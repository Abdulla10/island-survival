using System;
using System.Collections.Generic;
using IslandSurvival.Core.Buildings;
using IslandSurvival.Core.Resources;

namespace IslandSurvival.Core.Survival
{
    /// <summary>
    /// Aggregate needs of the settlement's survivors. Values are 0..100.
    /// Hunger/Thirst/Fatigue: 0 = fine, 100 = critical. Health/Energy/Morale: 100 = best.
    /// Counts are doubles so the simulation is deterministic and loses nothing to rounding;
    /// the UI shows them floored.
    /// </summary>
    public sealed class Population
    {
        public double Count { get; set; }
        public double Sick { get; set; }
        public double Injured { get; set; }
        public double Lost { get; set; }
        public double Hunger { get; set; }
        public double Thirst { get; set; }
        public double Health { get; set; } = 100;
        public double Energy { get; set; } = 100;
        public double Fatigue { get; set; }
        public double Morale { get; set; } = 60;
        public double ShelterQuality { get; set; } = 60;

        public static Population Initial(int count) => new Population { Count = count, Health = 90, Morale = 55, ShelterQuality = 50 };

        public double Healthy => Math.Max(0, Count - Sick - Injured);
        public int DisplayCount => (int)Math.Floor(Count);
    }

    public enum DisasterType { Hurricane, HeavyRain, Flood, Heatwave, Drought, Wildfire, SeaStorm, AnimalAttack }

    /// <summary>A world event scheduled by the server. Severity 0..1.</summary>
    public sealed class ActiveEvent
    {
        public DisasterType Type { get; set; }
        public DateTime StartUtc { get; set; }
        public DateTime EndUtc { get; set; }
        public double Severity { get; set; } = 0.5;
        public bool IsActiveAt(DateTime t) => t >= StartUtc && t < EndUtc;
    }

    public static class DisasterInfo
    {
        public static string NameAr(DisasterType t)
        {
            switch (t)
            {
                case DisasterType.Hurricane: return "إعصار";
                case DisasterType.HeavyRain: return "أمطار غزيرة";
                case DisasterType.Flood: return "فيضان";
                case DisasterType.Heatwave: return "موجة حر";
                case DisasterType.Drought: return "جفاف";
                case DisasterType.Wildfire: return "حريق";
                case DisasterType.SeaStorm: return "عاصفة بحرية";
                case DisasterType.AnimalAttack: return "هجوم حيوانات";
                default: return t.ToString();
            }
        }

        /// <summary>Production multiplier a disaster applies to a building type.</summary>
        public static double ProductionModifier(DisasterType d, BuildingType b, double sev)
        {
            switch (d)
            {
                case DisasterType.Hurricane: return 1 - 0.6 * sev;
                case DisasterType.HeavyRain:
                    if (b == BuildingType.Desalination) return 1 + 0.3 * sev;
                    if (b == BuildingType.Farm || b == BuildingType.Quarry) return 1 - 0.25 * sev;
                    return 1;
                case DisasterType.Flood:
                    if (b == BuildingType.Farm) return 1 - 0.8 * sev;
                    if (b == BuildingType.Quarry || b == BuildingType.IronMine) return 1 - 0.5 * sev;
                    return 1 - 0.1 * sev;
                case DisasterType.Heatwave:
                    if (b == BuildingType.Farm) return 1 - 0.3 * sev;
                    return 1 - 0.1 * sev;
                case DisasterType.Drought:
                    if (b == BuildingType.Desalination) return 1 - 0.5 * sev;
                    if (b == BuildingType.Farm) return 1 - 0.5 * sev;
                    return 1;
                case DisasterType.Wildfire:
                    if (b == BuildingType.Sawmill) return 1 - 0.6 * sev;
                    if (b == BuildingType.Farm) return 1 - 0.4 * sev;
                    return 1;
                case DisasterType.SeaStorm:
                    if (b == BuildingType.Harbor) return 1 - 1.0 * sev;
                    return 1;
                default: return 1;
            }
        }

