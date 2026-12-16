using System;
using System.Collections.Generic;
using IslandSurvival.Core.Resources;
using IslandSurvival.Core.Survival;

namespace IslandSurvival.Core.Buildings
{
    public sealed class Construction
    {
        public int TargetLevel { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        /// <summary>Resources paid; used to refund on cancel.</summary>
        public ResourceBag Paid { get; set; } = new ResourceBag();
    }

    public sealed class PlacedBuilding
    {
        public int Id { get; set; }
        public BuildingType Type { get; set; }
        /// <summary>Completed level (0 while the first construction is running).</summary>
        public int Level { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Hp { get; set; }
        public Construction Construction { get; set; }

        public BuildingDefinition Def => BuildingCatalog.Get(Type);
        public bool IsUnderConstruction => Construction != null;
        public bool IsOperational => Level > 0;
        public int MaxHp => Def.MaxHp(Level);
        public double Integrity => Level <= 0 ? 0 : Math.Max(0, Math.Min(1, (double)Hp / MaxHp));

        public bool Overlaps(int x, int y, int w, int d) =>
            x < X + Def.Width && x + w > X && y < Y + Def.Depth && y + d > Y;
    }

    /// <summary>The full simulated state of one player's island settlement.</summary>
    public sealed class Settlement
    {
        public const int GridSize = 48;

        public List<PlacedBuilding> Buildings { get; } = new List<PlacedBuilding>();
        public ResourceBag Resources { get; set; } = new ResourceBag();
        public Population Population { get; set; } = new Population();
        public int NextBuildingId { get; set; } = 1;
        /// <summary>Server time up to which the economy/survival simulation has been applied.</summary>
        public DateTime SimulatedUntilUtc { get; set; }
        /// <summary>Fractional production carried between ticks so nothing is lost to rounding.</summary>
        public double[] Carry { get; set; } = new double[ResourceInfo.Count];

        public PlacedBuilding Find(int id) => ListUtil.Find(Buildings, b => b.Id == id);

        public int HighestLevel(BuildingType t)
        {
            int best = 0;
            foreach (var b in Buildings) if (b.Type == t && b.Level > best) best = b.Level;
            return best;
        }

        public int Count(BuildingType t)
        {
            int n = 0;
            foreach (var b in Buildings) if (b.Type == t) n++;
            return n;
        }

        public int FireLevel => HighestLevel(BuildingType.SurvivalFire);

        public int ActiveConstructions
        {
            get { int n = 0; foreach (var b in Buildings) if (b.IsUnderConstruction) n++; return n; }
        }

        public int HousingCapacity
        {
            get { int n = 0; foreach (var b in Buildings) n += b.Def.Housing(b.Level); return n; }
        }

        /// <summary>Per-resource storage cap. Premium currencies are uncapped.</summary>
        public long StorageCap(ResourceType t)
        {
            if (ResourceInfo.IsPremium(t)) return long.MaxValue;
            long cap = 0;
            foreach (var b in Buildings)
                if (b.Type == BuildingType.Warehouse || b.Type == BuildingType.SurvivalFire)
                    cap += b.Def.StorageCapacity(b.Level);
            if (t == ResourceType.Medicine || t == ResourceType.Fuel || t == ResourceType.Iron) cap /= 4;
            return Math.Max(cap, 500);
        }

        /// <summary>Amount of each resource protected from raids (warehouse protection).</summary>
        public long ProtectedAmount(ResourceType t)
        {
            long p = 300;
            foreach (var b in Buildings)
                if (b.Type == BuildingType.Warehouse) p += (long)(b.Def.StorageCapacity(b.Level) * 0.2);
            return p;
        }

        /// <summary>Creates a brand-new settlement exactly as a new player receives it.</summary>
        public static Settlement CreateNew(DateTime nowUtc)
        {
            var s = new Settlement { SimulatedUntilUtc = nowUtc };
            int c = GridSize / 2 - 2;
            s.Buildings.Add(new PlacedBuilding { Id = s.NextBuildingId++, Type = BuildingType.SurvivalFire, Level = 1, X = c, Y = c, Hp = BuildingCatalog.Get(BuildingType.SurvivalFire).MaxHp(1) });
            s.Buildings.Add(new PlacedBuilding { Id = s.NextBuildingId++, Type = BuildingType.SurvivorCamp, Level = 1, X = c - 5, Y = c, Hp = BuildingCatalog.Get(BuildingType.SurvivorCamp).MaxHp(1) });
            s.Resources = ResourceBag.Of(
                (ResourceType.Wood, 600), (ResourceType.Stone, 300), (ResourceType.Food, 400),
                (ResourceType.Water, 400), (ResourceType.Gold, 50));
            s.Population = Population.Initial(6);
            return s;
        }
    }

