using UnityEditor;
using UnityEngine;
using Chess.Core;

namespace Chess.EditorTools
{
    /// <summary>
    /// 기물 이름 변경 (2026-12-30: JS → J). unitName + 관련 에셋 파일 이름을 한 번에 바꿈.
    /// AssetDatabase.RenameAsset이라 .meta(GUID) 유지 → 씬·프리팹·덱 연결 안 끊김.
    /// 저장 데이터의 옛 이름은 UnitNames.cs(클라)·common.js UNIT_RENAMES(서버)가 새 이름으로 읽어 줌.
    /// 실행 후: functions 에서 node scripts/export-units.js (서버 units.json 갱신)
    /// </summary>
    public static class UnitRenameMenu
    {
        const string OldName = "JS";
        const string NewName = "J";

        static readonly (string path, string newFileName)[] Files =
        {
            ("Assets/Project/Data/Knight/JS.asset",                  "J"),
            ("Assets/Project/Data/Knight/JS_A.asset",                "J_A"),
            ("Assets/Project/Data/Knight/JS_P.asset",                "J_P"),
            ("Assets/Project/Sprites/Property/Knight/JS.png",        "J"),
            ("Assets/Project/Sprites/Skill/KNIGHT/JS(액티브).png",    "J(액티브)"),
            ("Assets/Project/Sprites/Skill/KNIGHT/JS(패시브).png",    "J(패시브)"),
            ("Assets/Project/Sprites/Skill/KNIGHT/JS_A.prefab",      "J_A"),
            ("Assets/Project/Sprites/Skill/KNIGHT/JS_P.prefab",      "J_P"),
        };

        [MenuItem("Tools/Data/기물 이름 변경 (JS → J)")]
        static void Run()
        {
            if (!EditorUtility.DisplayDialog("기물 이름 변경",
                    $"{OldName} → {NewName}\nunitName과 관련 에셋 파일 {Files.Length}개 이름을 바꿉니다.\n(파일 이름 변경은 Undo 불가 — git으로 되돌림)",
                    "변경", "취소"))
                return;

            // 1) unitName
            var def = AssetDatabase.LoadAssetAtPath<UnitDefinition>(Files[0].path);
            if (def == null) { Debug.LogError($"[Rename] {Files[0].path} 없음 — 이미 바꿨는지 확인"); return; }
            Undo.RecordObject(def, "Rename unit");
            def.unitName = NewName;
            EditorUtility.SetDirty(def);
            AssetDatabase.SaveAssets();

            // 2) 파일 이름
            int ok = 0;
            foreach (var (path, newFileName) in Files)
            {
                if (AssetDatabase.LoadMainAssetAtPath(path) == null) { Debug.LogWarning($"[Rename] 건너뜀 (없음): {path}"); continue; }
                string err = AssetDatabase.RenameAsset(path, newFileName);
                if (string.IsNullOrEmpty(err)) ok++;
                else Debug.LogError($"[Rename] {path} → {newFileName} 실패: {err}");
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[Rename] {OldName} → {NewName} 완료: unitName + 파일 {ok}/{Files.Length}개. 다음: functions에서 node scripts/export-units.js");
        }
    }
}
