using System.Collections.Generic;

namespace Chess.Core
{
    /// <summary>
    /// 기물 이름 변경 기록 (옛 이름 → 새 이름). unitName은 저장 데이터의 키라서,
    /// 이름을 바꾸면 서버 보유 목록·저장된 덱에 옛 이름이 남는다 → 읽을 때 새 이름으로 바꿔 씀.
    /// 서버 functions/src/common.js UNIT_RENAMES 와 같은 내용으로 유지할 것.
    /// </summary>
    public static class UnitNames
    {
        static readonly Dictionary<string, string> Renames = new Dictionary<string, string>
        {
            { "JS", "J" },   // 2026-12-30
        };

        public static string Canonical(string name)
            => name != null && Renames.TryGetValue(name, out var now) ? now : name;

        /// <summary>저장된 덱의 옛 이름을 새 이름으로. 바뀐 게 있으면 true.</summary>
        public static bool Fix(SavedDeckData d)
        {
            if (d == null) return false;
            bool changed = false;
            string Fx(string n) { var c = Canonical(n); if (c != n) changed = true; return c; }
            d.kingName = Fx(d.kingName);
            d.pawnName = Fx(d.pawnName);
            if (d.customUnitNames != null)
                for (int i = 0; i < d.customUnitNames.Count; i++) d.customUnitNames[i] = Fx(d.customUnitNames[i]);
            if (d.slots != null)
                foreach (var s in d.slots) if (s != null) s.unitName = Fx(s.unitName);
            return changed;
        }
    }
}
