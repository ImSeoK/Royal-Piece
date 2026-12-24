using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Tools → UI → 모바일 UI 기준 적용 / 앵커 점검 리포트
///
/// 기준: 세로 고정, 1080×1920 기준 해상도, ScreenMatchMode = Expand.
///   Expand = 기준 화면(1080×1920)이 항상 통째로 들어가도록 배율을 정하고, 남는 공간은 긴 쪽 축으로 준다.
///   - 세로로 긴 폰(1080×2340): 배율 1, 캔버스 1080×2340 → 세로 +420
///   - 태블릿(3:4): 캔버스 약 1440×1920 → 가로 +360
///   남는 공간은 각 UI의 앵커(위/아래/늘어남)로 처리한다.
/// </summary>
public static class MobileUISetup
{
    static readonly Vector2 ReferenceResolution = new Vector2(1080, 1920);

    [MenuItem("Tools/UI/모바일 UI 기준 적용 (세로 고정 + 전 씬 CanvasScaler)")]
    static void Apply()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        // ① 화면 세로 고정
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
        PlayerSettings.allowedAutorotateToPortrait = true;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.allowedAutorotateToLandscapeLeft = false;
        PlayerSettings.allowedAutorotateToLandscapeRight = false;

        // ② 빌드 씬의 모든 루트 캔버스 스케일러 통일
        string startScene = EditorSceneManager.GetActiveScene().path;
        var log = new StringBuilder("[MobileUI] 적용 결과\n- 화면 방향: 세로 고정\n");

        foreach (var s in EditorBuildSettings.scenes)
        {
            if (!s.enabled) continue;
            var scene = EditorSceneManager.OpenScene(s.path, OpenSceneMode.Single);
            int changed = 0;

            foreach (var scaler in Object.FindObjectsByType<CanvasScaler>(FindObjectsInactive.Include))
            {
                var canvas = scaler.GetComponent<Canvas>();
                if (canvas == null || !canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;

                Undo.RecordObject(scaler, "Mobile UI Scaler");
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = ReferenceResolution;
                scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
                EditorUtility.SetDirty(scaler);
                changed++;
                log.Append($"- {scene.name}/{GetPath(scaler.transform)}\n");
            }

            if (changed > 0) EditorSceneManager.SaveScene(scene);
        }

        if (!string.IsNullOrEmpty(startScene)) EditorSceneManager.OpenScene(startScene);
        AssetDatabase.SaveAssets();
        Debug.Log(log.ToString());
    }

    /// <summary>
    /// 세로 공간이 늘어날 때 어긋날 가능성이 큰 UI를 찾아 Console에 출력한다 (아무것도 바꾸지 않음).
    /// 대상: 캔버스 바로 아래(2단계까지) 요소 중 앵커가 화면 중앙 한 점인데 위/아래로 멀리 떨어져 있는 것
    ///   → 위쪽이면 앵커를 위(Top)로, 아래쪽이면 아래(Bottom)로 바꾸는 게 맞다.
    /// </summary>
    [MenuItem("Tools/UI/앵커 점검 리포트 (현재 씬)")]
    static void Report()
    {
        var sb = new StringBuilder($"[MobileUI] 앵커 점검 — {EditorSceneManager.GetActiveScene().name}\n");
        int count = 0;

        foreach (var canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include))
        {
            if (!canvas.isRootCanvas || canvas.renderMode == RenderMode.WorldSpace) continue;
            foreach (var rt in Children(canvas.transform, 2))
            {
                bool centerPoint = rt.anchorMin == rt.anchorMax && Mathf.Approximately(rt.anchorMin.y, 0.5f);
                float y = rt.anchoredPosition.y;
                if (!centerPoint || Mathf.Abs(y) < 400f) continue;

                string to = y > 0 ? "위(Top)" : "아래(Bottom)";
                sb.Append($"- {GetPath(rt)}  (y={y:0}) → 앵커를 {to}로\n");
                count++;
            }
        }

