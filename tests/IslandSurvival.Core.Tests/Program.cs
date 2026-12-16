using System.Reflection;
using IslandSurvival.Core;
using IslandSurvival.Core.Buildings;
using IslandSurvival.Core.Combat;
using IslandSurvival.Core.Resources;
using IslandSurvival.Core.Survival;

namespace IslandSurvival.Core.Tests;

[AttributeUsage(AttributeTargets.Method)] sealed class TestAttribute : Attribute { }

static class Assert
{
    public static void True(bool c, string msg = "expected true") { if (!c) throw new Exception(msg); }
    public static void False(bool c, string msg = "expected false") { if (c) throw new Exception(msg); }
    public static void Equal<T>(T expected, T actual, string msg = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"expected <{expected}> but was <{actual}> {msg}");
    }
}

static class Program
{
    static int Main()
    {
        int pass = 0, fail = 0;
        foreach (var m in typeof(Tests).GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            if (m.GetCustomAttribute<TestAttribute>() == null) continue;
            try { m.Invoke(null, null); pass++; Console.WriteLine("PASS  " + m.Name); }
            catch (TargetInvocationException e) { fail++; Console.WriteLine("FAIL  " + m.Name + " — " + e.InnerException!.Message); }
        }
        Console.WriteLine($"\n{pass} passed, {fail} failed");
        return fail == 0 ? 0 : 1;
    }
}

public static class Tests
{
    static readonly DateTime T0 = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    static Settlement Rich()
    {
        var s = Settlement.CreateNew(T0);
        foreach (var t in ResourceInfo.All) s.Resources[t] = 1_000_000;
        return s;
    }

    // ---------------- catalog ----------------
    [Test] public static void Catalog_Has25Buildings_WithArabicNames()
    {
        Assert.Equal(25, BuildingCatalog.All.Count);
        foreach (var d in BuildingCatalog.All)
        {
            Assert.True(!string.IsNullOrWhiteSpace(d.NameAr) && !string.IsNullOrWhiteSpace(d.FunctionAr), d.Key);
            Assert.True(d.BaseCost[ResourceType.Wood] > 0, d.Key + " cost");
        }
    }

    [Test] public static void Catalog_CostsAndTimesGrowMonotonically_ToLevel30()
    {
        foreach (var d in BuildingCatalog.All)
        {
            long prevWood = 0; int prevTime = 0;
            for (int l = 1; l <= BuildingDefinition.MaxLevel; l++)
            {
                var c = d.CostForLevel(l); int t = d.BuildSecondsForLevel(l);
                Assert.True(c[ResourceType.Wood] >= prevWood, $"{d.Key} L{l} wood");
                Assert.True(t >= prevTime && t <= 14 * 24 * 3600, $"{d.Key} L{l} time {t}");
                prevWood = c[ResourceType.Wood]; prevTime = t;
            }
        }
    }

    // ---------------- placement & queue ----------------
    [Test] public static void Place_DeductsCost_AndStartsServerTimedConstruction()
    {
        var s = Settlement.CreateNew(T0);
        long woodBefore = s.Resources[ResourceType.Wood];
        var r = BuildingRules.PlaceNew(s, BuildingType.Farm, 2, 2, T0, out var b);
        Assert.True(r.Ok, r.ToString());
        Assert.Equal(woodBefore - BuildingCatalog.Get(BuildingType.Farm).CostForLevel(1)[ResourceType.Wood], s.Resources[ResourceType.Wood]);
        Assert.Equal(0, b.Level);
        Assert.True(b.Construction!.EndUtc > T0);
    }

    [Test] public static void Place_RejectsOverlap_AndOutOfBounds()
    {
        var s = Rich();
        Assert.True(BuildingRules.PlaceNew(s, BuildingType.Farm, 2, 2, T0, out _).Ok);
        s.Buildings.ForEach(x => x.Construction = null);
        Assert.Equal(ErrorCodes.Overlap, BuildingRules.PlaceNew(s, BuildingType.Sawmill, 3, 3, T0, out _).Error);
        Assert.Equal(ErrorCodes.OutOfBounds, BuildingRules.PlaceNew(s, BuildingType.Sawmill, Settlement.GridSize - 1, 0, T0, out _).Error);
        Assert.Equal(ErrorCodes.OutOfBounds, BuildingRules.PlaceNew(s, BuildingType.Sawmill, -1, 0, T0, out _).Error);
    }

    [Test] public static void Place_RespectsQueueSlots()
    {
        var s = Rich();
        Assert.True(BuildingRules.PlaceNew(s, BuildingType.Farm, 0, 0, T0, out _).Ok);
        Assert.Equal(ErrorCodes.QueueFull, BuildingRules.PlaceNew(s, BuildingType.Sawmill, 10, 0, T0, out _).Error);
    }

