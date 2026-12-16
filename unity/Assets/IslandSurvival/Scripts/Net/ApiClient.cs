using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace IslandSurvival.Client.Net
{
    /// <summary>Server address. Baked at build time into Resources/server_url.txt (from the SERVER_URL repo variable).</summary>
    public static class ClientConfig
    {
        private static string _url;
        public static string ServerUrl
        {
            get
            {
                if (_url != null) return _url;
                var saved = PlayerPrefs.GetString("server_url_override", "");
                if (!string.IsNullOrWhiteSpace(saved)) return _url = saved.TrimEnd('/');
                var asset = Resources.Load<TextAsset>("server_url");
                _url = asset != null ? asset.text.Trim().TrimEnd('/') : "";
                return _url;
            }
            set { _url = value?.Trim().TrimEnd('/'); PlayerPrefs.SetString("server_url_override", _url ?? ""); PlayerPrefs.Save(); }
        }
        public static bool HasServer => !string.IsNullOrWhiteSpace(ServerUrl);
    }

    /// <summary>Session token storage: iOS Keychain on device, PlayerPrefs only inside the editor.</summary>
    public static class SecureStore
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] private static extern void IS_KeychainSet(string key, string value);
        [DllImport("__Internal")] private static extern IntPtr IS_KeychainGet(string key);
        [DllImport("__Internal")] private static extern void IS_KeychainDelete(string key);
        [DllImport("__Internal")] private static extern void IS_Free(IntPtr p);

        public static void Set(string key, string value) => IS_KeychainSet(key, value);
        public static string Get(string key)
        {
            var p = IS_KeychainGet(key);
            if (p == IntPtr.Zero) return null;
            var s = Marshal.PtrToStringAnsi(p);
            IS_Free(p);
            return s;
        }
        public static void Delete(string key) => IS_KeychainDelete(key);
#else
        public static void Set(string key, string value) { PlayerPrefs.SetString("dev_" + key, value); PlayerPrefs.Save(); }
        public static string Get(string key) { var v = PlayerPrefs.GetString("dev_" + key, ""); return v.Length == 0 ? null : v; }
        public static void Delete(string key) => PlayerPrefs.DeleteKey("dev_" + key);
#endif
    }

    public sealed class ApiResponse
    {
        public long Status;
        public JToken Body;
        public string NetworkError;
        public bool Ok => NetworkError == null && Status >= 200 && Status < 300;
        public string ErrorCode => Body?["error"]?.ToString() ?? (NetworkError != null ? "network" : "http_" + Status);
    }

    /// <summary>
    /// HTTPS JSON client. Every state-changing call carries an Idempotency-Key so a retry after a dropped
    /// connection can never apply the same action twice on the server.
    /// </summary>
    public sealed class ApiClient
    {
        private const string TokenKey = "session_token";
        public string Token { get; private set; }
        public bool HasSession => !string.IsNullOrEmpty(Token);

        public ApiClient() { Token = SecureStore.Get(TokenKey); }

        public void SaveSession(string token) { Token = token; SecureStore.Set(TokenKey, token); }
        public void ClearSession() { Token = null; SecureStore.Delete(TokenKey); }

        public Task<ApiResponse> Get(string path) => Send("GET", path, null, null);

        public Task<ApiResponse> Post(string path, object body, bool idempotent = true) =>
            Send("POST", path, body == null ? "{}" : JToken.FromObject(body).ToString(Newtonsoft.Json.Formatting.None),
                 idempotent ? Guid.NewGuid().ToString("N") : null);

        private async Task<ApiResponse> Send(string method, string path, string json, string idemKey)
        {
            // Retries reuse the same idempotency key.
            ApiResponse last = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                last = await SendOnce(method, path, json, idemKey);
                if (last.NetworkError == null && last.Status < 500 && last.Status != 429) return last;
                await Task.Delay(600 * (attempt + 1));
            }
            return last;
        }

        private Task<ApiResponse> SendOnce(string method, string path, string json, string idemKey)
        {
            var tcs = new TaskCompletionSource<ApiResponse>();
            var req = new UnityWebRequest(ClientConfig.ServerUrl + path, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = 20 };
            if (json != null)
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
                req.SetRequestHeader("Content-Type", "application/json");
            }
            if (HasSession) req.SetRequestHeader("Authorization", "Bearer " + Token);
            if (idemKey != null) req.SetRequestHeader("Idempotency-Key", idemKey);
            var op = req.SendWebRequest();
            op.completed += _ =>
            {
                var res = new ApiResponse { Status = req.responseCode };
                if (req.result == UnityWebRequest.Result.ConnectionError || req.result == UnityWebRequest.Result.DataProcessingError)
                    res.NetworkError = req.error;
                var text = req.downloadHandler?.text;
                if (!string.IsNullOrEmpty(text))
                {
                    try { res.Body = JToken.Parse(text); } catch (Exception) { res.Body = null; }
                }
                req.Dispose();
                tcs.TrySetResult(res);
            };
            return tcs.Task;
        }
    }
}
