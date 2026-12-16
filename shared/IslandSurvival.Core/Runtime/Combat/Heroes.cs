using System;
using System.Collections.Generic;

namespace IslandSurvival.Core.Combat
{
    public enum HeroClass { Leader, Fighter, Medic, Engineer, Hunter, Explorer, Sniper, Sailor }
    public enum Rarity { Common = 1, Rare = 2, Epic = 3, Legendary = 4 }

    public sealed class HeroDefinition
    {
        public string Key;
        public string NameAr;
        public string NameEn;
        public HeroClass Class;
        public Rarity Rarity;
        public string StoryAr;
        public string SkillKey;
        public string SkillNameAr;
        public string SkillDescAr;
        public double BaseAttack, BaseDefense, BaseHp;
    }

    /// <summary>An owned hero. Stats grow with level (1..80) and stars (1..5).</summary>
    public sealed class HeroInstance
    {
        public const int MaxLevel = 80;
        public const int MaxStars = 5;

        public string Key { get; set; }
        public int Level { get; set; } = 1;
        public int Stars { get; set; } = 1;
        public long Xp { get; set; }
        public int SkillLevel { get; set; } = 1;
        /// <summary>Flat percent bonuses from equipped items.</summary>
        public double EquipAttackPct { get; set; }
        public double EquipDefensePct { get; set; }
        public double EquipHpPct { get; set; }

        public HeroDefinition Def => HeroCatalog.Get(Key);

        public static long XpForLevel(int level) => (long)(100 * Math.Pow(level, 1.8));

        /// <summary>Adds XP and levels up. Returns levels gained. Level is capped by stars (stars*16).</summary>
        public int AddXp(long amount)
        {
            if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
            int gained = 0;
            Xp += amount;
            int cap = Math.Min(MaxLevel, Stars * 16);
            while (Level < cap && Xp >= XpForLevel(Level))
            {
                Xp -= XpForLevel(Level);
                Level++; gained++;
            }
            if (Level >= cap) Xp = Math.Min(Xp, XpForLevel(Level));
            return gained;
        }

        /// <summary>Shards required to go to the next star.</summary>
        public int ShardsForNextStar() => Stars >= MaxStars ? int.MaxValue : 10 * Stars * Stars;

        private double Growth => 1 + 0.04 * (Level - 1) + 0.15 * (Stars - 1);
        public double Attack => Def.BaseAttack * Growth * (1 + EquipAttackPct);
        public double Defense => Def.BaseDefense * Growth * (1 + EquipDefensePct);
        public double Hp => Def.BaseHp * Growth * (1 + EquipHpPct);
    }

    public static class HeroCatalog
    {
        private static readonly Dictionary<string, HeroDefinition> _defs = Build();
        public static IReadOnlyCollection<HeroDefinition> All => _defs.Values;
        public static HeroDefinition Get(string key) => _defs[key];
        public static bool Exists(string key) => key != null && _defs.ContainsKey(key);

