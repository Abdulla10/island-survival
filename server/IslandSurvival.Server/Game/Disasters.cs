using System.Security.Cryptography;
using System.Text;
using IslandSurvival.Core;
using IslandSurvival.Core.Buildings;
using IslandSurvival.Core.Survival;

namespace IslandSurvival.Server.Game;

/// <summary>
/// Server-side disaster schedule. Each player's island gets disasters derived from a server secret,
/// the player id and the day — so the schedule is stable, cannot be predicted by the client,
/// and is identical every time the state is recomputed.
/// Watchtowers reveal upcoming disasters in advance so the player can prepare.
/// </summary>
public sealed class DisasterScheduler(IConfiguration config)
{
    private readonly byte[] _secret = Encoding.UTF8.GetBytes(config["Game:DisasterSecret"] ?? throw new InvalidOperationException("Game:DisasterSecret is not configured"));
    private static readonly DateTime Epoch = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public List<ActiveEvent> EventsBetween(Guid playerId, DateTime fromUtc, DateTime toUtc, int fireLevel)
    {
        var list = new List<ActiveEvent>();
        if (fireLevel < 2) return list; // new players get a calm start
        int d0 = (int)Math.Floor((fromUtc - Epoch).TotalDays) - 1;
        int d1 = (int)Math.Floor((toUtc - Epoch).TotalDays) + 1;
        for (int d = d0; d <= d1; d++)
        {
            var e = ForDay(playerId, d, fireLevel);
            if (e != null && e.EndUtc > fromUtc && e.StartUtc < toUtc) list.Add(e);
        }
        return list;
    }

    private ActiveEvent? ForDay(Guid playerId, int day, int fireLevel)
    {
        var h = HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes(playerId.ToString("N") + ":" + day));
        var rng = new DeterministicRandom(BitConverter.ToUInt64(h, 0));
        if (!rng.Chance(0.45)) return null;
        var type = (DisasterType)rng.NextInt(0, 8);
        var start = Epoch.AddDays(day).AddHours(rng.NextInt(0, 22)).AddMinutes(rng.NextInt(0, 60));
        double hours = 1.5 + rng.NextDouble() * 4.5;
        double sev = Math.Min(1.0, 0.25 + rng.NextDouble() * 0.35 + fireLevel * 0.015);
        return new ActiveEvent { Type = type, StartUtc = start, EndUtc = start.AddHours(hours), Severity = Math.Round(sev, 3) };
    }

    /// <summary>Warning window granted by the watchtower (hours).</summary>
    public static double WarningHours(Settlement s)
    {
        int tower = s.HighestLevel(BuildingType.Watchtower);
        return tower <= 0 ? 0 : 2 + tower * 0.8;
    }
}