        /// <summary>Fraction of max HP lost per hour by an exposed building (before wall mitigation).</summary>
        public static double DamagePerHour(DisasterType d, BuildingType b, double sev)
        {
            switch (d)
            {
                case DisasterType.Hurricane: return 0.04 * sev;
                case DisasterType.Flood:
                    return (b == BuildingType.Farm || b == BuildingType.Warehouse || b == BuildingType.SurvivorCamp || b == BuildingType.Harbor) ? 0.03 * sev : 0.005 * sev;
                case DisasterType.Wildfire:
                    return (b == BuildingType.Sawmill || b == BuildingType.SurvivorCamp || b == BuildingType.Farm || b == BuildingType.Kitchen) ? 0.035 * sev : 0.008 * sev;
                case DisasterType.SeaStorm:
                    return (b == BuildingType.Harbor || b == BuildingType.Shipyard) ? 0.05 * sev : 0.004 * sev;
                case DisasterType.AnimalAttack:
                    return (b == BuildingType.Farm) ? 0.02 * sev : 0;
                default: return 0;
            }
        }
    }

    /// <summary>What happened during a simulation window — shown to the player as a report.</summary>
    public sealed class SimulationReport
    {
        public ResourceBag Produced { get; } = new ResourceBag();
        public ResourceBag Consumed { get; } = new ResourceBag();
        public ResourceBag LostToCap { get; } = new ResourceBag();
        public ResourceBag LostToEvents { get; } = new ResourceBag();
        public List<int> CompletedBuildingIds { get; } = new List<int>();
        public Dictionary<int, int> BuildingDamage { get; } = new Dictionary<int, int>();
        public double NewSurvivors { get; set; }
        public double SurvivorsLost { get; set; }
        public double NewlySick { get; set; }
        public double NewlyInjured { get; set; }
        public double Recovered { get; set; }
    }

    /// <summary>
    /// The settlement simulation: production, consumption, survivor needs, disease, morale,
    /// population growth and disaster effects. Runs on the server whenever a player's state is read
    /// or changed (lazy evaluation) — this is why progress continues while the app is closed.
    /// The same code runs on the client to animate predicted values between server syncs.
    /// </summary>
    public static class SettlementSimulator
    {
        public const double FoodPerPersonHour = 1.5;
        public const double WaterPerPersonHour = 2.0;
        public const double MedicinePerSickHour = 0.25;
        public const double WoodPerFuel = 2.0;
        private const double MaxStepHours = 0.25;

        /// <summary>Advance from s.SimulatedUntilUtc to toUtc. Events may be null.</summary>
        public static SimulationReport Advance(Settlement s, DateTime toUtc, IList<ActiveEvent> events)
        {
            var report = new SimulationReport();
            if (toUtc <= s.SimulatedUntilUtc) return report;
            // Offline catch-up is capped at 7 days so a long absence cannot create runaway values.
            if ((toUtc - s.SimulatedUntilUtc).TotalDays > 7) s.SimulatedUntilUtc = toUtc.AddDays(-7);

            var t = s.SimulatedUntilUtc;
            while (t < toUtc)
            {
                var next = t.AddHours(MaxStepHours);
                if (next > toUtc) next = toUtc;
                // Split the step exactly at construction completion so upgrades take effect on time.
                foreach (var b in s.Buildings)
                    if (b.Construction != null && b.Construction.EndUtc > t && b.Construction.EndUtc < next)
                        next = b.Construction.EndUtc;
                if (events != null)
                    foreach (var e in events)
                    {
                        if (e.StartUtc > t && e.StartUtc < next) next = e.StartUtc;
                        if (e.EndUtc > t && e.EndUtc < next) next = e.EndUtc;
                    }

                foreach (var done in BuildingRules.CompleteDue(s, t)) report.CompletedBuildingIds.Add(done.Id);
                Step(s, t, (next - t).TotalHours, events, report);
                t = next;
            }
            foreach (var done in BuildingRules.CompleteDue(s, toUtc)) report.CompletedBuildingIds.Add(done.Id);
            s.SimulatedUntilUtc = toUtc;
            return report;
        }

