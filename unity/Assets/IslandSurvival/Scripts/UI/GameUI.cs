using System;
using System.Collections.Generic;
using System.Linq;
using IslandSurvival.Client.Game;
using IslandSurvival.Client.World;
using IslandSurvival.Core.Buildings;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace IslandSurvival.Client.UI
{
    /// <summary>
    /// All game screens, built with UI Toolkit (Arabic text shaped by Unity 6's advanced text generator).
    /// Portrait-first layout that respects the iPhone safe area / Dynamic Island and does not stretch on iPad.
    /// Every button calls a real server endpoint.
    /// </summary>
    public sealed class GameUI : MonoBehaviour
    {
        public GameSession Session;
        public SettlementView View;
        public StrategyCamera Camera;

        private VisualElement _root, _safe, _screen, _hud, _sheet;
        private Label _toast;
        private float _toastUntil;
        private Font _font, _fontBold;
        private int _selectedId = -1;
        private readonly Dictionary<string, Label> _resLabels = new Dictionary<string, Label>();
        private Label _popLabel, _queueLabel, _eventLabel;

        static readonly Color Panel = new Color(0.09f, 0.12f, 0.15f, 0.92f);
        static readonly Color Accent = new Color(0.95f, 0.62f, 0.18f);
        static readonly Color AccentDark = new Color(0.62f, 0.36f, 0.08f);
        static readonly Color TextCol = new Color(0.96f, 0.94f, 0.88f);
        static readonly Color Muted = new Color(0.72f, 0.72f, 0.68f);

        public void Init(PanelSettings panel)
        {
            _font = Resources.Load<Font>("Fonts/Tajawal-Regular");
            _fontBold = Resources.Load<Font>("Fonts/Tajawal-Bold") ?? _font;
            var doc = gameObject.AddComponent<UIDocument>();
            doc.panelSettings = panel;
            _root = doc.rootVisualElement;
            var sheet = Resources.Load<StyleSheet>("UI/Game");
            if (sheet != null) _root.styleSheets.Add(sheet);
            _root.AddToClassList("is-root");
            if (_font != null) _root.style.unityFontDefinition = new StyleFontDefinition(_font);
            _root.style.color = TextCol;
            _root.style.fontSize = 30;

            _safe = new VisualElement { name = "safe" };
            _safe.style.position = Position.Absolute;
            _safe.style.left = 0; _safe.style.right = 0; _safe.style.top = 0; _safe.style.bottom = 0;
            _safe.pickingMode = PickingMode.Ignore;
            _root.Add(_safe);
            _root.pickingMode = PickingMode.Ignore;
            ApplySafeArea();

            _toast = Text("", 30, true);
            _toast.style.position = Position.Absolute;
            _toast.style.alignSelf = Align.Center;
            _toast.style.top = Length.Percent(42);
            _toast.style.backgroundColor = new Color(0, 0, 0, 0.8f);
            Pad(_toast, 18, 28);
            Round(_toast, 18);
            _toast.style.display = DisplayStyle.None;
            _toast.pickingMode = PickingMode.Ignore;
            _root.Add(_toast);
        }

        private Rect _lastSafe;
        private void ApplySafeArea()
        {
            var sa = Screen.safeArea;
            _lastSafe = sa;
            if (Screen.width <= 0 || Screen.height <= 0) return;
            _safe.style.left = Length.Percent(sa.xMin / Screen.width * 100);
            _safe.style.right = Length.Percent((Screen.width - sa.xMax) / Screen.width * 100);
            _safe.style.top = Length.Percent((Screen.height - sa.yMax) / Screen.height * 100);
            _safe.style.bottom = Length.Percent(sa.yMin / Screen.height * 100);
        }

        private void Update()
        {
            if (_safe != null && Screen.safeArea != _lastSafe) ApplySafeArea();
            if (_toast != null && _toast.style.display == DisplayStyle.Flex && Time.unscaledTime > _toastUntil) _toast.style.display = DisplayStyle.None;
            if (_hud != null && Time.frameCount % 15 == 0) RefreshTimers();
        }

        // ------------------------------ helpers ------------------------------
        public Label Text(string s, int size = 30, bool bold = false)
        {
            var l = new Label(s);
            l.style.fontSize = size;
            if (bold && _fontBold != null) l.style.unityFontDefinition = new StyleFontDefinition(_fontBold);
            l.style.unityTextAlign = TextAnchor.MiddleRight;
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.color = TextCol;
            return l;
        }

        public Button Btn(string s, Action onClick, bool primary = true, int size = 30)
        {
            var b = new Button(() => { Haptics.Tap(); onClick(); }) { text = s };
            b.style.fontSize = size;
            if (_fontBold != null) b.style.unityFontDefinition = new StyleFontDefinition(_fontBold);
            b.style.backgroundColor = primary ? Accent : new Color(0.22f, 0.26f, 0.30f);
            b.style.color = primary ? new Color(0.1f, 0.07f, 0.03f) : TextCol;
            b.style.borderBottomWidth = 5; b.style.borderTopWidth = 0; b.style.borderLeftWidth = 0; b.style.borderRightWidth = 0;
            b.style.borderBottomColor = primary ? AccentDark : new Color(0.12f, 0.14f, 0.16f);
            Round(b, 16); Pad(b, 14, 22);
            b.style.marginTop = 8; b.style.marginBottom = 8;
            return b;
        }

        static void Pad(VisualElement e, float v, float h) { e.style.paddingTop = v; e.style.paddingBottom = v; e.style.paddingLeft = h; e.style.paddingRight = h; }
        static void Round(VisualElement e, float r) { e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r; e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r; }

        VisualElement Card()
        {
            var c = new VisualElement();
            c.style.backgroundColor = Panel;
            Round(c, 24); Pad(c, 24, 26);
            c.style.maxWidth = 900; c.style.width = Length.Percent(100); c.style.alignSelf = Align.Center;
            return c;
        }

        VisualElement Row(bool rtl = true)
        {
            var r = new VisualElement();
            r.style.flexDirection = rtl ? FlexDirection.RowReverse : FlexDirection.Row;
            r.style.alignItems = Align.Center;
            r.style.flexWrap = Wrap.Wrap;
            return r;
        }

        public void Toast(string msg, float seconds = 2.6f)
        {
            _toast.text = msg;
            _toast.style.display = DisplayStyle.Flex;
            _toast.BringToFront();
            _toastUntil = Time.unscaledTime + seconds;
        }

        void ClearScreen()
        {
            _screen?.RemoveFromHierarchy();
            _screen = null;
        }

        // ------------------------------ screens ------------------------------
        public void ShowSplash(string status)
        {
            ClearScreen();
            _screen = new VisualElement();
            _screen.style.flexGrow = 1; _screen.style.justifyContent = Justify.Center; _screen.style.alignItems = Align.Center;
            _screen.style.backgroundColor = new Color(0, 0, 0, 0.25f);
            var t = Text("النجاة من الجزيرة", 72, true); t.style.unityTextAlign = TextAnchor.MiddleCenter;
            var s = Text(status, 30); s.style.unityTextAlign = TextAnchor.MiddleCenter; s.style.color = Muted;
            _screen.Add(t); _screen.Add(s);
            _safe.Add(_screen);
        }

        public void ShowLogin(Action<bool, string, string> submit, string serverInfo)
        {
            ClearScreen();
            _screen = new VisualElement();
            _screen.style.flexGrow = 1; _screen.style.justifyContent = Justify.Center; Pad(_screen, 30, 30);
            var card = Card();
            var title = Text("النجاة من الجزيرة", 60, true); title.style.unityTextAlign = TextAnchor.MiddleCenter;
            var sub = Text("تحطمت سفينتك… ونجوت. ابنِ مخيمك وأنقذ الناجين.", 28); sub.style.unityTextAlign = TextAnchor.MiddleCenter; sub.style.color = Muted;
            card.Add(title); card.Add(sub);
            var user = Field("اسم المستخدم", false);
            var pass = Field("كلمة المرور", true);
            card.Add(user.Item1); card.Add(pass.Item1);
            card.Add(Btn("دخول", () => submit(false, user.Item2.value, pass.Item2.value)));
            card.Add(Btn("حساب جديد", () => submit(true, user.Item2.value, pass.Item2.value), primary: false));
            var info = Text(serverInfo, 22); info.style.color = Muted; info.style.unityTextAlign = TextAnchor.MiddleCenter;
            card.Add(info);
            _screen.Add(card);
            _safe.Add(_screen);
        }

        (VisualElement, TextField) Field(string label, bool password)
        {
            var wrap = new VisualElement(); wrap.style.marginTop = 14;
            wrap.Add(Text(label, 26));
            var f = new TextField { isPasswordField = password, maxLength = password ? 128 : 20 };
            f.style.fontSize = 32; f.style.height = 74;
            if (_font != null) f.style.unityFontDefinition = new StyleFontDefinition(_font);
            wrap.Add(f);
            return (wrap, f);
        }

        // ------------------------------ HUD ------------------------------
        public void ShowHud()
        {
            ClearScreen();
            _screen = new VisualElement { pickingMode = PickingMode.Ignore };
            _screen.style.flexGrow = 1; _screen.style.justifyContent = Justify.SpaceBetween;

            _hud = new VisualElement();
            _hud.style.backgroundColor = Panel; Round(_hud, 22); Pad(_hud, 12, 16);
            _hud.style.marginLeft = 12; _hud.style.marginRight = 12; _hud.style.marginTop = 8;
            var resRow = Row(); resRow.style.justifyContent = Justify.SpaceBetween;
            foreach (var key in new[] { "wood", "stone", "food", "water", "iron", "fuel", "medicine", "gold" })
            {
                var cell = new VisualElement(); cell.style.alignItems = Align.Center; cell.style.width = Length.Percent(24); cell.style.marginBottom = 6;
                var name = Text(Texts.Resource(key), 20); name.style.color = Muted; name.style.unityTextAlign = TextAnchor.MiddleCenter;
                var val = Text("0", 28, true); val.style.unityTextAlign = TextAnchor.MiddleCenter;
                cell.Add(name); cell.Add(val);
                _resLabels[key] = val;
                resRow.Add(cell);
            }
            _hud.Add(resRow);
            _popLabel = Text("", 24); _hud.Add(_popLabel);
            _eventLabel = Text("", 24); _eventLabel.style.color = new Color(1f, 0.6f, 0.45f); _hud.Add(_eventLabel);
            _queueLabel = Text("", 24); _queueLabel.style.color = Muted; _hud.Add(_queueLabel);
            _screen.Add(_hud);

            _sheet = new VisualElement();
            _sheet.style.marginLeft = 12; _sheet.style.marginRight = 12;
            _screen.Add(_sheet);

            var bar = Row(); bar.style.justifyContent = Justify.SpaceAround;
            bar.style.backgroundColor = Panel; Round(bar, 22); Pad(bar, 6, 10);
            bar.style.marginLeft = 12; bar.style.marginRight = 12; bar.style.marginBottom = 8;
            bar.Add(Btn("بناء", ShowBuildMenu, size: 28));
            bar.Add(Btn("المعركة", ShowBattleMenu, size: 28));
            bar.Add(Btn("الأبطال", ShowHeroes, size: 28));
            bar.Add(Btn("الترتيب", ShowLeaderboard, size: 28));
            _screen.Add(bar);
            _safe.Add(_screen);
            Refresh();
        }

        public void Refresh()
        {
            var s = Session.State;
            if (s == null || _hud == null) return;
            foreach (var kv in _resLabels)
            {
                long v = s["resources"].Value<long>(kv.Key);
                var capTok = s["storageCaps"]?[kv.Key];
                kv.Value.text = Texts.Short(v);
                kv.Value.style.color = capTok != null && v >= capTok.Value<long>() ? new Color(1f, 0.5f, 0.4f) : TextCol;
            }
            var p = s["population"];
            _popLabel.text = $"الناجون {p.Value<int>("count")}/{p.Value<int>("housing")}   المعنويات {p.Value<double>("morale"):0}   الصحة {p.Value<double>("health"):0}   الجوع {p.Value<double>("hunger"):0}   العطش {p.Value<double>("thirst"):0}";
            var ev = s["activeEvents"]?.FirstOrDefault();
            var up = s["upcomingEvents"]?.FirstOrDefault();
            _eventLabel.text = ev != null ? "⚠ " + ev.Value<string>("nameAr") + " يضرب الجزيرة الآن"
                             : up != null ? "برج المراقبة: " + up.Value<string>("nameAr") + " قادم بعد " + Texts.Duration((up.Value<DateTime>("startUtc") - Session.ServerNow).TotalSeconds) : "";
            _eventLabel.style.display = _eventLabel.text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (_selectedId >= 0) ShowBuildingPanel(_selectedId);
            RefreshTimers();
        }

        void RefreshTimers()
        {
            var s = Session.State;
            if (s == null || _queueLabel == null) return;
            var parts = new List<string>();
            foreach (var b in s["buildings"])
            {
                var c = b["construction"];
                if (c == null || c.Type == JTokenType.Null) continue;
                var def = Session.BuildingDef(b.Value<string>("type"));
                double left = (c.Value<DateTime>("endUtc") - Session.ServerNow).TotalSeconds;
                parts.Add((def?.Value<string>("nameAr") ?? b.Value<string>("type")) + " ← " + c.Value<int>("targetLevel") + " (" + Texts.Duration(left) + ")");
                if (left <= -1 && !_refreshing) { _refreshing = true; Pending?.Invoke(); }
            }
            _queueLabel.text = parts.Count == 0 ? "قائمة البناء فارغة" : "قيد البناء: " + string.Join("  •  ", parts);
        }
        private bool _refreshing;
        public event Action Pending;
        public void RefreshDone() => _refreshing = false;

        // ------------------------------ building panel ------------------------------
        public void OnBuildingSelected(int id)
        {
            _selectedId = id;
            if (id < 0) { _sheet.Clear(); return; }
            ShowBuildingPanel(id);
        }

        void ShowBuildingPanel(int id)
        {
            _sheet.Clear();
            var b = Session.State["buildings"].FirstOrDefault(x => x.Value<int>("id") == id);
            if (b == null) return;
            var def = Session.BuildingDef(b.Value<string>("type"));
            var card = Card();
            int level = b.Value<int>("level");
            card.Add(Text((def?.Value<string>("nameAr") ?? "") + " — المستوى " + level, 36, true));
            var fn = Text(def?.Value<string>("functionAr") ?? "", 24); fn.style.color = Muted; card.Add(fn);
            card.Add(Text($"السلامة {b.Value<int>("hp")}/{b.Value<int>("maxHp")}", 24));
            var row = Row();
            var c = b["construction"];
            if (c != null && c.Type != JTokenType.Null)
            {
                row.Add(Btn("إلغاء البناء", () => Do("/api/settlement/cancel", new { buildingId = id }, "أُلغي البناء واسترجعت نصف الموارد"), false, 26));
            }
            else if (level < 30 && def != null)
            {
                var next = def["levels"][level];
                var cost = string.Join("  ", ((JObject)next["cost"]).Properties().Where(p => p.Value.Value<long>() > 0).Select(p => Texts.Resource(p.Name) + " " + Texts.Short(p.Value.Value<long>())));
                card.Add(Text("تكلفة التطوير: " + cost + "   الوقت: " + Texts.Duration(next.Value<int>("seconds")), 24));
                row.Add(Btn("تطوير", () => Do("/api/settlement/upgrade", new { buildingId = id }, "بدأ التطوير"), true, 26));
            }
            if (b.Value<int>("hp") < b.Value<int>("maxHp"))
                row.Add(Btn("إصلاح", () => Do("/api/settlement/repair", new { buildingId = id }, "تم الإصلاح"), false, 26));
            row.Add(Btn("إغلاق", () => { _selectedId = -1; _sheet.Clear(); }, false, 26));
            card.Add(row);
            _sheet.Add(card);
        }

        async void Do(string path, object body, string success)
        {
            var r = await Session.Act(path, body);
            if (r.Ok) Toast(success); else Toast(Texts.Error(r.ErrorCode));
        }

        // ------------------------------ build menu ------------------------------
        void ShowBuildMenu()
        {
            _sheet.Clear(); _selectedId = -1;
            var card = Card();
            card.Add(Text("اختر مبنى", 36, true));
            var scroll = new ScrollView(); scroll.style.maxHeight = Screen.height * 0.35f;
            int fire = 0;
            foreach (var b in Session.State["buildings"]) if (b.Value<string>("type") == "survival_fire") fire = Math.Max(fire, b.Value<int>("level"));
            foreach (var d in Session.Catalog["buildings"])
            {
                int unlock = d.Value<int>("unlockFireLevel");
                int count = Session.State["buildings"].Count(x => x.Value<string>("type") == d.Value<string>("key"));
                bool locked = unlock > fire, full = count >= d.Value<int>("maxCount");
                var cost = string.Join("  ", ((JObject)d["levels"][0]["cost"]).Properties().Where(p => p.Value.Value<long>() > 0).Select(p => Texts.Resource(p.Name) + " " + p.Value));
                string label = d.Value<string>("nameAr") + (locked ? "  (يُفتح مع نار النجاة " + unlock + ")" : full ? "  (الحد الأقصى)" : "  —  " + cost);
                var key = d.Value<string>("key");
                var btn = Btn(label, () =>
                {
                    if (!BuildingCatalog.TryGet(key, out var def)) return;
                    _sheet.Clear();
                    var focus = Camera.GroundPoint(new Vector2(Screen.width / 2f, Screen.height / 2f)) ?? Vector3.zero;
                    View.BeginPlacement(def.Type, focus);
                    ShowPlacementBar(key);
                }, !locked && !full, 24);
                btn.SetEnabled(!locked && !full);
                scroll.Add(btn);
            }
            card.Add(scroll);
            card.Add(Btn("إغلاق", () => _sheet.Clear(), false, 26));
            _sheet.Add(card);
        }

        void ShowPlacementBar(string key)
        {
            _sheet.Clear();
            var card = Card();
            card.Add(Text("المس مكاناً على الأرض لوضع المبنى", 28, true));
            var row = Row();
            row.Add(Btn("تأكيد البناء", async () =>
            {
                var cell = View.GhostCell;
                var r = await Session.Act("/api/settlement/build", new { type = key, x = cell.x, y = cell.y });
                if (r.Ok) { View.CancelPlacement(); _sheet.Clear(); Toast("بدأ البناء"); }
                else Toast(Texts.Error(r.ErrorCode));
            }, true, 26));
            row.Add(Btn("إلغاء", () => { View.CancelPlacement(); _sheet.Clear(); }, false, 26));
            card.Add(row);
            _sheet.Add(card);
        }

        // ------------------------------ battle ------------------------------
        void ShowBattleMenu()
        {
            _sheet.Clear(); _selectedId = -1;
            var s = Session.State;
            var card = Card();
            card.Add(Text("أوكار الوحوش", 36, true));
            int next = s.Value<int>("pveLevelCleared") + 1;
            var troops = (JObject)s["troops"];
            string list = string.Join("  ", troops.Properties().Select(p => TroopName(p.Name) + " " + p.Value));
            card.Add(Text("قواتك: " + (list.Length == 0 ? "لا يوجد" : list), 24));
            card.Add(Btn("هاجم وكر المستوى " + next + " بكل القوات", async () =>
            {
                var army = troops.Properties().Where(p => p.Value.Value<int>() > 0).ToDictionary(p => p.Name, p => p.Value.Value<int>());
                var heroes = s["heroes"].Select(h => h.Value<string>("key")).Take(3).ToList();
                var r = await Session.Act("/api/battle/pve", new { level = next, troops = army, heroes });
                if (!r.Ok) { Toast(Texts.Error(r.ErrorCode)); return; }
                ShowBattleReport(r.Body["battle"]);
            }));
            card.Add(Btn("إغلاق", () => _sheet.Clear(), false, 26));
            _sheet.Add(card);
        }

        static string TroopName(string key)
        {
            var p = key.Split(':');
            string n = p[0] == "infantry" ? "مشاة" : p[0] == "archer" ? "رماة" : "مستكشفون";
            return n + (p.Length > 1 ? " م" + p[1] : "");
        }

        void ShowBattleReport(JToken b)
        {
            _sheet.Clear();
            var card = Card();
            string outcome = b.Value<string>("outcome");
            card.Add(Text(outcome == "AttackerWins" ? "انتصار!" : outcome == "Draw" ? "تعادل" : "هزيمة", 44, true));
            card.Add(Text($"عدد الجولات: {b["rounds"].Count()}", 26));
            card.Add(Text($"خسائرك: {b["attacker"].Value<int>("dead")} قتيل، {b["attacker"].Value<int>("wounded")} جريح", 26));
            card.Add(Text($"خسائر الوحوش: {b["defender"].Value<int>("dead") + b["defender"].Value<int>("wounded")}", 26));
            var loot = ((JObject)b["loot"]).Properties().Where(p => p.Value.Value<long>() > 0).Select(p => Texts.Resource(p.Name) + " " + p.Value);
            var lootText = string.Join("  ", loot);
            if (lootText.Length > 0) card.Add(Text("الغنائم: " + lootText, 26));
            if (b.Value<long>("heroXp") > 0) card.Add(Text("خبرة الأبطال: +" + b.Value<long>("heroXp"), 26));
            card.Add(Btn("حسناً", () => _sheet.Clear(), true, 26));
            _sheet.Add(card);
        }

        // ------------------------------ heroes & leaderboard ------------------------------
        void ShowHeroes()
        {
            _sheet.Clear(); _selectedId = -1;
            var card = Card();
            card.Add(Text("الأبطال", 36, true));
            foreach (var h in Session.State["heroes"])
            {
                var def = Session.Catalog["heroes"].FirstOrDefault(x => x.Value<string>("key") == h.Value<string>("key"));
                card.Add(Text($"{def?.Value<string>("nameAr")} — المستوى {h.Value<int>("level")} — {new string('★', h.Value<int>("stars"))}", 28, true));
                var st = Text($"الهجوم {h.Value<double>("attack")}  الدفاع {h.Value<double>("defense")}  الصحة {h.Value<double>("hp")}   المهارة: {def?.Value<string>("skillNameAr")}", 22);
                st.style.color = Muted; card.Add(st);
            }
            card.Add(Btn("إغلاق", () => _sheet.Clear(), false, 26));
            _sheet.Add(card);
        }

        async void ShowLeaderboard()
        {
            _sheet.Clear(); _selectedId = -1;
            var r = await Session.Api.Get("/api/leaderboard");
            if (!r.Ok) { Toast(Texts.Error(r.ErrorCode)); return; }
            var card = Card();
            card.Add(Text("ترتيب اللاعبين", 36, true));
            var scroll = new ScrollView(); scroll.style.maxHeight = Screen.height * 0.35f;
            foreach (var e in r.Body)
                scroll.Add(Text($"{e.Value<int>("rank")}.  {e.Value<string>("username")}   القوة {Texts.Short(e.Value<long>("power"))}   نار النجاة {e.Value<int>("fireLevel")}", 26));
            card.Add(scroll);
            card.Add(Btn("إغلاق", () => _sheet.Clear(), false, 26));
            _sheet.Add(card);
        }
    }

    /// <summary>Light haptic feedback on taps (UIImpactFeedbackGenerator on iOS).</summary>
    public static class Haptics
    {
#if UNITY_IOS && !UNITY_EDITOR
        [System.Runtime.InteropServices.DllImport("__Internal")] private static extern void IS_HapticLight();
        public static void Tap() => IS_HapticLight();
#else
        public static void Tap() { }
#endif
    }
}
