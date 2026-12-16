using UnityEngine;

namespace Chess.Presentation
{
    /// <summary>
    /// 정사영 카메라가 어떤 화면 비율에서도 최소 가로 폭(minVisibleWidth)을 보여 주도록 orthographicSize를 조정한다.
    ///
    /// 배경: 보드는 8칸(월드 -0.5 ~ 7.5). 기준 화면 9:16 + size 8이면 가로 9칸이 보여 양옆 0.5칸 여백.
    ///       Galaxy S24(1080×2340)처럼 세로로 긴 폰은 size 8 그대로면 가로 7.4칸만 보여 보드 양옆이 잘린다.
    ///       → 가로 9칸을 지키도록 size를 키우고(세로가 더 보임), 9:16보다 넓은 화면에서는 기본 size를 유지.
    /// UI 캔버스(Expand)와 같은 원리: 기준 폭을 지키고 남는 공간은 세로로 준다.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [ExecuteAlways]
    public class CameraWidthFitter : MonoBehaviour
    {
        [Tooltip("항상 보여야 하는 최소 가로 폭 (월드 단위). 보드 8칸 + 양옆 여백")]
        public float minVisibleWidth = 9f;

        [Tooltip("기준 화면(9:16)에서의 orthographicSize — 이보다 작아지지 않음")]
        public float baseOrthographicSize = 8f;

        Camera _cam;
        float _lastAspect;

        void OnEnable()
        {
            _cam = GetComponent<Camera>();
            Fit();
        }

        void Update()
        {
            if (_cam != null && !Mathf.Approximately(_cam.aspect, _lastAspect)) Fit();
        }

        void Fit()
        {
            if (_cam == null || !_cam.orthographic || _cam.aspect <= 0f) return;
            _lastAspect = _cam.aspect;
            float sizeForWidth = minVisibleWidth / (2f * _cam.aspect);
            _cam.orthographicSize = Mathf.Max(baseOrthographicSize, sizeForWidth);
        }
    }
}
