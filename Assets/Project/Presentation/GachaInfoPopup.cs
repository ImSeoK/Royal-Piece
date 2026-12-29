using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Chess.Core;

namespace Chess.Presentation
{
    /// <summary>
    /// 가챠 확률 정보 팝업 (확률형 아이템 표시). 코드로 생성, UIKit·UITheme 사용.
    /// 확률은 서버 gachaInfo가 실제 뽑기와 같은 코드로 계산해 보냄 → 클라는 표시만.
    /// 구성(위→아래): 제목·닫기 / 배너명·확률 기준일·풀 버전 / 등급 % 칩 / 보장 안내 / UnitGrid / 계산식.
    /// 사용: GachaInfoPopup.Open(canvasRoot, font);
    /// </summary>
    public class GachaInfoPopup : MonoBehaviour
    {
        const float Margin   = 40f;    // 화면 가장자리 ↔ 패널
        const float MarginTop = 150f;  // 노치·상단 HUD 여유
        const float MarginBottom = 110f;
        const float Pad      = 36f;    // 패널 안쪽
        const float HeaderH  = 88f;
        const float SubH     = 40f;
        const float ChipH    = 112f;
        const float ChipGap  = 16f;
        const float InfoH    = 168f;
        const float FooterH  = 64f;
        const float Gap      = 24f;

        static readonly UnitRarity[] ChipOrder = { UnitRarity.Common, UnitRarity.Rare, UnitRarity.Epic, UnitRarity.Legendary };
        static readonly string[] ServerRarity = { "Common", "Rare", "Epic", "Legendary" };   // UnitRarity 순서와 같음

        static GachaInfoPopup _open;

        TMP_FontAsset _font;
        TextMeshProUGUI _sub, _info, _footer, _loading;
        readonly TextMeshProUGUI[] _chipPct = new TextMeshProUGUI[4];
        UnitGrid _grid;
        bool _closed;

        public static void Open(Transform canvasRoot, TMP_FontAsset font = null)
        {
            if (_open != null || canvasRoot == null) return;
            var rt = UIKit.Rect("GachaInfoPopup", canvasRoot);
            UIKit.Stretch(rt);
            rt.SetAsLastSibling();
            _open = rt.gameObject.AddComponent<GachaInfoPopup>();
            _open._font = font != null ? font : UIKit.SceneFont();
            _open.Build(rt);
            _open.Load();
        }

        void OnDestroy() { if (_open == this) _open = null; }

        public void Close()
        {
            if (_closed) return;
            _closed = true;
            Destroy(gameObject);
        }

        // ── 화면 만들기 ──────────────────────────────────────

