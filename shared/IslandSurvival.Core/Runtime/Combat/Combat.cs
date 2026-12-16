using System;
using System.Collections.Generic;
using IslandSurvival.Core.Resources;

namespace IslandSurvival.Core.Combat
{
    public enum TroopClass { Infantry = 0, Archer = 1, Scout = 2 }

    public enum Terrain { Plains, Forest, Beach, Mountain, Settlement, Sea }

    public sealed class TroopStats
    {
        public double Attack, Defense, Hp, Range, Speed, Load;
        public ResourceBag TrainCost;
        public int TrainSeconds;
    }

    /// <summary>
    /// Troop data and class counters:
    /// Infantry beats Scouts (hold the line), Scouts beat Archers (close the gap), Archers beat Infantry (outrange).
    /// </summary>
    public static class TroopCatalog
    {
        public const int MaxTier = 10;
        public const double CounterBonus = 1.25;

        public static string NameAr(TroopClass c, int tier)
        {
            string n = c == TroopClass.Infantry ? "مشاة" : c == TroopClass.Archer ? "رماة" : "مستكشفون";
            return n + " — المستوى " + tier;
        }

        public static TroopStats Get(TroopClass c, int tier)
        {
            if (tier < 1 || tier > MaxTier) throw new ArgumentOutOfRangeException(nameof(tier));
            double g = Math.Pow(1.32, tier - 1);
            switch (c)
            {
                case TroopClass.Infantry:
                    return new TroopStats { Attack = 10 * g, Defense = 14 * g, Hp = 60 * g, Range = 1, Speed = 1.0, Load = 12,
                        TrainCost = ResourceBag.Of((ResourceType.Food, (long)(20 * g)), (ResourceType.Wood, (long)(15 * g)), (ResourceType.Iron, tier >= 4 ? (long)(4 * g) : 0)),
                        TrainSeconds = (int)(12 * Math.Pow(1.25, tier - 1)) };
                case TroopClass.Archer:
                    return new TroopStats { Attack = 15 * g, Defense = 7 * g, Hp = 40 * g, Range = 3, Speed = 1.0, Load = 8,
                        TrainCost = ResourceBag.Of((ResourceType.Food, (long)(18 * g)), (ResourceType.Wood, (long)(25 * g)), (ResourceType.Iron, tier >= 4 ? (long)(5 * g) : 0)),
                        TrainSeconds = (int)(14 * Math.Pow(1.25, tier - 1)) };
                default:
                    return new TroopStats { Attack = 13 * g, Defense = 9 * g, Hp = 48 * g, Range = 1, Speed = 1.8, Load = 16,
                        TrainCost = ResourceBag.Of((ResourceType.Food, (long)(24 * g)), (ResourceType.Wood, (long)(12 * g)), (ResourceType.Iron, tier >= 4 ? (long)(6 * g) : 0)),
                        TrainSeconds = (int)(16 * Math.Pow(1.25, tier - 1)) };
            }
        }

        public static double CounterMultiplier(TroopClass attacker, TroopClass target)
        {
            if (attacker == TroopClass.Infantry && target == TroopClass.Scout) return CounterBonus;
            if (attacker == TroopClass.Scout && target == TroopClass.Archer) return CounterBonus;
            if (attacker == TroopClass.Archer && target == TroopClass.Infantry) return CounterBonus;
            return 1.0;
        }

        public static double TerrainMultiplier(TroopClass c, Terrain t, bool defending)
        {
            switch (t)
            {
                case Terrain.Forest: return c == TroopClass.Archer ? 0.9 : c == TroopClass.Scout ? 1.1 : 1.0;
                case Terrain.Mountain: return c == TroopClass.Archer ? 1.15 : c == TroopClass.Scout ? 0.85 : 1.0;
                case Terrain.Beach: return c == TroopClass.Scout ? 0.9 : 1.0;
                case Terrain.Settlement: return defending ? 1.1 : 1.0;
                default: return 1.0;
            }
        }
    }

    public sealed class TroopStack
    {
        public TroopClass Class { get; set; }
        public int Tier { get; set; } = 1;
        public int Count { get; set; }
        public TroopStack() { }
        public TroopStack(TroopClass c, int tier, int count) { Class = c; Tier = tier; Count = count; }
        public TroopStack Clone() => new TroopStack(Class, Tier, Count);
    }

    /// <summary>Percent bonuses applied to a whole army (from heroes, research, equipment).</summary>
    public sealed class ArmyModifiers
    {
        public double AttackPct, DefensePct, HpPct, CritChance = 0.05, CritDamage = 0.5;
        /// <summary>Extra % per troop class (index = TroopClass).</summary>
        public double[] ClassAttackPct = new double[3];
        public static ArmyModifiers None => new ArmyModifiers();
    }

    public sealed class Army
    {
        public List<TroopStack> Stacks { get; set; } = new List<TroopStack>();
        public ArmyModifiers Modifiers { get; set; } = new ArmyModifiers();
        /// <summary>Flat defense bonus from walls/towers when defending a settlement (0..1).</summary>
        public double FortificationPct { get; set; }