        private static Dictionary<string, HeroDefinition> Build()
        {
            var list = new[]
            {
                new HeroDefinition { Key = "rashid", NameAr = "راشد", NameEn = "Rashid", Class = HeroClass.Leader, Rarity = Rarity.Legendary,
                    StoryAr = "قبطان السفينة المنكوبة. حمّل نفسه مسؤولية كل راكب نجا، وأقسم ألا يترك أحداً على الجزيرة.",
                    SkillKey = "rally", SkillNameAr = "نداء الصمود", SkillDescAr = "يرفع هجوم ودفاع كل القوات",
                    BaseAttack = 60, BaseDefense = 60, BaseHp = 600 },
                new HeroDefinition { Key = "noura", NameAr = "نورة", NameEn = "Noura", Class = HeroClass.Medic, Rarity = Rarity.Epic,
                    StoryAr = "طبيبة طوارئ كانت في طريقها إلى مهمة إغاثة. حقيبتها الطبية أول ما أنقذته من الحطام.",
                    SkillKey = "field_care", SkillNameAr = "إسعاف ميداني", SkillDescAr = "يزيد نقاط صحة القوات ويحوّل جزءاً أكبر من القتلى إلى جرحى",
                    BaseAttack = 25, BaseDefense = 45, BaseHp = 700 },
                new HeroDefinition { Key = "salem", NameAr = "سالم", NameEn = "Salem", Class = HeroClass.Fighter, Rarity = Rarity.Epic,
                    StoryAr = "بحّار قوي البنية، اعتاد العواصف وحمل الأثقال. يقف دائماً في الصف الأول.",
                    SkillKey = "shield_wall", SkillNameAr = "جدار الدروع", SkillDescAr = "يرفع دفاع المشاة",
                    BaseAttack = 55, BaseDefense = 70, BaseHp = 800 },
                new HeroDefinition { Key = "maryam", NameAr = "مريم", NameEn = "Maryam", Class = HeroClass.Engineer, Rarity = Rarity.Rare,
                    StoryAr = "مهندسة إنشاءات. ترى في كل خشبة طافية جزءاً من مأوى جديد.",
                    SkillKey = "fortify", SkillNameAr = "تحصين", SkillDescAr = "يرفع دفاع المستوطنة عند الدفاع",
                    BaseAttack = 30, BaseDefense = 50, BaseHp = 550 },
                new HeroDefinition { Key = "hamad", NameAr = "حمد", NameEn = "Hamad", Class = HeroClass.Hunter, Rarity = Rarity.Rare,
                    StoryAr = "صياد من البادية تعلّم تتبع الأثر منذ صغره. يعرف متى يقترب الخطر قبل أن يُرى.",
                    SkillKey = "beast_slayer", SkillNameAr = "صائد الوحوش", SkillDescAr = "يرفع هجوم الرماة",
                    BaseAttack = 50, BaseDefense = 30, BaseHp = 500 },
                new HeroDefinition { Key = "layla", NameAr = "ليلى", NameEn = "Layla", Class = HeroClass.Explorer, Rarity = Rarity.Rare,
                    StoryAr = "عالمة جغرافيا مولعة بالخرائط القديمة. تؤمن أن للجزيرة سراً دفيناً.",
                    SkillKey = "pathfinder", SkillNameAr = "مستكشفة الدروب", SkillDescAr = "يرفع هجوم المستكشفين وسرعتهم",
                    BaseAttack = 40, BaseDefense = 35, BaseHp = 520 },
                new HeroDefinition { Key = "faris", NameAr = "فارس", NameEn = "Faris", Class = HeroClass.Sniper, Rarity = Rarity.Epic,
                    StoryAr = "رامٍ هادئ لا يتكلم كثيراً. يقال إنه لم يخطئ هدفاً قط.",
                    SkillKey = "precision", SkillNameAr = "الطلقة الدقيقة", SkillDescAr = "يرفع فرصة الضربة الحرجة وضررها",
                    BaseAttack = 70, BaseDefense = 25, BaseHp = 450 },
                new HeroDefinition { Key = "yousef", NameAr = "يوسف", NameEn = "Yousef", Class = HeroClass.Sailor, Rarity = Rarity.Common,
                    StoryAr = "أصغر أفراد الطاقم، يعرف أسرار الحبال والأشرعة. حلمه بناء سفينة تعيدهم إلى الديار.",
                    SkillKey = "sea_legs", SkillNameAr = "ابن البحر", SkillDescAr = "يرفع قوة القوات في المعارك البحرية",
                    BaseAttack = 35, BaseDefense = 35, BaseHp = 480 },
            };
            var d = new Dictionary<string, HeroDefinition>();
            foreach (var h in list) d.Add(h.Key, h);
            return d;
        }
    }

    /// <summary>Turns a hero squad (max 3 heroes) into army-wide modifiers. Heroes affect battles only through these numbers.</summary>
    public static class HeroEffects
    {
        public const int MaxSquadSize = 3;

        public static ArmyModifiers ForSquad(IList<HeroInstance> heroes, bool defendingSettlement, bool naval)
        {
            var m = new ArmyModifiers();
            if (heroes == null) return m;
            int n = 0;
            foreach (var h in heroes)
            {
                if (h == null || n++ >= MaxSquadSize) continue;
                // Base stat contribution: every hero adds a little general strength.
                m.AttackPct += h.Attack / 2000.0;
                m.DefensePct += h.Defense / 2000.0;
                m.HpPct += h.Hp / 20000.0;
                double sk = 0.03 + 0.01 * h.SkillLevel;
                switch (h.Def.SkillKey)
                {
                    case "rally": m.AttackPct += sk; m.DefensePct += sk; break;
                    case "field_care": m.HpPct += sk * 1.5; break;
                    case "shield_wall": m.DefensePct += sk; break;
                    case "fortify": if (defendingSettlement) m.DefensePct += sk * 2; break;
                    case "beast_slayer": m.ClassAttackPct[(int)TroopClass.Archer] += sk * 2; break;
                    case "pathfinder": m.ClassAttackPct[(int)TroopClass.Scout] += sk * 2; break;
                    case "precision": m.CritChance += 0.02 + 0.01 * h.SkillLevel; m.CritDamage += sk; break;
                    case "sea_legs": if (naval) { m.AttackPct += sk * 2; m.DefensePct += sk; } break;
                }
            }
            return m;
        }
    }
}
