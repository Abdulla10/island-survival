using System;
using System.Collections.Generic;
using IslandSurvival.Client.Game;
using IslandSurvival.Core.Buildings;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace IslandSurvival.Client.World
{
    /// <summary>
    /// Renders the server's settlement state: one object per building (model swaps by visual stage,
    /// scaffolding during construction, darkened when damaged), plus a placement ghost for new buildings.
    /// </summary>
    public sealed class SettlementView : MonoBehaviour
    {
        private sealed class Entry { public GameObject Go; public string Key; public int Stage; public bool Building; public int Hp, MaxHp; public BuildingType Type; }

        public Material BuildingMaterial;
        public IslandBuilder Island;
        public GameSession Session;
        public event Action<int> BuildingSelected;

        private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>();
        private readonly Dictionary<string, Mesh> _meshCache = new Dictionary<string, Mesh>();
        private GameObject _ghost, _selection;
        public BuildingType? GhostType { get; private set; }
        public Vector2Int GhostCell { get; private set; }

        public void Sync(JObject state)
        {
            var seen = new HashSet<int>();
            foreach (var b in state["buildings"])
            {
                int id = b.Value<int>("id");
                seen.Add(id);
                if (!BuildingCatalog.TryGet(b.Value<string>("type"), out var def)) continue;
                int stage = b.Value<int>("visualStage");
                bool constructing = b["construction"] != null && b["construction"].Type != JTokenType.Null;
                int level = b.Value<int>("level");
                int hp = b.Value<int>("hp"), maxHp = b.Value<int>("maxHp");
                string key = def.Key + ":" + (level == 0 && constructing ? "scaffold" : stage.ToString());

                if (!_entries.TryGetValue(id, out var e))
                {
                    e = new Entry { Go = new GameObject("Building_" + id), Type = def.Type };
                    e.Go.transform.SetParent(transform, false);
                    e.Go.AddComponent<MeshFilter>();
                    var mr = e.Go.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = BuildingMaterial;
                    e.Go.AddComponent<BoxCollider>();
                    e.Go.AddComponent<BuildingTag>().Id = id;
                    _entries[id] = e;
                    e.Go.transform.localScale = new Vector3(1, 0.05f, 1);
                    e.Go.AddComponent<PopIn>();
                }
                if (e.Key != key)
                {
                    var mesh = GetMesh(key, def.Type, stage, level == 0 && constructing);
                    e.Go.GetComponent<MeshFilter>().sharedMesh = mesh;
                    var col = e.Go.GetComponent<BoxCollider>();
                    col.center = mesh.bounds.center; col.size = mesh.bounds.size;
                    e.Key = key;
                }
                float cx = b.Value<int>("x") + def.Width * 0.5f, cy = b.Value<int>("y") + def.Depth * 0.5f;
                e.Go.transform.position = IslandBuilder.GridToWorld(cx, cy, Island.PlateauHeight);
                e.Building = constructing; e.Hp = hp; e.MaxHp = maxHp;
                var block = new MaterialPropertyBlock();
                float integrity = maxHp > 0 ? Mathf.Clamp01((float)hp / maxHp) : 1;
                block.SetColor("_Tint", Color.Lerp(new Color(0.45f, 0.4f, 0.38f), Color.white, integrity));
                e.Go.GetComponent<MeshRenderer>().SetPropertyBlock(block);
            }
            var remove = new List<int>();
            foreach (var kv in _entries) if (!seen.Contains(kv.Key)) remove.Add(kv.Key);
            foreach (var id in remove) { Destroy(_entries[id].Go); _entries.Remove(id); }
        }

        private Mesh GetMesh(string key, BuildingType type, int stage, bool scaffold)
        {
            if (!_meshCache.TryGetValue(key, out var m))
                _meshCache[key] = m = scaffold ? BuildingVisuals.Scaffold(type) : BuildingVisuals.Create(type, stage);
            return m;
        }

        public bool TrySelect(Camera cam, Vector2 screen)
        {
            if (GhostType.HasValue) return false;
            var ray = cam.ScreenPointToRay(screen);
            if (Physics.Raycast(ray, out var hit, 2000f) && hit.collider.GetComponent<BuildingTag>() is BuildingTag tag)
            {
                Highlight(tag.Id);
                BuildingSelected?.Invoke(tag.Id);
                return true;
            }
            Highlight(-1);
            BuildingSelected?.Invoke(-1);
            return false;
        }

        public Vector3? PositionOf(int id) => _entries.TryGetValue(id, out var e) ? e.Go.transform.position : (Vector3?)null;

        private void Highlight(int id)
        {
            if (_selection == null)
            {
                _selection = new GameObject("Selection");
                var k = new MeshKit();
                k.Box(Vector3.zero, new Vector3(1, 0.06f, 1), new Color(1f, 0.85f, 0.3f));
                _selection.AddComponent<MeshFilter>().sharedMesh = k.Build("selection");
                _selection.AddComponent<MeshRenderer>().sharedMaterial = BuildingMaterial;
            }
            if (id < 0 || !_entries.TryGetValue(id, out var e)) { _selection.SetActive(false); return; }
            var def = BuildingCatalog.Get(e.Type);
            _selection.SetActive(true);
            _selection.transform.position = e.Go.transform.position + Vector3.up * 0.05f;
            _selection.transform.localScale = new Vector3(def.Width * IslandBuilder.CellSize + 0.6f, 1, def.Depth * IslandBuilder.CellSize + 0.6f);
        }

        // ---------------- placement ----------------
        public void BeginPlacement(BuildingType type, Vector3 around)
        {
            CancelPlacement();
            GhostType = type;
            _ghost = new GameObject("Ghost");
            _ghost.AddComponent<MeshFilter>().sharedMesh = BuildingVisuals.Create(type, 1);
            _ghost.AddComponent<MeshRenderer>().sharedMaterial = BuildingMaterial;
            MoveGhost(around);
        }

        public void MoveGhost(Vector3 world)
        {
            if (!GhostType.HasValue) return;
            var def = BuildingCatalog.Get(GhostType.Value);
            int gx = Mathf.RoundToInt((world.x - IslandBuilder.GridOrigin) / IslandBuilder.CellSize - def.Width * 0.5f);
            int gy = Mathf.RoundToInt((world.z - IslandBuilder.GridOrigin) / IslandBuilder.CellSize - def.Depth * 0.5f);
            gx = Mathf.Clamp(gx, 0, Settlement.GridSize - def.Width);
            gy = Mathf.Clamp(gy, 0, Settlement.GridSize - def.Depth);
            GhostCell = new Vector2Int(gx, gy);
            _ghost.transform.position = IslandBuilder.GridToWorld(gx + def.Width * 0.5f, gy + def.Depth * 0.5f, Island.PlateauHeight);
            bool free = IsFree(gx, gy, def);
            var block = new MaterialPropertyBlock();
            block.SetColor("_Tint", free ? new Color(0.6f, 1.2f, 0.6f) : new Color(1.4f, 0.4f, 0.4f));
            _ghost.GetComponent<MeshRenderer>().SetPropertyBlock(block);
        }

        /// <summary>Client-side preview only; the server re-checks everything.</summary>
        private bool IsFree(int gx, int gy, BuildingDefinition def)
        {
            foreach (var e in _entries.Values)
            {
                var d = BuildingCatalog.Get(e.Type);
                var p = e.Go.transform.position;
                float ex = (p.x - IslandBuilder.GridOrigin) / IslandBuilder.CellSize - d.Width * 0.5f;
                float ey = (p.z - IslandBuilder.GridOrigin) / IslandBuilder.CellSize - d.Depth * 0.5f;
                if (gx < ex + d.Width - 0.01f && gx + def.Width > ex + 0.01f && gy < ey + d.Depth - 0.01f && gy + def.Depth > ey + 0.01f) return false;
            }
            return true;
        }

        public void CancelPlacement()
        {
            if (_ghost != null) Destroy(_ghost);
            _ghost = null; GhostType = null;
        }
    }

    public sealed class BuildingTag : MonoBehaviour { public int Id; }

    /// <summary>Small "pop" animation when a building appears.</summary>
    public sealed class PopIn : MonoBehaviour
    {
        private float _t;
        private void Update()
        {
            _t += Time.deltaTime * 2.2f;
            float s = _t >= 1 ? 1 : 1 + Mathf.Sin(_t * Mathf.PI) * 0.15f * (1 - _t);
            transform.localScale = new Vector3(1, Mathf.Min(1, _t) * s, 1);
            if (_t >= 1) { transform.localScale = Vector3.one; Destroy(this); }
        }
    }
}
