using UnityEngine;

namespace Chess.Presentation
{
    /// <summary>
    /// 펀치홀 카메라·상태바·하단 내비게이션 바를 피해 UI를 안전 영역(Screen.safeArea) 안에 맞춘다.
    ///
    /// 사용법: 캔버스 바로 아래에 화면 전체로 늘어난(Stretch) 빈 오브젝트 "SafeArea"를 만들고 이 컴포넌트를 붙인 뒤,
    ///        버튼·텍스트 등 가려지면 안 되는 UI를 그 아래로 옮긴다.
    ///        배경 이미지는 SafeArea 밖(캔버스 바로 아래)에 두어야 화면 끝까지 채워진다.
    ///        (Tools → UI → 선택한 오브젝트 안에 SafeArea 적용 — 배경 패널을 선택하면 그 안의 UI만 옮겨짐)
    ///        extraTop / extraBottom: 안전 영역 안쪽으로 더 비워 둘 여백. 값을 바꾸면 바로 반영된다.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    [ExecuteAlways]
    public class SafeAreaFitter : MonoBehaviour
    {
        [Tooltip("안전 영역 위에 추가로 비워 둘 여백 (캔버스 단위, 기준 해상도 1080×1920 기준)")]
        public float extraTop = 40f;

        [Tooltip("안전 영역 아래에 추가로 비워 둘 여백")]
        public float extraBottom = 0f;

        RectTransform _rt;
        float _lastTop, _lastBottom;
        Rect _lastSafeArea;
        Vector2Int _lastScreen;

        void OnEnable()
        {
            _rt = GetComponent<RectTransform>();
            Apply();
        }

        void Update()
        {
            if (Screen.safeArea != _lastSafeArea || Screen.width != _lastScreen.x || Screen.height != _lastScreen.y
                || _lastTop != extraTop || _lastBottom != extraBottom)
                Apply();
        }

        void Apply()
        {
            if (_rt == null || Screen.width <= 0 || Screen.height <= 0) return;

            Rect safe = Screen.safeArea;
            _lastSafeArea = safe;
            _lastScreen = new Vector2Int(Screen.width, Screen.height);
            _lastTop = extraTop;
            _lastBottom = extraBottom;

            var min = safe.position;
            var max = safe.position + safe.size;
            min.x /= Screen.width;  min.y /= Screen.height;
            max.x /= Screen.width;  max.y /= Screen.height;

            _rt.anchorMin = min;
            _rt.anchorMax = max;
            _rt.offsetMin = new Vector2(0f, extraBottom);
            _rt.offsetMax = new Vector2(0f, -extraTop);
        }
    }
}