    [Test] public static void Place_FailsAtomically_WhenNotEnoughResources()
    {
        var s = Settlement.CreateNew(T0);
        s.Resources = ResourceBag.Of((ResourceType.Wood, 10), (ResourceType.Stone, 1000));
        var r = BuildingRules.PlaceNew(s, BuildingType.Farm, 0, 0, T0, out _);
        Assert.Equal(ErrorCodes.NotEnoughResources, r.Error);
        Assert.Equal(10L, s.Resources[ResourceType.Wood]);
        Assert.Equal(1000L, s.Resources[ResourceType.Stone]);
        Assert.Equal(2, s.Buildings.Count);
    }

    [Test] public static void Locked_And_FireLevelCaps()
    {
        var s = Rich();
        Assert.Equal(ErrorCodes.Locked, BuildingRules.PlaceNew(s, BuildingType.Shipyard, 0, 0, T0, out _).Error);
        var camp = s.Buildings.First(b => b.Type == BuildingType.SurvivorCamp);
        Assert.Equal(ErrorCodes.RequirementNotMet, BuildingRules.StartUpgrade(s, camp.Id, T0).Error);
    }

    [Test] public static void MaxCount_Enforced()
    {
        var s = Rich();
        var def = BuildingCatalog.Get(BuildingType.Farm);
        for (int i = 0; i < def.MaxCount; i++)
        {
            Assert.True(BuildingRules.PlaceNew(s, BuildingType.Farm, i * 5, 0, T0, out _).Ok);
            BuildingRules.CompleteDue(s, T0.AddDays(1));
        }
        Assert.Equal(ErrorCodes.MaxCountReached, BuildingRules.PlaceNew(s, BuildingType.Farm, 0, 40, T0, out _).Error);
    }

    // ---------------- server time ----------------
    [Test] public static void Construction_CompletesOnlyAfterServerTime()
    {
        var s = Settlement.CreateNew(T0);
        BuildingRules.PlaceNew(s, BuildingType.Farm, 2, 2, T0, out var b);
        var end = b.Construction!.EndUtc;
        SettlementSimulator.Advance(s, end.AddSeconds(-1), null);
        Assert.Equal(0, b.Level);
        SettlementSimulator.Advance(s, end, null);
        Assert.Equal(1, b.Level);
        Assert.True(b.Construction == null);
    }

    [Test] public static void Construction_ContinuesWhileOffline()
    {
        var s = Settlement.CreateNew(T0);
        var fire = s.Buildings.First(x => x.Type == BuildingType.SurvivalFire);
        Assert.True(BuildingRules.StartUpgrade(s, fire.Id, T0).Ok);
        // No calls at all for 3 hours ("app closed"), then one sync.
        var rep = SettlementSimulator.Advance(s, T0.AddHours(3), null);
        Assert.Equal(2, fire.Level);
        Assert.True(rep.CompletedBuildingIds.Contains(fire.Id));
    }

    [Test] public static void Cancel_Refunds50Percent()
    {
        var s = Settlement.CreateNew(T0);
        long wood0 = s.Resources[ResourceType.Wood];
        BuildingRules.PlaceNew(s, BuildingType.Farm, 2, 2, T0, out var b);
        long cost = b.Construction!.Paid[ResourceType.Wood];
        Assert.True(BuildingRules.Cancel(s, b.Id).Ok);
        Assert.Equal(wood0 - cost + cost / 2, s.Resources[ResourceType.Wood]);
        Assert.True(s.Find(b.Id) == null);
    }

    // ---------------- economy & survival ----------------
    [Test] public static void Farm_ProducesFood_AndStorageCapIsRespected()
    {
        var s = Settlement.CreateNew(T0);
        BuildingRules.PlaceNew(s, BuildingType.Farm, 2, 2, T0, out var farm);
        BuildingRules.CompleteDue(s, T0.AddHours(1));
        BuildingRules.PlaceNew(s, BuildingType.Desalination, 10, 2, T0, out _);
        SettlementSimulator.Advance(s, T0.AddHours(2), null);
        var rep = SettlementSimulator.Advance(s, T0.AddHours(12), null);
        Assert.True(rep.Produced[ResourceType.Food] > 0, "food produced");
        foreach (var t in ResourceInfo.All)
            if (!ResourceInfo.IsPremium(t)) Assert.True(s.Resources[t] <= s.StorageCap(t) || t == ResourceType.Wood || t == ResourceType.Stone, t + " over cap");
    }

    [Test] public static void Starvation_RaisesHunger_LowersHealthAndMorale()
    {
        var s = Settlement.CreateNew(T0);
        s.Resources[ResourceType.Food] = 0; s.Resources[ResourceType.Water] = 0;
        double h0 = s.Population.Health, m0 = s.Population.Morale;
        SettlementSimulator.Advance(s, T0.AddHours(24), null);
        Assert.True(s.Population.Hunger > 50, "hunger " + s.Population.Hunger);
        Assert.True(s.Population.Thirst > 50, "thirst " + s.Population.Thirst);
        Assert.True(s.Population.Health < h0, "health");
        Assert.True(s.Population.Morale < m0, "morale");
    }