        public int TotalTroops { get { int n = 0; foreach (var s in Stacks) n += s.Count; return n; } }

        public double Power
        {
            get
            {
                double p = 0;
                foreach (var s in Stacks)
                {
                    var st = TroopCatalog.Get(s.Class, s.Tier);
                    p += s.Count * (st.Attack + st.Defense + st.Hp / 5);
                }
                return p * (1 + Modifiers.AttackPct + Modifiers.DefensePct) * (1 + FortificationPct);
            }
        }

        public double LoadCapacity
        {
            get { double l = 0; foreach (var s in Stacks) l += s.Count * TroopCatalog.Get(s.Class, s.Tier).Load; return l; }
        }

        public Army Clone()
        {
            var a = new Army { Modifiers = Modifiers, FortificationPct = FortificationPct };
            foreach (var s in Stacks) a.Stacks.Add(s.Clone());
            return a;
        }

        public bool IsValid()
        {
            if (Stacks.Count == 0) return false;
            foreach (var s in Stacks) if (s.Count < 0 || s.Tier < 1 || s.Tier > TroopCatalog.MaxTier) return false;
            return TotalTroops > 0;
        }
    }

    public sealed class RoundLog
    {
        public int Round;
        /// <summary>Per side, per stack index: troops lost this round (used by the client to drive the battle animation).</summary>
        public int[] AttackerLosses;
        public int[] DefenderLosses;
        public int AttackerCrits, DefenderCrits;
    }

    public enum BattleOutcome { AttackerWins, DefenderWins, Draw }

    public sealed class BattleResult
    {
        public BattleOutcome Outcome;
        public ulong Seed;
        public Army AttackerStart, DefenderStart, AttackerEnd, DefenderEnd;
        public List<RoundLog> Rounds = new List<RoundLog>();
        public int AttackerDead, DefenderDead;
        /// <summary>A share of losses become wounded (sent to hospital) instead of dead.</summary>
        public int AttackerWounded, DefenderWounded;
    }

    /// <summary>
    /// Deterministic round-based battle simulation. The server runs it and stores the seed;
    /// the client can replay the identical rounds to render the fight, so the visuals always
    /// match the real result (no pre-recorded videos, no client-side outcomes).
    /// </summary>
    public static class BattleSimulator
    {
        public const int MaxRounds = 12;
        public const double WoundedShare = 0.35;

        public static BattleResult Simulate(Army attacker, Army defender, Terrain terrain, ulong seed)
        {
            if (attacker == null || !attacker.IsValid()) throw new ArgumentException("Invalid attacker army");
            var rng = new DeterministicRandom(seed);
            var a = attacker.Clone();
            var d = defender == null ? new Army() : defender.Clone();
            var result = new BattleResult { Seed = seed, AttackerStart = attacker.Clone(), DefenderStart = d.Clone() };

            if (d.TotalTroops == 0)
            {
                result.Outcome = BattleOutcome.AttackerWins;
                result.AttackerEnd = a; result.DefenderEnd = d;
                return result;
            }

            int aStartTotal = a.TotalTroops, dStartTotal = d.TotalTroops;
            var aHpPool = HpPools(a, false, terrain);
            var dHpPool = HpPools(d, true, terrain);

            for (int round = 1; round <= MaxRounds; round++)
            {
                var log = new RoundLog { Round = round, AttackerLosses = new int[a.Stacks.Count], DefenderLosses = new int[d.Stacks.Count] };
                // Both sides strike simultaneously from the state at the start of the round.
                var dmgToD = ComputeDamage(a, d, terrain, false, round, rng, out log.AttackerCrits);
                var dmgToA = ComputeDamage(d, a, terrain, true, round, rng, out log.DefenderCrits);
                ApplyDamage(d, dHpPool, dmgToD, log.DefenderLosses, true, terrain);
                ApplyDamage(a, aHpPool, dmgToA, log.AttackerLosses, false, terrain);
                result.Rounds.Add(log);
                if (a.TotalTroops == 0 || d.TotalTroops == 0) break;
                // Morale break: a side that lost 70% of its troops retreats.
                if (a.TotalTroops <= aStartTotal * 0.3 || d.TotalTroops <= dStartTotal * 0.3) break;
            }

            double aRatio = (double)a.TotalTroops / aStartTotal;
            double dRatio = (double)d.TotalTroops / dStartTotal;
            if (d.TotalTroops == 0 && a.TotalTroops > 0) result.Outcome = BattleOutcome.AttackerWins;
            else if (a.TotalTroops == 0 && d.TotalTroops > 0) result.Outcome = BattleOutcome.DefenderWins;
            else if (Math.Abs(aRatio - dRatio) < 0.02) result.Outcome = BattleOutcome.Draw;
            else result.Outcome = aRatio > dRatio ? BattleOutcome.AttackerWins : BattleOutcome.DefenderWins;

            int aLost = aStartTotal - a.TotalTroops, dLost = dStartTotal - d.TotalTroops;
            result.AttackerWounded = (int)(aLost * WoundedShare);
            result.DefenderWounded = (int)(dLost * (WoundedShare + 0.15)); // defenders fight near their hospital
            result.AttackerDead = aLost - result.AttackerWounded;
            result.DefenderDead = dLost - result.DefenderWounded;
            result.AttackerEnd = a; result.DefenderEnd = d;
            return result;
        }

