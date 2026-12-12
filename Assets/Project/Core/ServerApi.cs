using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Firebase.Functions;
using UnityEngine;

namespace Chess.Core
{
    /// <summary>
    /// Cloud Functions 호출 창구. 재화·유닛·랭크를 바꾸는 모든 행동은 여기를 거쳐 서버가 처리한다.
    /// 에디터에서는 기본으로 로컬 에뮬레이터(127.0.0.1:5001)에 연결 (FirebaseEnv 메뉴로 실서버 전환).
    /// </summary>
    public static class ServerApi
    {
        public const string Region = "asia-northeast3";

        public class Result
        {
            public bool   ok;
            public string error;   // 서버가 보낸 사용자용 메시지
            public string code;    // FunctionsErrorCode 이름 (예: FailedPrecondition)
            public Dictionary<string, object> data = new Dictionary<string, object>();

            public int Int(string key, int fallback = 0)
                => data.TryGetValue(key, out var v) && v != null ? Convert.ToInt32(v) : fallback;
            public string Str(string key)
                => data.TryGetValue(key, out var v) ? v?.ToString() : null;
            public List<object> List(string key)
                => data.TryGetValue(key, out var v) ? v as List<object> : null;
            public Dictionary<string, object> Dict(string key)
                => data.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;
        }

        static FirebaseFunctions _functions;

        static FirebaseFunctions Functions
        {
            get
            {
                if (_functions == null)
                {
                    _functions = FirebaseFunctions.GetInstance(Region);
#if UNITY_EDITOR
                    if (FirebaseEnv.UseEmulator)
                        _functions.UseFunctionsEmulator("http://127.0.0.1:5001");
#endif
                }
                return _functions;
            }
        }

        /// <summary>서버 함수 호출. 실패해도 예외 없이 Result.ok=false 로 돌려줌.</summary>
        public static async Task<Result> Call(string name, Dictionary<string, object> payload = null)
        {
            var result = new Result();
            if (FirebaseManager.Instance == null || !FirebaseManager.Instance.IsServerAvailable)
            {
                result.error = "서버에 연결되지 않았습니다.";
                result.code  = "Unavailable";
                return result;
            }

            try
            {
                var res = await Functions.GetHttpsCallable(name).CallAsync(payload ?? new Dictionary<string, object>());
                if (res.Data is Dictionary<string, object> dict) result.data = dict;
                result.ok = true;

                // 응답에 재화 요약이 있으면 즉시 반영 (실시간 리스너보다 먼저 화면 갱신)
                PlayerInventory.Instance?.ApplySummary(result);
            }
            catch (FunctionsException e)
            {
                result.error = e.Message;
                result.code  = e.ErrorCode.ToString();
                Debug.LogWarning($"[Server] {name} 실패 ({result.code}): {e.Message}");
            }
            catch (Exception e)
            {
                result.error = "서버 통신에 실패했습니다.";
                result.code  = "Internal";
                Debug.LogError($"[Server] {name} 예외: {e}");
            }
            return result;
        }

        // ─── 자주 쓰는 호출 ──────────────────────────────────────────

        public static Task<Result> Dev(Dictionary<string, object> data) => Call("devGrant", data);
    }
}
