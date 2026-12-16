using System.Collections.Generic;
using IslandSurvival.Core.Buildings;
using UnityEngine;

namespace IslandSurvival.Client.World
{
    /// <summary>Small helper that accumulates coloured geometry into one mesh (one draw call per building).</summary>
    public sealed class MeshKit
    {
        private readonly List<Vector3> _v = new List<Vector3>();
        private readonly List<Vector3> _n = new List<Vector3>();
        private readonly List<Color> _c = new List<Color>();
        private readonly List<int> _t = new List<int>();

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
        {
            var n = Vector3.Cross(b - a, c - a).normalized;
            int i = _v.Count;
            _v.Add(a); _v.Add(b); _v.Add(c); _v.Add(d);
            for (int k = 0; k < 4; k++) { _n.Add(n); _c.Add(col); }
            _t.Add(i); _t.Add(i + 1); _t.Add(i + 2); _t.Add(i); _t.Add(i + 2); _t.Add(i + 3);
        }

        private void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
        {
            var n = Vector3.Cross(b - a, c - a).normalized;
            int i = _v.Count;
            _v.Add(a); _v.Add(b); _v.Add(c);
            for (int k = 0; k < 3; k++) { _n.Add(n); _c.Add(col); }
            _t.Add(i); _t.Add(i + 1); _t.Add(i + 2);
        }

        public void Box(Vector3 center, Vector3 size, Color col, float shadeSides = 0.85f)
        {
            Vector3 h = size * 0.5f;
            Vector3 p(float x, float y, float z) => center + new Vector3(x * h.x, y * h.y, z * h.z);
            var side = col * shadeSides; side.a = 1;
            Quad(p(-1, 1, -1), p(-1, 1, 1), p(1, 1, 1), p(1, 1, -1), col);
            Quad(p(-1, -1, -1), p(-1, 1, -1), p(1, 1, -1), p(1, -1, -1), side);
            Quad(p(1, -1, 1), p(1, 1, 1), p(-1, 1, 1), p(-1, -1, 1), side);
            Quad(p(-1, -1, 1), p(-1, 1, 1), p(-1, 1, -1), p(-1, -1, -1), side * 0.95f);
            Quad(p(1, -1, -1), p(1, 1, -1), p(1, 1, 1), p(1, -1, 1), side * 0.95f);
        }

        /// <summary>Gable roof along X.</summary>
        public void Roof(Vector3 baseCenter, float w, float d, float h, Color col, float overhang = 0.25f)
        {
            float x = w * 0.5f + overhang, z = d * 0.5f + overhang;
            Vector3 b = baseCenter;
            Vector3 a1 = b + new Vector3(-x, 0, -z), a2 = b + new Vector3(x, 0, -z), a3 = b + new Vector3(x, 0, z), a4 = b + new Vector3(-x, 0, z);
            Vector3 r1 = b + new Vector3(-x, h, 0), r2 = b + new Vector3(x, h, 0);
            Quad(a1, r1, r2, a2, col);
            Quad(a3, r2, r1, a4, col * 0.88f);
            Tri(a4, r1, a1, col * 0.8f);
            Tri(a2, r2, a3, col * 0.8f);
        }

