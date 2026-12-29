using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Chess.Core;

namespace Chess.Presentation
{
    /// <summary>기물 카드 1장에 보여줄 내용. 확률표·기물 사전 공용.</summary>
    public class UnitTileData
    {
        public string     unitName;        // 표시 이름 (= UnitDefinition.unitName, 서버 이름)
        public UnitRarity rarity;
        public bool       isQueen;
        public Sprite     icon;            // null이면 회색 실루엣 (앱에 없는 신규 기물 등)
        public Sprite     typeSymbol;      // 기물 타입 심볼 (UnitDefinition.typeSymbol) — 퀸 표시에 사용
        public string     footer;          // 맨 아래 한 줄 (확률표: "1.25%", 사전: 비움)
        public bool       dim;             // 미보유 어둡게 (사전 전용, 확률표는 항상 false)
        public object     tag;             // 탭 시 호출한 쪽이 쓰는 값 (예: UnitDefinition)

        /// <summary>앱의 기물 정의에서 채움. def가 없으면 이름·희귀도만.</summary>
        public static UnitTileData From(UnitDefinition def, string fallbackName = null, UnitRarity fallbackRarity = UnitRarity.Common)
        {
            if (def == null)
                return new UnitTileData { unitName = fallbackName, rarity = fallbackRarity };
            return new UnitTileData
            {
                unitName = def.unitName, rarity = def.rarity, isQueen = def.isQueen,
                icon = def.icon, typeSymbol = def.typeSymbol, tag = def,
            };
        }
    }

    /// <summary>
    /// 코드로 만드는 기물 카드. 구성(위→아래): 그림(퀸이면 왼쪽 위 타입 심볼) · 이름 · 아래 한 줄.
    /// 테두리 = 희귀도 색. 크기는 부모(GridLayoutGroup 등)가 정하고 안쪽은 앵커로 따라감.
    /// </summary>
    public class UnitTile : MonoBehaviour
    {
        public const float NameH   = 34f;
        public const float FooterH = 32f;
        public const float InnerPad = 8f;
        public const float QueenSymbolSize = 40f;

        public UnitTileData Data { get; private set; }
        public Action<UnitTileData> onClick;

        Image _border, _bg, _imgBox, _icon, _silhouette;
        TextMeshProUGUI _name, _footer;
        Image _queen;
        CanvasGroup _group;

        public static UnitTile Create(Transform parent, TMP_FontAsset font = null)
        {
            var rt = UIKit.Rect("UnitTile", parent);
            var tile = rt.gameObject.AddComponent<UnitTile>();
            tile.Build(rt, font);
            return tile;
        }

        void Build(RectTransform rt, TMP_FontAsset font)
        {
            _group = rt.gameObject.AddComponent<CanvasGroup>();

            // 테두리(희귀도 색) → 안쪽 배경
            _border = UIKit.Img(rt.gameObject, UIKit.T.rarityCommon, UIKit.T.panelSprite);
            _border.raycastTarget = true;   // 탭 + 스크롤 드래그
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = _border;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() => onClick?.Invoke(Data));

            var bg = UIKit.Rect("Bg", rt);
            Inset(bg, UIKit.T.tileBorder, UIKit.T.tileBorder, UIKit.T.tileBorder, UIKit.T.tileBorder);
            _bg = UIKit.Img(bg.gameObject, UIKit.T.tileBg, UIKit.T.panelSprite);

            float bottomH = NameH + FooterH + InnerPad;

            // 그림 칸
            var box = UIKit.Rect("ImageBox", bg);
            Inset(box, InnerPad, InnerPad, InnerPad, bottomH + InnerPad * 0.5f);
            _imgBox = UIKit.Img(box.gameObject, UIKit.T.tileImageBg, UIKit.T.panelSprite);
            box.gameObject.AddComponent<RectMask2D>();

            var sil = UIKit.Rect("Silhouette", box);
            sil.anchorMin = new Vector2(0.2f, 0f); sil.anchorMax = new Vector2(0.8f, 0.85f);
            sil.offsetMin = sil.offsetMax = Vector2.zero;
            _silhouette = UIKit.Img(sil.gameObject, UIKit.T.tileSilhouette, UIKit.T.badgeSprite);
            _silhouette.type = Image.Type.Simple;
            _silhouette.preserveAspect = true;

            var icon = UIKit.Rect("Icon", box);
            Inset(icon, 4f, 4f, 4f, 4f);
            _icon = UIKit.Img(icon.gameObject, Color.white, null);
            _icon.preserveAspect = true;

            // 퀸 표시: 게임 공용 타입 심볼(체스 말 아트)을 희귀도 색으로 — 가챠 카드 뒷면 심볼과 같은 방식
            var q = UIKit.Rect("QueenSymbol", box);
            q.anchorMin = q.anchorMax = q.pivot = new Vector2(0f, 1f);
            q.anchoredPosition = new Vector2(6f, -6f);
            q.sizeDelta = new Vector2(QueenSymbolSize, QueenSymbolSize);
            _queen = UIKit.Img(q.gameObject, Color.white, null);
            _queen.preserveAspect = true;
            var sh = q.gameObject.AddComponent<Shadow>();   // 밝은 그림 위에서도 보이게
            sh.effectColor = new Color(0f, 0f, 0f, 0.6f); sh.effectDistance = new Vector2(2f, -2f);

            // 이름
            _name = UIKit.Text(bg, "", UIKit.T.sizeSub, UIKit.T.textMain, TextAlignmentOptions.Center, font);
            BottomBand(_name.rectTransform, FooterH + InnerPad, NameH);
            _name.overflowMode = TextOverflowModes.Ellipsis;
            _name.enableAutoSizing = true;
            _name.fontSizeMin = UIKit.T.sizeSmall - 4f; _name.fontSizeMax = UIKit.T.sizeSub;

            // 아래 한 줄
            _footer = UIKit.Text(bg, "", UIKit.T.sizeSub, UIKit.T.rarityCommon, TextAlignmentOptions.Center, font);
            BottomBand(_footer.rectTransform, InnerPad, FooterH);
            _footer.fontStyle = FontStyles.Bold;
        }

        public void Set(UnitTileData d)
        {
            Data = d;
            var col = UIKit.RarityColor(d.rarity);
            _border.color = col;
            _footer.color = col;
            _name.text = d.unitName ?? "";
            _footer.text = d.footer ?? "";
            _footer.gameObject.SetActive(!string.IsNullOrEmpty(d.footer));
            bool showQueen = d.isQueen && d.typeSymbol != null;
            _queen.gameObject.SetActive(showQueen);
            if (showQueen) { _queen.sprite = d.typeSymbol; _queen.color = col; }

            bool hasIcon = d.icon != null;
            _icon.gameObject.SetActive(hasIcon);
            _silhouette.gameObject.SetActive(!hasIcon);
            if (hasIcon) { _icon.sprite = d.icon; _icon.color = d.dim ? UIKit.T.tileDimTint : Color.white; }

            _group.alpha = d.dim ? UIKit.T.tileDimAlpha : 1f;
        }

        // ── 배치 도우미 ──
        static void Inset(RectTransform rt, float l, float r, float top, float bottom)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(l, bottom);
            rt.offsetMax = new Vector2(-r, -top);
        }

        static void BottomBand(RectTransform rt, float y, float h)
        {
            rt.anchorMin = new Vector2(0f, 0f); rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.offsetMin = new Vector2(InnerPad, y);
            rt.offsetMax = new Vector2(-InnerPad, y + h);
        }
    }
}
