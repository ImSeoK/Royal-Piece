using UnityEngine;
using UnityEngine.UI;
using TMPro;
using DG.Tweening;

namespace Chess.Presentation
{
    /// <summary>
    /// 화면 아래쪽에 잠깐 떴다 사라지는 안내 문구. 어느 씬에서든 <c>Toast.Show("...")</c> 한 줄로 사용.
    /// 첫 호출 때 자기 전용 캔버스를 코드로 만들어 씬 전환 후에도 유지 — 씬·Inspector 연결 불필요.
    /// 터치를 막지 않음 (GraphicRaycaster 없음). 폰트는 현재 씬의 기존 텍스트를 따라감.
    /// </summary>
    public class Toast : MonoBehaviour
    {
        // 기준 해상도·배율은 프로젝트 캔버스와 동일 (1080×1920, Expand)
        static readonly Vector2 RefResolution = new Vector2(1080f, 1920f);
        const float BottomOffset = 260f;    // 하단 내비게이션 바·주요 버튼 위
        const float FontSize     = 30f;
        static readonly Color BoxColor  = new Color(0.07f, 0.09f, 0.15f, 0.92f);
        static readonly Color TextColor = Color.white;

        static Toast _instance;

        CanvasGroup     _group;
        TextMeshProUGUI _text;
        Sequence        _seq;

        /// <summary>안내 문구 표시. 이미 떠 있으면 내용을 바꾸고 시간을 다시 잼.</summary>
        public static void Show(string message, float duration = 2f)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (_instance == null)
            {
                var go = new GameObject("Toast");
                DontDestroyOnLoad(go);
                _instance = go.AddComponent<Toast>();
                _instance.Build();
            }
            _instance.Play(message, duration);
        }

        void Build()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode   = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5000;   // 팝업·결과창 위

            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = RefResolution;
            scaler.screenMatchMode     = CanvasScaler.ScreenMatchMode.Expand;

            _group = gameObject.AddComponent<CanvasGroup>();
            _group.alpha          = 0f;
            _group.blocksRaycasts = false;
            _group.interactable   = false;

            // 배경 상자 — 글자 길이에 맞춰 가로 자동
            var box   = new GameObject("Box", typeof(RectTransform), typeof(Image),
                                       typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
            var boxRt = (RectTransform)box.transform;
            boxRt.SetParent(transform, false);
            boxRt.anchorMin = boxRt.anchorMax = new Vector2(0.5f, 0f);
            boxRt.pivot     = new Vector2(0.5f, 0f);
            boxRt.anchoredPosition = new Vector2(0f, BottomOffset);

            var img = box.GetComponent<Image>();
            img.color         = BoxColor;
            img.raycastTarget = false;

            var layout = box.GetComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(44, 44, 22, 22);
            layout.childAlignment         = TextAnchor.MiddleCenter;
            layout.childControlWidth      = true;
            layout.childControlHeight     = true;
            layout.childForceExpandWidth  = false;
            layout.childForceExpandHeight = false;

            var fitter = box.GetComponent<ContentSizeFitter>();
            fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            fitter.verticalFit   = ContentSizeFitter.FitMode.PreferredSize;

            var textGo = new GameObject("Text", typeof(RectTransform), typeof(TextMeshProUGUI));
            textGo.transform.SetParent(boxRt, false);
            _text = textGo.GetComponent<TextMeshProUGUI>();
            _text.fontSize      = FontSize;
            _text.color         = TextColor;
            _text.alignment     = TextAlignmentOptions.Center;
            _text.raycastTarget = false;
            _text.textWrappingMode = TextWrappingModes.NoWrap;
        }

        void Play(string message, float duration)
        {
            MatchSceneFont();
            _text.text = message;
            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)_text.transform.parent);

            _seq?.Kill();
            _seq = DOTween.Sequence()
                .Append(_group.DOFade(1f, 0.15f))
                .AppendInterval(duration)
                .Append(_group.DOFade(0f, 0.3f))
                .SetUpdate(true);   // 일시정지(timeScale 0) 중에도 동작
        }

        /// <summary>현재 씬 UI와 같은 폰트 사용 (Cinzel + 한글 Pretendard 대체 글꼴)</summary>
        void MatchSceneFont()
        {
            foreach (var t in FindObjectsByType<TextMeshProUGUI>(FindObjectsSortMode.None))
            {
                if (t == _text || t.font == null) continue;
                if (_text.font != t.font) _text.font = t.font;
                return;
            }
        }
    }
}
