using System;
using System.IO;
using System.Linq;
using IslandSurvival.Client;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;

namespace IslandSurvival.EditorTools
{
    /// <summary>
    /// Headless project setup + iOS build, run by CI (GameCI unity-builder, buildMethod).
    /// Everything the project needs (render pipeline, scene, UI panel, player settings, icon) is created
    /// here from code so the repository stays text-only and reviewable.
    /// </summary>
    public static class BuildScript
    {
        const string Root = "Assets/IslandSurvival";
        const string Generated = Root + "/Generated";
        const string ScenePath = Root + "/Scenes/Main.unity";
        public const string BundleId = "com.abdulla10.islandsurvival";

        [MenuItem("Island Survival/Prepare Project")]
        public static void PrepareProject()
        {
            Directory.CreateDirectory(Generated);
            Directory.CreateDirectory(Root + "/Scenes");
            SetupRenderPipeline();
            SetupUiPanel();
            SetupScene();
            SetupPlayerSettings();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[IslandSurvival] Project prepared.");
        }

        static void SetupRenderPipeline()
        {
            string rendererPath = Generated + "/URP_Renderer.asset", assetPath = Generated + "/URP_Mobile.asset";
            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(assetPath);
            if (urp == null)
            {
                var renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, rendererPath);
                urp = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(urp, assetPath);
            }
            urp.shadowDistance = 160f;
            urp.shadowCascadeCount = 2;
            urp.msaaSampleCount = 4;
            urp.supportsHDR = false;
            urp.renderScale = 1f;
            EditorUtility.SetDirty(urp);
            GraphicsSettings.defaultRenderPipeline = urp;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = urp;
            }
            QualitySettings.SetQualityLevel(current, false);
        }

        static void SetupUiPanel()
        {
            string panelPath = Root + "/Resources/UI/GamePanel.asset";
            var panel = AssetDatabase.LoadAssetAtPath<PanelSettings>(panelPath);
            if (panel == null)
            {
                panel = ScriptableObject.CreateInstance<PanelSettings>();
                AssetDatabase.CreateAsset(panel, panelPath);
            }
            panel.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(Root + "/Resources/UI/RuntimeTheme.tss");
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1170, 2532);   // iPhone portrait reference
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = 0.5f;                                          // iPad: no distorted stretching
            EditorUtility.SetDirty(panel);
        }

        static void SetupScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("GameBootstrap").AddComponent<GameBootstrap>();
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }

        static void SetupPlayerSettings()
        {
            PlayerSettings.companyName = "Abdulla Aljaberi";
            PlayerSettings.productName = "النجاة من الجزيرة";
            var ios = NamedBuildTarget.iOS;
            PlayerSettings.SetApplicationIdentifier(ios, BundleId);
            PlayerSettings.SetScriptingBackend(ios, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetArchitecture(ios, 1);                     // ARM64
            PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.iOS, false);
            PlayerSettings.SetGraphicsAPIs(BuildTarget.iOS, new[] { GraphicsDeviceType.Metal });
            PlayerSettings.iOS.targetOSVersionString = "15.0";
            PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneAndiPad;
            PlayerSettings.iOS.requiresFullScreen = true;
            PlayerSettings.iOS.hideHomeButton = false;
            PlayerSettings.iOS.appleEnableAutomaticSigning = false;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.allowedAutorotateToPortrait = true;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = false;
            PlayerSettings.allowedAutorotateToLandscapeRight = false;
            PlayerSettings.bundleVersion = Environment.GetEnvironmentVariable("APP_VERSION") ?? "0.1.0";
            PlayerSettings.iOS.buildNumber = Environment.GetEnvironmentVariable("BUILD_NUMBER") ?? "1";
            PlayerSettings.stripEngineCode = true;
            PlayerSettings.SetManagedStrippingLevel(ios, ManagedStrippingLevel.Low);

            // Both input backends: touch handled through UnityEngine.Input, UI Toolkit through the Input System.
            var settings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset").FirstOrDefault();
            if (settings != null)
            {
                var so = new SerializedObject(settings);
                var prop = so.FindProperty("activeInputHandler");
                if (prop != null) { prop.intValue = 2; so.ApplyModifiedProperties(); }
            }
            SetIcon();
        }

        /// <summary>Generates the app icon (original artwork drawn in code: island, palm and sunset sea).</summary>
        static void SetIcon()
        {
            const int S = 1024;
            var tex = new Texture2D(S, S, TextureFormat.RGB24, false);
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
            for (int x = 0; x < S; x++)
            {
                float u = x / (float)S, v = y / (float)S;
                Color c = Color.Lerp(new Color(1f, 0.55f, 0.25f), new Color(0.20f, 0.30f, 0.55f), v);      // sky
                float sun = Vector2.Distance(new Vector2(u, v), new Vector2(0.68f, 0.52f));
                if (sun < 0.16f) c = Color.Lerp(new Color(1f, 0.92f, 0.55f), c, sun / 0.16f * 0.4f);
                if (v < 0.42f) c = Color.Lerp(new Color(0.05f, 0.25f, 0.40f), new Color(0.10f, 0.50f, 0.58f), v / 0.42f); // sea
                float isl = (u - 0.42f) * (u - 0.42f) / 0.11f + (v - 0.40f) * (v - 0.40f) / 0.008f;
                if (isl < 1f && v >= 0.36f) c = new Color(0.90f, 0.78f, 0.52f);                                   // sand
                float trunk = Mathf.Abs(u - (0.40f + (v - 0.42f) * 0.25f));
                if (v > 0.42f && v < 0.74f && trunk < 0.018f) c = new Color(0.35f, 0.22f, 0.12f);              // palm trunk
                for (int i = 0; i < 5; i++)
                {
                    float a = -0.2f + i * 0.8f;
                    Vector2 tip = new Vector2(0.48f, 0.74f) + new Vector2(Mathf.Cos(a), Mathf.Sin(a) * 0.5f - 0.15f) * 0.2f;
                    Vector2 p0 = new Vector2(0.48f, 0.74f);
                    Vector2 d = tip - p0; float t = Mathf.Clamp01(Vector2.Dot(new Vector2(u, v) - p0, d) / d.sqrMagnitude);
                    if (Vector2.Distance(new Vector2(u, v), p0 + d * t) < 0.035f * (1 - t * 0.7f)) c = new Color(0.16f, 0.42f, 0.18f);
                }
                px[y * S + x] = c;
            }
            tex.SetPixels32(px); tex.Apply();
            string path = Generated + "/AppIcon.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            AssetDatabase.ImportAsset(path);
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
        }

        /// <summary>CI entry point: prepare, then export the Xcode project.</summary>
        public static void BuildIOS()
        {
            PrepareProject();
            string output = GetArg("-customBuildPath") ?? "build/iOS";
            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = output,
                target = BuildTarget.iOS,
                options = BuildOptions.None,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            Debug.Log($"[IslandSurvival] Build result: {report.summary.result}, errors: {report.summary.totalErrors}, size: {report.summary.totalSize}");
            if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
        }

        static string GetArg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
