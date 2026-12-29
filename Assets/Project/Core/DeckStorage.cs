using System.Collections.Generic;
using UnityEngine;

namespace Chess.Core
{
    /// <summary>
    /// 저장된 덱(PlayerPrefs) 읽기·쓰기·검증.
    /// - 계정(uid)마다 별도 키: "PlayerDeck_{uid}" → 계정을 바꿔도 다른 계정 덱이 보이지 않음
    /// - 보유하지 않은 기물은 덱에서 제거 (판매·강화 재료 소모·계정 전환)
    /// </summary>
    public static class DeckStorage
    {
        const string LegacyKey = "PlayerDeck";

        static string Key
        {
            get
            {
                string uid = FirebaseManager.Instance?.UID;
                return string.IsNullOrEmpty(uid) ? LegacyKey : $"{LegacyKey}_{uid}";
            }
        }

        public static bool HasDeck()
        {
            MigrateLegacy();
            return PlayerPrefs.HasKey(Key);
        }

        public static SavedDeckData Load()
        {
            MigrateLegacy();
            if (!PlayerPrefs.HasKey(Key)) return null;
            SavedDeckData data;
            try { data = JsonUtility.FromJson<SavedDeckData>(PlayerPrefs.GetString(Key)); }
            catch { return null; }
            if (UnitNames.Fix(data)) Save(data);   // 이름 바뀐 기물(JS→J 등) 저장된 덱도 새 이름으로
            return data;
        }

        public static void Save(SavedDeckData data)
        {
            PlayerPrefs.SetString(Key, JsonUtility.ToJson(data));
            PlayerPrefs.Save();
        }

        /// <summary>예전 단일 키 덱을 현재 계정 키로 한 번 옮김 (보유 검증은 불러올 때 따로 함)</summary>
        static void MigrateLegacy()
        {
            string key = Key;
            if (key == LegacyKey || PlayerPrefs.HasKey(key) || !PlayerPrefs.HasKey(LegacyKey)) return;
            PlayerPrefs.SetString(key, PlayerPrefs.GetString(LegacyKey));
            PlayerPrefs.DeleteKey(LegacyKey);
            PlayerPrefs.Save();
        }

        /// <summary>
        /// 보유하지 않은 기물을 덱에서 제거. 같은 기물을 여러 칸에 넣었다면 보유 개수만큼만 인정.
        /// 킹·폰(기본 기물)은 건드리지 않음. 바뀐 게 있으면 true.
        /// </summary>
        public static bool RemoveUnowned(SavedDeckData data, List<OwnedUnitInstance> owned)
        {
            if (data == null || owned == null) return false;
            bool changed = false;

            if (data.slots != null)
            {
                var left = CountByName(owned);
                changed |= data.slots.RemoveAll(s => !Take(left, s.unitName)) > 0;
            }
            if (data.customUnitNames != null)
            {
                var left = CountByName(owned);
                changed |= data.customUnitNames.RemoveAll(n => !Take(left, n)) > 0;
            }
            return changed;
        }

        /// <summary>저장된 덱을 보유 목록 기준으로 정리하고, 바뀌었으면 다시 저장</summary>
        public static void PruneSaved(List<OwnedUnitInstance> owned)
        {
            var data = Load();
            if (data == null || !RemoveUnowned(data, owned)) return;
            Save(data);
            Debug.Log("[Deck] 보유하지 않은 기물을 저장된 덱에서 제거했습니다.");
        }

        /// <summary>
        /// 기물 이름 목록에 맞춰 실제 보유 인스턴스를 고름 (같은 이름이면 강화 레벨 높은 것부터, 중복 사용 없음).
        /// 못 찾으면 그 자리는 null.
        /// </summary>
        public static List<OwnedUnitInstance> PickInstances(List<string> unitNames, List<OwnedUnitInstance> owned)
        {
            var used = new HashSet<OwnedUnitInstance>();
            var result = new List<OwnedUnitInstance>();
            foreach (var name in unitNames)
            {
                OwnedUnitInstance best = null;
                foreach (var inst in owned)
                {
                    if (inst == null || inst.unitName != name || used.Contains(inst)) continue;
                    if (best == null || inst.enhanceLevel > best.enhanceLevel) best = inst;
                }
                if (best != null) used.Add(best);
                result.Add(best);
            }
            return result;
        }

        static Dictionary<string, int> CountByName(List<OwnedUnitInstance> owned)
        {
            var d = new Dictionary<string, int>();
            foreach (var u in owned)
                if (u != null) d[u.unitName] = d.TryGetValue(u.unitName, out int c) ? c + 1 : 1;
            return d;
        }

        static bool Take(Dictionary<string, int> left, string name)
        {
            if (string.IsNullOrEmpty(name) || !left.TryGetValue(name, out int c) || c <= 0) return false;
            left[name] = c - 1;
            return true;
        }
    }
}
