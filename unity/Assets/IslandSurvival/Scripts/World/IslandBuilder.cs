using System.Collections.Generic;
using IslandSurvival.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace IslandSurvival.Client.World
{
    /// <summary>
    /// Generates the island terrain mesh procedurally from a seed: sandy beaches, grass, forest floor,
    /// rocky hills and a mountain, with a flat buildable plateau in the centre that maps 1:1 to the
    /// 48×48 settlement grid used by the server.
    /// </summary>
    public sealed class IslandBuilder : MonoBehaviour
    {
        public const float CellSize = 2f;
        public const int Resolution = 160;
        public const float WorldSize = 220f;
        public static float GridOrigin => -Core.Buildings.Settlement.GridSize * CellSize * 0.5f;

        public float PlateauHeight { get; private set; } = 2f;
        public Bounds PlayBounds { get; private set; }

        private float[,] _heights;

        public static Vector3 GridToWorld(float gx, float gy, float y) =>
            new Vector3(GridOrigin + gx * CellSize, y, GridOrigin + gy * CellSize);

        public void Build(int seed, Material terrainMat, Material waterMat)
        {
            var rng = new DeterministicRandom((ulong)seed * 2654435761UL + 1);
            float ox = (float)rng.NextDouble() * 1000f, oz = (float)rng.NextDouble() * 1000f;
            _heights = new float[Resolution + 1, Resolution + 1];
            var verts = new Vector3[(Resolution + 1) * (Resolution + 1)];
            var colors = new Color[verts.Length];
            float half = WorldSize * 0.5f;
            float plateau = Core.Buildings.Settlement.GridSize * CellSize * 0.5f + 4f;

            for (int z = 0; z <= Resolution; z++)
            for (int x = 0; x <= Resolution; x++)
            {
                float wx = -half + x * WorldSize / Resolution;
                float wz = -half + z * WorldSize / Resolution;
                float d = new Vector2(wx, wz).magnitude / half;
                float coastNoise = (Mathf.PerlinNoise(ox + wx * 0.02f, oz + wz * 0.02f) - 0.5f) * 0.35f;
                float island = Mathf.Clamp01(1f - Mathf.SmoothStep(0.55f + coastNoise, 0.95f + coastNoise, d));
                float hills = Fbm(ox + wx * 0.015f, oz + wz * 0.015f) * 14f;
                // Mountain in the north-east.
                float m = Mathf.Max(0, 1f - Vector2.Distance(new Vector2(wx, wz), new Vector2(half * 0.45f, half * 0.4f)) / (half * 0.35f));
                float h = island * (2.5f + hills * Mathf.SmoothStep(0.3f, 1f, island)) + m * m * 28f * island - (1 - island) * 6f;
                // Flatten the settlement plateau so buildings sit level.
                float px = Mathf.Max(Mathf.Abs(wx), Mathf.Abs(wz));
                float blend = Mathf.Clamp01((px - plateau) / 10f);
                h = Mathf.Lerp(PlateauHeight, h, Mathf.SmoothStep(0, 1, blend));
                _heights[x, z] = h;
                verts[z * (Resolution + 1) + x] = new Vector3(wx, h, wz);
            }

            var tris = new List<int>(Resolution * Resolution * 6);
            for (int z = 0; z < Resolution; z++)
            for (int x = 0; x < Resolution; x++)
            {
                int i = z * (Resolution + 1) + x;
                tris.Add(i); tris.Add(i + Resolution + 1); tris.Add(i + 1);
                tris.Add(i + 1); tris.Add(i + Resolution + 1); tris.Add(i + Resolution + 2);
            }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32, name = "Island" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            var normals = mesh.normals;
            for (int i = 0; i < verts.Length; i++) colors[i] = Biome(verts[i], normals[i], ox);
            mesh.SetColors(colors);
            mesh.RecalculateBounds();

            var terrain = new GameObject("Terrain");
            terrain.transform.SetParent(transform, false);
            terrain.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = terrain.AddComponent<MeshRenderer>();
            mr.sharedMaterial = terrainMat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            terrain.AddComponent<MeshCollider>().sharedMesh = mesh;
            terrain.layer = 0;

            var water = new GameObject("Ocean");
            water.transform.SetParent(transform, false);
            water.AddComponent<MeshFilter>().sharedMesh = OceanMesh(900f, 220);
            var wr = water.AddComponent<MeshRenderer>();
            wr.sharedMaterial = waterMat;
            wr.shadowCastingMode = ShadowCastingMode.Off;

            PlayBounds = new Bounds(Vector3.zero, new Vector3(WorldSize * 0.8f, 40, WorldSize * 0.8f));
        }

        public float HeightAt(float wx, float wz)
        {
            float half = WorldSize * 0.5f;
            float fx = Mathf.Clamp((wx + half) / WorldSize * Resolution, 0, Resolution - 0.001f);
            float fz = Mathf.Clamp((wz + half) / WorldSize * Resolution, 0, Resolution - 0.001f);
            int x = (int)fx, z = (int)fz;
            float tx = fx - x, tz = fz - z;
            float a = Mathf.Lerp(_heights[x, z], _heights[x + 1, z], tx);
            float b = Mathf.Lerp(_heights[x, z + 1], _heights[x + 1, z + 1], tx);
            return Mathf.Lerp(a, b, tz);
        }

        private static float Fbm(float x, float z)
        {
            float s = 0, amp = 0.5f, f = 1;
            for (int i = 0; i < 4; i++) { s += amp * Mathf.PerlinNoise(x * f, z * f); f *= 2.1f; amp *= 0.5f; }
            return s;
        }

        private static Color Biome(Vector3 p, Vector3 n, float seed)
        {
            float slope = 1f - n.y;
            float jitter = (Mathf.PerlinNoise(p.x * 0.3f + seed, p.z * 0.3f) - 0.5f) * 0.08f;
            Color sand = new Color(0.86f, 0.78f, 0.58f), wetSand = new Color(0.62f, 0.55f, 0.40f);
            Color grass = new Color(0.36f, 0.56f, 0.24f), forest = new Color(0.22f, 0.40f, 0.17f);
            Color rock = new Color(0.45f, 0.43f, 0.40f), snowRock = new Color(0.70f, 0.69f, 0.66f);
            Color c;
            if (p.y < 0.2f) c = wetSand;
            else if (p.y < 1.4f) c = Color.Lerp(sand, grass, Mathf.InverseLerp(0.9f, 1.4f, p.y));
            else if (p.y < 9f) c = Color.Lerp(grass, forest, Mathf.PerlinNoise(p.x * 0.05f + seed, p.z * 0.05f));
            else c = Color.Lerp(rock, snowRock, Mathf.InverseLerp(18f, 30f, p.y));
            if (slope > 0.35f) c = Color.Lerp(c, rock, Mathf.InverseLerp(0.35f, 0.6f, slope));
            return new Color(c.r + jitter, c.g + jitter, c.b + jitter, 1);
        }

        private static Mesh OceanMesh(float size, int res)
        {
            var v = new Vector3[(res + 1) * (res + 1)];
            var t = new int[res * res * 6];
            for (int z = 0, i = 0; z <= res; z++)
                for (int x = 0; x <= res; x++, i++)
                    v[i] = new Vector3(-size / 2 + x * size / res, 0, -size / 2 + z * size / res);
            for (int z = 0, k = 0; z < res; z++)
                for (int x = 0; x < res; x++)
                {
                    int i = z * (res + 1) + x;
                    t[k++] = i; t[k++] = i + res + 1; t[k++] = i + 1;
                    t[k++] = i + 1; t[k++] = i + res + 1; t[k++] = i + res + 2;
                }
            var m = new Mesh { indexFormat = IndexFormat.UInt32, name = "Ocean" };
            m.vertices = v; m.triangles = t;
            m.RecalculateNormals();
            m.bounds = new Bounds(Vector3.zero, new Vector3(size, 10, size));
            return m;
        }
    }
}