        void Build(RectTransform root)
        {
            var T = UIKit.T;

            // 뒤 어둡게 + 뒤쪽 터치 막기
            UIKit.Img(root.gameObject, new Color(0.01f, 0.02f, 0.05f, 0.72f), null).raycastTarget = true;

            var panel = UIKit.Rect("Panel", root);
            panel.anchorMin = Vector2.zero; panel.anchorMax = Vector2.one;
            panel.offsetMin = new Vector2(Margin, MarginBottom);
            panel.offsetMax = new Vector2(-Margin, -MarginTop);
            UIKit.Panel(panel.gameObject).raycastTarget = true;
            var outline = panel.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(T.accent.r, T.accent.g, T.accent.b, 0.45f);
            outline.effectDistance = new Vector2(2f, -2f);

            float y = -Pad;

            // 제목 + 닫기
            var title = UIKit.Text(panel, "확률 정보", T.sizeTitle + 10f, T.accent, TextAlignmentOptions.Left, _font);
            title.fontStyle = FontStyles.Bold;
            TopRow(title.rectTransform, y, HeaderH, Pad, Pad + 160f);
            var close = UIKit.SecondaryButton(panel, "닫기", Close, _font);
            var crt = (RectTransform)close.transform;
            crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(1f, 1f);
            crt.anchoredPosition = new Vector2(-Pad, y - 4f);
            crt.sizeDelta = new Vector2(140f, 80f);
            y -= HeaderH;

            // 배너·기준일·버전
            _sub = UIKit.Text(panel, "", T.sizeSmall, T.textSub, TextAlignmentOptions.Left, _font);
            TopRow(_sub.rectTransform, y, SubH, Pad, Pad);
            y -= SubH + Gap;

            // 등급 % 칩 4개
            var chips = UIKit.Rect("RateChips", panel);
            TopRow(chips, y, ChipH, Pad, Pad);
            var hlg = chips.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = ChipGap;
            hlg.childControlWidth = hlg.childControlHeight = true;
            hlg.childForceExpandWidth = hlg.childForceExpandHeight = true;
            for (int i = 0; i < ChipOrder.Length; i++)
            {
                var r = ChipOrder[i];
                var col = UIKit.RarityColor(r);
                var chip = UIKit.Rect($"Chip_{r}", chips);
                UIKit.Img(chip.gameObject, new Color(col.r, col.g, col.b, 0.14f), T.chipSprite);
                var ol = chip.gameObject.AddComponent<Outline>();
                ol.effectColor = col; ol.effectDistance = new Vector2(2f, -2f);

                var name = UIKit.Text(chip, UIKit.RarityName(r), T.sizeSmall, Color.Lerp(col, Color.white, 0.3f), TextAlignmentOptions.Center, _font);
                Band(name.rectTransform, 0.55f, 0.95f);
                _chipPct[i] = UIKit.Text(chip, "-", T.sizeTitle + 4f, col, TextAlignmentOptions.Center, _font);
                _chipPct[i].fontStyle = FontStyles.Bold;
                Band(_chipPct[i].rectTransform, 0.05f, 0.6f);
            }
            y -= ChipH + Gap;

            // 보장 안내
            var info = UIKit.Rect("Guarantee", panel);
            TopRow(info, y, InfoH, Pad, Pad);
            UIKit.Img(info.gameObject, T.rowBg, T.rowSprite != null ? T.rowSprite : T.panelSprite);
            _info = UIKit.Text(info, "", T.sizeSub, T.textMain, TextAlignmentOptions.TopLeft, _font);
            _info.textWrappingMode = TextWrappingModes.Normal;
            _info.lineSpacing = 8f;
            _info.richText = true;
            var irt = _info.rectTransform;
            irt.anchorMin = Vector2.zero; irt.anchorMax = Vector2.one;
            irt.offsetMin = new Vector2(24f, 16f); irt.offsetMax = new Vector2(-24f, -16f);
            y -= InfoH + Gap;

            // 계산식 (맨 아래)
            _footer = UIKit.Text(panel, "", T.sizeSmall - 2f, T.textSub, TextAlignmentOptions.Center, _font);
            _footer.textWrappingMode = TextWrappingModes.Normal;
            var frt = _footer.rectTransform;
            frt.anchorMin = new Vector2(0f, 0f); frt.anchorMax = new Vector2(1f, 0f);
            frt.pivot = new Vector2(0.5f, 0f);
            frt.offsetMin = new Vector2(Pad, Pad * 0.6f); frt.offsetMax = new Vector2(-Pad, Pad * 0.6f + FooterH);

            // 등급 탭 + 기물 그리드 (남는 공간 전부)
            var area = UIKit.Rect("GridArea", panel);
            area.anchorMin = Vector2.zero; area.anchorMax = Vector2.one;
            area.offsetMin = new Vector2(Pad, Pad * 0.6f + FooterH + 12f);
            area.offsetMax = new Vector2(-Pad, y);
            _grid = UnitGrid.Create(area, _font);
            _grid.onTileClick = null;   // 확률표는 탭 반응 없음 (기물 사전 때 상세 연결)

            _loading = UIKit.Text(area, "불러오는 중...", T.sizeBody, T.textSub, TextAlignmentOptions.Center, _font);
            UIKit.Stretch(_loading.rectTransform);
        }

        // ── 데이터 ──────────────────────────────────────────

        async void Load()
        {
            var res = await ServerApi.Call("gachaInfo");
            if (this == null || _closed) return;

            var banners = res.ok ? res.List("banners") : null;
            var b = banners != null && banners.Count > 0 ? banners[0] as Dictionary<string, object> : null;
            if (b == null)
            {
                Toast.Show(res.ok ? "확률 정보를 불러오지 못했습니다." : (res.error ?? "서버 통신에 실패했습니다."));
                Close();
                return;
            }
            Apply(b);
        }