        private static double[] HpPools(Army army, bool defending, Terrain terrain)
        {
            var pools = new double[army.Stacks.Count];
            for (int i = 0; i < army.Stacks.Count; i++)
            {
                var s = army.Stacks[i];
                pools[i] = s.Count * UnitHp(army, s);
            }
            return pools;
        }

        private static double UnitHp(Army army, TroopStack s) => TroopCatalog.Get(s.Class, s.Tier).Hp * (1 + army.Modifiers.HpPct);

        /// <summary>Returns raw damage per target stack index.</summary>
        private static double[] ComputeDamage(Army src, Army dst, Terrain terrain, bool srcDefending, int round, DeterministicRandom rng, out int crits)
        {
            crits = 0;
            var dmg = new double[dst.Stacks.Count];
            for (int i = 0; i < src.Stacks.Count; i++)
            {
                var s = src.Stacks[i];
                if (s.Count <= 0) continue;
                var st = TroopCatalog.Get(s.Class, s.Tier);
                // Ranged troops get a free opening volley; melee troops engage from round 2 unless they are fast scouts.
                if (round == 1 && st.Range < 2 && s.Class != TroopClass.Scout) continue;

                int target = PickTarget(s, dst);
                if (target < 0) continue;
                var t = dst.Stacks[target];
                var tst = TroopCatalog.Get(t.Class, t.Tier);

                double atk = st.Attack * (1 + src.Modifiers.AttackPct + src.Modifiers.ClassAttackPct[(int)s.Class]);
                atk *= TroopCatalog.TerrainMultiplier(s.Class, terrain, srcDefending);
                double def = tst.Defense * (1 + dst.Modifiers.DefensePct) * (1 + dst.FortificationPct);
                double perUnit = atk * atk / (atk + def); // diminishing returns vs defense
                double total = perUnit * s.Count * TroopCatalog.CounterMultiplier(s.Class, t.Class);

                // Variance ±10% and crits, both from the deterministic RNG.
                total *= 0.9 + rng.NextDouble() * 0.2;
                if (rng.Chance(src.Modifiers.CritChance)) { total *= 1 + src.Modifiers.CritDamage; crits++; }
                dmg[target] += total;
            }
            return dmg;
        }

        /// <summary>Targeting: troops attack the class they counter if present, otherwise the front line (infantry → scouts → archers).</summary>
        private static int PickTarget(TroopStack attacker, Army dst)
        {
            TroopClass preferred = attacker.Class == TroopClass.Infantry ? TroopClass.Scout
                                 : attacker.Class == TroopClass.Scout ? TroopClass.Archer : TroopClass.Infantry;
            int best = -1;
            for (int i = 0; i < dst.Stacks.Count; i++)
                if (dst.Stacks[i].Count > 0 && dst.Stacks[i].Class == preferred) { best = i; break; }
            if (best >= 0) return best;
            TroopClass[] order = { TroopClass.Infantry, TroopClass.Scout, TroopClass.Archer };
            foreach (var c in order)
                for (int i = 0; i < dst.Stacks.Count; i++)
                    if (dst.Stacks[i].Count > 0 && dst.Stacks[i].Class == c) return i;
            return -1;
        }

        private static void ApplyDamage(Army army, double[] pools, double[] dmg, int[] lossesOut, bool defending, Terrain terrain)
        {
            for (int i = 0; i < army.Stacks.Count; i++)
            {
                if (dmg[i] <= 0) continue;
                var s = army.Stacks[i];
                pools[i] = Math.Max(0, pools[i] - dmg[i]);
                int alive = (int)Math.Ceiling(pools[i] / UnitHp(army, s) - 1e-9);
                alive = Math.Min(alive, s.Count);
                lossesOut[i] = s.Count - alive;
                s.Count = alive;
            }
        }

        /// <summary>
        /// Loot after a successful raid: limited by surviving troops' carry capacity and by
        /// what the defender has above warehouse protection. Premium currencies are never lootable.
        /// </summary>
        public static ResourceBag ComputeLoot(Army survivingAttacker, ResourceBag defenderStock, Func<ResourceType, long> protectedAmount, double lootShare = 0.3)
        {
            var loot = new ResourceBag();
            double capacity = survivingAttacker.LoadCapacity;
            var lootable = new long[ResourceInfo.Count];
            long totalLootable = 0;
            foreach (var t in ResourceInfo.All)
            {
                if (ResourceInfo.IsPremium(t)) continue;
                long avail = Math.Max(0, defenderStock[t] - protectedAmount(t));
                lootable[(int)t] = (long)(avail * lootShare);
                totalLootable += lootable[(int)t];
            }
            if (totalLootable == 0 || capacity <= 0) return loot;
            double scale = Math.Min(1.0, capacity / totalLootable);
            foreach (var t in ResourceInfo.All) loot[t] = (long)Math.Floor(lootable[(int)t] * scale);
            return loot;
        }
    }
}