        sb.Append(count == 0 ? "의심 항목 없음" : $"총 {count}개");
        Debug.Log(sb.ToString());
    }

    /// <summary>
    /// 선택한 오브젝트 안에 "SafeArea"(SafeAreaFitter) 컨테이너를 만들고, 그 오브젝트의 자식 UI를 전부 그 안으로 옮긴다.
    /// 예) MainMenu·DeckBuilder: BackgroundPanel 선택 → 배경 이미지는 화면 끝까지, 안의 UI만 안전 영역 안으로.
    ///     팝업(설정·상점 등 화면 전체를 덮는 패널)은 선택한 오브젝트 밖에 있으므로 영향 없음.
    /// 앵커 값은 그대로 유지(worldPositionStays=false) → 각 UI가 안전 영역 기준으로 다시 배치된다. Ctrl+Z로 되돌리기 가능.
    /// </summary>
    [MenuItem("Tools/UI/선택한 오브젝트 안에 SafeArea 적용")]
    static void AddSafeArea()
    {
        var parent = Selection.activeGameObject != null ? Selection.activeGameObject.transform as RectTransform : null;
        if (parent == null)
        {
            EditorUtility.DisplayDialog("SafeArea", "Hierarchy에서 UI 오브젝트(예: BackgroundPanel)를 선택한 뒤 실행하세요.", "확인");
            return;
        }
        if (parent.Find("SafeArea") != null)
        {
            EditorUtility.DisplayDialog("SafeArea", "이미 SafeArea가 있습니다.", "확인");
            return;
        }

        var go = new GameObject("SafeArea", typeof(RectTransform));
        Undo.RegisterCreatedObjectUndo(go, "Add SafeArea");
        var rt = (RectTransform)go.transform;
        rt.SetParent(parent, false);
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        Undo.AddComponent<Chess.Presentation.SafeAreaFitter>(go);

        var children = new List<Transform>();
        foreach (Transform c in parent) if (c != rt) children.Add(c);

        // 화면 전체를 어둡게 덮는 팝업(이름에 Popup / Overlay)은 상태바까지 덮어야 하므로 밖에 둔다.
        // SafeArea는 맨 앞(뒤에 그려짐)에 두어 팝업이 항상 위에 그려지게 한다.
        var moved = new List<string>();
        var kept = new List<string>();
        foreach (var c in children)
        {
            if (c.name.Contains("Popup") || c.name.Contains("Overlay")) { kept.Add(c.name); continue; }
            Undo.SetTransformParent(c, rt, false, "Move into SafeArea");
            moved.Add(c.name);
        }
        rt.SetAsFirstSibling();

        EditorSceneManager.MarkSceneDirty(parent.gameObject.scene);
        Selection.activeGameObject = go;
        Debug.Log($"[MobileUI] {parent.name} 안에 SafeArea 추가\n- 옮김: {string.Join(", ", moved)}\n- 밖에 둠(팝업): {(kept.Count > 0 ? string.Join(", ", kept) : "없음")}");
    }

    /// <summary>
    /// DeckBuilder: 화면이 세로로 길어질 때 보드는 내려가고(가운데 기준) 캐릭터 목록은 아래로 붙어
    /// 칩-목록 간격이 벌어지던 문제 보정.
    ///   위 구역(BoardPanel·FilterPanel)을 위 기준으로 고정 → 기준 화면(1920)과 같은 간격 유지
    ///   UnitPickerPanel은 위 1170 지점부터 화면 아래 끝까지 늘어남 → 남는 세로 공간을 목록이 사용
    /// 1080×1920에서는 기존과 픽셀 단위로 동일. 여러 번 실행해도 결과 같음.
    /// </summary>
    [MenuItem("Tools/UI/DeckBuilder 레이아웃 보정")]
    static void FixDeckBuilder()
    {
        const string scenePath = "Assets/Scenes/DeckBuilder.unity";
        if (EditorSceneManager.GetActiveScene().path != scenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        }

        var board  = FindRect("BoardPanel");
        var filter = FindRect("FilterPanel");
        var picker = FindRect("UnitPickerPanel");
        if (board == null || filter == null || picker == null)
        {
            Debug.LogError("[MobileUI] DeckBuilder 보정 실패: BoardPanel / FilterPanel / UnitPickerPanel 중 찾지 못한 것이 있습니다.");
            return;
        }

        // 위에서 150 지점부터 높이 1170 (기준 화면에서의 기존 위치·크기 그대로)
        SetTop(board, top: 150f, height: 1170f);
        // 위에서 950 지점부터 높이 970 (칩은 패널 왼쪽 위 정렬이라 위치가 기존과 같음)
        SetTop(filter, top: 950f, height: 970f);

        // 아래 끝 ~ 위에서 1170 지점까지 늘어남
        Undo.RecordObject(picker, "DeckBuilder Layout");
        picker.anchorMin = new Vector2(0f, 0f);
        picker.anchorMax = new Vector2(1f, 1f);
        picker.pivot     = new Vector2(0.5f, 0f);
        picker.offsetMin = new Vector2(0f, 0f);
        picker.offsetMax = new Vector2(0f, -1170f);

        EditorSceneManager.MarkSceneDirty(picker.gameObject.scene);
        EditorSceneManager.SaveScene(picker.gameObject.scene);
        Debug.Log("[MobileUI] DeckBuilder 레이아웃 보정 완료 — 보드·칩은 위 고정, 캐릭터 목록이 남는 세로 공간 사용 (씬 저장됨)");
    }

    /// <summary>
    /// 화면 비율로 크기가 정해지던 팝업 상자를, 기준 화면(1080×1920)에서의 크기 그대로 "가운데 고정 크기"로 바꾼다.
    /// 세로로 긴 화면에서 팝업만 길쭉해지고 안쪽이 텅 비던 문제 보정. 1080×1920에서는 기존과 동일.
    /// (씬, 부모 이름, 오브젝트 이름) — SafeArea가 끼어 있어도 부모 이름으로 찾음.
    /// </summary>
    static readonly (string scene, string parent, string name)[] PopupBoxes =
    {
        ("MainMenu",    "MainMenuSettingPanel", "Panel"),
        ("MainMenu",    "ModeSelectPanel",      "ContentPanel"),
        ("DeckBuilder", "SkillPickerPopup",     "PopupBox"),
        ("Inventory",   "EnhancePopup",         "PopupBox"),
        ("Inventory",   "UnitDetailPopup",      "PopupBox"),
        ("SampleScene", "InGameSettingsPanel",  "Panel"),
        ("SampleScene", "InGameSettingsPanel",  "SoundPanel"),
    };

    [MenuItem("Tools/UI/팝업 크기 고정 (전 씬)")]
    static void FixPopups()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string startScene = EditorSceneManager.GetActiveScene().path;
        var log = new StringBuilder("[MobileUI] 팝업 크기 고정\n");

        foreach (var s in EditorBuildSettings.scenes)
        {
            if (!s.enabled) continue;
            string sceneName = System.IO.Path.GetFileNameWithoutExtension(s.path);
            bool any = false;
            foreach (var p in PopupBoxes) if (p.scene == sceneName) any = true;
            if (!any) continue;

            var scene = EditorSceneManager.OpenScene(s.path, OpenSceneMode.Single);
            foreach (var p in PopupBoxes)
            {
                if (p.scene != sceneName) continue;
                RectTransform target = null;
                foreach (var rt in Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include))
                    if (rt.name == p.name && rt.parent != null && rt.parent.name == p.parent) { target = rt; break; }

                if (target == null) { log.Append($"- ⚠ {sceneName}: {p.parent}/{p.name} 못 찾음\n"); continue; }
                if (target.anchorMin == target.anchorMax) { log.Append($"- {sceneName}: {p.parent}/{p.name} 이미 고정 크기\n"); continue; }

                // 기준 화면에서의 실제 크기·중심 계산 (부모 = 화면 전체 가정)
                Vector2 P = ReferenceResolution;
                Vector2 size = Vector2.Scale(target.anchorMax - target.anchorMin, P) + target.sizeDelta;
                Vector2 anchorCenter = Vector2.Scale((target.anchorMin + target.anchorMax) * 0.5f - new Vector2(0.5f, 0.5f), P);
                Vector2 center = anchorCenter + target.anchoredPosition + Vector2.Scale(new Vector2(0.5f, 0.5f) - target.pivot, size);

                Undo.RecordObject(target, "Fix Popup Size");
                target.anchorMin = target.anchorMax = new Vector2(0.5f, 0.5f);
                target.pivot = new Vector2(0.5f, 0.5f);
                target.sizeDelta = size;
                target.anchoredPosition = center;
                EditorUtility.SetDirty(target);
                log.Append($"- {sceneName}: {p.parent}/{p.name} → {size.x:0}×{size.y:0}, 중심 ({center.x:0},{center.y:0})\n");
            }
            EditorSceneManager.SaveScene(scene);
        }

        if (!string.IsNullOrEmpty(startScene)) EditorSceneManager.OpenScene(startScene);
        Debug.Log(log.ToString());
    }

    // 씬별 상단 패널 (SafeArea 바로 아래, 화면 위에 붙은 바)
    static readonly (string scene, string name)[] TopBars =
    {
        ("MainMenu", "TopPanel"), ("DeckBuilder", "TopPanel"), ("Inventory", "TopPanel"),
        ("Gacha", "HUD"), ("SampleScene", "HUDBar"),
    };

    /// <summary>상단 패널에 TopBarBackgroundFill 추가 — SafeArea로 내려간 만큼 위쪽 빈 공간을 패널 색으로 채움. 여러 번 실행해도 결과 같음.</summary>
    [MenuItem("Tools/UI/상단 패널 위 빈 공간 채우기 (전 씬)")]
    static void AddTopBarFill()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string startScene = EditorSceneManager.GetActiveScene().path;
        var log = new StringBuilder("[MobileUI] 상단 패널 위 빈 공간 채우기\n");

        foreach (var s in EditorBuildSettings.scenes)
        {
            if (!s.enabled) continue;
            string sceneName = System.IO.Path.GetFileNameWithoutExtension(s.path);
            string barName = null;
            foreach (var b in TopBars) if (b.scene == sceneName) barName = b.name;
            if (barName == null) continue;

            var scene = EditorSceneManager.OpenScene(s.path, OpenSceneMode.Single);
            RectTransform bar = null;
            foreach (var rt in Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include))
                if (rt.name == barName && rt.parent != null && rt.parent.name == "SafeArea") { bar = rt; break; }

            if (bar == null) { log.Append($"- ⚠ {sceneName}: SafeArea/{barName} 못 찾음\n"); continue; }
            if (bar.GetComponent<Chess.Presentation.TopBarBackgroundFill>() != null)
            {
                log.Append($"- {sceneName}: {barName} 이미 적용됨\n");
                continue;
            }

            Undo.AddComponent<Chess.Presentation.TopBarBackgroundFill>(bar.gameObject);
            EditorUtility.SetDirty(bar.gameObject);
            EditorSceneManager.SaveScene(scene);
            var img = bar.GetComponent<Image>();
            string note = img == null ? " (Image 없음 — Use Custom Color로 색 지정)"
                        : img.color.a < 0.001f ? " (패널이 투명 — 채울 색 없음, 필요하면 Use Custom Color)" : "";
            log.Append($"- {sceneName}: {barName} 적용{note}\n");
        }

        if (!string.IsNullOrEmpty(startScene)) EditorSceneManager.OpenScene(startScene);
        Debug.Log(log.ToString());
    }

    /// <summary>
    /// 인게임(SampleScene)·Inventory 개별 보정. 여러 번 실행해도 결과 같음.
    ///  SampleScene: 결과 화면 배경 BGPanel·BGDim이 1080×1920 고정이라 긴 화면에서 위아래가 비던 것 → 화면 전체로 늘림
    ///               HUDBar·PiecePanel·BoardArea·UnderHUDBar → GameCanvas 아래 SafeArea 안으로 (배경·결과창·설정창은 밖)
    ///  Inventory:   Divider가 아래 기준(위치 1565)이라 긴 화면에서 카드 목록 쪽으로 내려오던 것 → 위에서 355 지점에 고정
    /// </summary>
    [MenuItem("Tools/UI/인게임·인벤토리 보정")]
    static void FixGameAndInventory()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string startScene = EditorSceneManager.GetActiveScene().path;
        var log = new StringBuilder("[MobileUI] 인게임·인벤토리 보정\n");

        // ── SampleScene ──
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
        foreach (var n in new[] { "BGPanel", "BGDim" })
        {
            var r = FindRect(n);
            if (r == null) { log.Append($"- ⚠ SampleScene: {n} 못 찾음\n"); continue; }
            Undo.RecordObject(r, "Fix BG");
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.pivot = new Vector2(0.5f, 0.5f);
            r.anchoredPosition = Vector2.zero; r.sizeDelta = Vector2.zero;
            log.Append($"- SampleScene: {n} → 화면 전체\n");
        }

        var hud = FindRect("HUDBar");
        var gameCanvas = hud != null ? hud.parent as RectTransform : null;
        if (gameCanvas == null) log.Append("- ⚠ SampleScene: HUDBar 못 찾음\n");
        else if (gameCanvas.Find("SafeArea") != null) log.Append("- SampleScene: SafeArea 이미 있음\n");
        else
        {
            var go = new GameObject("SafeArea", typeof(RectTransform));
            Undo.RegisterCreatedObjectUndo(go, "Add SafeArea");
            var sa = (RectTransform)go.transform;
            sa.SetParent(gameCanvas, false);
            sa.anchorMin = Vector2.zero; sa.anchorMax = Vector2.one;
            sa.offsetMin = Vector2.zero; sa.offsetMax = Vector2.zero;
            go.AddComponent<Chess.Presentation.SafeAreaFitter>();
            sa.SetAsFirstSibling();
            foreach (var n in new[] { "HUDBar", "PiecePanel", "BoardArea", "UnderHUDBar" })
            {
                var r = FindRect(n);
                if (r == null || r.parent != gameCanvas) { log.Append($"- ⚠ SampleScene: {n} 못 찾음\n"); continue; }
                r.SetParent(sa, false);
            }
            log.Append("- SampleScene: SafeArea 추가 (HUDBar·PiecePanel·BoardArea·UnderHUDBar)\n");
        }
        EditorSceneManager.SaveScene(scene);

        // ── Inventory ──
        scene = EditorSceneManager.OpenScene("Assets/Scenes/Inventory.unity", OpenSceneMode.Single);
        var divider = FindRect("Divider");
        if (divider == null) log.Append("- ⚠ Inventory: Divider 못 찾음\n");
        else
        {
            Undo.RecordObject(divider, "Fix Divider");
            float w = divider.sizeDelta.x, h = divider.sizeDelta.y;
            divider.anchorMin = new Vector2(0f, 1f); divider.anchorMax = new Vector2(1f, 1f);
            divider.pivot = new Vector2(0.5f, 0.5f);
            divider.anchoredPosition = new Vector2(0f, -355f);
            divider.sizeDelta = new Vector2(w, h);
            log.Append("- Inventory: Divider → 위에서 355 고정\n");
        }
        EditorSceneManager.SaveScene(scene);

        if (!string.IsNullOrEmpty(startScene)) EditorSceneManager.OpenScene(startScene);
        Debug.Log(log.ToString());
    }

    /// <summary>
    /// UITheme 에셋 생성 (Assets/Project/Resources/UI/UITheme.asset) — 코드 UI 생김새를 모으는 곳.
    /// 스프라이트는 프로젝트에 있는 후보로 채움 (없으면 비워 둠 → 각 UI가 예전 이미지로 대체). 이미 있으면 선택만.
    /// </summary>
    [MenuItem("Tools/UI/테마 에셋 만들기 (UITheme)")]
    static void CreateTheme()
    {
        const string dir = "Assets/Project/Resources/UI";
        const string path = dir + "/UITheme.asset";
        var existing = AssetDatabase.LoadAssetAtPath<Chess.Presentation.UITheme>(path);
        if (existing != null) { Selection.activeObject = existing; Debug.Log("[UITheme] 이미 있음 — 선택함"); return; }

        if (!AssetDatabase.IsValidFolder("Assets/Project/Resources")) AssetDatabase.CreateFolder("Assets/Project", "Resources");
        if (!AssetDatabase.IsValidFolder(dir)) AssetDatabase.CreateFolder("Assets/Project/Resources", "UI");

        var t = ScriptableObject.CreateInstance<Chess.Presentation.UITheme>();
        Sprite S(string file) => AssetDatabase.LoadAssetAtPath<Sprite>("Assets/Project/Sprites/UI/" + file);
        t.panelSprite  = S("9Sliced.png");      // 테두리(64) 지정된 유일한 패널 → 크기 바꿔도 모서리 유지
        // 버튼·탭은 색을 입히므로 밝은(흰·회색) 스프라이트여야 함 — FilterChip은 어두운 남색이라 금색이 탁해짐
        t.buttonSprite = S("MainMenu_CenterPanel_Shot.png");   // 임무 카드와 같은 둥근 사각형 (임무판 [받기]가 쓰던 것)
        t.chipSprite   = S("MainMenu_CenterPanel_Shot.png");
        t.barSprite    = S("Square.png");       // 기존 임무 진행 막대
        t.badgeSprite  = S("Circle.png");
        t.rowSprite    = null;                  // 비움 = 임무 카드 배경 이미지 그대로
        AssetDatabase.CreateAsset(t, path);
        AssetDatabase.SaveAssets();
        Selection.activeObject = t;
        Debug.Log($"[UITheme] 생성: {path} — Inspector에서 스프라이트·색 조정");
    }

    /// <summary>
    /// Inventory 판매 확인 바(SellConfiirmBar) 정리 — 화면 아래 고정 패널(높이 150, 어두운 배경 + 위쪽 금색 선),
    /// 왼쪽 'N개 선택'·'총 N 로얄', 오른쪽 [취소]·[판매] 170×72. 색·스프라이트·글자 크기는 UITheme 값.
    /// 기존 HorizontalLayoutGroup은 제거하고 직접 배치. 여러 번 실행해도 결과 같음.
    /// </summary>
    [MenuItem("Tools/UI/인벤토리 판매 확인 바 정리")]
    static void FixSellBar()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string startScene = EditorSceneManager.GetActiveScene().path;
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/Inventory.unity", OpenSceneMode.Single);

        var bar = FindRect("SellConfiirmBar") ?? FindRect("SellConfirmBar");
        if (bar == null) { Debug.LogWarning("[MobileUI] Inventory: SellConfiirmBar 못 찾음"); return; }

        foreach (var lg in bar.GetComponents<HorizontalOrVerticalLayoutGroup>()) Undo.DestroyObjectImmediate(lg);
        foreach (var f in bar.GetComponents<ContentSizeFitter>()) Undo.DestroyObjectImmediate(f);

        // 바 본체: 아래 고정
        Undo.RecordObject(bar, "Sell Bar");
        bar.anchorMin = new Vector2(0f, 0f); bar.anchorMax = new Vector2(1f, 0f);
        bar.pivot = new Vector2(0.5f, 0f);
        bar.anchoredPosition = Vector2.zero; bar.sizeDelta = new Vector2(0f, 150f);
        bar.SetAsLastSibling();
        var theme = Chess.Presentation.UITheme.Current;
        var bg = bar.GetComponent<Image>();
        if (bg == null) bg = Undo.AddComponent<Image>(bar.gameObject);
        Undo.RecordObject(bg, "Sell Bar BG");
        bg.sprite = theme.panelSprite; bg.type = theme.panelSprite != null ? Image.Type.Sliced : Image.Type.Simple;
        bg.color = theme.panelDark; bg.raycastTarget = true;

        // 위쪽 금색 선
        var line = bar.Find("TopLine") as RectTransform;
        if (line == null)
        {
            var go = new GameObject("TopLine", typeof(RectTransform), typeof(Image));
            Undo.RegisterCreatedObjectUndo(go, "Sell Bar Line");
            line = (RectTransform)go.transform; line.SetParent(bar, false);
        }
        line.anchorMin = new Vector2(0f, 1f); line.anchorMax = new Vector2(1f, 1f);
        line.pivot = new Vector2(0.5f, 1f); line.anchoredPosition = Vector2.zero; line.sizeDelta = new Vector2(0f, 3f);
        var lineImg = line.GetComponent<Image>();
        lineImg.color = theme.divider; lineImg.raycastTarget = false;
        line.SetAsFirstSibling();

        PlaceText(bar, "SellCountText", 22f, theme.sizeTitle, theme.textMain);
        PlaceText(bar, "SellTotalGoldText", -26f, theme.sizeBody, theme.accent);

        PlaceButton(bar, "SellCancelButton", -230f, theme.secondary, theme.secondaryText, theme.chipSprite, theme.sizeButton);
        PlaceButton(bar, "SellConfirmButton", -40f, theme.accent, theme.accentText, theme.buttonSprite, theme.sizeButton);

        EditorUtility.SetDirty(bar.gameObject);
        EditorSceneManager.SaveScene(scene);
        if (!string.IsNullOrEmpty(startScene) && startScene != scene.path) EditorSceneManager.OpenScene(startScene);
        Debug.Log("[MobileUI] Inventory: 판매 확인 바 정리 완료 (아래 고정 150, 취소·판매 170×72)");
    }

    static void PlaceText(RectTransform bar, string name, float y, float size, Color color)
    {
        var rt = bar.Find(name) as RectTransform;
        if (rt == null) { Debug.LogWarning($"[MobileUI] {name} 못 찾음"); return; }
        Undo.RecordObject(rt, "Sell Bar Text");
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 0.5f);
        rt.pivot = new Vector2(0f, 0.5f);
        rt.anchoredPosition = new Vector2(40f, y); rt.sizeDelta = new Vector2(480f, 48f);
        var t = rt.GetComponent<TMPro.TextMeshProUGUI>();
        if (t == null) return;
        Undo.RecordObject(t, "Sell Bar Text");
        t.fontSize = size; t.color = color; t.enableAutoSizing = false;
        t.alignment = TMPro.TextAlignmentOptions.MidlineLeft;
        t.textWrappingMode = TMPro.TextWrappingModes.NoWrap;
        t.raycastTarget = false;
    }

    static void PlaceButton(RectTransform bar, string name, float x, Color fill, Color textColor, Sprite sprite, float fontSize)
    {
        var rt = bar.Find(name) as RectTransform;
        if (rt == null) { Debug.LogWarning($"[MobileUI] {name} 못 찾음"); return; }
        Undo.RecordObject(rt, "Sell Bar Button");
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0.5f);
        rt.pivot = new Vector2(1f, 0.5f);
        rt.anchoredPosition = new Vector2(x, 0f); rt.sizeDelta = new Vector2(170f, 72f);
        var img = rt.GetComponent<Image>();
        if (img != null)
        {
            Undo.RecordObject(img, "Sell Bar Button");
            if (sprite != null) { img.sprite = sprite; img.type = Image.Type.Sliced; }
            img.color = fill;
        }
        var t = rt.GetComponentInChildren<TMPro.TextMeshProUGUI>(true);
        if (t != null)
        {
            Undo.RecordObject(t, "Sell Bar Button");
            t.fontSize = fontSize; t.color = textColor; t.enableAutoSizing = false;
            t.alignment = TMPro.TextAlignmentOptions.Center; t.raycastTarget = false;
        }
    }

    static RectTransform FindRect(string name)
    {
        foreach (var rt in Object.FindObjectsByType<RectTransform>(FindObjectsInactive.Include))
            if (rt.name == name) return rt;
        return null;
    }

    static void SetTop(RectTransform rt, float top, float height)
    {
        Undo.RecordObject(rt, "DeckBuilder Layout");
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot     = new Vector2(0.5f, 1f);
        rt.anchoredPosition = new Vector2(0f, -top);
        rt.sizeDelta = new Vector2(0f, height);
    }

    static IEnumerable<RectTransform> Children(Transform root, int depth)
    {
        if (depth == 0) yield break;
        foreach (Transform c in root)
        {
            if (c is RectTransform rt) yield return rt;
            foreach (var g in Children(c, depth - 1)) yield return g;
        }
    }

    static string GetPath(Transform t)
    {
        string path = t.name;
        while (t.parent != null) { t = t.parent; path = t.name + "/" + path; }
        return path;
    }
}
