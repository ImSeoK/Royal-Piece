using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Chess.Core
{
    /// <summary>
    /// 화면 표시용 경제 수치. 실제 계산은 서버가 하고, 여기 값은 "얼마가 드는지/얼마를 받는지" 보여주는 용도.
    /// 로그인 후 서버(getEconomyConfig)에서 받아 갱신. 못 받으면 아래 기본값(서버 기본값과 동일) 사용.
    /// 기준: functions/src/config.js
    /// </summary>
    public static class EconomyConfig
    {
        public class Mission
        {
            public string id, stat;
            public int target, gems, currency;
        }

        // ─── 기본값 (서버 config.js와 동일하게 유지) ─────────────────
        public static int GachaSingleCost = 100;
        public static int GachaTenCost    = 900;
        public static int PityCap         = 100;
        public static Dictionary<UnitRarity, float> GachaRates = Rarity(60, 30, 8, 2);

        public static int EnhanceMaxLevel = 10;
        public static Dictionary<UnitRarity, float> EnhanceMaterials    = Rarity(3, 2, 2, 1);
        public static Dictionary<UnitRarity, float> EnhanceGoldPerLevel = Rarity(30, 60, 120, 200);

        public static Dictionary<UnitRarity, float> ExchangeMaterials = Rarity(5, 4, 3, 2);
        public static Dictionary<UnitRarity, float> ExchangeGold      = Rarity(100, 300, 800, 2000);

        public static Dictionary<UnitRarity, float> SellPrice = Rarity(50, 150, 400, 1000);

        public static int MatchGoldWin  = 80;
        public static int MatchGoldLoss = 30;

        public static int RankWin  = 45;
        public static int RankLoss = 30;
        public static int[] RankStreakBonus = { 0, 5, 10, 15, 20, 25 };

        public static int DailyResetHourKST = 5;
        public static int AttendanceGems = 40, AttendanceCurrency = 100;
        public static List<Mission> DailyMissions  = new List<Mission>
        {
            new Mission { id = "play1", stat = "games", target = 1, gems = 40 },
            new Mission { id = "play3", stat = "games", target = 3, gems = 60 },
            new Mission { id = "win1",  stat = "wins",  target = 1, gems = 60 },
            new Mission { id = "win3",  stat = "wins",  target = 3, currency = 150 },
        };
        public static List<Mission> WeeklyMissions = new List<Mission>
        {
            new Mission { id = "play10",     stat = "games",        target = 10, gems = 200 },
            new Mission { id = "win5",       stat = "wins",         target = 5,  gems = 200 },
            new Mission { id = "dailyDays4", stat = "completeDays", target = 4,  gems = 200 },
        };
        public static List<Mission> Achievements = new List<Mission>();

        public static bool Loaded { get; private set; }

        // ─── 계산 헬퍼 ──────────────────────────────────────────────
        public static int EnhanceCost(UnitRarity r, int currentLevel) => (int)EnhanceGoldPerLevel[r] * (currentLevel + 1);
        public static int EnhanceMaterialCount(UnitRarity r) => (int)EnhanceMaterials[r];
        public static int ExchangeMaterialCount(UnitRarity r) => (int)ExchangeMaterials[r];
        public static int ExchangeCost(UnitRarity r) => (int)ExchangeGold[r];
        public static int GetSellPrice(UnitRarity r) => (int)SellPrice[r];

        public static int StreakBonus(int streak)
        {
            if (RankStreakBonus.Length == 0) return 0;
            int i = Mathf.Clamp(streak, 1, RankStreakBonus.Length) - 1;
            return RankStreakBonus[i];
        }

        /// <summary>다음 랭크전 결과 예상 점수 변화 (표시용. 실제 값은 서버가 계산)</summary>
        public static int PredictRankDelta(bool win, int currentPoints, int currentStreak)
            => win ? RankWin + StreakBonus(currentStreak + 1) : -Mathf.Min(RankLoss, currentPoints);

        /// <summary>리셋 시각(05:00 KST) 기준 오늘 키 — 서버 dayKey와 같은 계산</summary>
        public static string TodayKey()
            => DateTime.UtcNow.AddHours(9 - DailyResetHourKST).ToString("yyyy-MM-dd");

        /// <summary>리셋 시각 기준 그 주 월요일의 키 — 서버 weekKey와 같은 계산</summary>
        public static string WeekKey()
        {
            var d = DateTime.UtcNow.AddHours(9 - DailyResetHourKST).Date;
            int dow = ((int)d.DayOfWeek + 6) % 7;   // 월=0 … 일=6
            return d.AddDays(-dow).ToString("yyyy-MM-dd");
        }

        // ─── 서버에서 받기 ──────────────────────────────────────────
        public static async Task LoadAsync()
        {
            var r = await ServerApi.Call("getEconomyConfig");
            if (!r.ok) { Debug.LogWarning("[EconomyConfig] 서버 설정 로드 실패 — 기본값 사용"); return; }
            try
            {
                Apply(r.data);
                Loaded = true;
                Debug.Log("[EconomyConfig] 서버 설정 적용");
            }
            catch (Exception e)
            {
                Debug.LogError($"[EconomyConfig] 설정 해석 실패 — 기본값 사용: {e.Message}");
            }
        }

        static void Apply(Dictionary<string, object> c)
        {
            var g = D(c, "gacha");
            if (g != null)
            {
                GachaSingleCost = I(g, "singleCost", GachaSingleCost);
                GachaTenCost    = I(g, "tenCost", GachaTenCost);
                PityCap         = I(g, "pityCap", PityCap);
                ReadRarity(D(g, "rates"), GachaRates);
            }
            var e = D(c, "enhance");
            if (e != null)
            {
                EnhanceMaxLevel = I(e, "maxLevel", EnhanceMaxLevel);
                ReadRarity(D(e, "materials"), EnhanceMaterials);
                ReadRarity(D(e, "goldPerLevel"), EnhanceGoldPerLevel);
            }
            var x = D(c, "exchange");
            if (x != null)
            {
                ReadRarity(D(x, "materials"), ExchangeMaterials);
                ReadRarity(D(x, "gold"), ExchangeGold);
            }
            ReadRarity(D(c, "sell"), SellPrice);

            var m = D(c, "match");
            if (m != null)
            {
                MatchGoldWin  = I(m, "goldWin", MatchGoldWin);
                MatchGoldLoss = I(m, "goldLoss", MatchGoldLoss);
            }
            var rk = D(c, "rank");
            if (rk != null)
            {
                RankWin  = I(rk, "win", RankWin);
                RankLoss = I(rk, "loss", RankLoss);
                if (rk.TryGetValue("streakBonus", out var sb) && sb is List<object> sbl)
                    RankStreakBonus = sbl.ConvertAll(v => Convert.ToInt32(v)).ToArray();
            }
            var d = D(c, "daily");
            if (d != null)
            {
                DailyResetHourKST = I(d, "resetHourKST", DailyResetHourKST);
                var at = D(d, "attendance");
                if (at != null) { AttendanceGems = I(at, "gems", 0); AttendanceCurrency = I(at, "currency", 0); }
                DailyMissions = Missions(d, "missions") ?? DailyMissions;
            }
            var w = D(c, "weekly");
            if (w != null) WeeklyMissions = Missions(w, "missions") ?? WeeklyMissions;
            Achievements = Missions(c, "achievements") ?? Achievements;
        }

        // ─── 파싱 유틸 ──────────────────────────────────────────────
        static Dictionary<UnitRarity, float> Rarity(float c, float r, float e, float l)
            => new Dictionary<UnitRarity, float>
            {
                { UnitRarity.Common, c }, { UnitRarity.Rare, r }, { UnitRarity.Epic, e }, { UnitRarity.Legendary, l },
            };

        static void ReadRarity(Dictionary<string, object> src, Dictionary<UnitRarity, float> dst)
        {
            if (src == null) return;
            foreach (UnitRarity r in Enum.GetValues(typeof(UnitRarity)))
                if (src.TryGetValue(r.ToString(), out var v) && v != null) dst[r] = Convert.ToSingle(v);
        }

        static List<Mission> Missions(Dictionary<string, object> src, string key)
        {
            if (!src.TryGetValue(key, out var raw) || !(raw is List<object> list)) return null;
            var outList = new List<Mission>();
            foreach (var item in list)
            {
                if (!(item is Dictionary<string, object> o)) continue;
                outList.Add(new Mission
                {
                    id = S(o, "id"), stat = S(o, "stat"),
                    target = I(o, "target", 0), gems = I(o, "gems", 0), currency = I(o, "currency", 0),
                });
            }
            return outList;
        }

        static Dictionary<string, object> D(Dictionary<string, object> src, string key)
            => src != null && src.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;
        static int I(Dictionary<string, object> src, string key, int fallback)
            => src.TryGetValue(key, out var v) && v != null ? Convert.ToInt32(v) : fallback;
        static string S(Dictionary<string, object> src, string key)
            => src.TryGetValue(key, out var v) ? v?.ToString() : "";
    }
}
