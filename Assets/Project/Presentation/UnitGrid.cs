using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Chess.Core;

namespace Chess.Presentation
{
    /// <summary>
    /// 등급 탭 [전체·일반·레어·에픽·전설] + 등급별 묶음(제목 + 4열 UnitTile) 스크롤 목록.
    /// 확률표·기물 사전 공용. 그리드 부분만 스크롤.
    /// 사용: var g = UnitGrid.Create(area, font); g.groupTitle = r => ...; g.onTileClick = d => ...; g.SetItems(list);
    /// </summary>
    public class UnitGrid : MonoBehaviour
    {
        public const int   Columns  = 4;
        public const float TabH     = 88f;
        public const float TabGap   = 12f;
        public const float TabToList = 24f;
        public const float CellGap  = 16f;
        public const float HeaderH  = 44f;
        public const float GroupGap = 28f;
        /// <summary>카드 높이 = 폭 × 이 값 + 이름·한 줄 칸 (시안 비율)</summary>
        public const float ImageRatio = 0.62f;

        static readonly UnitRarity[] GroupOrder = { UnitRarity.Legendary, UnitRarity.Epic, UnitRarity.Rare, UnitRarity.Common };
        // 탭 순서: 전체(-1) · 일반 · 레어 · 에픽 · 전설
        static readonly int[] TabRarity = { -1, (int)UnitRarity.Common, (int)UnitRarity.Rare, (int)UnitRarity.Epic, (int)UnitRarity.Legendary };

        /// <summary>묶음 제목. 기본 "전설 · 4종". 확률표는 "전설 2% · 4종", 사전은 "전설 3/4 보유" 식으로 바꿔 끼움.</summary>
        public Func<UnitRarity, List<UnitTileData>, string> groupTitle;
        /// <summary>카드 탭 시. null이면 반응 없음.</summary>
        public Action<UnitTileData> onTileClick;

        TMP_FontAsset _font;
        RectTransform _view, _content;
        ScrollRect _scroll;
        readonly Image[] _tabBg = new Image[5];
        readonly TextMeshProUGUI[] _tabText = new TextMeshProUGUI[5];
        int _tab;   // TabRarity 인덱스
        List<UnitTileData> _items = new List<UnitTileData>();

        /// <summary>area 전체를 채움 (위 탭, 아래 스크롤)</summary>
        public static UnitGrid Create(RectTransform area, TMP_FontAsset font = null)
        {
            var rt = UIKit.Rect("UnitGrid", area);
            UIKit.Stretch(rt);
            var g = rt.gameObject.AddComponent<UnitGrid>();
            g._font = font;
            g.Build(rt);
            return g;
        }

        void Build(RectTransform rt)
        {
            // 탭 줄 (가로 균등)
            var bar = UIKit.Rect("Tabs", rt);
            bar.anchorMin = new Vector2(0f, 1f); bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(0.5f, 1f);
            bar.offsetMin = new Vector2(0f, -TabH); bar.offsetMax = Vector2.zero;
            var hlg = bar.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = TabGap;
            hlg.childControlWidth = hlg.childControlHeight = true;
            hlg.childForceExpandWidth = hlg.childForceExpandHeight = true;

            for (int i = 0; i < TabRarity.Length; i++)
            {
                int idx = i;
                var tab = UIKit.Rect($"Tab_{i}", bar);
                _tabBg[i] = UIKit.Img(tab.gameObject, UIKit.T.tabOff, UIKit.T.chipSprite);
                _tabBg[i].raycastTarget = true;
                var btn = tab.gameObject.AddComponent<Button>();
                btn.targetGraphic = _tabBg[i];
                btn.onClick.AddListener(() => SelectTab(idx));
                string label = TabRarity[i] < 0 ? "전체" : UIKit.RarityName((UnitRarity)TabRarity[i]);
                _tabText[i] = UIKit.Text(tab, label, UIKit.T.sizeTab, UIKit.T.tabTextOff, TextAlignmentOptions.Center, _font);
                _tabText[i].fontStyle = FontStyles.Bold;
                UIKit.Stretch(_tabText[i].rectTransform);
            }

            // 스크롤 목록
            _view = UIKit.Rect("List", rt);
            _view.anchorMin = Vector2.zero; _view.anchorMax = Vector2.one;
            _view.offsetMin = Vector2.zero; _view.offsetMax = new Vector2(0f, -(TabH + TabToList));
            _view.gameObject.AddComponent<RectMask2D>();
            UIKit.Img(_view.gameObject, new Color(0, 0, 0, 0), null).raycastTarget = true;   // 빈 곳 드래그도 스크롤

            _content = UIKit.Rect("Content", _view);
            _content.anchorMin = new Vector2(0f, 1f); _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = Vector2.zero; _content.sizeDelta = Vector2.zero;
            var vlg = _content.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = GroupGap;
            vlg.childControlWidth = true;  vlg.childForceExpandWidth = true;
            vlg.childControlHeight = true; vlg.childForceExpandHeight = false;
            _content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _scroll = _view.gameObject.AddComponent<ScrollRect>();
            _scroll.content = _content;
            _scroll.viewport = _view;
            _scroll.horizontal = false;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 30f;

            PaintTabs();
        }