    public sealed class BuildPreview
    {
        public ResourceBag Cost { get; set; }
        public int Seconds { get; set; }
        public int TargetLevel { get; set; }
    }

    /// <summary>
    /// Authoritative building rules. Every method takes the server's clock as a parameter;
    /// the device clock is never trusted.
    /// </summary>
    public static class BuildingRules
    {
        public static int BuildQueueSlots(Settlement s)
        {
            int cc = s.HighestLevel(BuildingType.CommandCenter);
            return 1 + (cc >= 1 ? 1 : 0) + (cc >= 15 ? 1 : 0);
        }

        /// <summary>Research center level reduces build time (max 30%).</summary>
        public static double BuildSpeedMultiplier(Settlement s)
        {
            int rc = s.HighestLevel(BuildingType.ResearchCenter);
            return 1.0 - Math.Min(0.30, rc * 0.01);
        }

        public static BuildPreview Preview(Settlement s, BuildingType type, int targetLevel)
        {
            var def = BuildingCatalog.Get(type);
            return new BuildPreview
            {
                TargetLevel = targetLevel,
                Cost = def.CostForLevel(targetLevel),
                Seconds = Math.Max(1, (int)Math.Ceiling(def.BuildSecondsForLevel(targetLevel) * BuildSpeedMultiplier(s))),
            };
        }

        public static GameResult CheckRequirements(Settlement s, BuildingType type, int targetLevel)
        {
            var def = BuildingCatalog.Get(type);
            if (targetLevel > BuildingDefinition.MaxLevel) return GameResult.Fail(ErrorCodes.MaxLevel);
            if (s.FireLevel < def.UnlockFireLevel)
                return GameResult.Fail(ErrorCodes.Locked, "survival_fire>=" + def.UnlockFireLevel);

            if (type == BuildingType.SurvivalFire)
            {
                // Upgrading the fire requires camp and warehouse to keep pace (from level 3).
                if (targetLevel >= 3 && s.HighestLevel(BuildingType.SurvivorCamp) < targetLevel - 1)
                    return GameResult.Fail(ErrorCodes.RequirementNotMet, "survivor_camp>=" + (targetLevel - 1));
                if (targetLevel >= 4 && s.HighestLevel(BuildingType.Warehouse) < targetLevel - 2)
                    return GameResult.Fail(ErrorCodes.RequirementNotMet, "warehouse>=" + (targetLevel - 2));
            }
            else if (targetLevel > s.FireLevel)
            {
                return GameResult.Fail(ErrorCodes.RequirementNotMet, "survival_fire>=" + targetLevel);
            }
            if (type == BuildingType.Shipyard && s.HighestLevel(BuildingType.Harbor) < Math.Max(1, targetLevel - 2))
                return GameResult.Fail(ErrorCodes.RequirementNotMet, "harbor>=" + Math.Max(1, targetLevel - 2));
            return GameResult.Success();
        }

        public static GameResult CanPlaceAt(Settlement s, BuildingType type, int x, int y, int ignoreId = 0)
        {
            var def = BuildingCatalog.Get(type);
            if (x < 0 || y < 0 || x + def.Width > Settlement.GridSize || y + def.Depth > Settlement.GridSize)
                return GameResult.Fail(ErrorCodes.OutOfBounds);
            foreach (var b in s.Buildings)
                if (b.Id != ignoreId && b.Overlaps(x, y, def.Width, def.Depth))
                    return GameResult.Fail(ErrorCodes.Overlap, b.Def.Key + "#" + b.Id);
            return GameResult.Success();
        }

