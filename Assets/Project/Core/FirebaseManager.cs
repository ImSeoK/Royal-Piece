using UnityEngine;
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Firebase;
using Firebase.Auth;
using Firebase.Firestore;
using Google;
using AppleAuth;
using AppleAuth.Enums;
using AppleAuth.Interfaces;
using AppleAuth.Native;

namespace Chess.Core
{
    /// <summary>
    /// 서버(users/{uid}) 플레이어 데이터. 게임 데이터는 서버만 수정하고, 클라이언트는 실시간 리스너로 받아 표시만 함.
    /// </summary>
    public class FirestorePlayerData
    {
        public int currency;
        public int gems;
        public List<OwnedUnitEntry> ownedUnits = new List<OwnedUnitEntry>();
        public int rankPoints;
        public int rankStreak;
        public int rankBestDivision;
        public int pity;
        public PeriodState daily  = new PeriodState();
        public PeriodState weekly = new PeriodState();
        public int attendanceDays;
        public int mailPending;     // 안 받은 우편 수 (서버가 우편 생성·수령 때 갱신)
        public Dictionary<string, int> stats = new Dictionary<string, int>();
        public List<string> achievementsClaimed = new List<string>();
        public string email = "";

        /// <summary>daily 블록이 오늘(05:00 KST 기준) 것인지. 아니면 표시상 0으로 취급.</summary>
        public bool IsDailyCurrent => daily.key == EconomyConfig.TodayKey();

        /// <summary>weekly 블록이 이번 주(월요일 05:00 KST 기준) 것인지</summary>
        public bool IsWeeklyCurrent => weekly.key == EconomyConfig.WeekKey();

        public int Stat(string key) => stats.TryGetValue(key, out var v) ? v : 0;
    }

    /// <summary>일일/주간 미션 진행 상태</summary>
    public class PeriodState
    {
        public string key = "";
        public int games, wins, completeDays, rankedGames;
        public bool attended;
        public List<string> claimed = new List<string>();

        public int Get(string stat)
        {
            switch (stat)
            {
                case "games":        return games;
                case "wins":         return wins;
                case "completeDays": return completeDays;
                case "rankedGames":  return rankedGames;
                default:             return 0;
            }
        }
    }

    public class OwnedUnitEntry
    {
        public string instanceId;
        public string unitName;
        public int    enhanceLevel;
    }

    public class FirebaseManager : MonoBehaviour
    {
        public static FirebaseManager Instance { get; private set; }

        [Header("Google Sign-In")]
        [Tooltip("Firebase Console → Authentication → Google → Web client ID")]
        public string googleWebClientId;

        public bool   IsInitialized { get; private set; }
        public bool   IsLoggedIn    => _auth?.CurrentUser != null || _cloneTestUID != null;
        public bool   IsAnonymous   => _cloneTestUID == null && (_auth?.CurrentUser?.IsAnonymous ?? false);
        public string UID           => _cloneTestUID ?? _auth?.CurrentUser?.UserId;
        public string Email         => (!string.IsNullOrEmpty(_auth?.CurrentUser?.Email))
                                        ? _auth.CurrentUser.Email
                                        : CachedData?.email ?? "";

        /// <summary>현재 로그인 제공자 반환. "google.com" / "apple.com" / "anonymous" / ""</summary>
        public string GetProvider()
        {
            if (_auth?.CurrentUser == null) return "";
            foreach (var info in _auth.CurrentUser.ProviderData)
            {
                if (info.ProviderId == "google.com") return "google.com";
                if (info.ProviderId == "apple.com")  return "apple.com";
            }
            return _auth.CurrentUser.IsAnonymous ? "anonymous" : "";
        }

        string _cloneTestUID;

