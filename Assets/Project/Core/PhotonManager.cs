using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using Fusion;
using Fusion.Sockets;
using Fusion.Photon.Realtime;

namespace Chess.Core
{
    /// <summary>
    /// Photon Fusion 매칭 관리자.
    /// Shared 모드: Photon 클라우드가 방을 유지하고 두 플레이어가 동등하게 참가 (방장 기기가 서버 역할을 하지 않음).
    /// → 한쪽이 나가도 방이 남아, 남은 쪽은 OnPlayerLeft(상대 이탈)를 확실히 받음.
    /// Normal: 속성(gameMode)이 일치하는 세션에 무작위 참가, 없으면 생성.
    /// Ranked: 점수 기반 매칭 — 100점 버킷, 1분마다 ±N 확장.
    /// </summary>
    public class PhotonManager : MonoBehaviour, INetworkRunnerCallbacks
    {
        public static PhotonManager Instance { get; private set; }

        public event Action OnMatchReady;
        public event Action<string> OnMatchFailed;
        /// <summary>대전 중 상대가 나감 (Shared 모드: 상대의 정상 종료·강제 종료 모두 OnPlayerLeft로 들어옴)</summary>
        public event Action OnOpponentLeft;
        /// <summary>대전 중 내 연결이 끊김 (Shared 모드: 내 Photon 클라우드 연결이 끊긴 경우만 해당)</summary>
        public event Action<string> OnConnectionLost;

        /// <summary>Shared 모드의 마스터 클라이언트 여부 (씬 로드 담당일 뿐, 서버 역할은 아님)</summary>
        public bool IsHost { get; private set; }
        public NetworkRunner Runner => _runner;

        NetworkRunner _runner;
        bool _matchReadyFired;

        // ─── 랭크 매칭 전용 ────────────────────────────────────────
        bool _isRanked;
        int  _myScore;
        int  _tolerance;          // 현재 허용 점수 차 (0 → 100 → 200 → ...)
        bool _migrating;          // 세션 전환 중 플래그 (중복 방지)
        Coroutine _expandRoutine;

        /// <summary>
        /// 대전 규칙 버전. 전투 규칙·동기화 데이터가 바뀌어 구버전과 같이 두면 디싱크가 나는 업데이트일 때만 올린다.
        /// Photon AppVersion으로 쓰여 버전이 다르면 서로 세션을 아예 보지 못한다 (구버전 빌드 = 빈 AppVersion).
        /// UI·버그 수정만 있는 업데이트는 올리지 않음 → 구·신 버전끼리 계속 매칭됨.
        /// </summary>
        public const string MATCH_RULE_VERSION = "r4";  // r2 = v1.0.1 (D.C 부활·시간 초과 무작위 이동) / r3 = 인챈터 패시브 4종·상시 패시브 8종 Always / r4 = 기물 이름 JS→J (덱 이름 통신)

        const int BUCKET_SIZE    = 100;  // 버킷 간격
        const int EXPAND_SECONDS = 60;   // 확장 주기

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        // ─── 외부 진입점 ───────────────────────────────────────────

        public async void StartMatchmaking(GameMode mode)
        {
            _matchReadyFired = false;
            _migrating       = false;
            _isRanked        = (mode == GameMode.Ranked);
            _myScore         = _isRanked ? RankSystem.GetPoints() : 0;
            _tolerance       = 0;

            if (_expandRoutine != null) { StopCoroutine(_expandRoutine); _expandRoutine = null; }

            await ShutdownRunner();
            await CreateRunner();

            string modeKey = _isRanked ? "ranked" : "normal";
            var props = new Dictionary<string, SessionProperty> { ["gameMode"] = modeKey };
            if (_isRanked) props["rankScore"] = _myScore;

            var args = new StartGameArgs
            {
                GameMode          = Fusion.GameMode.Shared,
                PlayerCount       = 2,
                SceneManager      = _runner.GetComponent<NetworkSceneManagerDefault>(),
                SessionProperties = props,
                CustomPhotonAppSettings = VersionedAppSettings(),
            };

            Debug.Log($"[Photon] 매칭 시작: {modeKey}" + (_isRanked ? $" (점수={_myScore})" : ""));
            var result = await _runner.StartGame(args);

            if (!result.Ok)
            {
                Debug.LogError($"[Photon] StartGame 실패: {result.ShutdownReason}");
                OnMatchFailed?.Invoke(result.ShutdownReason.ToString());
                return;
            }

            if (_isRanked)
                _expandRoutine = StartCoroutine(ExpandTolerance());
        }

