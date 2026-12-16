using System;
using System.Threading.Tasks;
using IslandSurvival.Client.Net;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace IslandSurvival.Client.Game
{
    /// <summary>
    /// Holds the latest authoritative state from the server and the clock offset between device and server.
    /// The device clock is used only to animate countdowns between syncs, never to decide anything.
    /// </summary>
    public sealed class GameSession
    {
        public readonly ApiClient Api = new ApiClient();
        public JObject State { get; private set; }
        public JObject Catalog { get; private set; }
        public string Username { get; private set; }
        private TimeSpan _serverOffset;
        public event Action StateChanged;

        public DateTime ServerNow => DateTime.UtcNow + _serverOffset;

        public void Apply(JToken state)
        {
            if (state is JObject o)
            {
                State = o;
                var t = o.Value<DateTime>("serverTimeUtc");
                _serverOffset = DateTime.SpecifyKind(t, DateTimeKind.Utc) - DateTime.UtcNow;
                StateChanged?.Invoke();
            }
        }

        public async Task<ApiResponse> LoadCatalog()
        {
            var r = await Api.Get("/api/catalog");
            if (r.Ok) Catalog = (JObject)r.Body;
            return r;
        }

        public async Task<ApiResponse> Auth(bool register, string user, string pass)
        {
            var r = await Api.Post(register ? "/api/auth/register" : "/api/auth/login",
                new { username = user, password = pass, device = SystemInfo.deviceModel }, idempotent: false);
            if (r.Ok) { Api.SaveSession(r.Body.Value<string>("token")); Username = r.Body.Value<string>("username"); }
            return r;
        }

        public async Task<ApiResponse> Refresh()
        {
            var r = await Api.Get("/api/me/state");
            if (r.Ok) Apply(r.Body);
            else if (r.Status == 401) Api.ClearSession();
            return r;
        }

        /// <summary>Sends an action; on success the response (or its "state" field) replaces local state.</summary>
        public async Task<ApiResponse> Act(string path, object body)
        {
            var r = await Api.Post(path, body);
            if (r.Ok) Apply(r.Body["state"] ?? r.Body);
            return r;
        }

        public JObject BuildingDef(string key)
        {
            if (Catalog == null) return null;
            foreach (var b in Catalog["buildings"]) if (b.Value<string>("key") == key) return (JObject)b;
            return null;
        }
    }

    public static class Texts
    {
        public static string Error(string code)
        {
            switch (code)
            {
                case "not_enough_resources": return "الموارد غير كافية";
                case "out_of_bounds": return "المكان خارج حدود المستوطنة";
                case "overlap": return "المكان مشغول بمبنى آخر";
                case "build_queue_full": return "قائمة البناء ممتلئة";
                case "max_count_reached": return "وصلت للحد الأقصى من هذا المبنى";
                case "building_locked": return "يحتاج مستوى أعلى من نار النجاة";
                case "max_level": return "وصل المبنى لأعلى مستوى";
                case "already_upgrading": return "المبنى قيد التطوير";
                case "requirement_not_met": return "متطلبات التطوير غير مكتملة";
                case "building_damaged": return "أصلح المبنى أولاً";
                case "building_not_damaged": return "المبنى سليم";
                case "not_enough_troops": return "القوات غير كافية";
                case "invalid_army": return "اختيار القوات غير صحيح";
                case "pve_level_locked": return "هذا الوكر مقفل، اهزم الأوكار الأسهل أولاً";
                case "target_protected": return "هذه الجزيرة محمية حالياً";
                case "invalid_credentials": return "اسم المستخدم أو كلمة المرور غير صحيحة";
                case "username_taken": return "اسم المستخدم مستخدم من قبل";
                case "invalid_username": return "الاسم من 3 إلى 20 حرفاً أو رقماً";
                case "weak_password": return "كلمة المرور 8 أحرف على الأقل";
                case "rate_limited": return "محاولات كثيرة، انتظر دقيقة";
                case "banned": return "هذا الحساب موقوف";
                case "network": return "تعذر الاتصال بالخادم، تحقق من الإنترنت";
                default: return "حدث خطأ (" + code + ")";
            }
        }

        public static string Resource(string key)
        {
            switch (key)
            {
                case "wood": return "خشب"; case "stone": return "حجارة"; case "food": return "طعام";
                case "water": return "ماء"; case "iron": return "حديد"; case "fuel": return "وقود";
                case "medicine": return "أدوية"; case "gold": return "ذهب"; case "crystal": return "بلورات";
                default: return key;
            }
        }

        public static string Duration(double seconds)
        {
            if (seconds < 0) seconds = 0;
            var t = TimeSpan.FromSeconds(Math.Ceiling(seconds));
            if (t.TotalHours >= 1) return $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
            return $"{t.Minutes:00}:{t.Seconds:00}";
        }

        public static string Short(long n) => n >= 1_000_000 ? (n / 100_000 / 10.0) + "M" : n >= 10_000 ? (n / 100 / 10.0) + "K" : n.ToString();
    }
}
