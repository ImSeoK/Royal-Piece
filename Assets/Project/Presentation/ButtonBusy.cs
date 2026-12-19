using System;
using UnityEngine.UI;
using TMPro;

namespace Chess.Presentation
{
    /// <summary>
    /// 서버 호출 중 버튼 글자를 "처리 중..."류로 바꾸고 잠금. 돌려받은 동작을 호출하면 원래 글자로 복구.
    /// 버튼 스타일(색·크기)은 그대로 — 글자만 바뀜.
    /// </summary>
    public static class ButtonBusy
    {
        public static Action Begin(Button button, string busyText)
        {
            if (button == null) return () => { };
            var label = button.GetComponentInChildren<TMP_Text>(true);
            string original = label != null ? label.text : null;

            button.interactable = false;
            if (label != null) label.text = busyText;

            return () =>
            {
                if (label != null && original != null) label.text = original;
            };
        }
    }
}