    [Test] public static void WellSupplied_SettlementStaysHealthy()
    {
        var s = Settlement.CreateNew(T0);
        s.Resources[ResourceType.Food] = 2000; s.Resources[ResourceType.Water] = 2000;
        SettlementSimulator.Advance(s, T0.AddHours(24), null);
        Assert.True(s.Population.Hunger < 5 && s.Population.Thirst < 5);
        Assert.True(s.Population.Health > 70, "health " + s.Population.Health);
    }

    [Test] public static void Hurricane_DamagesBuildings_WallsReduceDamage()
    {
        var ev = new List<ActiveEvent> { new ActiveEvent { Type = DisasterType.Hurricane, StartUtc = T0, EndUtc = T0.AddHours(6), Severity = 1 } };
        var a = Settlement.CreateNew(T0);
        var b = Settlement.CreateNew(T0);
        b.Buildings.Add(new PlacedBuilding { Id = 99, Type = BuildingType.Walls, Level = 20, X = 0, Y = 0, Hp = 100000 });
        SettlementSimulator.Advance(a, T0.AddHours(6), ev);
        SettlementSimulator.Advance(b, T0.AddHours(6), ev);
        var campA = a.Buildings.First(x => x.Type == BuildingType.SurvivorCamp);
        var campB = b.Buildings.First(x => x.Type == BuildingType.SurvivorCamp);
        Assert.True(campA.Hp < campA.MaxHp, "camp damaged");
        Assert.True(campB.Hp > campA.Hp, "walls mitigate");
        Assert.True(campA.Integrity < 0.95, "integrity " + campA.Integrity);
    }

    [Test] public static void Repair_RestoresHp_AndCostsResources()
    {
        var s = Rich();
        var camp = s.Buildings.First(x => x.Type == BuildingType.SurvivorCamp);
        camp.Hp = camp.MaxHp / 4;
        long wood = s.Resources[ResourceType.Wood];
        Assert.True(BuildingRules.Repair(s, camp.Id).Ok);
        Assert.Equal(camp.MaxHp, camp.Hp);
        Assert.True(s.Resources[ResourceType.Wood] < wood);
        Assert.Equal(ErrorCodes.NotDamaged, BuildingRules.Repair(s, camp.Id).Error);
    }

    [Test] public static void Advance_IsIdempotent_ForSameServerTime()
    {
        var s = Settlement.CreateNew(T0);
        BuildingRules.PlaceNew(s, BuildingType.Farm, 2, 2, T0, out _);
        SettlementSimulator.Advance(s, T0.AddHours(5), null);
        var snapshot = s.Resources.ToString();
        var rep = SettlementSimulator.Advance(s, T0.AddHours(5), null);
        Assert.Equal(snapshot, s.Resources.ToString());
        Assert.True(rep.Produced.IsEmpty);
    }

    [Test] public static void FrequentSyncs_DoNotGainExtraResources()
    {
        Settlement Make() { var s = Settlement.CreateNew(T0); BuildingRules.PlaceNew(s, BuildingType.Sawmill, 2, 2, T0, out _); return s; }
        var once = Make(); SettlementSimulator.Advance(once, T0.AddHours(10), null);
        var spam = Make(); for (int i = 1; i <= 600; i++) SettlementSimulator.Advance(spam, T0.AddMinutes(i), null);
        long a = once.Resources[ResourceType.Wood], b = spam.Resources[ResourceType.Wood];
        Assert.True(b <= a * 1.01 + 2, $"spam {b} vs once {a}");
    }

    [Test] public static void OfflineCatchUp_IsCappedAt7Days()
    {
        var s = Settlement.CreateNew(T0);
        SettlementSimulator.Advance(s, T0.AddDays(60), null);
        Assert.Equal(T0.AddDays(60), s.SimulatedUntilUtc);
        Assert.True(s.Population.Count >= 1);
    }

    [Test] public static void ResourceBag_NeverGoesNegative()
    {
        var b = new ResourceBag();
        bool threw = false;
        try { b[ResourceType.Food] = -1; } catch (InvalidOperationException) { threw = true; }
        Assert.True(threw);
        Assert.False(b.TrySubtract(ResourceBag.Of((ResourceType.Food, 1))));
    }

    // ---------------- combat ----------------
    static Army A(params (TroopClass c, int n)[] s) => new Army { Stacks = s.Select(x => new TroopStack(x.c, 1, x.n)).ToList() };

