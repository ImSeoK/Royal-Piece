using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Chess.Core;

namespace Chess.Presentation
{
    /// <summary>
    /// 강제 업데이트 안내. 화면 전체를 덮어 뒤 UI 터치를 막고, [업데이트] 버튼으로 스토어 이동만 가능.
    /// 코드로 캔버스를 만들어 씬·Inspector 연결 불필요 (Toast와 같은 방식). 닫기 버튼 없음.
    /// </summary>
    public class UpdateRequiredPopup : MonoBehaviour
    {
        static readonly Vector2 RefResolution = new Vector2(1080f, 1920f);
        static readonly Color DimColor    = new Color(0f, 0f, 0f, 0.85f);
        static readonly Color BoxColor    = new Color(0.07f, 0.09f, 0.15f, 1f);
        static readonly Color ButtonColor = new Color(1f, 0.776f, 0.259f, 1f);   // #ffc642
        static readonly Color ButtonText  = new Color(0.1f, 0.08f, 0.02f, 1f);

        static UpdateRequiredPopup _instance;

        public static void Show()
        {
            if (_instance != null) return;
            var go = new GameObject("UpdateRequiredPopup");
            _instance = go.AddComponent<UpdateRequiredPopup>();
            _instance.Build();
        }

        void Build()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 6000;   // 토스트보다 위

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = RefResolution;
            scaler.screenMatchMode     = CanvasScaler.ScreenMatchMode.Expand;
            gameObject.AddComponent<GraphicRaycaster>();

            // 전체 화면 어둡게 + 터치 차단
            var dim = NewRect("Dim", transform);
            dim.anchorMin = Vector2.zero; dim.anchorMax = Vector2.one;
            dim.offsetMin = dim.offsetMax = Vector2.zero;
            dim.gameObject.AddComponent<Image>().color = DimColor;

            var box = NewRect("Box", dim);
            box.sizeDelta = new Vector2(820f, 520f);
            box.gameObject.AddComponent<Image>().color = BoxColor;

            var title = NewText("Title", box, "업데이트가 필요합니다", 46f, Color.white);
            title.rectTransform.anchoredPosition = new Vector2(0f, 160f);
            title.rectTransform.sizeDelta        = new Vector2(740f, 80f);
            title.fontStyle = FontStyles.Bold;

            var body = NewText("Body", box,
                "새 버전이 출시되었습니다.\n스토어에서 업데이트한 뒤 다시 실행해 주세요.",
                32f, new Color(0.8f, 0.82f, 0.88f, 1f));
            body.rectTransform.anchoredPosition = new Vector2(0f, 20f);
            body.rectTransform.sizeDelta        = new Vector2(740f, 140f);

            var btnRt = NewRect("UpdateButton", box);
            btnRt.anchoredPosition = new Vector2(0f, -160f);
            btnRt.sizeDelta        = new Vector2(420f, 110f);
            var btnImg = btnRt.gameObject.AddComponent<Image>();
            btnImg.color = ButtonColor;
            var btn = btnRt.gameObject.AddComponent<Button>();
            btn.targetGraphic = btnImg;
            btn.onClick.AddListener(AppVersionInfo.OpenStorePage);

            var label = NewText("Label", btnRt, "업데이트", 38f, ButtonText);
            label.rectTransform.anchorMin = Vector2.zero; label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = label.rectTransform.offsetMax = Vector2.zero;
            label.fontStyle = FontStyles.Bold;
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        TextMeshProUGUI NewText(string name, Transform parent, string text, float size, Color color)
        {
            var t = NewRect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            t.text          = text;
            t.fontSize      = size;
            t.color         = color;
            t.alignment     = TextAlignmentOptions.Center;
            t.raycastTarget = false;
            // 현재 씬 UI와 같은 폰트 (한글 대체 글꼴 포함)
            foreach (var other in FindObjectsByType<TextMeshProUGUI>())
            {
                if (other == t || other.font == null) continue;
                t.font = other.font;
                break;
            }
            return t;
        }
    }
}
