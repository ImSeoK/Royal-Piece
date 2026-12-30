using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using TMPro;
using Chess.Core;

namespace Chess.Presentation
{
    /// <summary>
    /// 계정 삭제 확인 팝업 (구글 플레이 정책: 앱 안에서 계정 삭제). 코드로 생성, UIKit·UITheme 사용.
    /// "삭제"를 입력해야 [삭제] 버튼이 켜짐 → 서버 deleteAccount → 기기 저장값 정리·로그아웃 → Login 씬.
    /// 사용: AccountDeletePopup.Open(canvasRoot, font);
    /// </summary>
    public class AccountDeletePopup : MonoBehaviour
    {
        const string ConfirmWord = "삭제";
        const float PanelW = 880f;
        const float PanelH = 660f;
        const float Pad    = 44f;

        static AccountDeletePopup _open;

        TMP_FontAsset _font;
        TMP_InputField _input;
        Button _deleteBtn, _cancelBtn;
        bool _busy;

        public static void Open(Transform canvasRoot, TMP_FontAsset font = null)
        {
            if (_open != null || canvasRoot == null) return;
            var rt = UIKit.Rect("AccountDeletePopup", canvasRoot);
            UIKit.Stretch(rt);
            rt.SetAsLastSibling();
            _open = rt.gameObject.AddComponent<AccountDeletePopup>();
            _open._font = font != null ? font : UIKit.SceneFont();
            _open.Build(rt);
        }

        void OnDestroy() { if (_open == this) _open = null; }

        void Close()
        {
            if (_busy) return;
            Destroy(gameObject);
        }

        // ── 화면 만들기 ──────────────────────────────────────

        void Build(RectTransform root)
        {
            var T = UIKit.T;

            // 뒤 어둡게 + 뒤쪽 터치 막기
            UIKit.Img(root.gameObject, new Color(0.01f, 0.02f, 0.05f, 0.72f), null).raycastTarget = true;

            var panel = UIKit.Rect("Panel", root);
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(PanelW, PanelH);
            UIKit.Panel(panel.gameObject).raycastTarget = true;
            var outline = panel.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(T.danger.r, T.danger.g, T.danger.b, 0.6f);
            outline.effectDistance = new Vector2(2f, -2f);

            float w = PanelW - Pad * 2f;
            float y = -Pad;

            var title = UIKit.Text(panel, "계정 삭제", T.sizeTitle + 6f, T.danger, TextAlignmentOptions.Center, _font);
            title.fontStyle = FontStyles.Bold;
            UIKit.Place(title.rectTransform, Pad, y, w, 60f);
            y -= 60f + 24f;

            var warn = UIKit.Text(panel,
                "보유한 기물, 로얄, 로열 젬, 전적과 랭크가 모두 삭제되며\n<color=#" + ColorUtility.ToHtmlStringRGB(T.danger) + ">복구할 수 없습니다.</color>\n\n결제한 상품도 되돌려 받을 수 없습니다.",
                T.sizeBody - 2f, T.textMain, TextAlignmentOptions.Center, _font);
            warn.textWrappingMode = TextWrappingModes.Normal;
            UIKit.Place(warn.rectTransform, Pad, y, w, 190f);
            y -= 190f + 20f;

            var hint = UIKit.Text(panel, $"계속하려면 '{ConfirmWord}'를 입력하세요", T.sizeSub, T.textSub, TextAlignmentOptions.Center, _font);
            UIKit.Place(hint.rectTransform, Pad, y, w, 40f);
            y -= 40f + 14f;

            _input = MakeInput(panel, Pad + 120f, y, w - 240f, 88f);
            y -= 88f + 40f;

            float bw = (w - 24f) / 2f, bh = 92f;
            _cancelBtn = UIKit.SecondaryButton(panel, "취소", Close, _font);
            UIKit.Place((RectTransform)_cancelBtn.transform, Pad, y, bw, bh);
            _deleteBtn = UIKit.PrimaryButton(panel, "삭제", OnDeleteClicked, _font);
            UIKit.Place((RectTransform)_deleteBtn.transform, Pad + bw + 24f, y, bw, bh);
            var dt = _deleteBtn.GetComponentInChildren<TextMeshProUGUI>(true);
            if (dt != null) dt.color = Color.white;

            Refresh();
        }

        TMP_InputField MakeInput(RectTransform parent, float x, float y, float w, float h)
        {
            var T = UIKit.T;
            var rt = UIKit.Rect("Input", parent);
            UIKit.Place(rt, x, y, w, h);
            rt.gameObject.SetActive(false);   // 칸을 다 연결한 뒤 켜야 TMP_InputField가 정상 초기화됨

            var bg = UIKit.Img(rt.gameObject, T.tabOff, T.chipSprite);
            bg.raycastTarget = true;
            var ol = rt.gameObject.AddComponent<Outline>();
            ol.effectColor = T.secondary; ol.effectDistance = new Vector2(2f, -2f);

            var area = UIKit.Rect("TextArea", rt);
            UIKit.Stretch(area);
            area.offsetMin = new Vector2(24f, 6f); area.offsetMax = new Vector2(-24f, -6f);
            area.gameObject.AddComponent<RectMask2D>();

            var ph = UIKit.Text(area, ConfirmWord, T.sizeBody, T.textDone, TextAlignmentOptions.Center, _font);
            UIKit.Stretch(ph.rectTransform);
            var text = UIKit.Text(area, "", T.sizeBody, T.textMain, TextAlignmentOptions.Center, _font);
            UIKit.Stretch(text.rectTransform);

            var input = rt.gameObject.AddComponent<TMP_InputField>();
            input.targetGraphic = bg;
            input.textViewport = area;
            input.textComponent = text;
            input.placeholder = ph;
            if (_font != null) input.fontAsset = _font;
            input.pointSize = T.sizeBody;
            input.characterLimit = 10;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.onValueChanged.AddListener(_ => Refresh());
            rt.gameObject.SetActive(true);
            return input;
        }

        void Refresh()
        {
            bool match = _input != null && _input.text.Trim() == ConfirmWord;
            if (_deleteBtn == null) return;
            _deleteBtn.interactable = match && !_busy;
            if (_deleteBtn.image != null) _deleteBtn.image.color = match ? UIKit.T.danger : UIKit.T.disabled;
        }

        // ── 삭제 ─────────────────────────────────────────────

        async void OnDeleteClicked()
        {
            if (_busy || _input == null || _input.text.Trim() != ConfirmWord) return;
            var fm = FirebaseManager.Instance;
            if (fm == null) { Toast.Show("서버에 연결되지 않았습니다."); return; }

            _busy = true;
            var restore = ButtonBusy.Begin(_deleteBtn, "삭제 중...");
            _cancelBtn.interactable = false;
            _input.interactable = false;

            var result = await fm.DeleteAccountAsync();
            if (this == null) return;

            if (result.ok)
            {
                Toast.Show("계정이 삭제되었습니다.");
                SceneManager.LoadScene("Login");
                return;
            }

            restore();
            _busy = false;
            _cancelBtn.interactable = true;
            _input.interactable = true;
            Refresh();
            Toast.Show(string.IsNullOrEmpty(result.error) ? "계정 삭제에 실패했습니다." : result.error);
        }
    }
}
