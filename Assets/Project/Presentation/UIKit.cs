using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Events;
using TMPro;

namespace Chess.Presentation
{
    /// <summary>
    /// 코드로 UI를 만들 때 쓰는 공용 함수 모음. 생김새(스프라이트·색·글자 크기)는 전부 <see cref="UITheme"/>에서 가져옴.
    /// 규칙: 코드 UI는 여기 함수로 만들고, 색·크기 숫자를 각 화면 코드에 직접 쓰지 않는다.
    /// </summary>
    public static class UIKit
    {
        public static UITheme T => UITheme.Current;

        // ── 배치 ──────────────────────────────────────────────

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>왼쪽 위 기준 배치 (x 오른쪽+, y 아래로 음수)</summary>
        public static void Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
        }

        public static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        // ── 그림 ──────────────────────────────────────────────

        /// <summary>Image 추가. sprite가 있으면 Sliced(테두리 지정된 스프라이트는 늘려도 모서리 유지).</summary>
        public static Image Img(GameObject go, Color color, Sprite sprite)
        {
            var img = go.GetComponent<Image>();
            if (img == null) img = go.AddComponent<Image>();   // ?? 는 Unity 객체 null 판정과 안 맞아 직접 비교
            img.color = color;
            img.raycastTarget = false;
            img.sprite = sprite;
            img.type = sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            return img;
        }

        /// <summary>테마 패널 배경 (바·팝업)</summary>
        public static Image Panel(GameObject go) => Img(go, T.panelDark, T.panelSprite);

        // ── 글자 ──────────────────────────────────────────────

        public static TextMeshProUGUI Text(Transform parent, string text, float size, Color color,
                                           TextAlignmentOptions align, TMP_FontAsset font = null)
        {
            var rt = Rect("Text", parent);
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            var f = font != null ? font : T.font;
            if (f != null) t.font = f;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.alignment = align;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.raycastTarget = false;
            return t;
        }

        /// <summary>현재 씬 UI의 글꼴 (테마에 폰트가 지정돼 있으면 그것)</summary>
        public static TMP_FontAsset SceneFont(TextMeshProUGUI exclude = null)
        {
            if (T.font != null) return T.font;
            foreach (var t in Object.FindObjectsByType<TextMeshProUGUI>())
                if (t != exclude && t.font != null) return t.font;
            return null;
        }

        // ── 희귀도 ────────────────────────────────────────────

        public static Color RarityColor(Chess.Core.UnitRarity r) => r switch
        {
            Chess.Core.UnitRarity.Rare      => T.rarityRare,
            Chess.Core.UnitRarity.Epic      => T.rarityEpic,
            Chess.Core.UnitRarity.Legendary => T.rarityLegendary,
            _                               => T.rarityCommon,
        };

        public static string RarityName(Chess.Core.UnitRarity r) => r switch
        {
            Chess.Core.UnitRarity.Rare      => "레어",
            Chess.Core.UnitRarity.Epic      => "에픽",
            Chess.Core.UnitRarity.Legendary => "전설",
            _                               => "일반",
        };

        // ── 버튼 ──────────────────────────────────────────────

        /// <summary>강조 버튼 (금색) — 받기·판매·확인</summary>
        public static Button PrimaryButton(Transform parent, string label, UnityAction onClick, TMP_FontAsset font = null)
            => MakeButton(parent, label, onClick, T.buttonSprite, T.accent, T.accentText, font);

        /// <summary>보조 버튼 (칩) — 취소·닫기</summary>
        public static Button SecondaryButton(Transform parent, string label, UnityAction onClick, TMP_FontAsset font = null)
            => MakeButton(parent, label, onClick, T.chipSprite, T.secondary, T.secondaryText, font);

        static Button MakeButton(Transform parent, string label, UnityAction onClick,
                                 Sprite sprite, Color fill, Color textColor, TMP_FontAsset font)
        {
            var rt = Rect("Button", parent);
            var img = Img(rt.gameObject, fill, sprite);
            img.raycastTarget = true;
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            SetDisabledTint(btn);
            if (onClick != null) btn.onClick.AddListener(onClick);
            var t = Text(rt, label, T.sizeButton, textColor, TextAlignmentOptions.Center, font);
            t.fontStyle = FontStyles.Bold;
            Stretch(t.rectTransform);
            return btn;
        }

        /// <summary>비활성 버튼을 테마 회색으로 (Button 색 틴트 방식)</summary>
        public static void SetDisabledTint(Button btn)
        {
            var cb = btn.colors;
            cb.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.85f);
            btn.colors = cb;
        }

        /// <summary>기존 씬 버튼을 테마 강조/보조 스타일로 칠함 (실행 중, 상태에 따라)</summary>
        public static void StyleButton(Button btn, bool primary, bool enabled = true)
        {
            if (btn == null) return;
            btn.interactable = enabled;
            if (btn.image != null) btn.image.color = !enabled ? T.disabled : primary ? T.accent : T.secondary;
            var t = btn.GetComponentInChildren<TextMeshProUGUI>(true);
            if (t != null) t.color = primary ? T.accentText : T.secondaryText;
        }
    }
}
