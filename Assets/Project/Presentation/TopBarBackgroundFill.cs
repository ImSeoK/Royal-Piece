using UnityEngine;
using UnityEngine.UI;

namespace Chess.Presentation
{
    /// <summary>
    /// 상단 패널(SafeArea 안에서 위에 붙은 바) 위쪽의 빈 공간 — 상태바·펀치홀·SafeArea 여백만큼 —
    /// 을 패널과 같은 색으로 화면 맨 위까지 채운다. 패널과 그 안의 버튼·텍스트 위치는 그대로.
    ///
    /// 패널에 붙이면 자식으로 채움 조각(씬에 저장되지 않는 숨김 오브젝트)을 만들어 높이를 매 프레임 맞춘다.
    /// 기기마다 비는 높이가 달라도 자동, 에디터 화면에서도 바로 보임. 클릭은 막지 않음.
    /// (Tools → UI → 상단 패널 위 빈 공간 채우기 (전 씬) 으로 일괄 적용)
    /// </summary>
    [ExecuteAlways]
    [RequireComponent(typeof(RectTransform))]
    public class TopBarBackgroundFill : MonoBehaviour
    {
        [Tooltip("켜면 패널 색 대신 아래 색으로 채움 (패널이 투명한 경우 등)")]
        public bool useCustomColor = false;
        public Color customColor = new Color(0.067f, 0.078f, 0.125f, 1f);

        [Tooltip("불투명할 때 패널 쪽으로 겹쳐 그리는 양 — 패널 스프라이트의 둥근 모서리 이음새를 가림 (반투명이면 자동 0)")]
        public float overlap = 12f;

        const string FillName = "TopBarFill (auto)";
        const float ScreenTopBleed = 40f;   // 화면 위로 더 늘림 — 같은 스프라이트의 둥근 위 모서리를 화면 밖으로

        RectTransform _rt;
        RectTransform _fillRt;
        Image _source;
        Image _fill;
        readonly Vector3[] _corners = new Vector3[4];

        void OnEnable()
        {
            _rt = (RectTransform)transform;
            _source = GetComponent<Image>();
            EnsureFill();
            Refresh();
        }

        void OnDisable()
        {
            if (_fill != null) _fill.enabled = false;
        }

        void OnDestroy()
        {
            if (_fillRt == null) return;
            if (Application.isPlaying) Destroy(_fillRt.gameObject);
            else DestroyImmediate(_fillRt.gameObject);
        }

        void LateUpdate() => Refresh();   // SafeAreaFitter(Update) 반영 뒤

        void EnsureFill()
        {
            if (_fillRt == null)
            {
                var existing = transform.Find(FillName);
                if (existing != null) _fillRt = (RectTransform)existing;
            }
            if (_fillRt == null)
            {
                var go = new GameObject(FillName, typeof(RectTransform), typeof(Image));
                go.hideFlags = HideFlags.HideAndDontSave;   // 씬에 저장하지 않음 — 켤 때마다 다시 만듦
                go.layer = gameObject.layer;
                _fillRt = (RectTransform)go.transform;
                _fillRt.SetParent(transform, false);
            }
            _fillRt.SetAsFirstSibling();   // 패널 안 다른 요소보다 뒤에 그림
            _fill = _fillRt.GetComponent<Image>();
            _fill.raycastTarget = false;
            _fillRt.anchorMin = new Vector2(0f, 1f);
            _fillRt.anchorMax = new Vector2(1f, 1f);
            _fillRt.pivot     = new Vector2(0.5f, 0f);
        }

        void Refresh()
        {
            if (_rt == null) return;
            if (_fillRt == null || _fill == null) EnsureFill();

            var canvas = GetComponentInParent<Canvas>();
            if (canvas == null) { _fill.enabled = false; return; }
            var canvasRt = (RectTransform)canvas.rootCanvas.transform;

            // 패널 위 끝 → 화면(최상위 캔버스) 위 끝까지 거리, 패널 로컬 단위로
            canvasRt.GetWorldCorners(_corners);
            float canvasTop = _corners[1].y;
            _rt.GetWorldCorners(_corners);
            float panelTop = _corners[1].y;
            float scale = _rt.lossyScale.y;
            float gap = scale > 0f ? (canvasTop - panelTop) / scale : 0f;

            Color color = useCustomColor ? customColor : (_source != null ? _source.color : customColor);
            bool show = gap > 0.5f && color.a > 0.001f && (_source == null || _source.enabled || useCustomColor);
            _fill.enabled = show;
            if (!show) return;

            float ov = color.a >= 0.999f ? Mathf.Max(0f, overlap) : 0f;
            _fillRt.anchoredPosition = new Vector2(0f, -ov);
            _fillRt.sizeDelta        = new Vector2(0f, gap + ov + ScreenTopBleed);
            _fill.color = color;

            // 패널과 같은 스프라이트·그리기 방식 — 이미지 색은 '색 × 스프라이트 텍스처'라 색만 같으면 실제로 보이는 색이 달라짐
            if (_source != null)
            {
                _fill.material = _source.material;
                if (_fill.sprite != _source.sprite) _fill.sprite = _source.sprite;
                _fill.type = _source.sprite != null && _source.type == Image.Type.Sliced ? Image.Type.Sliced : Image.Type.Simple;
                _fill.pixelsPerUnitMultiplier = _source.pixelsPerUnitMultiplier;
            }
            else _fill.sprite = null;
        }
    }
}
