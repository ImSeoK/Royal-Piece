using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace Chess.Core
{
    /// <summary>
    /// 가챠 — 확률 계산·천장·젬 차감은 전부 서버(gachaPull)가 처리. 여기는 호출과 표시용 값만.
    /// 확률/비용은 EconomyConfig(서버 config/economy) 기준.
    /// </summary>
    public class GachaSystem : MonoBehaviour
    {
        public static GachaSystem Instance { get; private set; }

        public int singlePullCost => EconomyConfig.GachaSingleCost;
        public int tenPullCost    => EconomyConfig.GachaTenCost;
        public int pityCap        => EconomyConfig.PityCap;

        /// <summary>현재 천장 카운터 (서버 값)</summary>
        public int PityCounter => FirebaseManager.Instance?.CachedData?.pity ?? 0;
        public int PityRemaining => pityCap - PityCounter;

        /// <summary>마지막 실패 메시지 (젬 부족 등)</summary>
        public string LastError { get; private set; }

        void Awake()
        {
            if (Instance == null) Instance = this;
            else Destroy(gameObject);
        }

        /// <summary>서버 함수 미리 깨우기 — 가챠 씬 진입 시 호출. 젬·DB 변화 없음, 결과는 무시.</summary>
        public Task WarmUpAsync()
            => ServerApi.Call("gachaPull", new Dictionary<string, object> { { "warmup", true } });

        /// <summary>뽑기 (count = 1 또는 10). 실패 시 null — LastError에 사유.</summary>
        public async Task<List<UnitDefinition>> PullAsync(int count)
        {
            LastError = null;
            var inv = PlayerInventory.Instance;
            if (inv == null) { LastError = "인벤토리가 없습니다."; return null; }

            int cost = count == 10 ? tenPullCost : singlePullCost;
            if (inv.gems < cost) { LastError = "로열 젬이 부족합니다."; return null; }

            var r = await ServerApi.Call("gachaPull", new Dictionary<string, object> { { "count", count } });
            if (!r.ok) { LastError = r.error; return null; }

            var results = new List<UnitDefinition>();
            foreach (var item in r.List("results") ?? new List<object>())
            {
                var dict = item as Dictionary<string, object>;
                var inst = inv.AddLocal(dict);
                var def  = dict != null ? inv.GetDefinition(dict["unitName"].ToString()) : null;
                if (def != null) results.Add(def);
                else Debug.LogWarning($"[Gacha] 클라이언트에 없는 유닛: {dict?["unitName"]} (유닛 DB 확인)");
            }
            // 천장 카운터 즉시 반영 (리스너 갱신보다 먼저 화면에 보이도록)
            var cached = FirebaseManager.Instance?.CachedData;
            if (cached != null) cached.pity = r.Int("pity", cached.pity);
            inv.NotifyChanged();
            Debug.Log($"[Gacha] {count}연 결과: {string.Join(", ", results.ConvertAll(u => u.unitName))} / 천장 {r.Int("pity")}/{pityCap}");
            return results;
        }
    }
}