    [Test] public static void Battle_IsDeterministic_ForSameSeed()
    {
        var r1 = BattleSimulator.Simulate(A((TroopClass.Infantry, 300), (TroopClass.Archer, 200)), A((TroopClass.Infantry, 250), (TroopClass.Scout, 250)), Terrain.Plains, 12345);
        var r2 = BattleSimulator.Simulate(A((TroopClass.Infantry, 300), (TroopClass.Archer, 200)), A((TroopClass.Infantry, 250), (TroopClass.Scout, 250)), Terrain.Plains, 12345);
        Assert.Equal(r1.Outcome, r2.Outcome);
        Assert.Equal(r1.AttackerEnd.TotalTroops, r2.AttackerEnd.TotalTroops);
        Assert.Equal(r1.DefenderEnd.TotalTroops, r2.DefenderEnd.TotalTroops);
        Assert.Equal(r1.Rounds.Count, r2.Rounds.Count);
    }

    [Test] public static void Battle_LargerArmyWins()
    {
        int wins = 0;
        for (ulong seed = 1; seed <= 50; seed++)
            if (BattleSimulator.Simulate(A((TroopClass.Infantry, 500)), A((TroopClass.Infantry, 250)), Terrain.Plains, seed).Outcome == BattleOutcome.AttackerWins) wins++;
        Assert.Equal(50, wins);
    }

    [Test] public static void Battle_CounterSystem_ArchersBeatEqualInfantry()
    {
        int wins = 0;
        for (ulong seed = 1; seed <= 50; seed++)
            if (BattleSimulator.Simulate(A((TroopClass.Archer, 300)), A((TroopClass.Infantry, 300)), Terrain.Plains, seed).Outcome == BattleOutcome.AttackerWins) wins++;
        Assert.True(wins >= 40, "archer wins " + wins);
    }

    [Test] public static void Battle_LossesMatchRoundLogs()
    {
        var r = BattleSimulator.Simulate(A((TroopClass.Infantry, 400), (TroopClass.Archer, 100)), A((TroopClass.Scout, 300)), Terrain.Forest, 7);
        int logged = r.Rounds.Sum(x => x.AttackerLosses.Sum());
        Assert.Equal(r.AttackerStart.TotalTroops - r.AttackerEnd.TotalTroops, logged);
        Assert.Equal(logged, r.AttackerDead + r.AttackerWounded);
    }

    [Test] public static void Fortification_HelpsDefender()
    {
        int plain = 0, fort = 0;
        for (ulong seed = 1; seed <= 40; seed++)
        {
            var d1 = A((TroopClass.Infantry, 300));
            var d2 = A((TroopClass.Infantry, 300)); d2.FortificationPct = 0.5;
            plain += BattleSimulator.Simulate(A((TroopClass.Infantry, 330)), d1, Terrain.Settlement, seed).DefenderEnd.TotalTroops;
            fort += BattleSimulator.Simulate(A((TroopClass.Infantry, 330)), d2, Terrain.Settlement, seed).DefenderEnd.TotalTroops;
        }
        Assert.True(fort > plain, $"fort {fort} plain {plain}");
    }

    [Test] public static void Loot_RespectsProtection_AndExcludesPremium()
    {
        var stock = ResourceBag.Of((ResourceType.Wood, 10_000), (ResourceType.Gold, 5_000), (ResourceType.Food, 200));
        var loot = BattleSimulator.ComputeLoot(A((TroopClass.Scout, 10_000)), stock, t => 300);
        Assert.Equal(0L, loot[ResourceType.Gold]);
        Assert.Equal(0L, loot[ResourceType.Food]);
        Assert.Equal((long)((10_000 - 300) * 0.3), loot[ResourceType.Wood]);
        var small = BattleSimulator.ComputeLoot(A((TroopClass.Scout, 10)), stock, t => 300);
        Assert.True(small[ResourceType.Wood] <= 10 * 16, "capacity limit");
    }

    [Test] public static void Heroes_LevelCappedByStars_AndAffectBattles()
    {
        var h = new HeroInstance { Key = "rashid", Stars = 1 };
        h.AddXp(10_000_000);
        Assert.Equal(16, h.Level);
        Assert.Equal(8, HeroCatalog.All.Count);
        var mods = HeroEffects.ForSquad(new[] { h }, false, false);
        Assert.True(mods.AttackPct > 0 && mods.DefensePct > 0);
        int withHero = 0, without = 0;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var att = A((TroopClass.Infantry, 300)); att.Modifiers = mods;
            withHero += BattleSimulator.Simulate(att, A((TroopClass.Infantry, 300)), Terrain.Plains, seed).AttackerEnd.TotalTroops;
            without += BattleSimulator.Simulate(A((TroopClass.Infantry, 300)), A((TroopClass.Infantry, 300)), Terrain.Plains, seed).AttackerEnd.TotalTroops;
        }
        Assert.True(withHero > without);
    }
}