        void Apply(Dictionary<string, object> b)
        {
            _loading.gameObject.SetActive(false);

            string bannerName = Str(b, "name") ?? "일반 소환";
            string updatedAt  = Str(b, "updatedAt");
            string poolVer    = Str(b, "poolVersion");
            _sub.text = bannerName
                      + (string.IsNullOrEmpty(updatedAt) ? "" : $" · 확률 기준 {updatedAt}")
                      + (string.IsNullOrEmpty(poolVer)   ? "" : $" ({poolVer})");

            var rates = b.TryGetValue("rates", out var rv) ? rv as Dictionary<string, object> : null;
            var rateOf = new Dictionary<UnitRarity, double>();
            for (int i = 0; i < ChipOrder.Length; i++)
            {
                var r = ChipOrder[i];
                double p = Num(rates, ServerRarity[(int)r]);
                rateOf[r] = p;
                _chipPct[i].text = Pct(p);
            }

            // 보장 안내
            var T = UIKit.T;
            string gold = ColorUtility.ToHtmlStringRGB(T.accent);
            string sub  = ColorUtility.ToHtmlStringRGB(T.textSub);
            var lines = new List<string>();
            int pityCap = (int)Num(b, "pityCap");
            if (pityCap > 0)
                lines.Add($"<color=#{gold}><b>천장</b></color> · {pityCap}회째 소환은 전설 확정");
            if (b.TryGetValue("tenPullGuaranteeRare", out var tg) && tg is bool tgb && tgb)
            {
                lines.Add($"<color=#{gold}><b>10연 보장</b></color> · 10번째 칸은 레어 이상 확정");
                var tenth = b.TryGetValue("tenthSlotRates", out var tv) ? tv as Dictionary<string, object> : null;
                if (tenth != null)
                    lines.Add($"<size=85%><color=#{sub}>10번째 칸 확률: 전설 {Pct(Num(tenth, "Legendary"))} / 에픽 {Pct(Num(tenth, "Epic"))} / 레어 {Pct(Num(tenth, "Rare"))}</color></size>");
            }
            _info.text = string.Join("\n", lines);

            // 기물 목록
            var items = new List<UnitTileData>();
            bool anyQueen = false;
            var inv = PlayerInventory.Instance;
            if (b.TryGetValue("units", out var uv) && uv is List<object> units)
            {
                foreach (var o in units)
                {
                    if (!(o is Dictionary<string, object> u)) continue;
                    string name = Str(u, "unitName");
                    var rarity = ParseRarity(Str(u, "rarity"));
                    var def = inv != null ? inv.GetDefinition(name) : null;   // 앱에 없는 신규 기물 → 이름 + 실루엣
                    var d = UnitTileData.From(def, name, rarity);
                    d.unitName = name;
                    d.rarity   = rarity;   // 서버 값 우선 (실제 뽑기 기준)
                    d.isQueen  = u.TryGetValue("isQueen", out var q) && q is bool qb && qb;
                    d.footer   = Num(u, "percent").ToString("0.00") + "%";
                    d.dim      = false;    // 확률표는 보유 구분 없음
                    anyQueen |= d.isQueen;
                    items.Add(d);
                }
            }
            _grid.groupTitle = (r, list) => $"{UIKit.RarityName(r)} {Pct(rateOf.TryGetValue(r, out var p) ? p : 0)} · {list.Count}종";
            _grid.SetItems(items);

            _footer.text = "기물별 확률 = 등급 확률 × (기물 가중치 ÷ 같은 등급 가중치 합)"
                         + (anyQueen ? "\n퀸 기물은 가중치가 낮게 설정되어 있습니다" : "");
        }

        // ── 도우미 ──────────────────────────────────────────

        static string Pct(double p) => p.ToString("0.##") + "%";

        static string Str(Dictionary<string, object> d, string k)
            => d != null && d.TryGetValue(k, out var v) ? v?.ToString() : null;

        static double Num(Dictionary<string, object> d, string k)
        {
            if (d == null || !d.TryGetValue(k, out var v) || v == null) return 0;
            try { return Convert.ToDouble(v); } catch { return 0; }
        }

        static UnitRarity ParseRarity(string s)
            => Enum.TryParse(s, out UnitRarity r) ? r : UnitRarity.Common;

        /// <summary>위에서 y만큼 내려온 가로 띠 (좌우 여백 l·r)</summary>
        static void TopRow(RectTransform rt, float y, float h, float l, float r)
        {
            rt.anchorMin = new Vector2(0f, 1f); rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(l, y - h);
            rt.offsetMax = new Vector2(-r, y);
        }

        /// <summary>부모 높이 비율 구간 (가로 전체)</summary>
        static void Band(RectTransform rt, float yMin, float yMax)
        {
            rt.anchorMin = new Vector2(0f, yMin); rt.anchorMax = new Vector2(1f, yMax);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }
    }
}
