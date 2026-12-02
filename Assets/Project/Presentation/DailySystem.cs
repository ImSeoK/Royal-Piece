using UnityEngine;
using System.Collections.Generic;
using System.Threading.Tasks;
using Chess.Core;

namespace Chess.Presentation
{
    /// <summary>
    /// 출석·일일/주간 미션·업적·우편 — 진행도와 지급은 전부 서버. 여기는 조회와 수령 요청만.
    ///
    /// 미션/업적/우편함 전용 UI가 생기기 전까지는 달성한 보상을 자동으로 수령한다 (autoClaimRewards).
    /// UI를 만들면 autoClaimRewards를 끄고 ClaimMissionAsync / ClaimAchievementAsync / ClaimAllMailAsync 를 버튼에 연결.
    /// </summary>
    public class DailySystem : MonoBehaviour
    {
        public static DailySystem Instance { get; private set; }

        [Tooltip("미션/업적/우편 UI가 생기기 전까지 달성 보상 자동 수령")]
        public bool autoClaimRewards = true;

        /// <summary>메인메뉴 "N승 미션" 표시 기준 미션 id (서버 config daily.missions)</summary>
        public const string WIN_MISSION_ID = "win3";

        bool _claiming;
        bool _mailChecked;

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }

        void Start()
        {
            if (Instance != this) return;
            FirebaseManager.Instance?.SubscribeDataChanged(OnServerData);
        }

        void OnDestroy()
        {
            if (Instance == this) FirebaseManager.Instance?.UnsubscribeDataChanged(OnServerData);
        }

        static FirestorePlayerData Data => FirebaseManager.Instance?.CachedData;

        // ─── 출석 ──────────────────────────────────────────────────

        public bool IsDailyBonusClaimed()
        {
            var d = Data;
            return d != null && d.IsDailyCurrent && d.daily.attended;
        }

        /// <summary>오늘 출석 보상 수령 (서버). 성공 시 true.</summary>
        public async Task<bool> ClaimDailyBonusAsync()
        {
            if (IsDailyBonusClaimed()) return false;
            var r = await ServerApi.Call("claimAttendance");
            if (!r.ok) return false;
            var bonus = r.Dict("cumulativeBonus");
            Debug.Log($"[DailySystem] 출석 {r.Int("totalDays")}일째" + (bonus != null ? $" — 누적 보너스 +{bonus["gems"]}젬" : ""));
            return true;
        }

        // ─── 일일 미션 (메인메뉴 표시용) ────────────────────────────

        static int DailyStat(string stat)
        {
            var d = Data;
            return d != null && d.IsDailyCurrent ? d.daily.Get(stat) : 0;
        }

        static EconomyConfig.Mission WinMission => EconomyConfig.DailyMissions.Find(m => m.id == WIN_MISSION_ID);

        public int GetMissionTarget() => WinMission?.target ?? 3;
        public int GetMissionWins()   => DailyStat("wins");

        public bool IsMissionClaimed()
        {
            var d = Data;
            return d != null && d.IsDailyCurrent && d.daily.claimed.Contains(WIN_MISSION_ID);
        }

        public bool IsMissionComplete() => GetMissionWins() >= GetMissionTarget();

        // ─── 수령 ──────────────────────────────────────────────────

        public Task<ServerApi.Result> ClaimMissionAsync(string period, string id)
            => ServerApi.Call("claimMission", new Dictionary<string, object> { { "period", period }, { "id", id } });

        public Task<ServerApi.Result> ClaimAchievementAsync(string id)
            => ServerApi.Call("claimAchievement", new Dictionary<string, object> { { "id", id } });

        public Task<ServerApi.Result> ClaimAllMailAsync()
            => ServerApi.Call("claimMail");

        /// <summary>AI 대전 결과 보고 — 재화 지급 없음, 업적(AI 승리 누적) 진행용</summary>
        public void ReportAiGame(bool won)
        {
            if (FirebaseManager.Instance == null || !FirebaseManager.Instance.IsServerAvailable) return;
            _ = ServerApi.Call("reportAiGame", new Dictionary<string, object> { { "won", won } });
        }

        // ─── 자동 수령 (전용 UI 생기기 전까지) ──────────────────────

        void OnServerData(FirestorePlayerData data)
        {
            if (!autoClaimRewards || data == null || _claiming) return;
            _ = AutoClaimAsync(data);
        }

        async Task AutoClaimAsync(FirestorePlayerData data)
        {
            _claiming = true;
            try
            {
                if (data.IsDailyCurrent)
                    foreach (var m in EconomyConfig.DailyMissions)
                        if (data.daily.Get(m.stat) >= m.target && !data.daily.claimed.Contains(m.id))
                            await LogClaim(await ClaimMissionAsync("daily", m.id), $"일일 미션 {m.id}");

                foreach (var m in EconomyConfig.WeeklyMissions)
                    if (data.weekly.Get(m.stat) >= m.target && !data.weekly.claimed.Contains(m.id))
                        await LogClaim(await ClaimMissionAsync("weekly", m.id), $"주간 미션 {m.id}");

                foreach (var a in EconomyConfig.Achievements)
                    if (data.Stat(a.stat) >= a.target && !data.achievementsClaimed.Contains(a.id))
                        await LogClaim(await ClaimAchievementAsync(a.id), $"업적 {a.id}");

                // 우편(시즌 보상·승급 보상)은 접속 시 1회 + 랭크 변화 시 확인
                if (!_mailChecked)
                {
                    _mailChecked = true;
                    await LogClaim(await ClaimAllMailAsync(), "우편");
                }
            }
            finally { _claiming = false; }
        }

        int _lastRankBest = -1;

        Task LogClaim(ServerApi.Result r, string label)
        {
            if (r.ok)
            {
                var g = r.Dict("granted");
                int gems = g != null && g.ContainsKey("gems") ? System.Convert.ToInt32(g["gems"]) : 0;
                int cur  = g != null && g.ContainsKey("currency") ? System.Convert.ToInt32(g["currency"]) : 0;
                if (gems > 0 || cur > 0) Debug.Log($"[DailySystem] {label} 수령: +{gems}젬 +{cur}골드");
            }
            // 승급 우편은 대전 중 생성되므로, 최고 디비전이 바뀌면 다음 갱신 때 우편을 다시 확인
            var d = Data;
            if (d != null && d.rankBestDivision != _lastRankBest)
            {
                if (_lastRankBest >= 0) _mailChecked = false;
                _lastRankBest = d.rankBestDivision;
            }
            return Task.CompletedTask;
        }

        /// <summary>메인메뉴 진입 시 호출 — 우편(주간 시즌 보상 등)을 다시 확인</summary>
        public void RecheckMail()
        {
            _mailChecked = false;
            if (Data != null) OnServerData(Data);
        }
    }
}
