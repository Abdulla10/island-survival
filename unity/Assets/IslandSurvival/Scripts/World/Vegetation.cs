using System.Collections.Generic;
using IslandSurvival.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace IslandSurvival.Client.World
{
    /// <summary>
    /// Scatters palms, broadleaf trees, bushes and rocks over the island outside the settlement plateau,
    /// merged into a few large meshes (one draw call per chunk) so thousands of plants stay cheap on mobile.
    /// Not yet done: wind sway (planned as a vertex-shader effect).
    /// </summary>
    public static class Vegetation
    {
        public static void Scatter(IslandBuilder island, Material mat, int seed)
        {
            var rng = new DeterministicRandom((ulong)seed * 7919UL + 3);
            float half = IslandBuilder.WorldSize * 0.5f;
            float plateau = Core.Buildings.Settlement.GridSize * IslandBuilder.CellSize * 0.5f + 6f;
            const int chunks = 4;
            var kits = new MeshKit[chunks * chunks];
            var counts = new int[kits.Length];
            for (int i = 0; i < kits.Length; i++) kits[i] = new MeshKit();

            for (int n = 0; n < 2600; n++)
            {
                float x = (float)(rng.NextDouble() * 2 - 1) * half, z = (float)(rng.NextDouble() * 2 - 1) * half;
                if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) < plateau) continue;
                float h = island.HeightAt(x, z);
                if (h < 0.6f || h > 24f) continue;
                int ci = Mathf.Clamp((int)((x + half) / IslandBuilder.WorldSize * chunks), 0, chunks - 1);
                int cj = Mathf.Clamp((int)((z + half) / IslandBuilder.WorldSize * chunks), 0, chunks - 1);
                var k = kits[cj * chunks + ci];
                if (counts[cj * chunks + ci] > 1400) continue;
                counts[cj * chunks + ci]++;
                var p = new Vector3(x, h - 0.1f, z);
                float r = (float)rng.NextDouble();
                float sc = 0.8f + (float)rng.NextDouble() * 0.6f;
                if (h < 2.2f && r < 0.7f) Palm(k, p, sc, rng);
                else if (r < 0.55f) Tree(k, p, sc, rng);
                else if (r < 0.8f) Bush(k, p, sc);
                else Rock(k, p, sc, rng);
            }

            var root = new GameObject("Vegetation");
            root.transform.SetParent(island.transform, false);
            for (int i = 0; i < kits.Length; i++)
            {
                var go = new GameObject("Chunk" + i);
                go.transform.SetParent(root.transform, false);
                var m = kits[i].Build("veg" + i);
                go.AddComponent<MeshFilter>().sharedMesh = m;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = ShadowCastingMode.On;
            }
        }

        static void Palm(MeshKit k, Vector3 p, float s, DeterministicRandom rng)
        {
            var trunk = new Color(0.55f, 0.42f, 0.28f);
            float h = 5.5f * s;
            float lean = (float)(rng.NextDouble() - 0.5) * 1.2f;
            for (int i = 0; i < 5; i++)
                k.Cylinder(p + new Vector3(lean * i / 5f, h * i / 5f, 0), 0.28f * s * (1 - i * 0.08f), h / 5f, trunk * (0.9f + 0.05f * (i % 2)), 6, 0.26f * s * (1 - (i + 1) * 0.08f));
            var top = p + new Vector3(lean, h, 0);
            var leaf = new Color(0.30f, 0.55f, 0.22f);
            for (int i = 0; i < 7; i++)
            {
                float a = i * Mathf.PI * 2 / 7 + (float)rng.NextDouble() * 0.3f;
                var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                k.Box(top + dir * 1.4f * s + Vector3.down * 0.35f * s, new Vector3(0.7f * s + Mathf.Abs(dir.x) * 2.2f * s, 0.12f, 0.7f * s + Mathf.Abs(dir.z) * 2.2f * s), leaf * (0.85f + 0.1f * (i % 3)));
            }
        }

        static void Tree(MeshKit k, Vector3 p, float s, DeterministicRandom rng)
        {
            k.Cylinder(p, 0.32f * s, 2.4f * s, new Color(0.42f, 0.30f, 0.18f), 6, 0.24f * s);
            var leaf = Color.Lerp(new Color(0.18f, 0.40f, 0.16f), new Color(0.30f, 0.52f, 0.20f), (float)rng.NextDouble());
            k.Cone(p + Vector3.up * 1.8f * s, 2.0f * s, 3.2f * s, leaf, 8);
            k.Cone(p + Vector3.up * 3.3f * s, 1.5f * s, 2.6f * s, leaf * 1.08f, 8);
        }

        static void Bush(MeshKit k, Vector3 p, float s)
        {
            var c = new Color(0.27f, 0.47f, 0.20f);
            k.Cone(p, 1.1f * s, 1.1f * s, c, 7);
            k.Cone(p + new Vector3(0.6f * s, 0, 0.3f * s), 0.8f * s, 0.9f * s, c * 1.1f, 7);
        }

        static void Rock(MeshKit k, Vector3 p, float s, DeterministicRandom rng)
        {
            var c = new Color(0.50f, 0.49f, 0.46f);
            k.Box(p + Vector3.up * 0.4f * s, new Vector3(1.6f * s, 0.9f * s, 1.2f * s), c, 0.8f);
            k.Box(p + new Vector3(0.5f, 0.7f, 0.3f) * s, new Vector3(0.9f * s, 0.7f * s, 0.8f * s), c * 1.08f, 0.8f);
        }
    }

    /// <summary>Day/night cycle driven by the device clock (purely cosmetic): sun angle, colour and ambient.</summary>
    public sealed class DayNightCycle : MonoBehaviour
    {
        public Light Sun;
        public float DayLengthMinutes = 24f;

        private void Update()
        {
            float t = (float)(System.DateTime.UtcNow.TimeOfDay.TotalMinutes % DayLengthMinutes / DayLengthMinutes);
            float angle = t * 360f - 90f;                       // -90 = midnight, 90 = noon
            Sun.transform.rotation = Quaternion.Euler(Mathf.Max(8f, angle), -35f, 0);
            float day = Mathf.Clamp01(Mathf.Sin(t * Mathf.PI * 2 - Mathf.PI / 2) * 0.5f + 0.5f);
            float light = Mathf.SmoothStep(0.12f, 1f, day);
            Sun.intensity = Mathf.Lerp(0.18f, 1.25f, light);
            Sun.color = Color.Lerp(new Color(0.55f, 0.62f, 0.95f), Color.Lerp(new Color(1f, 0.62f, 0.38f), new Color(1f, 0.95f, 0.85f), light), light);
            RenderSettings.ambientSkyColor = Color.Lerp(new Color(0.12f, 0.16f, 0.30f), new Color(0.55f, 0.68f, 0.85f), light);
            RenderSettings.fogColor = Color.Lerp(new Color(0.08f, 0.10f, 0.18f), new Color(0.66f, 0.80f, 0.90f), light);
            if (Camera.main != null) Camera.main.backgroundColor = RenderSettings.fogColor;
        }
    }
}
