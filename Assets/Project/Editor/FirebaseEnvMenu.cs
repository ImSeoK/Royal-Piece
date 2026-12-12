using UnityEditor;
using Chess.Core;

/// <summary>Tools → Firebase → 에뮬레이터 사용 (체크 = 로컬 에뮬레이터, 해제 = 실서버). 다음 Play부터 적용.</summary>
public static class FirebaseEnvMenu
{
    const string MenuPath = "Tools/Firebase/에뮬레이터 사용";

    [MenuItem(MenuPath)]
    static void Toggle()
    {
        bool next = !EditorPrefs.GetBool(FirebaseEnv.PrefKey, true);
        EditorPrefs.SetBool(FirebaseEnv.PrefKey, next);
        UnityEngine.Debug.Log(next
            ? "[Firebase] 다음 Play부터 로컬 에뮬레이터에 연결합니다"
            : "[Firebase] 다음 Play부터 ⚠ 실서버에 연결합니다");
    }

    [MenuItem(MenuPath, true)]
    static bool ToggleValidate()
    {
        Menu.SetChecked(MenuPath, EditorPrefs.GetBool(FirebaseEnv.PrefKey, true));
        return !EditorApplication.isPlaying; // Play 중에는 바꿔도 적용 안 되므로 비활성
    }
}
