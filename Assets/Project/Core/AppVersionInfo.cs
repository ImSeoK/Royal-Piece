using UnityEngine;

namespace Chess.Core
{
    /// <summary>
    /// 앱 빌드 번호(Android Bundle Version Code) 조회. 강제 업데이트 판정·설정 창 표시에 사용.
    /// </summary>
    public static class AppVersionInfo
    {
        static int? _cached;

        /// <summary>Android 빌드 번호. 에디터·조회 실패 시 0 (= 강제 업데이트 검사 안 함).</summary>
        public static int VersionCode
        {
            get
            {
                if (_cached.HasValue) return _cached.Value;
                _cached = Query();
                return _cached.Value;
            }
        }

        static int Query()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var pm = activity.Call<AndroidJavaObject>("getPackageManager"))
                using (var info = pm.Call<AndroidJavaObject>("getPackageInfo", activity.Call<string>("getPackageName"), 0))
                    return info.Get<int>("versionCode");
            }
            catch { return 0; }
#else
            return 0;
#endif
        }

        /// <summary>스토어 앱 페이지 열기 (Play 스토어 앱 → 없으면 웹)</summary>
        public static void OpenStorePage()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            string id = Application.identifier;
            try
            {
                using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
                using (var uriClass = new AndroidJavaClass("android.net.Uri"))
                using (var uri = uriClass.CallStatic<AndroidJavaObject>("parse", "market://details?id=" + id))
                using (var intent = new AndroidJavaObject("android.content.Intent", "android.intent.action.VIEW", uri))
                {
                    activity.Call("startActivity", intent);
                    return;
                }
            }
            catch { }
            Application.OpenURL("https://play.google.com/store/apps/details?id=" + id);
#else
            Application.OpenURL("https://play.google.com/store/apps/details?id=" + Application.identifier);
#endif
        }
    }
}
