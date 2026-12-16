using System.Text.Json;
using System.Text.Json.Serialization;
using IslandSurvival.Core;
using IslandSurvival.Core.Buildings;
using IslandSurvival.Core.Combat;
using IslandSurvival.Core.Resources;
using IslandSurvival.Core.Survival;

namespace IslandSurvival.Server.Game;

public sealed class TrainingJob
{
    public TroopClass Class { get; set; }
    public int Tier { get; set; }
    public int Count { get; set; }
    public DateTime StartUtc { get; set; }
    public DateTime EndUtc { get; set; }
}

/// <summary>Everything the server persists for one player.</summary>
public sealed class PlayerState
{
    public Settlement Settlement { get; set; } = null!;
    /// <summary>Ready troops, key "infantry:1".</summary>
    public Dictionary<string, int> Troops { get; set; } = new();
    public Dictionary<string, int> Wounded { get; set; } = new();
    public List<TrainingJob> Training { get; set; } = new();
    public List<HeroInstance> Heroes { get; set; } = new();
    public DateTime ProtectedUntilUtc { get; set; }
    public int PveLevelCleared { get; set; }
    public double WoundedHealCarry { get; set; }

    public static string TroopKey(TroopClass c, int tier) => $"{c.ToString().ToLowerInvariant()}:{tier}";

    public static bool TryParseTroopKey(string key, out TroopClass c, out int tier)
    {
        c = default; tier = 0;
        var p = key.Split(':');
        return p.Length == 2 && Enum.TryParse(p[0], true, out c) && int.TryParse(p[1], out tier) && tier is >= 1 and <= TroopCatalog.MaxTier;
    }

    public int TroopCount(TroopClass c, int tier) => Troops.TryGetValue(TroopKey(c, tier), out var n) ? n : 0;

    public static PlayerState CreateNew(DateTime nowUtc) => new()
    {
        Settlement = Settlement.CreateNew(nowUtc),
        Troops = { [TroopKey(TroopClass.Infantry, 1)] = 40, [TroopKey(TroopClass.Archer, 1)] = 20 },
        Heroes = { new HeroInstance { Key = "yousef" }, new HeroInstance { Key = "hamad" } },
        ProtectedUntilUtc = nowUtc.AddDays(3),
    };

    /// <summary>Settlement + troops power; used for leaderboards and matchmaking.</summary>
    public long Power()
    {
        double p = 0;
        foreach (var b in Settlement.Buildings) p += b.Level * b.Level * 10;
        foreach (var kv in Troops)
            if (TryParseTroopKey(kv.Key, out var c, out var t))
            {
                var st = TroopCatalog.Get(c, t);
                p += kv.Value * (st.Attack + st.Defense + st.Hp / 5) / 10;
            }
        foreach (var h in Heroes) p += (h.Attack + h.Defense + h.Hp / 10) * 2;
        return (long)p;
    }
}

// ------------------------------ persistence DTOs ------------------------------
// Explicit DTOs keep the stored JSON stable even if Core classes are refactored.

internal sealed class StateDto
{
    public int V { get; set; } = 1;
    public List<BuildingDto> Buildings { get; set; } = new();
    public Dictionary<string, long> Resources { get; set; } = new();
    public double[] Carry { get; set; } = Array.Empty<double>();
    public Population Population { get; set; } = new();
    public int NextBuildingId { get; set; }
    public DateTime SimulatedUntilUtc { get; set; }
    public Dictionary<string, int> Troops { get; set; } = new();
    public Dictionary<string, int> Wounded { get; set; } = new();
    public List<TrainingJob> Training { get; set; } = new();
    public List<HeroInstance> Heroes { get; set; } = new();
    public DateTime ProtectedUntilUtc { get; set; }
    public int PveLevelCleared { get; set; }
    public double WoundedHealCarry { get; set; }
}

internal sealed class BuildingDto
{
    public int Id { get; set; }
    public BuildingType Type { get; set; }
    public int Level { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Hp { get; set; }
    public int? TargetLevel { get; set; }
    public DateTime? StartUtc { get; set; }
    public DateTime? EndUtc { get; set; }
    public Dictionary<string, long>? Paid { get; set; }
}

public static class StateSerializer
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
        IgnoreReadOnlyProperties = true,
    };

    public static string Serialize(PlayerState s)
    {
        var st = s.Settlement;
        var dto = new StateDto
        {
            Resources = st.Resources.ToDictionary(),
            Carry = st.Carry,
            Population = st.Population,
            NextBuildingId = st.NextBuildingId,
            SimulatedUntilUtc = st.SimulatedUntilUtc,
            Troops = s.Troops, Wounded = s.Wounded, Training = s.Training, Heroes = s.Heroes,
            ProtectedUntilUtc = s.ProtectedUntilUtc, PveLevelCleared = s.PveLevelCleared, WoundedHealCarry = s.WoundedHealCarry,
        };
        foreach (var b in st.Buildings)
            dto.Buildings.Add(new BuildingDto
            {
                Id = b.Id, Type = b.Type, Level = b.Level, X = b.X, Y = b.Y, Hp = b.Hp,
                TargetLevel = b.Construction?.TargetLevel, StartUtc = b.Construction?.StartUtc, EndUtc = b.Construction?.EndUtc,
                Paid = b.Construction?.Paid.ToDictionary(),
            });
        return JsonSerializer.Serialize(dto, Options);
    }

    public static PlayerState Deserialize(string json)
    {
        var dto = JsonSerializer.Deserialize<StateDto>(json, Options)!;
        var st = new Settlement
        {
            Resources = ResourceBag.FromDictionary(dto.Resources),
            Population = dto.Population,
            NextBuildingId = dto.NextBuildingId,
            SimulatedUntilUtc = DateTime.SpecifyKind(dto.SimulatedUntilUtc, DateTimeKind.Utc),
            Carry = dto.Carry.Length == ResourceInfo.Count ? dto.Carry : new double[ResourceInfo.Count],
        };
        foreach (var b in dto.Buildings)
            st.Buildings.Add(new PlacedBuilding
            {
                Id = b.Id, Type = b.Type, Level = b.Level, X = b.X, Y = b.Y, Hp = b.Hp,
                Construction = b.TargetLevel == null ? null : new Construction
                {
                    TargetLevel = b.TargetLevel.Value,
                    StartUtc = DateTime.SpecifyKind(b.StartUtc!.Value, DateTimeKind.Utc),
                    EndUtc = DateTime.SpecifyKind(b.EndUtc!.Value, DateTimeKind.Utc),
                    Paid = ResourceBag.FromDictionary(b.Paid),
                },
            });
        return new PlayerState
        {
            Settlement = st, Troops = dto.Troops, Wounded = dto.Wounded, Training = dto.Training, Heroes = dto.Heroes,
            ProtectedUntilUtc = DateTime.SpecifyKind(dto.ProtectedUntilUtc, DateTimeKind.Utc),
            PveLevelCleared = dto.PveLevelCleared, WoundedHealCarry = dto.WoundedHealCarry,
        };
    }
}
