using System.Threading.Tasks;
using IslandSurvival.Client.Game;
using IslandSurvival.Client.Net;
using IslandSurvival.Client.UI;
using IslandSurvival.Client.World;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace IslandSurvival.Client
{
    /// <summary>
    /// Entry point (the only object in the scene). Builds the world, connects to the server,
    /// handles login/session restore, and keeps the state in sync.
    /// </summary>
    public sealed class GameBootstrap : MonoBehaviour
    {
        private GameSession _session;
        private GameUI _ui;
        private SettlementView _view;
        private StrategyCamera _cam;
        private float _nextSync;
        private const float SyncInterval = 20f;

        private void Awake()
        {
            Application.targetFrameRate = QualityTuning.TargetFps();
            QualityTuning.Apply();
            Screen.sleepTimeout = SleepTimeout.SystemSetting;

            _session = new GameSession();
            var terrainMat = new Material(Shader.Find("IslandSurvival/VertexColorLit"));
            var buildingMat = new Material(Shader.Find("IslandSurvival/VertexColorLit"));
            var oceanMat = new Material(Shader.Find("IslandSurvival/Ocean"));
            oceanMat.SetFloat("_IslandRadius", 128f);

            // Lighting: warm tropical sun, soft sky ambient, distance fog.
            var sunGo = new GameObject("Sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.94f, 0.82f);
            sun.intensity = 1.25f;
            sun.shadows = LightShadows.Soft;
            sunGo.transform.rotation = Quaternion.Euler(48, -35, 0);
            sunGo.AddComponent<DayNightCycle>().Sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.68f, 0.85f);
            RenderSettings.ambientEquatorColor = new Color(0.50f, 0.55f, 0.50f);
            RenderSettings.ambientGroundColor = new Color(0.30f, 0.27f, 0.22f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.66f, 0.80f, 0.90f);
            RenderSettings.fogStartDistance = 220; RenderSettings.fogEndDistance = 650;

            var islandGo = new GameObject("Island");
            var island = islandGo.AddComponent<IslandBuilder>();
            island.Build(1337, terrainMat, oceanMat);
            Vegetation.Scatter(island, terrainMat, 1337);

            var camGo = new GameObject("MainCamera") { tag = "MainCamera" };
            _cam = camGo.AddComponent<StrategyCamera>();
            _cam.Cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.Cam.backgroundColor = RenderSettings.fogColor;
            camGo.AddComponent<AudioListener>();
            _cam.FocusOn(Vector3.zero, 85f);
            _cam.PlayIntro();

            var viewGo = new GameObject("Settlement");
            _view = viewGo.AddComponent<SettlementView>();
            _view.BuildingMaterial = buildingMat;
            _view.Island = island;
            _view.Session = _session;

            var uiGo = new GameObject("UI");
            _ui = uiGo.AddComponent<GameUI>();
            _ui.Session = _session; _ui.View = _view; _ui.Camera = _cam;
            _ui.Init(Resources.Load<PanelSettings>("UI/GamePanel"));

            _cam.Tapped += OnTap;
            _view.BuildingSelected += id =>
            {
                _ui.OnBuildingSelected(id);
                var p = _view.PositionOf(id);
                if (p.HasValue) _cam.FocusOn(p.Value);
            };
            _session.StateChanged += () => { _view.Sync(_session.State); _ui.Refresh(); };
            _ui.Pending += async () => { await Task.Delay(800); await _session.Refresh(); _ui.RefreshDone(); };
        }

        private async void Start()
        {
            _ui.ShowSplash("جارِ الاتصال بالخادم…");
            if (!ClientConfig.HasServer)
            {
                _ui.ShowSplash("لم يُضبط عنوان الخادم في هذه النسخة");
                return;
            }
            var cat = await _session.LoadCatalog();
            if (!cat.Ok) { _ui.ShowSplash(Texts.Error(cat.ErrorCode) + "\n" + ClientConfig.ServerUrl); Invoke(nameof(Retry), 5f); return; }

            if (_session.Api.HasSession)
            {
                var r = await _session.Refresh();
                if (r.Ok) { EnterGame(); return; }
            }
            ShowLogin();
        }

        private void Retry() => Start();

        private void ShowLogin()
        {
            _ui.ShowLogin(async (register, user, pass) =>
            {
                var r = await _session.Auth(register, (user ?? "").Trim(), pass ?? "");
                if (!r.Ok) { _ui.Toast(Texts.Error(r.ErrorCode)); return; }
                var s = await _session.Refresh();
                if (s.Ok) EnterGame(); else _ui.Toast(Texts.Error(s.ErrorCode));
            }, "الخادم: " + ClientConfig.ServerUrl);
        }

        private void EnterGame()
        {
            _ui.ShowHud();
            _view.Sync(_session.State);
            _nextSync = Time.unscaledTime + SyncInterval;
        }

        private void OnTap(Vector2 screen)
        {
            if (_session.State == null) return;
            if (_view.GhostType.HasValue)
            {
                var g = _cam.GroundPoint(screen);
                if (g.HasValue) _view.MoveGhost(g.Value);
                return;
            }
            _view.TrySelect(_cam.Cam, screen);
        }

        private async void Update()
        {
            if (_session?.State != null && Time.unscaledTime >= _nextSync)
            {
                _nextSync = Time.unscaledTime + SyncInterval;
                await _session.Refresh();
            }
        }

        // Returning from background: resync immediately (progress continued on the server).
        private async void OnApplicationPause(bool paused)
        {
            if (!paused && _session?.State != null) await _session.Refresh();
        }
    }

    /// <summary>Picks quality and frame rate from the device's capability.</summary>
    public static class QualityTuning
    {
        public static int TargetFps() => SystemInfo.systemMemorySize >= 4000 ? 60 : 30;

        public static void Apply()
        {
            int mem = SystemInfo.systemMemorySize;
            int level = mem >= 6000 ? 3 : mem >= 4000 ? 2 : mem >= 3000 ? 1 : 0;
            QualitySettings.shadowDistance = new[] { 0f, 80f, 140f, 200f }[level];
            QualitySettings.shadows = level == 0 ? ShadowQuality.Disable : ShadowQuality.All;
            QualitySettings.lodBias = new[] { 0.6f, 0.9f, 1.2f, 1.6f }[level];
            QualitySettings.antiAliasing = level >= 2 ? 4 : 0;
        }
    }
}