        public void LoadGameScene()
        {
            // Shared: 마스터 클라이언트(씬 권한자)만 씬을 로드하고, 상대는 자동으로 따라옴
            if (_runner == null || !_runner.IsSceneAuthority) return;
            _runner.LoadScene(SceneRef.FromIndex(4));
        }

        public async void Disconnect()
        {
            if (_expandRoutine != null) { StopCoroutine(_expandRoutine); _expandRoutine = null; }
            await ShutdownRunner();
        }

        // ─── 랭크 매칭 — 버킷 확장 코루틴 ────────────────────────

        IEnumerator ExpandTolerance()
        {
            while (!_matchReadyFired)
            {
                yield return new WaitForSeconds(EXPAND_SECONDS);
                if (_matchReadyFired) yield break;

                _tolerance += BUCKET_SIZE;
                Debug.Log($"[Photon] 랭크 범위 확장: ±{_tolerance}점");
                // OnSessionListUpdated가 다음 업데이트에서 자동으로 새 세션 탐색
            }
        }

        // ─── INetworkRunnerCallbacks ────────────────────────────────

        public void OnPlayerJoined(NetworkRunner runner, PlayerRef player)
        {
            IsHost = runner.IsSharedModeMasterClient;
            int count = 0;
            foreach (var _ in runner.ActivePlayers) count++;
            Debug.Log($"[Photon] 플레이어 입장 (총 {count}명, IsHost={IsHost})");

            if (count >= 2 && !_matchReadyFired)
            {
                _matchReadyFired = true;
                if (_expandRoutine != null) { StopCoroutine(_expandRoutine); _expandRoutine = null; }
                Debug.Log("[Photon] 2인 매칭 완료 → OnMatchReady");
                OnMatchReady?.Invoke();
            }
        }

        public void OnPlayerLeft(NetworkRunner runner, PlayerRef player)
        {
            Debug.Log($"[Photon] 플레이어 퇴장: {player}");
            if (player != runner.LocalPlayer)
                OnOpponentLeft?.Invoke();
        }

        public void OnShutdown(NetworkRunner runner, ShutdownReason shutdownReason)
        {
            Debug.Log($"[Photon] Shutdown: {shutdownReason}");
            if (shutdownReason != ShutdownReason.Ok &&
                shutdownReason != ShutdownReason.OperationCanceled)
            {
                OnMatchFailed?.Invoke(shutdownReason.ToString());
                OnConnectionLost?.Invoke(shutdownReason.ToString());
            }
        }

        public void OnConnectedToServer(NetworkRunner runner)
            => Debug.Log("[Photon] 서버 연결됨");

        public void OnDisconnectedFromServer(NetworkRunner runner, NetDisconnectReason reason)
        {
            Debug.Log($"[Photon] 서버 연결 끊김: {reason}");
            // Shared 모드: 상대 이탈은 OnPlayerLeft로 따로 들어온다.
            // 여기로 오는 것은 내 Photon 클라우드 연결이 끊긴 경우 → 내 연결 끊김으로 처리
            OnConnectionLost?.Invoke(reason.ToString());
        }

        public void OnConnectFailed(NetworkRunner runner, NetAddress remoteAddress, NetConnectFailedReason reason)
        {
            Debug.LogError($"[Photon] 연결 실패: {reason}");
            OnMatchFailed?.Invoke(reason.ToString());
        }