        public void Cylinder(Vector3 baseCenter, float radius, float height, Color col, int seg = 10, float topRadius = -1)
        {
            if (topRadius < 0) topRadius = radius;
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * Mathf.PI * 2 / seg, a1 = (i + 1) * Mathf.PI * 2 / seg;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0)), d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                Vector3 b0 = baseCenter + d0 * radius, b1 = baseCenter + d1 * radius;
                Vector3 t0 = baseCenter + d0 * topRadius + Vector3.up * height, t1 = baseCenter + d1 * topRadius + Vector3.up * height;
                Quad(b1, t1, t0, b0, col * (0.8f + 0.2f * Mathf.Abs(Mathf.Cos(a0))));
                if (topRadius > 0.001f) Tri(baseCenter + Vector3.up * height, t0, t1, col);
            }
        }

        public void Cone(Vector3 baseCenter, float radius, float height, Color col, int seg = 9) => Cylinder(baseCenter, radius, height, col, seg, 0f);

        public Mesh Build(string name)
        {
            var m = new Mesh { name = name, indexFormat = _v.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
            m.SetVertices(_v); m.SetNormals(_n); m.SetColors(_c); m.SetTriangles(_t, 0);
            m.RecalculateBounds();
            return m;
        }
    }

    /// <summary>
    /// Procedural stand-in geometry for each building type and visual stage (1..5), so upgrades visibly
    /// change the settlement. TEMPORARY: replaced by licensed/original 3D models in the art milestone.
    /// </summary>
    public static class BuildingVisuals
    {
        static readonly Color Wood = new Color(0.55f, 0.38f, 0.22f), DarkWood = new Color(0.38f, 0.26f, 0.15f);
        static readonly Color Stone = new Color(0.62f, 0.60f, 0.56f), Thatch = new Color(0.78f, 0.65f, 0.36f);
        static readonly Color Canvas = new Color(0.85f, 0.80f, 0.68f), Metal = new Color(0.45f, 0.48f, 0.52f);
        static readonly Color Leaf = new Color(0.25f, 0.48f, 0.20f), Fire = new Color(1f, 0.55f, 0.15f), Water = new Color(0.25f, 0.6f, 0.8f);

        public static Mesh Create(BuildingType type, int stage)
        {
            var def = BuildingCatalog.Get(type);
            float w = def.Width * IslandBuilder.CellSize, d = def.Depth * IslandBuilder.CellSize;
            var k = new MeshKit();
            int s = Mathf.Max(1, stage);
            Color baseCol = s >= 4 ? Stone : (s >= 2 ? DarkWood : Wood);
            k.Box(new Vector3(0, 0.15f, 0), new Vector3(w * 0.96f, 0.3f, d * 0.96f), baseCol * 0.9f);
            float bh = 1.6f + s * 0.45f;

            switch (type)
            {
                case BuildingType.SurvivalFire:
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * Mathf.PI / 4;
                        k.Box(new Vector3(Mathf.Cos(a) * 1.4f, 0.45f, Mathf.Sin(a) * 1.4f), new Vector3(0.7f, 0.5f, 0.7f), Stone);
                    }
                    k.Cone(new Vector3(0, 0.3f, 0), 1.0f, 1.6f + s * 0.35f, Fire, 7);
                    for (int i = 0; i < s; i++)
                    {
                        float a = i * 1.3f;
                        k.Box(new Vector3(Mathf.Cos(a) * (2.8f + i * 0.3f), 1.6f + i * 0.4f, Mathf.Sin(a) * (2.8f + i * 0.3f)), new Vector3(0.25f, 3.2f + i * 0.8f, 0.25f), DarkWood);
                    }
                    break;
                case BuildingType.SurvivorCamp:
                    if (s <= 2) { k.Roof(new Vector3(0, 0.3f, 0), w * 0.6f, d * 0.5f, 2.2f + s * 0.4f, Canvas, 0.1f); }
                    else { k.Box(new Vector3(0, 0.3f + bh / 2, 0), new Vector3(w * 0.7f, bh, d * 0.55f), Wood); k.Roof(new Vector3(0, 0.3f + bh, 0), w * 0.7f, d * 0.55f, 1.6f, Thatch); }
                    break;
                case BuildingType.Farm:
                    for (int r = 0; r < 4; r++)
                        k.Box(new Vector3(0, 0.45f, -d * 0.35f + r * d * 0.22f), new Vector3(w * 0.85f, 0.3f + s * 0.06f, 0.6f), Leaf * (0.9f + 0.05f * r));
                    k.Box(new Vector3(w * 0.4f, 1.2f, d * 0.4f), new Vector3(0.2f, 1.8f, 0.2f), Wood);
                    break;
                case BuildingType.Desalination:
                    k.Cylinder(new Vector3(-w * 0.2f, 0.3f, 0), 1.1f, 1.4f + s * 0.4f, Metal);
                    k.Cylinder(new Vector3(w * 0.25f, 0.3f, 0), 0.9f, 0.8f, Water);
                    k.Box(new Vector3(0, 1.4f, 0), new Vector3(w * 0.5f, 0.2f, 0.25f), Metal);
                    break;
                case BuildingType.Sawmill:
                    k.Box(new Vector3(0, 0.3f + bh / 2, 0), new Vector3(w * 0.6f, bh, d * 0.6f), Wood);
                    k.Roof(new Vector3(0, 0.3f + bh, 0), w * 0.6f, d * 0.6f, 1.4f, s >= 3 ? Metal : Thatch);
                    for (int i = 0; i < 3; i++) k.Box(new Vector3(-w * 0.3f + i * 0.5f, 0.6f, d * 0.4f), new Vector3(0.45f, 0.45f, 2.2f), DarkWood);
                    break;
                case BuildingType.IronMine:
                case BuildingType.Quarry:
                    k.Box(new Vector3(0, 0.9f, 0), new Vector3(w * 0.7f, 1.4f + s * 0.3f, d * 0.6f), Stone * 0.8f);
                    k.Box(new Vector3(0, 0.8f, d * 0.31f), new Vector3(1.4f, 1.3f, 0.1f), new Color(0.1f, 0.1f, 0.1f));
                    k.Box(new Vector3(w * 0.3f, 0.6f, d * 0.4f), new Vector3(1f, 0.6f, 0.8f), type == BuildingType.IronMine ? new Color(0.5f, 0.3f, 0.25f) : Stone);
                    break;
                case BuildingType.Watchtower:
                    for (int i = 0; i < 4; i++) k.Box(new Vector3((i % 2 - 0.5f) * 1.6f, 2.5f + s * 0.4f, (i / 2 - 0.5f) * 1.6f), new Vector3(0.25f, 5f + s * 0.8f, 0.25f), Wood);
                    k.Box(new Vector3(0, 5f + s * 0.8f, 0), new Vector3(2.4f, 0.25f, 2.4f), DarkWood);
                    k.Roof(new Vector3(0, 6.2f + s * 0.8f, 0), 2.2f, 2.2f, 1.2f, Thatch);
                    break;
                case BuildingType.Walls:
                    k.Box(new Vector3(0, 1f + s * 0.25f, 0), new Vector3(w * 0.95f, 2f + s * 0.5f, d * 0.5f), s >= 3 ? Stone : Wood);
                    break;
                case BuildingType.Harbor:
                case BuildingType.Shipyard:
                    k.Box(new Vector3(0, 0.5f, 0), new Vector3(w * 0.9f, 0.3f, d * 0.6f), Wood);
                    for (int i = 0; i < 4; i++) k.Box(new Vector3(-w * 0.4f + i * w * 0.27f, 0.2f, d * 0.32f), new Vector3(0.3f, 1.2f, 0.3f), DarkWood);
                    k.Box(new Vector3(0, 0.3f + bh / 2, -d * 0.2f), new Vector3(w * 0.4f, bh, d * 0.3f), Wood);
                    k.Roof(new Vector3(0, 0.3f + bh, -d * 0.2f), w * 0.4f, d * 0.3f, 1.2f, Thatch);
                    if (type == BuildingType.Shipyard) { k.Box(new Vector3(0, 1.4f, d * 0.15f), new Vector3(w * 0.5f, 1.2f, 1.6f), DarkWood); k.Box(new Vector3(0, 3.5f, d * 0.15f), new Vector3(0.2f, 4f, 0.2f), Wood); }
                    break;
                default:
                    // Generic hall: footprint and storeys grow with stage; colour hints the role.
                    var roofCol = def.Role == BuildingRole.Military ? new Color(0.55f, 0.22f, 0.18f)
                                : def.Role == BuildingRole.Medical ? new Color(0.85f, 0.85f, 0.85f)
                                : def.Role == BuildingRole.Research ? new Color(0.25f, 0.35f, 0.55f)
                                : def.Role == BuildingRole.Social ? new Color(0.6f, 0.45f, 0.2f) : Thatch;
                    k.Box(new Vector3(0, 0.3f + bh / 2, 0), new Vector3(w * 0.75f, bh, d * 0.7f), s >= 4 ? Stone : Wood);
                    k.Roof(new Vector3(0, 0.3f + bh, 0), w * 0.75f, d * 0.7f, 1.5f + s * 0.15f, roofCol);
                    if (s >= 3) k.Box(new Vector3(w * 0.3f, 0.3f + bh + 0.8f, d * 0.2f), new Vector3(0.6f, 1.6f, 0.6f), Stone);
                    break;
            }
            return k.Build(def.Key + "_s" + s);
        }

        /// <summary>Scaffolding shown while a building is under construction.</summary>
        public static Mesh Scaffold(BuildingType type)
        {
            var def = BuildingCatalog.Get(type);
            float w = def.Width * IslandBuilder.CellSize, d = def.Depth * IslandBuilder.CellSize;
            var k = new MeshKit();
            for (int i = 0; i < 4; i++)
                k.Box(new Vector3((i % 2 - 0.5f) * w * 0.85f, 2f, (i / 2 - 0.5f) * d * 0.85f), new Vector3(0.18f, 4f, 0.18f), new Color(0.75f, 0.6f, 0.35f));
            k.Box(new Vector3(0, 3.9f, -d * 0.42f), new Vector3(w * 0.9f, 0.15f, 0.15f), new Color(0.75f, 0.6f, 0.35f));
            k.Box(new Vector3(0, 3.9f, d * 0.42f), new Vector3(w * 0.9f, 0.15f, 0.15f), new Color(0.75f, 0.6f, 0.35f));
            k.Box(new Vector3(0, 0.4f, 0), new Vector3(w * 0.5f, 0.5f, d * 0.4f), new Color(0.6f, 0.45f, 0.25f));
            return k.Build(def.Key + "_scaffold");
        }
    }
}
