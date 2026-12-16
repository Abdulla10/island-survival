// IslandSurvival.Core — shared, engine-independent game rules.
// Used by BOTH the authoritative server (ASP.NET Core) and the Unity client.
// The server is the source of truth; the client only uses these rules for previews and visuals.
// Language level is kept at C# 9 so the same sources compile inside Unity 6.
using System;
using System.Collections.Generic;

namespace IslandSurvival.Core
{
    /// <summary>Error codes are stable strings; the client maps them to Arabic/English text.</summary>
    public static class ErrorCodes
    {
        public const string NotEnoughResources = "not_enough_resources";
        public const string OutOfBounds = "out_of_bounds";
        public const string Overlap = "overlap";
        public const string QueueFull = "build_queue_full";
        public const string MaxCountReached = "max_count_reached";
        public const string Locked = "building_locked";
        public const string MaxLevel = "max_level";
        public const string AlreadyUpgrading = "already_upgrading";
        public const string RequirementNotMet = "requirement_not_met";
        public const string NotFound = "not_found";
        public const string Damaged = "building_damaged";
        public const string NotDamaged = "building_not_damaged";
        public const string InvalidArmy = "invalid_army";
        public const string NotEnoughTroops = "not_enough_troops";
    }

    public sealed class GameResult
    {
        public bool Ok { get; }
        public string Error { get; }
        public string Detail { get; }
        private GameResult(bool ok, string error, string detail) { Ok = ok; Error = error; Detail = detail; }
        public static GameResult Success() => new GameResult(true, null, null);
        public static GameResult Fail(string error, string detail = null) => new GameResult(false, error, detail);
        public override string ToString() => Ok ? "OK" : Error + (Detail != null ? " (" + Detail + ")" : "");
    }

    /// <summary>
    /// Deterministic PRNG (xorshift64*). Same seed => same sequence on server and client,
    /// so a battle replayed on the device matches the server result exactly.
    /// </summary>
    public sealed class DeterministicRandom
    {
        private ulong _state;
        public DeterministicRandom(ulong seed) { _state = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }

        public ulong NextULong()
        {
            _state ^= _state >> 12;
            _state ^= _state << 25;
            _state ^= _state >> 27;
            return _state * 0x2545F4914F6CDD1DUL;
        }

        /// <summary>Uniform double in [0,1).</summary>
        public double NextDouble() => (NextULong() >> 11) * (1.0 / 9007199254740992.0);

        public int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            return minInclusive + (int)(NextULong() % (ulong)(maxExclusive - minInclusive));
        }

        public bool Chance(double probability) => NextDouble() < probability;
    }

    public static class MathUtil
    {
        public static double Clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);
        public static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);
        public static long RoundToNice(double v)
        {
            if (v < 100) return (long)Math.Round(v);
            if (v < 10000) return (long)(Math.Round(v / 10.0) * 10);
            if (v < 1000000) return (long)(Math.Round(v / 100.0) * 100);
            return (long)(Math.Round(v / 1000.0) * 1000);
        }
    }

    internal static class ListUtil
    {
        public static T Find<T>(List<T> list, Predicate<T> match)
        {
            for (int i = 0; i < list.Count; i++) if (match(list[i])) return list[i];
            return default;
        }
    }
}