        public static GameResult PlaceNew(Settlement s, BuildingType type, int x, int y, DateTime nowUtc, out PlacedBuilding placed)
        {
            placed = null;
            var def = BuildingCatalog.Get(type);
            if (s.Count(type) >= def.MaxCount) return GameResult.Fail(ErrorCodes.MaxCountReached);
            var req = CheckRequirements(s, type, 1);
            if (!req.Ok) return req;
            var pos = CanPlaceAt(s, type, x, y);
            if (!pos.Ok) return pos;
            if (s.ActiveConstructions >= BuildQueueSlots(s)) return GameResult.Fail(ErrorCodes.QueueFull);

            var p = Preview(s, type, 1);
            if (!s.Resources.TrySubtract(p.Cost)) return GameResult.Fail(ErrorCodes.NotEnoughResources, s.Resources.Missing(p.Cost).ToString());

            placed = new PlacedBuilding
            {
                Id = s.NextBuildingId++, Type = type, Level = 0, X = x, Y = y, Hp = def.MaxHp(1),
                Construction = new Construction { TargetLevel = 1, StartUtc = nowUtc, EndUtc = nowUtc.AddSeconds(p.Seconds), Paid = p.Cost },
            };
            s.Buildings.Add(placed);
            return GameResult.Success();
        }

        public static GameResult StartUpgrade(Settlement s, int buildingId, DateTime nowUtc)
        {
            var b = s.Find(buildingId);
            if (b == null) return GameResult.Fail(ErrorCodes.NotFound);
            if (b.IsUnderConstruction) return GameResult.Fail(ErrorCodes.AlreadyUpgrading);
            if (b.Level >= BuildingDefinition.MaxLevel) return GameResult.Fail(ErrorCodes.MaxLevel);
            if (b.Integrity < 0.5) return GameResult.Fail(ErrorCodes.Damaged);
            int target = b.Level + 1;
            var req = CheckRequirements(s, b.Type, target);
            if (!req.Ok) return req;
            if (s.ActiveConstructions >= BuildQueueSlots(s)) return GameResult.Fail(ErrorCodes.QueueFull);
            var p = Preview(s, b.Type, target);
            if (!s.Resources.TrySubtract(p.Cost)) return GameResult.Fail(ErrorCodes.NotEnoughResources, s.Resources.Missing(p.Cost).ToString());
            b.Construction = new Construction { TargetLevel = target, StartUtc = nowUtc, EndUtc = nowUtc.AddSeconds(p.Seconds), Paid = p.Cost };
            return GameResult.Success();
        }

        /// <summary>Cancels a running construction and refunds 50% of what was paid.</summary>
        public static GameResult Cancel(Settlement s, int buildingId)
        {
            var b = s.Find(buildingId);
            if (b == null || !b.IsUnderConstruction) return GameResult.Fail(ErrorCodes.NotFound);
            s.Resources.Add(b.Construction.Paid.Scaled(0.5));
            b.Construction = null;
            if (b.Level == 0) s.Buildings.Remove(b);
            return GameResult.Success();
        }

        public static GameResult Move(Settlement s, int buildingId, int x, int y)
        {
            var b = s.Find(buildingId);
            if (b == null) return GameResult.Fail(ErrorCodes.NotFound);
            var pos = CanPlaceAt(s, b.Type, x, y, b.Id);
            if (!pos.Ok) return pos;
            b.X = x; b.Y = y;
            return GameResult.Success();
        }

        /// <summary>Repair cost scales with missing HP: 40% of the current level's cost at 0 HP.</summary>
        public static ResourceBag RepairCost(PlacedBuilding b)
        {
            if (b.Level <= 0) return new ResourceBag();
            double missing = 1.0 - b.Integrity;
            return b.Def.CostForLevel(b.Level).Scaled(0.4 * missing);
        }

        public static GameResult Repair(Settlement s, int buildingId)
        {
            var b = s.Find(buildingId);
            if (b == null) return GameResult.Fail(ErrorCodes.NotFound);
            if (b.Hp >= b.MaxHp) return GameResult.Fail(ErrorCodes.NotDamaged);
            var cost = RepairCost(b);
            if (!s.Resources.TrySubtract(cost)) return GameResult.Fail(ErrorCodes.NotEnoughResources, s.Resources.Missing(cost).ToString());
            b.Hp = b.MaxHp;
            return GameResult.Success();
        }

        /// <summary>Finishes every construction whose end time has passed (server time).</summary>
        public static List<PlacedBuilding> CompleteDue(Settlement s, DateTime nowUtc)
        {
            var done = new List<PlacedBuilding>();
            foreach (var b in s.Buildings)
            {
                if (b.Construction != null && b.Construction.EndUtc <= nowUtc)
                {
                    double integrity = b.Level == 0 ? 1.0 : b.Integrity;
                    b.Level = b.Construction.TargetLevel;
                    b.Hp = (int)Math.Round(b.MaxHp * integrity);
                    b.Construction = null;
                    done.Add(b);
                }
            }
            return done;
        }
    }
}
