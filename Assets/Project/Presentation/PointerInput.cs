using UnityEngine;
using UnityEngine.InputSystem;

namespace Chess.Presentation
{
    /// <summary>
    /// 마우스·터치 공용 입력 (새 Input System). Pointer.current = 마지막에 쓴 포인터 장치
    /// (에디터는 마우스, 폰은 터치스크린 — 첫 손가락 기준).
    /// </summary>
    public static class PointerInput
    {
        /// <summary>이번 프레임에 눌렀는지 + 화면 좌표</summary>
        public static bool PressedThisFrame(out Vector3 screenPos)
        {
            var p = Pointer.current;
            if (p != null && p.press.wasPressedThisFrame)
            {
                Vector2 v = p.position.ReadValue();
                screenPos = new Vector3(v.x, v.y, 0f);
                return true;
            }
            screenPos = default;
            return false;
        }

        /// <summary>이번 프레임에 뗐는지 (터치 끝 / 마우스 버튼 뗌)</summary>
        public static bool ReleasedThisFrame()
        {
            var p = Pointer.current;
            return p != null && p.press.wasReleasedThisFrame;
        }

        /// <summary>마우스 우클릭 (PC·에디터 전용 — 폰은 항상 false)</summary>
        public static bool RightClickedThisFrame()
        {
            var m = Mouse.current;
            return m != null && m.rightButton.wasPressedThisFrame;
        }
    }
}
