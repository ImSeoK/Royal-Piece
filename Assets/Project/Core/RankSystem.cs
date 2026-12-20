using UnityEngine;

namespace Chess.Core
{
    /// <summary>
    /// 랭크 표시용. 점수는 서버(대전 결과 처리 함수)만 바꾸고, 여기는 서버 값을 받아 등급 이름/진행도를 계산.
    /// 점수 규칙(승점·패점·연승 보너스)은 EconomyConfig 참고.
    /// </summary>
    public static class RankSystem
    {
        // 서버에서 받은 값 캐시. -1이면 아직 서버 동기화 전.
        static int _serverPoints = -1;

        /// <summary>서버 값 반영 (리스너/서버 응답에서 호출)</summary>
        public static void SetFromServer(int pts)
        {
            _serverPoints = pts;
            PlayerPrefs.SetInt(FirebaseManager.AccountKey("rank_points"), pts);
            PlayerPrefs.Save();
        }

        public static int GetPoints()
        {
            if (_serverPoints >= 0) return _serverPoints;
            return PlayerPrefs.GetInt(FirebaseManager.AccountKey("rank_points"), 0);
        }

        /// <summary>현재 연승 수 (서버 값)</summary>
        public static int GetStreak() => FirebaseManager.Instance?.CachedData?.rankStreak ?? 0;

        /// <summary>이번 판 결과 예상 점수 변화 (표시용)</summary>
        public static int PredictDelta(bool win) => EconomyConfig.PredictRankDelta(win, GetPoints(), GetStreak());

        public static string GetRankName() => GetRankName(GetPoints());

        /// <summary>주어진 점수의 등급 이름 (상대 표시용)</summary>
        public static string GetRankName(int pts)
        {
            if (pts >= 1200) return "S";
            if (pts >= 1100) return "A1";
            if (pts >= 1000) return "A2";
            if (pts >=  900) return "A3";
            if (pts >=  800) return "B1";
            if (pts >=  700) return "B2";
            if (pts >=  600) return "B3";
            if (pts >=  500) return "C1";
            if (pts >=  400) return "C2";
            if (pts >=  300) return "C3";
            if (pts >=  200) return "D1";
            if (pts >=  100) return "D2";
            return "D3";
        }

        /// <summary>등급 알파벳만 반환 (S/A/B/C/D)</summary>
        public static string GetTierLetter() => GetTierLetter(GetPoints());

        public static string GetTierLetter(int pts)
        {
            string rank = GetRankName(pts);
            return rank.Length > 0 ? rank[0].ToString() : "D";
        }

        /// <summary>현재 서브랭크 내 진행도 0~1</summary>
        public static float GetTierProgress()
        {
            int pts = GetPoints();
            if (pts >= 1200) return 1f;
            int tierMin = (pts / 100) * 100;
            return (pts - tierMin) / 100f;
        }

        /// <summary>다음 서브랭크까지 필요 포인트. S면 0.</summary>
        public static int GetPointsToNextTier()
        {
            int pts = GetPoints();
            if (pts >= 1200) return 0;
            return ((pts / 100) + 1) * 100 - pts;
        }

        /// <summary>등급별 뱃지 색상</summary>
        public static Color GetTierColor() => GetTierColor(GetPoints());

        public static Color GetTierColor(int pts)
        {
            switch (GetTierLetter(pts))
            {
                case "S": return HexToColor("#C9913A");
                case "A": return HexToColor("#B57BFF");
                case "B": return HexToColor("#5AADFF");
                case "C": return HexToColor("#888888");
                default:  return HexToColor("#666666");
            }
        }

        static Color HexToColor(string hex)
        {
            ColorUtility.TryParseHtmlString(hex, out Color c);
            return c;
        }
    }
}