        /// <summary>로그인 완료 시 (UID 전달)</summary>
        public event Action<string> OnLoginSuccess;
        /// <summary>로그인 실패 시 (에러 메시지 전달)</summary>
        public event Action<string> OnLoginFailed;
        /// <summary>Firebase 초기화 완료 + 기존 세션 없음 → 로그인 버튼 표시 신호</summary>
        public event Action OnFirebaseReady;
        /// <summary>서버 데이터 첫 로드 완료 시 (1회). null이면 서버 사용 불가(오프라인/클론).</summary>
        public event Action<FirestorePlayerData> OnDataReady;
        /// <summary>서버 데이터가 바뀔 때마다 (재화·유닛·랭크 등). 실시간 리스너.</summary>
        public event Action<FirestorePlayerData> OnDataChanged;
        /// <summary>계정 연동 완료 시 (UID 전달)</summary>
        public event Action<string> OnLinkSuccess;
        /// <summary>계정 연동 실패 시 (에러 메시지 전달)</summary>
        public event Action<string> OnLinkFailed;

        /// <summary>가장 최근 로드된 서버 데이터</summary>
        public FirestorePlayerData CachedData { get; private set; }

        FirebaseAuth      _auth;
        FirebaseFirestore _db;
        IAppleAuthManager _appleAuthManager;
        ListenerRegistration _userListener;

        /// <summary>서버 함수/Firestore를 실제로 쓸 수 있는 상태인지 (ParrelSync 클론은 false)</summary>
        public bool IsServerAvailable => _auth != null && _db != null;

        bool _firebaseReady;
        bool _dataLoadAttempted;

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            if (AppleAuthManager.IsCurrentPlatformSupported)
                _appleAuthManager = new AppleAuthManager(new PayloadDeserializer());

#if UNITY_EDITOR
            if (ParrelSync.ClonesManager.IsClone())
            {
                IsInitialized      = true;
                _dataLoadAttempted = true;
                _firebaseReady     = true;
                _cloneTestUID      = "clone-test-uid-player1";
                Debug.Log("[Firebase] ParrelSync 클론 — Firebase 초기화 스킵");
                OnDataReady?.Invoke(null);
                return;
            }
#endif

            _ = InitializeAsync();
        }

        void Update()
        {
            _appleAuthManager?.Update();
        }

        /// <summary>
        /// 종료(에디터에서는 Play 정지) 시 실시간 리스너 정리.
        /// 참고: SDK 13.14.0은 에디터에서 Play 재진입(도메인 리로드) 시 네이티브 연결 때문에 멈추는 버그가 있었다.
        /// 13.16.0에서 SDK가 직접 정리하도록 수정됨 → 13.17.1로 업그레이드. 여기서는 리스너만 끊는다.
        /// (Firestore TerminateAsync를 Wait로 기다리면 메인 스레드를 막아 끝나지 않으므로 쓰지 않음)
        /// </summary>
        void OnApplicationQuit()
        {
            _userListener?.Stop();
            _userListener = null;
        }

        // ─── 초기화 ────────────────────────────────────────────────

        async Task InitializeAsync()
        {
            var status = await FirebaseApp.CheckAndFixDependenciesAsync();
            if (status != DependencyStatus.Available)
            {
                Debug.LogError($"[Firebase] 초기화 실패: {status}");
                OnLoginFailed?.Invoke($"Firebase 초기화 실패: {status}");
                return;
            }

            _auth = FirebaseAuth.DefaultInstance;
            _db   = FirebaseFirestore.DefaultInstance;

#if UNITY_EDITOR
            // 에디터는 에뮬레이터·실서버를 오가므로 PC 디스크 캐시를 쓰지 않음 (서로 섞이지 않게)
            _db.Settings.PersistenceEnabled = false;
            if (FirebaseEnv.UseEmulator)
            {
                _db.Settings.Host       = "127.0.0.1:8080";
                _db.Settings.SslEnabled = false;
                Debug.Log("[Firebase] Firestore 에뮬레이터 연결 (127.0.0.1:8080)");
            }
#endif

            IsInitialized = true;
            Debug.Log("[Firebase] 초기화 완료");

            // 기존 세션 유지 중 → 자동 로그인
            if (_auth.CurrentUser != null)
            {
                string uid = _auth.CurrentUser.UserId;
                Debug.Log($"[Firebase] 기존 세션 유지: {uid}");
                SaveUID(uid);
                OnLoginSuccess?.Invoke(uid);
                await LoadAndBroadcastAsync(uid);
                return;
            }

            // 세션 없음 → 로그인 화면에 버튼 표시 신호
            _firebaseReady = true;
            OnFirebaseReady?.Invoke();
        }

