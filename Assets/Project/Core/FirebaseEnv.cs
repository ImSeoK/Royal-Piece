using UnityEngine;

namespace Chess.Core
{
    /// <summary>
    /// 에디터에서 Firebase 연결 대상(로컬 에뮬레이터 / 실서버) 선택.
    /// 상단 메뉴 Tools → Firebase → 에뮬레이터 사용 으로 전환 (기본: 에뮬레이터).
    /// 빌드된 앱은 항상 실서버.
    /// </summary>
    public static class FirebaseEnv
    {
#if UNITY_EDITOR
        public const string PrefKey = "RoyalPiece_UseFirebaseEmulator";

        // EditorPrefs는 메인 스레드에서만 읽을 수 있어서 Play 시작 시 한 번 읽어 둔다
        static bool _useEmulator = true;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void Load()
        {
            _useEmulator = UnityEditor.EditorPrefs.GetBool(PrefKey, true);
            if (_useEmulator)
                Debug.Log("[Firebase] 연결 대상: 로컬 에뮬레이터");
            else
                Debug.LogWarning("[Firebase] ⚠ 실서버 연결 — 여기서 바뀌는 데이터는 실제 Firebase에 저장됩니다");
        }

        public static bool UseEmulator => _useEmulator;
#else
        public static bool UseEmulator => false;
#endif
    }
}