        public void SetItems(List<UnitTileData> items)
        {
            _items = items ?? new List<UnitTileData>();
            Refresh();
        }

        public void SelectTab(int idx)
        {
            _tab = Mathf.Clamp(idx, 0, TabRarity.Length - 1);
            PaintTabs();
            Refresh();
        }

        void PaintTabs()
        {
            for (int i = 0; i < TabRarity.Length; i++)
            {
                bool on = i == _tab;
                Color col = TabRarity[i] < 0 ? UIKit.T.accent : UIKit.RarityColor((UnitRarity)TabRarity[i]);
                _tabBg[i].color = on ? col : UIKit.T.tabOff;
                _tabText[i].color = on ? UIKit.T.tabTextOn : UIKit.T.tabTextOff;
            }
        }

        void Refresh()
        {
            if (_content == null) return;
            for (int i = _content.childCount - 1; i >= 0; i--) Destroy(_content.GetChild(i).gameObject);

            float cellW = CellWidth();
            float cellH = cellW * ImageRatio + UnitTile.NameH + UnitTile.FooterH + UnitTile.InnerPad * 3.5f + UIKit.T.tileBorder * 2f;

            int filter = TabRarity[_tab];
            foreach (var r in GroupOrder)
            {
                if (filter >= 0 && filter != (int)r) continue;
                var list = _items.FindAll(d => d.rarity == r);
                if (list.Count == 0) continue;
                list.Sort((x, y) => string.CompareOrdinal(x.unitName ?? "", y.unitName ?? ""));   // 이름 앞글자순 (영문 → 가나다)

                var block = UIKit.Rect($"Group_{r}", _content);
                var bvlg = block.gameObject.AddComponent<VerticalLayoutGroup>();
                bvlg.spacing = 12f;
                bvlg.childControlWidth = true;  bvlg.childForceExpandWidth = true;
                bvlg.childControlHeight = true; bvlg.childForceExpandHeight = false;

                string title = groupTitle != null ? groupTitle(r, list) : $"{UIKit.RarityName(r)} · {list.Count}종";
                var head = UIKit.Text(block, title, UIKit.T.sizeBody, UIKit.RarityColor(r), TextAlignmentOptions.Left, _font);
                head.fontStyle = FontStyles.Bold;
                var hle = head.gameObject.AddComponent<LayoutElement>();
                hle.preferredHeight = HeaderH;

                var grid = UIKit.Rect("Grid", block);
                var glg = grid.gameObject.AddComponent<GridLayoutGroup>();
                glg.cellSize = new Vector2(cellW, cellH);
                glg.spacing = new Vector2(CellGap, CellGap);
                glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
                glg.constraintCount = Columns;

                foreach (var d in list)
                {
                    var tile = UnitTile.Create(grid, _font);
                    tile.Set(d);
                    tile.onClick = onTileClick;
                }
            }

            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
            _scroll.verticalNormalizedPosition = 1f;
        }

        float CellWidth()
        {
            float w = _view.rect.width;
            if (w <= 1f) { Canvas.ForceUpdateCanvases(); w = _view.rect.width; }
            if (w <= 1f) w = 928f;   // 레이아웃 전 대비 (1080 기준 팝업 안쪽 폭)
            return Mathf.Floor((w - CellGap * (Columns - 1)) / Columns);
        }
    }
}
