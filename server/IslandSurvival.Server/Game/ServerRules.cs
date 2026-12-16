using IslandSurvival.Core;
using IslandSurvival.Core.Buildings;
using IslandSurvival.Core.Combat;
using IslandSurvival.Core.Resources;
using IslandSurvival.Core.Survival;

namespace IslandSurvival.Server.Game;

/// <summary>Server-only rules layered on top of Core: troop training, wounded recovery, PvE camps, PvP raids.</summary>
public static class ServerRules
{
    public const int MaxTrainBatch = 1000;

    public static BuildingType CampFor(TroopClass c) => c switch
    {
        TroopClass.Infantry => BuildingType.InfantryCamp,
        TroopClass.Archer => BuildingType.ArcherCamp,
        _ => BuildingType.ScoutCamp,
    };

    /// <summary>Tier T needs its camp at level 3(T-1)+1 (tier 10 at level 28).</summary>
    public static int CampLevelForTier(int tier) => 3 * (tier - 1) + 1;

    /// <summary>Brings the whole player state up to server time: settlement simulation, finished training, healed wounded.</summary>
    public static SimulationReport Advance(PlayerState p, DateTime nowUtc, IList<ActiveEvent>? events)
    {
        var from = p.Settlement.SimulatedUntilUtc;
        var report = SettlementSimulator.Advance(p.Settlement, nowUtc, events);

        foreach (var job in p.Training.Where(j => j.EndUtc <= nowUtc).ToList())
        {
            var key = PlayerState.TroopKey(job.Class, job.Tier);
            p.Troops[key] = p.TroopCount(job.Class, job.Tier) + job.Count;
            p.Training.Remove(job);
        }

        // Hospitals return wounded troops to service: 10 per hospital level per hour.
        double hours = Math.Max(0, (nowUtc - from).TotalHours);
        int hospital = p.Settlement.Buildings.Where(b => b.Type == BuildingType.Hospital).Sum(b => b.Level);
        if (hospital > 0 && hours > 0 && p.Wounded.Count > 0)
        {
            double capacity = hospital * 10 * hours + p.WoundedHealCarry;
            int heal = (int)Math.Floor(capacity);
            p.WoundedHealCarry = capacity - heal;
            foreach (var key in p.Wounded.Keys.ToList())
            {
                if (heal <= 0) break;
                int n = Math.Min(heal, p.Wounded[key]);
                p.Wounded[key] -= n; heal -= n;
                p.Troops[key] = (p.Troops.TryGetValue(key, out var r) ? r : 0) + n;
                if (p.Wounded[key] == 0) p.Wounded.Remove(key);
            }
            if (p.Wounded.Count == 0) p.WoundedHealCarry = 0;
        }
        return report;
    }

    public static GameResult Train(PlayerState p, TroopClass c, int tier, int count, DateTime nowUtc)
    {
        if (count < 1 || count > MaxTrainBatch || tier < 1 || tier > TroopCatalog.MaxTier) return GameResult.Fail(ErrorCodes.InvalidArmy);
        var camp = CampFor(c);
        int campLevel = p.Settlement.HighestLevel(camp);
        if (campLevel < CampLevelForTier(tier)) return GameResult.Fail(ErrorCodes.RequirementNotMet, BuildingCatalog.Get(camp).Key + ">=" + CampLevelForTier(tier));
        if (p.Training.Any(j => j.Class == c)) return GameResult.Fail(ErrorCodes.QueueFull);

        var st = TroopCatalog.Get(c, tier);
        var cost = new ResourceBag();
        foreach (var (t, a) in st.TrainCost.NonZero()) cost[t] = a * count;
        if (!p.Settlement.Resources.TrySubtract(cost))
            return GameResult.Fail(ErrorCodes.NotEnoughResources, p.Settlement.Resources.Missing(cost).ToString());

        double speed = 1 - Math.Min(0.5, campLevel * 0.015);
        // Batch training is parallel-ish: time grows with sqrt(count).
        int seconds = Math.Max(5, (int)(st.TrainSeconds * Math.Sqrt(count) * 4 * speed));
        p.Training.Add(new TrainingJob { Class = c, Tier = tier, Count = count, StartUtc = nowUtc, EndUtc = nowUtc.AddSeconds(seconds) });
        return GameResult.Success();
    }

