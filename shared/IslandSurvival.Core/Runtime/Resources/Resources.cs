using System;
using System.Collections.Generic;
using System.Text;

namespace IslandSurvival.Core.Resources
{
    public enum ResourceType
    {
        Wood = 0,
        Stone = 1,
        Food = 2,
        Water = 3,
        Iron = 4,
        Fuel = 5,
        Medicine = 6,
        Gold = 7,
        Crystal = 8,
    }

    public static class ResourceInfo
    {
        public const int Count = 9;

        public static readonly ResourceType[] All =
        {
            ResourceType.Wood, ResourceType.Stone, ResourceType.Food, ResourceType.Water, ResourceType.Iron,
            ResourceType.Fuel, ResourceType.Medicine, ResourceType.Gold, ResourceType.Crystal,
        };

        public static string Key(ResourceType t)
        {
            switch (t)
            {
                case ResourceType.Wood: return "wood";
                case ResourceType.Stone: return "stone";
                case ResourceType.Food: return "food";
                case ResourceType.Water: return "water";
                case ResourceType.Iron: return "iron";
                case ResourceType.Fuel: return "fuel";
                case ResourceType.Medicine: return "medicine";
                case ResourceType.Gold: return "gold";
                case ResourceType.Crystal: return "crystal";
                default: throw new ArgumentOutOfRangeException(nameof(t));
            }
        }

        public static string NameAr(ResourceType t)
        {
            switch (t)
            {
                case ResourceType.Wood: return "الأخشاب";
                case ResourceType.Stone: return "الحجارة";
                case ResourceType.Food: return "الطعام";
                case ResourceType.Water: return "المياه";
                case ResourceType.Iron: return "الحديد";
                case ResourceType.Fuel: return "الوقود";
                case ResourceType.Medicine: return "الأدوية";
                case ResourceType.Gold: return "الذهب";
                case ResourceType.Crystal: return "البلورات النادرة";
                default: throw new ArgumentOutOfRangeException(nameof(t));
            }
        }

        public static bool TryParse(string key, out ResourceType type)
        {
            foreach (var t in All)
                if (string.Equals(Key(t), key, StringComparison.OrdinalIgnoreCase)) { type = t; return true; }
            type = default;
            return false;
        }

        /// <summary>Premium currencies are never produced passively, never stealable, and never capped by storage.</summary>
        public static bool IsPremium(ResourceType t) => t == ResourceType.Gold || t == ResourceType.Crystal;
    }

    /// <summary>
    /// A fixed-size bag of resource amounts. All amounts are non-negative whole numbers;
    /// any operation that would go negative is rejected (prevents balance manipulation).
    /// </summary>
    public sealed class ResourceBag
    {
        private readonly long[] _a = new long[ResourceInfo.Count];

        public ResourceBag() { }

        public long this[ResourceType t]
        {
            get => _a[(int)t];
            set
            {
                if (value < 0) throw new InvalidOperationException("Resource amount cannot be negative: " + t);
                _a[(int)t] = value;
            }
        }

        public static ResourceBag Of(params (ResourceType type, long amount)[] items)
        {
            var b = new ResourceBag();
            foreach (var (type, amount) in items) b[type] += amount;
            return b;
        }

        public ResourceBag Clone()
        {
            var b = new ResourceBag();
            Array.Copy(_a, b._a, _a.Length);
            return b;
        }

        public bool IsEmpty
        {
            get { for (int i = 0; i < _a.Length; i++) if (_a[i] != 0) return false; return true; }
        }

        public bool CanAfford(ResourceBag cost)
        {
            for (int i = 0; i < _a.Length; i++) if (_a[i] < cost._a[i]) return false;
            return true;
        }

        /// <summary>Returns the missing amount per resource (empty if affordable).</summary>
        public ResourceBag Missing(ResourceBag cost)
        {
            var m = new ResourceBag();
            for (int i = 0; i < _a.Length; i++) if (_a[i] < cost._a[i]) m._a[i] = cost._a[i] - _a[i];
            return m;
        }

        public void Add(ResourceBag other)
        {
            for (int i = 0; i < _a.Length; i++) _a[i] = checked(_a[i] + other._a[i]);
        }

        /// <summary>Atomic subtract: either the whole cost is removed or nothing changes.</summary>
        public bool TrySubtract(ResourceBag cost)
        {
            if (!CanAfford(cost)) return false;
            for (int i = 0; i < _a.Length; i++) _a[i] -= cost._a[i];
            return true;
        }

        public ResourceBag Scaled(double factor)
        {
            var b = new ResourceBag();
            for (int i = 0; i < _a.Length; i++) b._a[i] = (long)Math.Floor(_a[i] * factor);
            return b;
        }

        public IEnumerable<(ResourceType type, long amount)> NonZero()
        {
            for (int i = 0; i < _a.Length; i++)
                if (_a[i] != 0) yield return ((ResourceType)i, _a[i]);
        }

        public Dictionary<string, long> ToDictionary()
        {
            var d = new Dictionary<string, long>();
            foreach (var t in ResourceInfo.All) d[ResourceInfo.Key(t)] = _a[(int)t];
            return d;
        }

        public static ResourceBag FromDictionary(IDictionary<string, long> d)
        {
            var b = new ResourceBag();
            if (d == null) return b;
            foreach (var kv in d)
                if (ResourceInfo.TryParse(kv.Key, out var t)) b[t] = kv.Value;
            return b;
        }

        public override string ToString()
        {
            var sb = new StringBuilder();
            foreach (var (t, a) in NonZero()) { if (sb.Length > 0) sb.Append(", "); sb.Append(ResourceInfo.Key(t)).Append('=').Append(a); }
            return sb.Length == 0 ? "{}" : sb.ToString();
        }
    }
}