        // ─── 로그인 방법 ───────────────────────────────────────────

        /// <summary>
        /// GoogleSignIn 설정은 최초 1회만 — 플러그인이 인스턴스 생성 후 새 설정 객체를 넣으면 예외를 냄
        /// (이전엔 매 시도마다 새로 넣어 두 번째 로그인부터 실패 신호 없이 멈춤)
        /// </summary>
        void EnsureGoogleConfig()
        {
            if (GoogleSignIn.Configuration != null) return;
            GoogleSignIn.Configuration = new GoogleSignInConfiguration
            {
                WebClientId    = googleWebClientId,
                RequestIdToken = true,
                UseGameSignIn  = false,
            };
        }

        /// <summary>Google 계정으로 로그인</summary>
        public async Task SignInWithGoogleAsync()
        {
            if (string.IsNullOrEmpty(googleWebClientId))
            {
                OnLoginFailed?.Invoke("googleWebClientId가 설정되지 않았습니다.");
                return;
            }

            try
            {
                EnsureGoogleConfig();
                GoogleSignInUser googleUser = await GoogleSignIn.DefaultInstance.SignIn();
                Credential credential = GoogleAuthProvider.GetCredential(googleUser.IdToken, null);
                await SignInWithFirebaseCredentialAsync(credential);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Firebase] Google 로그인 실패: {e.Message}");
                OnLoginFailed?.Invoke(e.Message);
            }
        }

        /// <summary>게스트(익명) 계정에 Google 계정을 연동. 기존 데이터 유지.</summary>
        public async Task LinkWithGoogleAsync()
        {
            if (string.IsNullOrEmpty(googleWebClientId))
            {
                OnLinkFailed?.Invoke("googleWebClientId가 설정되지 않았습니다.");
                return;
            }

            if (_auth?.CurrentUser == null || !_auth.CurrentUser.IsAnonymous)
            {
                OnLinkFailed?.Invoke("게스트 계정이 아닙니다.");
                return;
            }

            try
            {
                EnsureGoogleConfig();
                GoogleSignInUser googleUser = await GoogleSignIn.DefaultInstance.SignIn();
                Credential credential = GoogleAuthProvider.GetCredential(googleUser.IdToken, null);
                var result = await _auth.CurrentUser.LinkWithCredentialAsync(credential);
                string uid = result.User.UserId;
                Debug.Log($"[Firebase] 계정 연동 완료: {uid}");
                SaveUID(uid);
                OnLinkSuccess?.Invoke(uid);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Firebase] 계정 연동 실패: {e.Message}");
                OnLinkFailed?.Invoke(e.Message);
            }
        }

        /// <summary>게스트 계정에 Apple ID를 연동 (iOS 전용). 기존 데이터 유지.</summary>
        public void LinkWithAppleAsync()
        {
            if (_appleAuthManager == null)
            {
                OnLinkFailed?.Invoke("이 기기에서는 Apple 로그인을 지원하지 않습니다.");
                return;
            }

            if (_auth?.CurrentUser == null || !_auth.CurrentUser.IsAnonymous)
            {
                OnLinkFailed?.Invoke("게스트 계정이 아닙니다.");
                return;
            }

            var loginArgs = new AppleAuthLoginArgs(LoginOptions.IncludeEmail | LoginOptions.IncludeFullName);

            _appleAuthManager.LoginWithAppleId(loginArgs,
                credential =>
                {
                    var appleCredential = credential as IAppleIDCredential;
                    if (appleCredential == null)
                    {
                        OnLinkFailed?.Invoke("Apple 자격증명을 받지 못했습니다.");
                        return;
                    }
                    string identityToken = Encoding.UTF8.GetString(appleCredential.IdentityToken);
                    _ = LinkWithAppleTokenAsync(identityToken);
                },
                error =>
                {
                    Debug.LogError($"[Firebase] Apple 연동 실패: {error}");
                    OnLinkFailed?.Invoke(error.ToString());
                });
        }

        async Task LinkWithAppleTokenAsync(string identityToken)
        {
            try
            {
                Credential credential = OAuthProvider.GetCredential("apple.com", identityToken, null, null);
                var result = await _auth.CurrentUser.LinkWithCredentialAsync(credential);
                string uid   = result.User.UserId;
                string email = result.User.Email ?? "";
                Debug.Log($"[Firebase] Apple 연동 완료: {uid}");
                SaveUID(uid);
                if (!string.IsNullOrEmpty(email) && (CachedData != null) && string.IsNullOrEmpty(CachedData.email))
                    CachedData.email = email;
                OnLinkSuccess?.Invoke(uid);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Firebase] Apple 연동 실패: {e.Message}");
                OnLinkFailed?.Invoke(e.Message);
            }
        }

        /// <summary>Apple ID로 로그인 (iOS 전용)</summary>
        public void SignInWithAppleAsync()
        {
            if (_appleAuthManager == null)
            {
                OnLoginFailed?.Invoke("이 기기에서는 Apple 로그인을 지원하지 않습니다.");
                return;
            }

            var loginArgs = new AppleAuthLoginArgs(LoginOptions.IncludeEmail | LoginOptions.IncludeFullName);

            _appleAuthManager.LoginWithAppleId(loginArgs,
                credential =>
                {
                    var appleCredential = credential as IAppleIDCredential;
                    if (appleCredential == null)
                    {
                        OnLoginFailed?.Invoke("Apple 자격증명을 받지 못했습니다.");
                        return;
                    }
                    string identityToken = Encoding.UTF8.GetString(appleCredential.IdentityToken);
                    _ = SignInWithAppleTokenAsync(identityToken);
                },
                error =>
                {
                    Debug.LogError($"[Firebase] Apple 로그인 실패: {error}");
                    OnLoginFailed?.Invoke(error.ToString());
                });
        }

        async Task SignInWithAppleTokenAsync(string identityToken)
        {
            try
            {
                Credential credential = OAuthProvider.GetCredential("apple.com", identityToken, null, null);
                await SignInWithFirebaseCredentialAsync(credential);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Firebase] Apple Firebase 인증 실패: {e.Message}");
                OnLoginFailed?.Invoke(e.Message);
            }
        }

        /// <summary>게스트(익명)로 로그인</summary>
        public async Task SignInAnonymouslyAsync()
        {
            try
            {
                var result = await _auth.SignInAnonymouslyAsync();
                string uid = result.User.UserId;
                Debug.Log($"[Firebase] 익명 로그인 완료: {uid}");
                SaveUID(uid);
                OnLoginSuccess?.Invoke(uid);
                await LoadAndBroadcastAsync(uid);
            }
            catch (Exception e)
            {
                Debug.LogError($"[Firebase] 익명 로그인 실패: {e.Message}");
                OnLoginFailed?.Invoke(e.Message);
            }
        }

        async Task SignInWithFirebaseCredentialAsync(Credential credential)
        {
            var result = await _auth.SignInWithCredentialAsync(credential);
            string uid   = result.UserId;
            string email = result.Email ?? "";
            Debug.Log($"[Firebase] 로그인 완료: {uid}");
            SaveUID(uid);
            OnLoginSuccess?.Invoke(uid);
            await LoadAndBroadcastAsync(uid, email);
        }

        // ─── 데이터 로드 ───────────────────────────────────────────

        async Task LoadAndBroadcastAsync(string uid, string email = "")
        {
            // 1) 서버에 플레이어 초기화 요청 (신규: 시작 재화·유닛 지급 / 기존: 빠진 필드 보충). 여러 번 불러도 안전.
            var init = await ServerApi.Call("initPlayer");
            if (!init.ok) Debug.LogError($"[Firebase] 플레이어 초기화 실패: {init.error}");

            // 2) 화면 표시용 경제 수치
            await EconomyConfig.LoadAsync();

            // 3) 유저 문서 실시간 구독 — 이후 서버가 바꾸는 모든 값이 자동 반영됨
            _pendingEmail = email;
            StartUserListener(uid);
        }

        string _pendingEmail = "";

        void StartUserListener(string uid)
        {
            _userListener?.Stop();
            // MetadataChanges.Include: 캐시 값과 서버 값이 같아도 "서버 확인됨" 이벤트를 받기 위함
            _userListener = _db.Collection("users").Document(uid).Listen(MetadataChanges.Include, snapshot =>
            {
                // 디스크 캐시에서 온 값은 옛 데이터일 수 있음 → 서버가 확인해 준 값만 사용
                if (snapshot.Metadata.IsFromCache) return;

                FirestorePlayerData data = snapshot.Exists ? Parse(snapshot.ToDictionary()) : new FirestorePlayerData();

                // Apple 첫 로그인 등 이메일이 서버에 없으면 저장 (클라이언트 쓰기 허용 필드)
                if (!string.IsNullOrEmpty(_pendingEmail) && string.IsNullOrEmpty(data.email))
                {
                    data.email = _pendingEmail;
                    UpdateClientFields(new Dictionary<string, object> { { "email", _pendingEmail } });
                }
                _pendingEmail = "";

                CachedData = data;
                if (!_dataLoadAttempted)
                {
                    _dataLoadAttempted = true;
                    Debug.Log($"[Firestore] 로드 완료: {data.ownedUnits.Count}개 유닛, {data.currency} 골드, {data.gems} 젬, {data.rankPoints}pt");
                    OnDataReady?.Invoke(data);
                }
                OnDataChanged?.Invoke(data);
            });
        }

        static FirestorePlayerData Parse(Dictionary<string, object> dict)
        {
            var data = new FirestorePlayerData
            {
                currency         = GetInt(dict, "currency"),
                gems             = GetInt(dict, "gems"),
                rankPoints       = GetInt(dict, "rankPoints"),
                rankStreak       = GetInt(dict, "rankStreak"),
                rankBestDivision = GetInt(dict, "rankBestDivision"),
                pity             = GetInt(dict, "pity"),
                mailPending      = GetInt(dict, "mailPending"),
                email            = dict.TryGetValue("email", out var em) ? em?.ToString() ?? "" : "",
                daily            = ParsePeriod(dict, "daily"),
                weekly           = ParsePeriod(dict, "weekly"),
            };

            if (dict.TryGetValue("attendance", out var at) && at is Dictionary<string, object> atd)
                data.attendanceDays = GetInt(atd, "totalDays");

            if (dict.TryGetValue("stats", out var st) && st is Dictionary<string, object> std)
                foreach (var kv in std) data.stats[kv.Key] = Convert.ToInt32(kv.Value);

            data.achievementsClaimed = GetStringList(dict, "achievementsClaimed");

            if (dict.TryGetValue("ownedUnits", out var rawUnits) && rawUnits is List<object> unitList)
            {
                foreach (var item in unitList)
                {
                    if (item is Dictionary<string, object> u)
                    {
                        data.ownedUnits.Add(new OwnedUnitEntry
                        {
                            instanceId   = u.TryGetValue("instanceId", out var id) ? id?.ToString() : Guid.NewGuid().ToString(),
                            unitName     = u.TryGetValue("unitName",   out var nm) ? nm?.ToString() : "",
                            enhanceLevel = GetInt(u, "enhanceLevel"),
                        });
                    }
                }
            }
            return data;
        }

        static PeriodState ParsePeriod(Dictionary<string, object> dict, string key)
        {
            var p = new PeriodState();
            if (!dict.TryGetValue(key, out var raw) || !(raw is Dictionary<string, object> d)) return p;
            p.key          = d.TryGetValue("key", out var k) ? k?.ToString() ?? "" : "";
            p.games        = GetInt(d, "games");
            p.wins         = GetInt(d, "wins");
            p.completeDays = GetInt(d, "completeDays");
            p.rankedGames  = GetInt(d, "rankedGames");
            p.attended     = d.TryGetValue("attended", out var a) && a is bool b && b;
            p.claimed      = GetStringList(d, "claimed");
            return p;
        }

        static int GetInt(Dictionary<string, object> d, string key)
            => d.TryGetValue(key, out var v) && v != null ? Convert.ToInt32(v) : 0;

        static List<string> GetStringList(Dictionary<string, object> d, string key)
        {
            var list = new List<string>();
            if (d.TryGetValue(key, out var v) && v is List<object> raw)
                foreach (var x in raw) if (x != null) list.Add(x.ToString());
            return list;
        }

        // ─── 클라이언트 쓰기 (표시용 필드만 — firestore.rules 허용 목록: email / nickname / settings) ───

        public void UpdateClientFields(Dictionary<string, object> fields)
        {
            if (!IsLoggedIn || !IsServerAvailable) return;
            _ = UpdateClientFieldsAsync(fields);
        }

        /// <summary>
        /// 강제 업데이트 기준: Firestore config/app 의 minVersionCode (이 빌드 번호 미만은 진행 차단).
        /// 문서·필드가 없거나 읽기 실패(오프라인 등)면 0 — 접속을 막지 않는 쪽으로 처리.
        /// </summary>
        public async Task<int> GetMinVersionCodeAsync()
        {
            if (!IsLoggedIn || !IsServerAvailable) return 0;
            try
            {
                var snap = await _db.Collection("config").Document("app").GetSnapshotAsync();
                if (snap.Exists && snap.TryGetValue("minVersionCode", out long min)) return (int)min;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Firestore] config/app 읽기 실패 — 업데이트 검사 생략: {e.Message}");
            }
            return 0;
        }

        /// <summary>우편함 한 통 (표시용)</summary>
        public class MailItem
        {
            public string id, title, body;
            public int gems, currency;
            public DateTime createdAt, expiresAt;
        }

        /// <summary>안 받은·기한 안 지난 우편 목록 (최근 순). 실패하면 null.</summary>
        public async Task<List<MailItem>> GetUnclaimedMailAsync()
        {
            string uid = UID;
            if (string.IsNullOrEmpty(uid) || !IsServerAvailable) return null;
            try
            {
                var snap = await _db.Collection("users").Document(uid).Collection("mail")
                                    .WhereEqualTo("claimed", false).Limit(100).GetSnapshotAsync();
                var now  = DateTime.UtcNow;
                var list = new List<MailItem>();
                foreach (var d in snap.Documents)
                {
                    var m = new MailItem { id = d.Id };
                    d.TryGetValue("title", out m.title);
                    d.TryGetValue("body",  out m.body);
                    if (d.TryGetValue("gems",     out long g)) m.gems     = (int)g;
                    if (d.TryGetValue("currency", out long c)) m.currency = (int)c;
                    if (d.TryGetValue("createdAt", out Timestamp ct)) m.createdAt = ct.ToDateTime();
                    if (d.TryGetValue("expiresAt", out Timestamp et)) m.expiresAt = et.ToDateTime();
                    if (m.expiresAt != default && m.expiresAt < now) continue;   // 기한 지남 — 서버도 지급 안 함
                    list.Add(m);
                }
                list.Sort((a, b) => b.createdAt.CompareTo(a.createdAt));
                return list;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Firestore] 우편 목록 읽기 실패: {e.Message}");
                return null;
            }
        }

        async Task UpdateClientFieldsAsync(Dictionary<string, object> fields)
        {
            string uid = UID;
            if (string.IsNullOrEmpty(uid)) return;
            try
            {
                await _db.Collection("users").Document(uid).UpdateAsync(fields);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Firestore] UpdateClientFields 실패: {e.Message}");
            }
        }

        // ─── 구독 헬퍼 ────────────────────────────────────────────

        /// <summary>Firebase 준비 완료(신규 유저) 구독. 이미 준비됐으면 즉시 콜백.</summary>
        public void SubscribeFirebaseReady(Action callback)
        {
            if (_firebaseReady)
                callback();
            else
                OnFirebaseReady += callback;
        }

        /// <summary>Firestore 데이터 로드 완료 구독. 이미 완료됐으면 즉시 콜백.</summary>
        public void SubscribeDataReady(Action<FirestorePlayerData> callback)
        {
            if (CachedData != null || _dataLoadAttempted)
                callback(CachedData);
            else
                OnDataReady += callback;
        }

        /// <summary>서버 데이터 변경 구독. 이미 데이터가 있으면 즉시 1회 콜백.</summary>
        public void SubscribeDataChanged(Action<FirestorePlayerData> callback)
        {
            OnDataChanged += callback;
            if (CachedData != null) callback(CachedData);
        }

        public void UnsubscribeDataChanged(Action<FirestorePlayerData> callback) => OnDataChanged -= callback;

        // ─── 유틸 ─────────────────────────────────────────────────

        static void SaveUID(string uid)
        {
            PlayerPrefs.SetString("firebase_uid", uid);
            PlayerPrefs.Save();
        }

        public static string GetCachedUID() => PlayerPrefs.GetString("firebase_uid", "");

        /// <summary>
        /// 기기 저장값(PlayerPrefs) 키를 계정별로: "{baseKey}_{uid}". 로그인 전이면 마지막 로그인 계정 uid 사용.
        /// 한 기기에서 계정을 바꿔도 다른 계정의 캐시·이름이 섞이지 않게 함.
        /// ParrelSync 클론은 서버 데이터가 없어서 원본 계정(같은 PC 저장소)의 캐시를 빌려 씀 — 에디터 테스트 전용.
        /// </summary>
        public static string AccountKey(string baseKey)
        {
            string uid = Instance != null ? Instance.UID : null;
            if (string.IsNullOrEmpty(uid) || uid.StartsWith("clone-test-")) uid = GetCachedUID();
            return string.IsNullOrEmpty(uid) ? baseKey : $"{baseKey}_{uid}";
        }

        /// <summary>
        /// 계정 삭제 (서버 deleteAccount: 유저 문서·우편·로그인 계정). 성공하면 이 계정의 기기 저장값을 지우고 로그아웃.
        /// 사운드 등 기기 설정은 남김. 호출한 쪽에서 성공 시 Login 씬으로 이동.
        /// </summary>
        public async Task<ServerApi.Result> DeleteAccountAsync()
        {
            string uid = UID;
            // 서버가 문서를 지우는 순간 리스너가 '빈 데이터'를 받아 화면·캐시가 0으로 바뀌지 않게 먼저 멈춤
            _userListener?.Stop();
            _userListener = null;

            var result = await ServerApi.Call("deleteAccount", new Dictionary<string, object> { { "confirm", true } });
            if (!result.ok)
            {
                if (!string.IsNullOrEmpty(uid)) StartUserListener(uid);   // 실패 → 원래대로
                return result;
            }

            // 계정별 기기 저장값: "{키}_{uid}" (AccountKey·DeckStorage 규칙)
            if (!string.IsNullOrEmpty(uid))
                foreach (var key in new[] { "PlayerInventory", "PlayerDeck", "rank_points", "player_name" })
                    PlayerPrefs.DeleteKey($"{key}_{uid}");
            Debug.Log($"[Firebase] 계정 삭제 완료: {uid}");
            SignOut();
            return result;
        }

        /// <summary>현재 세션 로그아웃. 로컬 캐시도 초기화.</summary>
        public void SignOut()
        {
            _userListener?.Stop();
            _userListener = null;
            _auth?.SignOut();
            _cloneTestUID      = null;
            CachedData         = null;
            _dataLoadAttempted = false;
            _firebaseReady     = true; // 이미 초기화된 상태 유지 → 로그인 씬에서 즉시 버튼 표시
            PlayerPrefs.DeleteKey("firebase_uid");
            PlayerPrefs.Save();
            Debug.Log("[Firebase] 로그아웃 완료");
        }
    }
}