    /// <summary>Builds an army from requested troop counts, checking the player owns them.</summary>
    public static GameResult TakeArmy(PlayerState p, IDictionary<string, int> request, out Army army)
    {
        army = new Army();
        if (request == null || request.Count == 0) return GameResult.Fail(ErrorCodes.InvalidArmy);
        foreach (var kv in request)
        {
            if (!PlayerState.TryParseTroopKey(kv.Key, out var c, out var t) || kv.Value <= 0) return GameResult.Fail(ErrorCodes.InvalidArmy, kv.Key);
            if (p.TroopCount(c, t) < kv.Value) return GameResult.Fail(ErrorCodes.NotEnoughTroops, kv.Key);
            army.Stacks.Add(new TroopStack(c, t, kv.Value));
        }
        return GameResult.Success();
    }

    public static List<HeroInstance> ResolveSquad(PlayerState p, IEnumerable<string>? keys)
    {
        var list = new List<HeroInstance>();
        if (keys == null) return list;
        foreach (var k in keys.Distinct().Take(HeroEffects.MaxSquadSize))
        {
            var h = p.Heroes.FirstOrDefault(x => x.Key == k);
            if (h != null) list.Add(h);
        }
        return list;
    }

    /// <summary>Applies battle losses to the owner's troop pool (dead removed, wounded moved to hospital).</summary>
    public static void ApplyLosses(PlayerState p, Army start, Army end, double woundedShare)
    {
        for (int i = 0; i < start.Stacks.Count; i++)
        {
            var s = start.Stacks[i]; var e = end.Stacks[i];
            int lost = s.Count - e.Count;
            if (lost <= 0) continue;
            var key = PlayerState.TroopKey(s.Class, s.Tier);
            p.Troops[key] = Math.Max(0, p.TroopCount(s.Class, s.Tier) - lost);
            if (p.Troops[key] == 0) p.Troops.Remove(key);
            int wounded = (int)(lost * woundedShare);
            if (wounded > 0) p.Wounded[key] = (p.Wounded.TryGetValue(key, out var w) ? w : 0) + wounded;
        }
    }

    // ------------------------------ PvE ------------------------------

    /// <summary>Wild beast camp of a given level (1..60). Fully determined by the level — no hidden randomness.</summary>
    public static Army BeastCamp(int level)
    {
        int tier = Math.Clamp((level + 2) / 3, 1, TroopCatalog.MaxTier);
        int count = (int)(30 * Math.Pow(level, 1.35));
        return new Army
        {
            Stacks =
            {
                new TroopStack(TroopClass.Infantry, tier, count / 2),
                new TroopStack(TroopClass.Scout, tier, count - count / 2),
            },
        };
    }

    public static ResourceBag BeastReward(int level)
    {
        double g = Math.Pow(level, 1.5);
        return ResourceBag.Of(
            (ResourceType.Food, (long)(120 * g)), (ResourceType.Wood, (long)(100 * g)),
            (ResourceType.Stone, (long)(60 * g)), (ResourceType.Iron, level >= 3 ? (long)(15 * g) : 0),
            (ResourceType.Medicine, level >= 5 ? (long)(3 * g) : 0));
    }

    public static long HeroXpFor(int level) => 80L * level * level;

    /// <summary>Adds loot respecting storage caps; returns what actually fit.</summary>
    public static ResourceBag Deposit(Settlement s, ResourceBag loot)
    {
        var added = new ResourceBag();
        foreach (var (t, a) in loot.NonZero())
        {
            long room = Math.Max(0, s.StorageCap(t) - s.Resources[t]);
            long add = Math.Min(room, a);
            s.Resources[t] += add; added[t] = add;
        }
        return added;
    }

    public static double Fortification(Settlement s) =>
        Math.Min(0.6, s.HighestLevel(BuildingType.Walls) * 0.015 + s.HighestLevel(BuildingType.Watchtower) * 0.005);

    public static Army DefendingArmy(PlayerState p)
    {
        var a = new Army { FortificationPct = Fortification(p.Settlement) };
        foreach (var kv in p.Troops)
            if (kv.Value > 0 && PlayerState.TryParseTroopKey(kv.Key, out var c, out var t))
                a.Stacks.Add(new TroopStack(c, t, kv.Value));
        // Defensive squad = strongest 3 heroes.
        var squad = p.Heroes.OrderByDescending(h => h.Attack + h.Defense).Take(HeroEffects.MaxSquadSize).ToList();
        a.Modifiers = HeroEffects.ForSquad(squad, defendingSettlement: true, naval: false);
        return a;
    }
}