        /// <summary>
        /// 랭크 매칭 핵심: 세션 목록에서 ±tolerance 범위 안 세션 탐색.
        /// 두 호스트가 서로 발견했을 때 낮은 점수가 높은 점수 쪽으로 이동
        /// (동점 시 세션 이름 사전순 — 결정론적 충돌 해소).
        /// </summary>
        public async void OnSessionListUpdated(NetworkRunner runner, List<SessionInfo> sessionList)
        {
            if (!_isRanked || _matchReadyFired || _migrating || _tolerance == 0) return;
            // 내 세션에 혼자 대기 중일 때만 탐색 (이미 상대가 들어왔으면 불필요)
            int players = 0;
            foreach (var _ in runner.ActivePlayers) players++;
            if (players > 1) return;

            foreach (var session in sessionList)
            {
                if (!session.IsOpen || session.PlayerCount >= 2) continue;
                if (session.Name == runner.SessionInfo?.Name) continue;  // 내 세션 제외
                if (!session.Properties.TryGetValue("rankScore", out var prop)) continue;

                int hostScore = (int)prop;
                if (Mathf.Abs(hostScore - _myScore) > _tolerance) continue;

                // 충돌 해소: 내 점수가 더 낮거나, 동점일 때 내 세션명이 사전순으로 앞이면 내가 이동
                bool iShouldMigrate = _myScore < hostScore ||
                    (_myScore == hostScore &&
                     string.Compare(runner.SessionInfo?.Name, session.Name, StringComparison.Ordinal) < 0);

                if (!iShouldMigrate) continue;

                _migrating = true;
                Debug.Log($"[Photon] 적합한 세션 발견 → 이동: 상대점수={hostScore}, 내점수={_myScore}, 허용범위=±{_tolerance}");
                await MigrateToSession(session.Name);
                return;
            }
        }

        // ─── 내부 유틸 ─────────────────────────────────────────────

        async Task MigrateToSession(string sessionName)
        {
            await ShutdownRunner();
            await CreateRunner();

            var args = new StartGameArgs
            {
                GameMode     = Fusion.GameMode.Shared,
                SessionName  = sessionName,
                SceneManager = _runner.GetComponent<NetworkSceneManagerDefault>(),
                CustomPhotonAppSettings = VersionedAppSettings(),
            };

            Debug.Log($"[Photon] 세션 합류: {sessionName}");
            var result = await _runner.StartGame(args);

            if (!result.Ok)
            {
                Debug.LogError($"[Photon] 세션 합류 실패: {result.ShutdownReason}");
                _migrating = false;
                // 실패 시 일반 매칭으로 복귀
                StartMatchmaking(GameMode.Ranked);
            }
        }

        /// <summary>전역 Photon 설정 복사본에 대전 규칙 버전을 AppVersion으로 넣는다 (매칭 풀 분리)</summary>
        static FusionAppSettings VersionedAppSettings()
        {
            var settings = new FusionAppSettings();
            PhotonAppSettings.Global.AppSettings.CopyTo(settings);
            settings.AppVersion = MATCH_RULE_VERSION;
            return settings;
        }

        async Task ShutdownRunner()
        {
            if (_runner == null) return;
            _runner.RemoveCallbacks(this);
            await _runner.Shutdown();
            _runner = null;
        }

        async Task CreateRunner()
        {
            // 이전 NetworkRunner 오브젝트 정리
            var old = GameObject.Find("NetworkRunner");
            if (old != null) Destroy(old);

            await Task.Yield();  // 프레임 넘겨서 Destroy 반영

            var runnerGO = new GameObject("NetworkRunner");
            DontDestroyOnLoad(runnerGO);
            _runner = runnerGO.AddComponent<NetworkRunner>();
            _runner.ProvideInput = true;
            _runner.AddCallbacks(this);
            runnerGO.AddComponent<NetworkSceneManagerDefault>();
        }

        // 사용하지 않는 콜백
        public void OnConnectRequest(NetworkRunner runner, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token) { }
        public void OnCustomAuthenticationResponse(NetworkRunner runner, Dictionary<string, object> data) { }
        public void OnHostMigration(NetworkRunner runner, HostMigrationToken hostMigrationToken) { }
        public void OnInput(NetworkRunner runner, NetworkInput input) { }
        public void OnInputMissing(NetworkRunner runner, PlayerRef player, NetworkInput input) { }
        public void OnObjectEnterAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
        public void OnObjectExitAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
        public void OnReliableDataProgress(NetworkRunner runner, PlayerRef player, ReliableKey key, float progress) { }
        public void OnReliableDataReceived(NetworkRunner runner, PlayerRef player, ReliableKey key, ReadOnlySpan<byte> data) { }
        public void OnSceneLoadDone(NetworkRunner runner) { }
        public void OnSceneLoadStart(NetworkRunner runner) { }
    }
}
