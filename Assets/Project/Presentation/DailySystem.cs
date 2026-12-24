using UnityEngine;
using System.Collections.Generic;
using System.Threading.Tasks;
using Chess.Core;

namespace Chess.Presentation
{
    /// <summary>
    /// 출석·일일/주간 미션·업적·우편 — 진행도와 지급은 전부 서버. 여기는 조회와 수령 요청만.
    /// 표시는 메인메뉴 임무판(MainMissionBoard)·우편함(MailboxPopup). 보상은 플레이어가 [받기]로 직접 수령.
    /// </summary>
    public class DailySystem : MonoBehaviour
    {
        public static DailySystem Instance { get; private set; }

        public enum Period { Daily, Weekly, Achievement }

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            DontDestroyOnLoad(gameObject);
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
            if (!r.ok) { Toast.Show(string.IsNullOrEmpty(r.error) ? "출석 보상을 받지 못했습니다." : r.error); return false; }
            var bonus = r.Dict("cumulativeBonus");
            int days  = r.Int("totalDays");
            string msg = $"출석 {days}일째  {GrantedText(r)}";
            if (bonus != null) msg += $"\n누적 출석 보너스 +{System.Convert.ToInt32(bonus["gems"]):N0} 젬";
            Toast.Show(msg, 2.5f);
            return true;
        }

        // ─── 미션·업적 조회 ─────────────────────────────────────────

        public static List<EconomyConfig.Mission> List(Period p) => p switch
        {
            Period.Daily  => EconomyConfig.DailyMissions,
            Period.Weekly => EconomyConfig.WeeklyMissions,
            _             => EconomyConfig.Achievements,
        };

        /// <summary>현재 진행 수치 (기간이 지난 블록이면 0)</summary>
        public static int Progress(Period p, EconomyConfig.Mission m)
        {
            var d = Data;
            if (d == null) return 0;
            return p switch
            {
                Period.Daily  => d.IsDailyCurrent  ? d.daily.Get(m.stat)  : 0,
                Period.Weekly => d.IsWeeklyCurrent ? d.weekly.Get(m.stat) : 0,
                _             => d.Stat(m.stat),
            };
        }

        public static bool IsClaimed(Period p, EconomyConfig.Mission m)
        {
            var d = Data;
            if (d == null) return false;
            return p switch
            {
                Period.Daily  => d.IsDailyCurrent  && d.daily.claimed.Contains(m.id),
                Period.Weekly => d.IsWeeklyCurrent && d.weekly.claimed.Contains(m.id),
                _             => d.achievementsClaimed.Contains(m.id),
            };
        }

        public static bool CanClaim(Period p, EconomyConfig.Mission m)
            => Data != null && Progress(p, m) >= m.target && !IsClaimed(p, m);

        public static int ClaimableCount(Period p)
        {
            int n = 0;
            foreach (var m in List(p)) if (CanClaim(p, m)) n++;
            return n;
        }

        public static int MailPending => Data?.mailPending ?? 0;

        /// <summary>미션·업적 표시 이름 (stat + 목표치로 생성 — 서버 설정이 바뀌어도 따라감)</summary>
        public static string DisplayName(Period p, EconomyConfig.Mission m)
        {
            int t = m.target;
            switch (m.stat)
            {
                case "games":        return p == Period.Achievement ? $"누적 {t}판 플레이" : $"{t}판 플레이하기";
                case "wins":         return $"{t}회 승리하기";
                case "completeDays": return $"일일 임무 모두 완료 {t}일";
                case "rankedGames":  return $"랭크전 {t}판 플레이";
                case "aiWins":       return $"AI 대전 {t}승";
                case "aiGames":      return $"AI 대전 {t}판";
                case "onlineWins":   return $"온라인 대전 {t}승";
                case "rankedWins":   return $"랭크전 {t}승";
                default:             return $"{m.id} ({t})";
            }
        }

        /// <summary>보상 문구 — "+40 젬" / "+150 로얄" / "+40 젬 +100 로얄"</summary>
        public static string RewardText(int gems, int currency)
        {
            var sb = new System.Text.StringBuilder();
            if (gems > 0)     sb.Append($"+{gems:N0} 젬");
            if (currency > 0) sb.Append(sb.Length > 0 ? " " : "").Append($"+{currency:N0} 로얄");
            return sb.ToString();
        }

        /// <summary>서버 수령 결과의 granted → 토스트 문구</summary>
        public static string GrantedText(ServerApi.Result r)
        {
            var g = r.Dict("granted");
            int gems = g != null && g.ContainsKey("gems") ? System.Convert.ToInt32(g["gems"]) : 0;
            int cur  = g != null && g.ContainsKey("currency") ? System.Convert.ToInt32(g["currency"]) : 0;
            return RewardText(gems, cur);
        }

        // ─── 수령 ──────────────────────────────────────────────────

        public Task<ServerApi.Result> ClaimMissionAsync(string period, string id)
            => ServerApi.Call("claimMission", new Dictionary<string, object> { { "period", period }, { "id", id } });

        public Task<ServerApi.Result> ClaimAchievementAsync(string id)
            => ServerApi.Call("claimAchievement", new Dictionary<string, object> { { "id", id } });

        public Task<ServerApi.Result> ClaimAsync(Period p, EconomyConfig.Mission m) => p switch
        {
            Period.Daily  => ClaimMissionAsync("daily",  m.id),
            Period.Weekly => ClaimMissionAsync("weekly", m.id),
            _             => ClaimAchievementAsync(m.id),
        };

        /// <summary>mailId가 있으면 그 한 통, 없으면 받을 수 있는 우편 전부</summary>
        public Task<ServerApi.Result> ClaimMailAsync(string mailId = null)
            => ServerApi.Call("claimMail", mailId == null ? null
                              : new Dictionary<string, object> { { "mailId", mailId } });

        /// <summary>AI 대전 결과 보고 — 재화 지급 없음, 업적(AI 승리 누적) 진행용</summary>
        public void ReportAiGame(bool won)
        {
            if (FirebaseManager.Instance == null || !FirebaseManager.Instance.IsServerAvailable) return;
            _ = ServerApi.Call("reportAiGame", new Dictionary<string, object> { { "won", won } });
        }
    }
}
