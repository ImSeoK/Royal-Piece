using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Chess.Core
{
    [System.Serializable]
    public class PlayerInventoryData
    {
        public List<OwnedUnitInstance> ownedUnits = new List<OwnedUnitInstance>();
        public int currency = 0;
        public int gems = 0;
    }

    /// <summary>
    /// 보유 재화·유닛. 진짜 값은 서버(users/{uid})에 있고, 여기는 화면 표시용 사본.
    /// - 서버 변경은 FirebaseManager 실시간 리스너로 들어와 ApplyFromServer 에서 반영
    /// - 강화/판매/교환/뽑기는 서버 함수 호출 → 응답으로 즉시 반영 → 리스너가 최종 값으로 다시 맞춤
    /// - PlayerPrefs 캐시는 오프라인(AI 대전)·로딩 전 표시용
    /// </summary>
    public class PlayerInventory : MonoBehaviour
    {
        public static PlayerInventory Instance { get; private set; }

        [Header("보유 유닛 인스턴스")]
        public List<OwnedUnitInstance> ownedUnitInstances = new List<OwnedUnitInstance>();

        [Header("재화 (서버 값 사본 — 직접 수정해도 서버에 반영되지 않음)")]
        public int currency = 0;
        public int gems = 0;

        [Header("전체 유닛 데이터베이스")]
        public List<UnitDefinition> allUnitsDatabase = new List<UnitDefinition>();

        /// <summary>재화·유닛이 바뀔 때마다 (화면 갱신용)</summary>
        public event System.Action OnChanged;

        public List<UnitDefinition> ownedUnits
        {
            get
            {
                var list = new List<UnitDefinition>();
                foreach (var inst in ownedUnitInstances)
                {
                    var def = GetDefinition(inst.unitName);
                    if (def != null) list.Add(def);
                }
                return list;
            }
        }

        // 오프라인 표시용 캐시 — 계정별 키 (예전 공용 키 "PlayerInventory"는 로드 때 삭제)
        private const string LEGACY_SAVE_KEY = "PlayerInventory";
        static string SAVE_KEY => FirebaseManager.AccountKey(LEGACY_SAVE_KEY);

        void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
                DontDestroyOnLoad(gameObject);
                LoadInventory(); // 빠른 로컬 로드 (오프라인 표시용)
            }
            else
                Destroy(gameObject);
        }

        void Start()
        {
            if (Instance != this) return;
            FirebaseManager.Instance?.SubscribeDataChanged(ApplyFromServer);
        }

        void OnDestroy()
        {
            if (Instance == this) FirebaseManager.Instance?.UnsubscribeDataChanged(ApplyFromServer);
        }

        // ─── 서버 → 로컬 반영 ────────────────────────────────────────

        void ApplyFromServer(FirestorePlayerData data)
        {
            if (data == null) return;

            currency = data.currency;
            gems     = data.gems;
            // 같은 instanceId면 기존 객체를 그대로 두고 값만 갱신한다.
            // 새 객체로 통째로 바꾸면 팝업·덱빌더가 들고 있던 참조가 옛 객체가 되어
            // (예: 강화 팝업에서 자기 자신이 재료 후보로 나옴) 비교가 어긋난다.
            var byId = new Dictionary<string, OwnedUnitInstance>();
            foreach (var u in ownedUnitInstances)
                if (u != null && !string.IsNullOrEmpty(u.instanceId)) byId[u.instanceId] = u;

            var next = new List<OwnedUnitInstance>(data.ownedUnits.Count);
            foreach (var entry in data.ownedUnits)
            {
                entry.unitName = UnitNames.Canonical(entry.unitName);   // 옛 이름(JS 등) → 새 이름 (서버는 다음 호출 때 고쳐 저장)
                if (!string.IsNullOrEmpty(entry.instanceId)
                    && byId.TryGetValue(entry.instanceId, out var existing)
                    && existing.unitName == entry.unitName)
                {
                    existing.enhanceLevel = entry.enhanceLevel;
                    next.Add(existing);
                }
                else
                {
                    next.Add(new OwnedUnitInstance(entry.unitName)
                    {
                        instanceId   = entry.instanceId,
                        enhanceLevel = entry.enhanceLevel,
                    });
                }
            }
            ownedUnitInstances.Clear();
            ownedUnitInstances.AddRange(next);
            RankSystem.SetFromServer(data.rankPoints);

            // 팔았거나 재료로 쓴 기물이 저장된 덱에 남지 않도록 정리
            if (ownedUnitInstances.Count > 0) DeckStorage.PruneSaved(ownedUnitInstances);

            SaveInventoryLocal();
            OnChanged?.Invoke();
        }

        /// <summary>서버 함수 응답의 재화 요약(currency/gems/rankPoints)을 즉시 반영</summary>
        public void ApplySummary(ServerApi.Result r)
        {
            if (r == null || !r.ok) return;
            bool changed = false;
            if (r.data.ContainsKey("currency")) { currency = r.Int("currency"); changed = true; }
            if (r.data.ContainsKey("gems"))     { gems     = r.Int("gems");     changed = true; }
            if (r.data.ContainsKey("rankPoints")) RankSystem.SetFromServer(r.Int("rankPoints"));
            if (changed) { SaveInventoryLocal(); OnChanged?.Invoke(); }
        }

        // ─── 서버 행동 ──────────────────────────────────────────────

        /// <summary>강화. 재료는 같은 유닛, 개수는 등급별(EconomyConfig). 성공 시 로컬도 즉시 갱신.</summary>
        public async Task<ServerApi.Result> EnhanceAsync(OwnedUnitInstance target, List<OwnedUnitInstance> materials)
        {
            var ids = new List<object>();
            foreach (var m in materials) if (m != null) ids.Add(m.instanceId);

            var r = await ServerApi.Call("enhanceUnit", new Dictionary<string, object>
            {
                { "targetId", target.instanceId },
                { "materialIds", ids },
            });
            if (r.ok)
            {
                RemoveLocal(ids);
                var t = r.Dict("target");
                if (t != null) target.enhanceLevel = System.Convert.ToInt32(t["enhanceLevel"]);
                SaveInventoryLocal();
                OnChanged?.Invoke();
            }
            return r;
        }

        /// <summary>여러 유닛 판매</summary>
        public async Task<ServerApi.Result> SellAsync(List<OwnedUnitInstance> units)
        {
            var ids = new List<object>();
            foreach (var u in units) if (u != null) ids.Add(u.instanceId);
            var r = await ServerApi.Call("sellUnits", new Dictionary<string, object> { { "instanceIds", ids } });
            if (r.ok)
            {
                RemoveLocal(ids);
                SaveInventoryLocal();
                OnChanged?.Invoke();
            }
            return r;
        }

        /// <summary>지정 교환 — 같은 등급 유닛 N개 + 골드 → 원하는 유닛 1개</summary>
        public async Task<ServerApi.Result> ExchangeAsync(string targetUnitName, List<OwnedUnitInstance> materials)
        {
            var ids = new List<object>();
            foreach (var m in materials) if (m != null) ids.Add(m.instanceId);
            var r = await ServerApi.Call("exchangeUnit", new Dictionary<string, object>
            {
                { "targetUnitName", targetUnitName },
                { "materialIds", ids },
            });
            if (r.ok)
            {
                RemoveLocal(ids);
                AddLocal(r.Dict("added"));
                SaveInventoryLocal();
                OnChanged?.Invoke();
            }
            return r;
        }

        /// <summary>서버가 돌려준 유닛 인스턴스({instanceId, unitName, enhanceLevel})를 로컬에 추가</summary>
        public OwnedUnitInstance AddLocal(Dictionary<string, object> inst)
        {
            if (inst == null) return null;
            string id = inst.TryGetValue("instanceId", out var i) ? i?.ToString() : null;
            if (string.IsNullOrEmpty(id) || ownedUnitInstances.Exists(u => u.instanceId == id)) return null;
            var o = new OwnedUnitInstance(inst["unitName"].ToString())
            {
                instanceId   = id,
                enhanceLevel = inst.TryGetValue("enhanceLevel", out var lv) ? System.Convert.ToInt32(lv) : 0,
            };
            ownedUnitInstances.Add(o);
            return o;
        }

        public void NotifyChanged()
        {
            SaveInventoryLocal();
            OnChanged?.Invoke();
        }

        void RemoveLocal(List<object> ids)
        {
            var set = new HashSet<string>();
            foreach (var id in ids) set.Add(id.ToString());
            ownedUnitInstances.RemoveAll(u => set.Contains(u.instanceId));
        }

        // ─── 표시용 계산 ────────────────────────────────────────────

        public int GetEnhanceCost(OwnedUnitInstance inst)
        {
            var def = GetDefinition(inst.unitName);
            return def != null ? EconomyConfig.EnhanceCost(def.rarity, inst.enhanceLevel) : 0;
        }

        public int GetSellPrice(UnitRarity rarity) => EconomyConfig.GetSellPrice(rarity);

        // ─── 로컬 캐시 ──────────────────────────────────────────────

        void SaveInventoryLocal()
        {
            var data = new PlayerInventoryData
            {
                currency   = currency,
                gems       = gems,
                ownedUnits = new List<OwnedUnitInstance>(ownedUnitInstances),
            };
            PlayerPrefs.SetString(SAVE_KEY, JsonUtility.ToJson(data));
            PlayerPrefs.Save();
        }

        public void LoadInventory()
        {
            // 시작 재화·유닛은 서버(initPlayer)가 지급. 캐시가 없으면 서버 로드 전까지 빈 상태.
            if (PlayerPrefs.HasKey(LEGACY_SAVE_KEY) && SAVE_KEY != LEGACY_SAVE_KEY) PlayerPrefs.DeleteKey(LEGACY_SAVE_KEY);
            if (!PlayerPrefs.HasKey(SAVE_KEY)) return;
            string json = PlayerPrefs.GetString(SAVE_KEY);
            PlayerInventoryData data = JsonUtility.FromJson<PlayerInventoryData>(json);
            currency = data.currency;
            gems     = data.gems;
            ownedUnitInstances = data.ownedUnits ?? new List<OwnedUnitInstance>();
            Debug.Log("[Inventory] 캐시 로드: " + ownedUnitInstances.Count + "개, " + currency + " 골드");
        }

        public UnitDefinition GetDefinition(string unitName)
            => allUnitsDatabase.Find(u => u.unitName == UnitNames.Canonical(unitName));

        /// <summary>로컬 캐시만 삭제 (서버 데이터는 그대로 — 다음 로드 때 서버 값으로 복구)</summary>
        public void ResetInventory()
        {
            PlayerPrefs.DeleteKey(SAVE_KEY);
            ownedUnitInstances.Clear();
            currency = 0;
            gems = 0;
            OnChanged?.Invoke();
        }

        // ─── 개발용 ─────────────────────────────────────────────────
        // 에디터(에뮬레이터)에서는 누구나, 실서버에서는 config/admins 에 등록된 계정만 동작

        [ContextMenu("DEV: 젬 10000 + 골드 100000")]
        void DevGrantCurrency() => _ = ServerApi.Dev(new Dictionary<string, object> { { "gems", 10000 }, { "currency", 100000 } });

        [ContextMenu("DEV: 가챠 유닛 전부 1개씩")]
        void DevGrantAllUnits() => _ = ServerApi.Dev(new Dictionary<string, object> { { "allUnits", true } });

        [ContextMenu("DEV: 오늘 출석/미션 초기화")]
        void DevResetDaily() => _ = ServerApi.Dev(new Dictionary<string, object> { { "resetDaily", true } });

        [ContextMenu("DEV: 주간 시즌 종료 실행 (에뮬레이터)")]
        void DevSeasonReset() => _ = ServerApi.Dev(new Dictionary<string, object> { { "runSeasonReset", true } });

        // 랭크 점수를 서버(원본)에 설정 → 리스너 → RankSystem 캐시 → 화면 순서로 반영
        [ContextMenu("DEV: 랭크 D (0점)")]    void DevRankD() => DevSetRank(0);
        [ContextMenu("DEV: 랭크 C (300점)")]  void DevRankC() => DevSetRank(300);
        [ContextMenu("DEV: 랭크 B (600점)")]  void DevRankB() => DevSetRank(600);
        [ContextMenu("DEV: 랭크 A (900점)")]  void DevRankA() => DevSetRank(900);
        [ContextMenu("DEV: 랭크 S (1200점)")] void DevRankS() => DevSetRank(1200);

        void DevSetRank(int points) => _ = ServerApi.Dev(new Dictionary<string, object> { { "rankPoints", points } });
    }
}