        private static void Step(Settlement s, DateTime at, double dt, IList<ActiveEvent> events, SimulationReport r)
        {
            if (dt <= 0) return;
            var pop = s.Population;
            var active = new List<ActiveEvent>();
            if (events != null) foreach (var e in events) if (e.IsActiveAt(at)) active.Add(e);

            int walls = s.HighestLevel(BuildingType.Walls);
            int towers = s.HighestLevel(BuildingType.Watchtower);
            double mitigation = Math.Min(0.6, walls * 0.015 + towers * 0.005);

            // ---------- workforce ----------
            double required = 0;
            foreach (var b in s.Buildings) if (b.IsOperational && b.Def.Produces != null) required += b.Def.WorkersRequired * (1 + b.Level / 10.0);
            double energyFactor = 0.5 + 0.5 * pop.Energy / 100.0;
            double available = pop.Healthy * energyFactor;
            double workforce = required <= 0 ? 1 : Math.Min(1, available / required);
            double moraleFactor = 0.6 + 0.6 * pop.Morale / 100.0;

            // ---------- production ----------
            var produced = new double[ResourceInfo.Count];
            double fuelWanted = 0;
            foreach (var b in s.Buildings)
            {
                if (!b.IsOperational || b.Def.Produces == null) continue;
                double weather = 1;
                foreach (var e in active) weather *= DisasterInfo.ProductionModifier(e.Type, b.Type, e.Severity);
                double amount = b.Def.ProductionPerHour(b.Level) * dt * workforce * moraleFactor * b.Integrity * Math.Max(0, weather);
                if (b.Type == BuildingType.PowerPlant) { fuelWanted += amount; continue; }
                produced[(int)b.Def.Produces.Value] += amount;
            }
            // Power plant converts wood -> fuel, limited by wood in stock.
            if (fuelWanted > 0)
            {
                double woodAvail = s.Resources[ResourceType.Wood] + produced[(int)ResourceType.Wood];
                double fuel = Math.Min(fuelWanted, woodAvail / WoodPerFuel);
                produced[(int)ResourceType.Fuel] += fuel;
                produced[(int)ResourceType.Wood] -= fuel * WoodPerFuel;
                r.Consumed[ResourceType.Wood] += (long)(fuel * WoodPerFuel);
            }

            // ---------- consumption ----------
            int kitchen = s.HighestLevel(BuildingType.Kitchen);
            double foodEff = 1 - Math.Min(0.25, kitchen * 0.01);
            bool heat = false; foreach (var e in active) if (e.Type == DisasterType.Heatwave) heat = true;
            double foodNeed = pop.Count * FoodPerPersonHour * foodEff * dt;
            double waterNeed = pop.Count * WaterPerPersonHour * (heat ? 1.5 : 1) * dt;

            int hospitalLvl = 0; int hospitals = 0;
            foreach (var b in s.Buildings) if (b.Type == BuildingType.Hospital && b.IsOperational) { hospitalLvl += b.Level; hospitals++; }
            double treatCapacity = hospitalLvl * 1.5 * dt;  // patients treated per step
            double patients = Math.Min(pop.Sick + pop.Injured, treatCapacity);
            double medNeed = patients * MedicinePerSickHour;

            double foodGot = Take(s, ResourceType.Food, produced, foodNeed, r);
            double waterGot = Take(s, ResourceType.Water, produced, waterNeed, r);
            double medGot = Take(s, ResourceType.Medicine, produced, medNeed, r);

            // ---------- store production (with caps & carry) ----------
            for (int i = 0; i < ResourceInfo.Count; i++)
            {
                var rt = (ResourceType)i;
                double v = produced[i] + s.Carry[i];
                long whole = (long)Math.Floor(v);
                s.Carry[i] = v - whole;
                if (whole > 0)
                {
                    long cap = s.StorageCap(rt);
                    long room = Math.Max(0, cap - s.Resources[rt]);
                    long add = Math.Min(room, whole);
                    s.Resources[rt] += add;
                    r.Produced[rt] += add;
                    if (whole > add) r.LostToCap[rt] += whole - add;
                }
                else if (whole < 0)
                {
                    long take = Math.Min(s.Resources[rt], -whole);
                    s.Resources[rt] -= take;
                }
            }

            // ---------- needs ----------
            double foodRatio = foodNeed <= 0 ? 1 : foodGot / foodNeed;
            double waterRatio = waterNeed <= 0 ? 1 : waterGot / waterNeed;
            pop.Hunger = MathUtil.Clamp(pop.Hunger + (foodRatio < 0.999 ? 18 * (1 - foodRatio) : -20) * dt, 0, 100);
            pop.Thirst = MathUtil.Clamp(pop.Thirst + (waterRatio < 0.999 ? 25 * (1 - waterRatio) : -25) * dt, 0, 100);

            double workload = available <= 0 ? 1 : Math.Min(1.5, required / Math.Max(0.001, available));
            double fatigueTarget = 20 + 50 * Math.Min(1, workload) + (heat ? 15 : 0);
            pop.Fatigue += (fatigueTarget - pop.Fatigue) * Math.Min(1, 0.2 * dt);
            pop.Energy = MathUtil.Clamp(100 - pop.Fatigue * 0.8 - pop.Hunger * 0.2, 0, 100);

            // ---------- shelter ----------
            int housing = s.HousingCapacity;
            double crowd = housing <= 0 ? 2 : pop.Count / housing;
            double avgCampIntegrity = 0; int camps = 0;
            foreach (var b in s.Buildings) if (b.Type == BuildingType.SurvivorCamp && b.IsOperational) { avgCampIntegrity += b.Integrity; camps++; }
            avgCampIntegrity = camps == 0 ? 0 : avgCampIntegrity / camps;
            pop.ShelterQuality = MathUtil.Clamp(100 * avgCampIntegrity * (crowd <= 1 ? 1 : 1 / crowd) * Math.Min(1, 0.5 + s.HighestLevel(BuildingType.SurvivorCamp) * 0.05), 0, 100);

            // ---------- disease & injuries ----------
            double diseaseRate = 0.004 + 0.01 * pop.Thirst / 100 + 0.006 * Math.Max(0, crowd - 1) + (100 - pop.ShelterQuality) * 0.00005;
            foreach (var e in active)
                if (e.Type == DisasterType.Flood || e.Type == DisasterType.HeavyRain) diseaseRate += 0.01 * e.Severity;
            diseaseRate *= 1 - Math.Min(0.6, hospitalLvl * 0.02);
            double newSick = Math.Min(pop.Healthy, pop.Healthy * diseaseRate * dt);
            pop.Sick += newSick; r.NewlySick += newSick;

            foreach (var e in active)
                if (e.Type == DisasterType.AnimalAttack || e.Type == DisasterType.Hurricane || e.Type == DisasterType.Wildfire)
                {
                    double inj = Math.Min(pop.Healthy, pop.Count * 0.02 * e.Severity * (1 - mitigation) * dt);
                    pop.Injured += inj; r.NewlyInjured += inj;
                }

            // Treatment (needs medicine) + natural slow recovery.
            double treated = medNeed <= 0 ? 0 : patients * (medGot / medNeed);
            double natural = (pop.Sick + pop.Injured) * 0.02 * dt;
            double recover = Math.Min(pop.Sick + pop.Injured, treated + natural);
            double fromSick = pop.Sick + pop.Injured <= 0 ? 0 : recover * pop.Sick / (pop.Sick + pop.Injured);
            pop.Sick = Math.Max(0, pop.Sick - fromSick);
            pop.Injured = Math.Max(0, pop.Injured - (recover - fromSick));
            r.Recovered += recover;

            // ---------- health ----------
            double sickRatio = pop.Count <= 0 ? 0 : (pop.Sick + pop.Injured) / pop.Count;
            double healthTarget = 100 - pop.Hunger * 0.5 - pop.Thirst * 0.6 - sickRatio * 60 - (100 - pop.ShelterQuality) * 0.15;
            pop.Health += (MathUtil.Clamp(healthTarget, 0, 100) - pop.Health) * Math.Min(1, 0.15 * dt);

            // Survivors are lost only under sustained critical conditions.
            if (pop.Health < 15 && pop.Count > 1)
            {
                double lost = Math.Min(pop.Count - 1, pop.Count * 0.01 * dt);
                pop.Count -= lost; pop.Lost += lost; r.SurvivorsLost += lost;
                pop.Sick = Math.Min(pop.Sick, pop.Count); pop.Injured = Math.Min(pop.Injured, pop.Count - pop.Sick);
            }

            // ---------- morale ----------
            double moraleTarget = 45 + s.FireLevel * 1.0 + kitchen * 0.6
                                  + (pop.ShelterQuality - 50) * 0.3
                                  - pop.Hunger * 0.35 - pop.Thirst * 0.4 - sickRatio * 30
                                  - (pop.Fatigue - 40) * 0.15;
            foreach (var e in active) moraleTarget -= 12 * e.Severity;
            pop.Morale += (MathUtil.Clamp(moraleTarget, 0, 100) - pop.Morale) * Math.Min(1, 0.1 * dt);

            // ---------- rescue (population growth) ----------
            int rescue = s.HighestLevel(BuildingType.RescueCenter);
            if (rescue > 0 && pop.Count < housing && pop.Hunger < 50 && pop.Thirst < 50)
            {
                double add = Math.Min(housing - pop.Count, (0.08 + rescue * 0.04) * dt * (0.5 + pop.Morale / 100));
                pop.Count += add; r.NewSurvivors += add;
            }

            // ---------- disaster building damage & resource loss ----------
            foreach (var e in active)
            {
                foreach (var b in s.Buildings)
                {
                    if (!b.IsOperational) continue;
                    double frac = DisasterInfo.DamagePerHour(e.Type, b.Type, e.Severity) * (1 - mitigation) * dt;
                    if (frac <= 0) continue;
                    int dmg = (int)Math.Ceiling(b.MaxHp * frac);
                    int before = b.Hp;
                    b.Hp = Math.Max((int)(b.MaxHp * 0.1), b.Hp - dmg); // never below 10%: buildings degrade, they don't vanish
                    int applied = before - b.Hp;
                    if (applied > 0) r.BuildingDamage[b.Id] = (r.BuildingDamage.TryGetValue(b.Id, out var d) ? d : 0) + applied;
                }
                if (e.Type == DisasterType.AnimalAttack)
                {
                    long food = s.Resources[ResourceType.Food];
                    long lost = (long)(food * 0.05 * e.Severity * (1 - mitigation) * dt);
                    s.Resources[ResourceType.Food] = food - lost; r.LostToEvents[ResourceType.Food] += lost;
                }
                if (e.Type == DisasterType.Wildfire)
                {
                    long wood = s.Resources[ResourceType.Wood];
                    long lost = (long)(wood * 0.04 * e.Severity * (1 - mitigation) * dt);
                    s.Resources[ResourceType.Wood] = wood - lost; r.LostToEvents[ResourceType.Wood] += lost;
                }
            }
        }

        /// <summary>Consumes from fresh production first, then from stock. Returns how much was obtained.</summary>
        private static double Take(Settlement s, ResourceType t, double[] produced, double need, SimulationReport r)
        {
            if (need <= 0) return 0;
            double fromProd = Math.Min(Math.Max(0, produced[(int)t]), need);
            produced[(int)t] -= fromProd;
            double rest = need - fromProd;
            double stock = s.Resources[t] + s.Carry[(int)t];
            double fromStock = Math.Min(stock, rest);
            // Carry fractional consumption into the carry buffer to stay exact.
            double v = s.Carry[(int)t] - fromStock;
            long whole = (long)Math.Floor(v);
            s.Carry[(int)t] = v - whole;
            if (whole < 0) s.Resources[t] = Math.Max(0, s.Resources[t] + whole);
            r.Consumed[t] += (long)Math.Round(fromProd + fromStock);
            return fromProd + fromStock;
        }
    }
}
