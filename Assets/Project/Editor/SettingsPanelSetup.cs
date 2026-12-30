using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Chess.Presentation;

/// <summary>
/// Tools → UI → 설정 패널 계정 삭제 버튼 만들기 (MainMenu 씬에서 실행)
/// 로그아웃 버튼 바로 아래에 글자 버튼(스프라이트 없음)을 씬에 실제로 만들고 deleteAccountButton 칸에 연결.
/// 만든 뒤 위치·크기·글자·색은 에디터에서 자유롭게 수정. Undo(Ctrl+Z) 가능.
/// </summary>
public static class SettingsPanelSetup
{
    const string ButtonName = "DeleteAccountButton";

    /// <summary>맨 아래 한 줄: 버전 글자(왼쪽) + 계정 삭제(오른쪽). 위치·크기·정렬만 바꿈 (글꼴·색 유지). Undo 가능.</summary>
    [MenuItem("Tools/UI/설정 패널 하단 정리")]
    static void ArrangeFooter()
    {
        var panel = Object.FindAnyObjectByType<MainMenuSettingsPanel>(FindObjectsInactive.Include);
        if (panel == null || panel.deleteAccountButton == null || panel.versionText == null)
        {
            EditorUtility.DisplayDialog("설정 패널 하단 정리", "MainMenu 씬에서 deleteAccountButton·versionText가 연결돼 있어야 합니다.", "확인");
            return;
        }

        var drt = (RectTransform)panel.deleteAccountButton.transform;
        var dText = panel.deleteAccountButton.GetComponentInChildren<TextMeshProUGUI>(true);
        var vrt = panel.versionText.rectTransform;
        // 버전 글자는 Footer 안에 있음 → 같은 화면 높이에 맞추려고 계정 삭제 버튼의 부모 좌표로 환산
        float rowY = drt.parent.InverseTransformPoint(vrt.TransformPoint(vrt.rect.center)).y;

        var targets = new System.Collections.Generic.List<Object> { drt, vrt, panel.versionText };
        if (dText != null) targets.Add(dText);
        Undo.RecordObjects(targets.ToArray(), "Arrange Settings Footer");

        drt.anchorMin = drt.anchorMax = drt.pivot = new Vector2(0.5f, 0.5f);
        drt.sizeDelta = new Vector2(200f, 56f);
        drt.anchoredPosition = new Vector2(250f, rowY);
        if (dText != null)
        {
            dText.alignment = TextAlignmentOptions.Right;
            dText.fontSize = panel.versionText.fontSize;
        }

        vrt.sizeDelta = new Vector2(400f, vrt.sizeDelta.y);
        vrt.anchoredPosition = new Vector2(-160f, vrt.anchoredPosition.y);
        panel.versionText.alignment = TextAlignmentOptions.Left;

        EditorSceneManager.MarkSceneDirty(panel.gameObject.scene);
        Selection.activeGameObject = drt.gameObject;
        Debug.Log($"[SettingsPanelSetup] 하단 정리 완료 — 버전 왼쪽(-160), 계정 삭제 오른쪽(250, {rowY:0}). 확인 후 씬 저장(Ctrl+S)");
    }

    [MenuItem("Tools/UI/설정 패널 계정 삭제 버튼 만들기")]
    static void CreateDeleteAccountButton()
    {
        var panel = Object.FindAnyObjectByType<MainMenuSettingsPanel>(FindObjectsInactive.Include);
        if (panel == null) { EditorUtility.DisplayDialog("계정 삭제 버튼", "MainMenuSettingsPanel이 없습니다. MainMenu 씬을 열고 실행하세요.", "확인"); return; }
        if (panel.deleteAccountButton != null)
        {
            Selection.activeGameObject = panel.deleteAccountButton.gameObject;
            EditorGUIUtility.PingObject(panel.deleteAccountButton.gameObject);
            Debug.Log("[SettingsPanelSetup] 이미 연결된 계정 삭제 버튼이 있습니다 — 선택만 함");
            return;
        }
        var logout = panel.logoutButton;
        if (logout == null) { EditorUtility.DisplayDialog("계정 삭제 버튼", "logoutButton이 연결돼 있지 않아 위치를 정할 수 없습니다.", "확인"); return; }

        var lrt = (RectTransform)logout.transform;
        var go = new GameObject(ButtonName, typeof(RectTransform));
        Undo.RegisterCreatedObjectUndo(go, "Create Delete Account Button");
        go.layer = logout.gameObject.layer;
        var rt = (RectTransform)go.transform;
        rt.SetParent(lrt.parent, false);
        rt.SetSiblingIndex(lrt.GetSiblingIndex() + 1);

        // 로그아웃과 같은 앵커, 바로 아래 (크기는 글자 버튼에 맞게 작게)
        rt.anchorMin = lrt.anchorMin; rt.anchorMax = lrt.anchorMax; rt.pivot = lrt.pivot;
        float w = Mathf.Max(240f, lrt.rect.width * 0.6f), h = 60f;
        rt.sizeDelta = new Vector2(w, h);
        rt.anchoredPosition = lrt.anchoredPosition + new Vector2(0f, -(lrt.rect.height * (1f - lrt.pivot.y) + h * rt.pivot.y + 16f));

        // 터치 영역용 투명 이미지 (스프라이트 없음)
        var img = go.AddComponent<Image>();
        img.color = new Color(0f, 0f, 0f, 0f);
        var btn = go.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.None;

        var trt = new GameObject("Text", typeof(RectTransform));
        trt.layer = go.layer;
        trt.transform.SetParent(rt, false);
        var tr = (RectTransform)trt.transform;
        tr.anchorMin = Vector2.zero; tr.anchorMax = Vector2.one; tr.offsetMin = tr.offsetMax = Vector2.zero;
        var text = trt.AddComponent<TextMeshProUGUI>();
        var logoutLabel = logout.GetComponentInChildren<TextMeshProUGUI>(true);
        if (logoutLabel != null) text.font = logoutLabel.font;
        text.text = "<u>계정 삭제</u>";
        text.fontSize = UITheme.Current.sizeSub;
        text.color = UITheme.Current.danger;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;

        Undo.RecordObject(panel, "Link Delete Account Button");
        panel.deleteAccountButton = btn;
        EditorUtility.SetDirty(panel);
        EditorSceneManager.MarkSceneDirty(panel.gameObject.scene);

        Selection.activeGameObject = go;
        EditorGUIUtility.PingObject(go);
        Debug.Log("[SettingsPanelSetup] 계정 삭제 버튼 생성·연결 완료 — 위치 확인 후 씬 저장(Ctrl+S)");
    }
}
