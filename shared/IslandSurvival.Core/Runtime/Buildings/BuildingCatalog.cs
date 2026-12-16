using System;
using System.Collections.Generic;
using IslandSurvival.Core.Resources;

namespace IslandSurvival.Core.Buildings
{
    public enum BuildingType
    {
        SurvivalFire = 1,       // نار النجاة — المبنى الرئيسي
        SurvivorCamp = 2,       // مخيم الناجين
        Farm = 3,               // المزرعة
        Desalination = 4,       // محطة تحلية المياه
        Sawmill = 5,            // المنشرة
        IronMine = 6,           // منجم الحديد
        Quarry = 7,             // المحجر
        Warehouse = 8,          // مخزن الموارد
        Hospital = 9,           // المستشفى
        InfantryCamp = 10,      // معسكر المشاة
        ArcherCamp = 11,        // معسكر الرماة
        ScoutCamp = 12,         // معسكر المستكشفين
        ResearchCenter = 13,    // مركز الأبحاث
        Workshop = 14,          // ورشة المعدات
        Watchtower = 15,        // برج المراقبة
        Walls = 16,             // الأسوار الدفاعية
        AllianceCenter = 17,    // مركز التحالف
        CommsCenter = 18,       // مركز الاتصالات
        Harbor = 19,            // الميناء
        Shipyard = 20,          // حوض بناء السفن
        RescueCenter = 21,      // مركز الإنقاذ
        PowerPlant = 22,        // محطة الطاقة
        TradeMarket = 23,       // سوق التبادل التجاري
        Kitchen = 24,           // مطبخ المستوطنة
        CommandCenter = 25,     // مركز القيادة
    }

    public enum BuildingRole { Core, Housing, Producer, Storage, Medical, Military, Research, Defense, Social, Naval, Utility }

    /// <summary>
    /// Static definition of a building type. All level-dependent values are computed by formula,
    /// so balancing is done by editing a handful of numbers (and can be overridden by server config).
    /// </summary>
    public sealed class BuildingDefinition
    {
        public const int MaxLevel = 30;

        public BuildingType Type { get; internal set; }
        public string Key { get; internal set; }
        public string NameAr { get; internal set; }
        public string NameEn { get; internal set; }
        public string FunctionAr { get; internal set; }
        public BuildingRole Role { get; internal set; }
        public int Width { get; internal set; } = 3;
        public int Depth { get; internal set; } = 3;
        public int MaxCount { get; internal set; } = 1;
        /// <summary>Survival Fire level required before this building can be constructed.</summary>
        public int UnlockFireLevel { get; internal set; } = 1;

        public ResourceBag BaseCost { get; internal set; } = new ResourceBag();
        public double CostGrowth { get; internal set; } = 1.27;
        public int BaseBuildSeconds { get; internal set; } = 30;
        public double TimeGrowth { get; internal set; } = 1.33;

        public ResourceType? Produces { get; internal set; }
        public double BaseProductionPerHour { get; internal set; }
        public int WorkersRequired { get; internal set; }
        /// <summary>Fuel burned per hour (power plant / kitchen style consumers).</summary>
        public double FuelPerHour { get; internal set; }

        public long BaseStorage { get; internal set; }
        public int BaseHousing { get; internal set; }
        public int BaseHp { get; internal set; } = 1000;

        /// <summary>Cost to go from (level-1) to level.</summary>
        public ResourceBag CostForLevel(int level)
        {
            if (level < 1 || level > MaxLevel) throw new ArgumentOutOfRangeException(nameof(level));
            double factor = Math.Pow(CostGrowth, level - 1);
            var bag = new ResourceBag();
            foreach (var (t, a) in BaseCost.NonZero())
                bag[t] = MathUtil.RoundToNice(a * factor);
            // From level 10, upgrades additionally need iron; from 20, fuel (mid/late game sinks).
            if (level >= 10 && BaseCost[ResourceType.Iron] == 0)
                bag[ResourceType.Iron] += MathUtil.RoundToNice(BaseCost[ResourceType.Wood] * 0.15 * factor);
            if (level >= 20 && BaseCost[ResourceType.Fuel] == 0)
                bag[ResourceType.Fuel] += MathUtil.RoundToNice(BaseCost[ResourceType.Wood] * 0.10 * factor);
            return bag;
        }

        public int BuildSecondsForLevel(int level)
        {
            if (level < 1 || level > MaxLevel) throw new ArgumentOutOfRangeException(nameof(level));
            double s = BaseBuildSeconds * Math.Pow(TimeGrowth, level - 1);
            return (int)Math.Min(s, 14 * 24 * 3600); // hard cap: 14 days
        }

        public double ProductionPerHour(int level) =>
            level <= 0 || Produces == null ? 0 : BaseProductionPerHour * level * (1 + 0.05 * (level - 1));

        public long StorageCapacity(int level) =>
            level <= 0 ? 0 : (long)(BaseStorage * level * (1 + 0.08 * (level - 1)));

        public int Housing(int level) => level <= 0 ? 0 : BaseHousing + (BaseHousing / 2) * (level - 1);

        public int MaxHp(int level) => (int)(BaseHp * (1 + 0.25 * (Math.Max(level, 1) - 1)));

        /// <summary>Visual stage used by the client to swap the 3D model (5 stages across 30 levels).</summary>
        public static int VisualStage(int level) => level <= 0 ? 0 : Math.Min(5, 1 + (level - 1) / 6);
    }

    public static class BuildingCatalog
    {
        private static readonly Dictionary<BuildingType, BuildingDefinition> _defs = Build();

        public static IReadOnlyCollection<BuildingDefinition> All => _defs.Values;

        public static BuildingDefinition Get(BuildingType t) => _defs[t];

        public static bool TryGet(string key, out BuildingDefinition def)
        {
            foreach (var d in _defs.Values)
                if (string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase)) { def = d; return true; }
            def = null;
            return false;
        }

        private static ResourceBag C(long wood, long stone = 0, long food = 0, long iron = 0, long fuel = 0, long water = 0) =>
            ResourceBag.Of((ResourceType.Wood, wood), (ResourceType.Stone, stone), (ResourceType.Food, food),
                           (ResourceType.Iron, iron), (ResourceType.Fuel, fuel), (ResourceType.Water, water));

        private static Dictionary<BuildingType, BuildingDefinition> Build()
        {
            var list = new List<BuildingDefinition>
            {
                new BuildingDefinition { Type = BuildingType.SurvivalFire, Key = "survival_fire", NameAr = "نار النجاة", NameEn = "Survival Fire",
                    FunctionAr = "قلب المستوطنة؛ مستواها يحدد أقصى مستوى لبقية المباني ويرفع المعنويات", Role = BuildingRole.Core,
                    Width = 4, Depth = 4, BaseCost = C(120, 80), BaseBuildSeconds = 60, TimeGrowth = 1.36, BaseStorage = 2000, BaseHousing = 4, BaseHp = 5000 },
                new BuildingDefinition { Type = BuildingType.SurvivorCamp, Key = "survivor_camp", NameAr = "مخيم الناجين", NameEn = "Survivor Camp",
                    FunctionAr = "مأوى الناجين؛ يزيد السعة السكانية وجودة المأوى", Role = BuildingRole.Housing,
                    MaxCount = 8, Width = 3, Depth = 3, BaseCost = C(60, 20), BaseBuildSeconds = 20, BaseHousing = 6, BaseHp = 800 },
                new BuildingDefinition { Type = BuildingType.Farm, Key = "farm", NameAr = "المزرعة", NameEn = "Farm",
                    FunctionAr = "تنتج الطعام", Role = BuildingRole.Producer, MaxCount = 6, Width = 4, Depth = 3,
                    BaseCost = C(50, 10), BaseBuildSeconds = 20, Produces = ResourceType.Food, BaseProductionPerHour = 60, WorkersRequired = 2, BaseHp = 600 },
                new BuildingDefinition { Type = BuildingType.Desalination, Key = "desalination", NameAr = "محطة تحلية المياه", NameEn = "Desalination Plant",
                    FunctionAr = "تنتج المياه الصالحة للشرب", Role = BuildingRole.Producer, MaxCount = 4, Width = 3, Depth = 3,
                    BaseCost = C(70, 40), BaseBuildSeconds = 30, Produces = ResourceType.Water, BaseProductionPerHour = 70, WorkersRequired = 2, BaseHp = 700 },
                new BuildingDefinition { Type = BuildingType.Sawmill, Key = "sawmill", NameAr = "المنشرة", NameEn = "Sawmill",
                    FunctionAr = "تنتج الأخشاب", Role = BuildingRole.Producer, MaxCount = 4, Width = 3, Depth = 3,
                    BaseCost = C(40, 20), BaseBuildSeconds = 20, Produces = ResourceType.Wood, BaseProductionPerHour = 80, WorkersRequired = 2, BaseHp = 700 },
                new BuildingDefinition { Type = BuildingType.IronMine, Key = "iron_mine", NameAr = "منجم الحديد", NameEn = "Iron Mine",
                    FunctionAr = "يستخرج الحديد", Role = BuildingRole.Producer, MaxCount = 3, Width = 3, Depth = 3, UnlockFireLevel = 3,
                    BaseCost = C(150, 100), BaseBuildSeconds = 90, Produces = ResourceType.Iron, BaseProductionPerHour = 25, WorkersRequired = 3, BaseHp = 900 },
                new BuildingDefinition { Type = BuildingType.Quarry, Key = "quarry", NameAr = "المحجر", NameEn = "Quarry",
                    FunctionAr = "يستخرج الحجارة", Role = BuildingRole.Producer, MaxCount = 4, Width = 3, Depth = 3,
                    BaseCost = C(60), BaseBuildSeconds = 25, Produces = ResourceType.Stone, BaseProductionPerHour = 55, WorkersRequired = 2, BaseHp = 900 },
                new BuildingDefinition { Type = BuildingType.Warehouse, Key = "warehouse", NameAr = "مخزن الموارد", NameEn = "Warehouse",
                    FunctionAr = "يرفع سعة التخزين ويحمي جزءاً من الموارد من السرقة", Role = BuildingRole.Storage, MaxCount = 3, Width = 3, Depth = 3,
                    BaseCost = C(80, 60), BaseBuildSeconds = 40, BaseStorage = 5000, BaseHp = 1200 },
                new BuildingDefinition { Type = BuildingType.Hospital, Key = "hospital", NameAr = "المستشفى", NameEn = "Hospital",
                    FunctionAr = "يعالج المرضى والجرحى ويقلل انتشار الأمراض", Role = BuildingRole.Medical, MaxCount = 2, Width = 3, Depth = 3, UnlockFireLevel = 2,
                    BaseCost = C(120, 80, food: 40), BaseBuildSeconds = 60, Produces = ResourceType.Medicine, BaseProductionPerHour = 6, WorkersRequired = 2, BaseHp = 900 },
                new BuildingDefinition { Type = BuildingType.InfantryCamp, Key = "infantry_camp", NameAr = "معسكر المشاة", NameEn = "Infantry Camp",
                    FunctionAr = "يدرّب المشاة — خط الدفاع الأمامي", Role = BuildingRole.Military, Width = 4, Depth = 4, UnlockFireLevel = 2,
                    BaseCost = C(150, 100, food: 50), BaseBuildSeconds = 60, BaseHp = 1500 },
                new BuildingDefinition { Type = BuildingType.ArcherCamp, Key = "archer_camp", NameAr = "معسكر الرماة", NameEn = "Archer Camp",
                    FunctionAr = "يدرّب الرماة — هجوم بعيد المدى", Role = BuildingRole.Military, Width = 4, Depth = 4, UnlockFireLevel = 3,
                    BaseCost = C(170, 90, food: 50), BaseBuildSeconds = 70, BaseHp = 1300 },
                new BuildingDefinition { Type = BuildingType.ScoutCamp, Key = "scout_camp", NameAr = "معسكر المستكشفين", NameEn = "Scout Camp",
                    FunctionAr = "يدرّب المستكشفين — سرعة وهجوم خاطف", Role = BuildingRole.Military, Width = 4, Depth = 4, UnlockFireLevel = 4,
                    BaseCost = C(160, 110, food: 60), BaseBuildSeconds = 80, BaseHp = 1300 },
                new BuildingDefinition { Type = BuildingType.ResearchCenter, Key = "research_center", NameAr = "مركز الأبحاث", NameEn = "Research Center",
                    FunctionAr = "يفتح التقنيات والتحسينات", Role = BuildingRole.Research, Width = 3, Depth = 3, UnlockFireLevel = 3,
                    BaseCost = C(200, 150, iron: 20), BaseBuildSeconds = 120, BaseHp = 1100 },
                new BuildingDefinition { Type = BuildingType.Workshop, Key = "workshop", NameAr = "ورشة المعدات", NameEn = "Equipment Workshop",
                    FunctionAr = "تصنع معدات الأبطال", Role = BuildingRole.Utility, Width = 3, Depth = 3, UnlockFireLevel = 5,
                    BaseCost = C(220, 160, iron: 60), BaseBuildSeconds = 150, BaseHp = 1100 },
                new BuildingDefinition { Type = BuildingType.Watchtower, Key = "watchtower", NameAr = "برج المراقبة", NameEn = "Watchtower",
                    FunctionAr = "يكشف الهجمات والكوارث مبكراً ويضيف دفاعاً", Role = BuildingRole.Defense, MaxCount = 4, Width = 2, Depth = 2, UnlockFireLevel = 2,
                    BaseCost = C(90, 70), BaseBuildSeconds = 45, BaseHp = 1400 },
                new BuildingDefinition { Type = BuildingType.Walls, Key = "walls", NameAr = "الأسوار الدفاعية", NameEn = "Defensive Walls",
                    FunctionAr = "تقلل أضرار الهجمات والعواصف على المستوطنة", Role = BuildingRole.Defense, Width = 2, Depth = 2, UnlockFireLevel = 3,
                    BaseCost = C(100, 200), BaseBuildSeconds = 90, BaseHp = 4000 },
                new BuildingDefinition { Type = BuildingType.AllianceCenter, Key = "alliance_center", NameAr = "مركز التحالف", NameEn = "Alliance Center",
                    FunctionAr = "يتيح المساعدات والتعزيزات بين أعضاء التحالف", Role = BuildingRole.Social, Width = 3, Depth = 3, UnlockFireLevel = 4,
                    BaseCost = C(180, 140), BaseBuildSeconds = 100, BaseHp = 1100 },
                new BuildingDefinition { Type = BuildingType.CommsCenter, Key = "comms_center", NameAr = "مركز الاتصالات", NameEn = "Communications Center",
                    FunctionAr = "يرفع مدى الاستطلاع وسرعة التقارير", Role = BuildingRole.Utility, Width = 2, Depth = 2, UnlockFireLevel = 6,
                    BaseCost = C(240, 120, iron: 80), BaseBuildSeconds = 160, BaseHp = 900 },
                new BuildingDefinition { Type = BuildingType.Harbor, Key = "harbor", NameAr = "الميناء", NameEn = "Harbor",
                    FunctionAr = "يتيح الصيد البحري ونقل القوات والتجارة بحراً", Role = BuildingRole.Naval, Width = 5, Depth = 4, UnlockFireLevel = 5,
                    BaseCost = C(300, 200, iron: 60), BaseBuildSeconds = 180, Produces = ResourceType.Food, BaseProductionPerHour = 40, WorkersRequired = 3, BaseHp = 1600 },
                new BuildingDefinition { Type = BuildingType.Shipyard, Key = "shipyard", NameAr = "حوض بناء السفن", NameEn = "Shipyard",
                    FunctionAr = "يبني السفن اللازمة للهروب واستكشاف الجزر", Role = BuildingRole.Naval, Width = 5, Depth = 5, UnlockFireLevel = 8,
                    BaseCost = C(500, 300, iron: 200, fuel: 50), BaseBuildSeconds = 300, BaseHp = 2000 },
                new BuildingDefinition { Type = BuildingType.RescueCenter, Key = "rescue_center", NameAr = "مركز الإنقاذ", NameEn = "Rescue Center",
                    FunctionAr = "ينقذ ناجين جدداً وينضمون للمستوطنة", Role = BuildingRole.Social, Width = 3, Depth = 3, UnlockFireLevel = 2,
                    BaseCost = C(110, 60, food: 60), BaseBuildSeconds = 50, BaseHp = 900 },
                new BuildingDefinition { Type = BuildingType.PowerPlant, Key = "power_plant", NameAr = "محطة الطاقة", NameEn = "Power Plant",
                    FunctionAr = "تحوّل الخشب إلى وقود وتشغّل المباني المتقدمة", Role = BuildingRole.Producer, Width = 3, Depth = 3, UnlockFireLevel = 4,
                    BaseCost = C(200, 150, iron: 40), BaseBuildSeconds = 120, Produces = ResourceType.Fuel, BaseProductionPerHour = 20, WorkersRequired = 2, BaseHp = 1200 },
                new BuildingDefinition { Type = BuildingType.TradeMarket, Key = "trade_market", NameAr = "سوق التبادل التجاري", NameEn = "Trade Market",
                    FunctionAr = "يتيح تبادل الموارد مع اللاعبين", Role = BuildingRole.Social, Width = 3, Depth = 3, UnlockFireLevel = 5,
                    BaseCost = C(220, 120), BaseBuildSeconds = 120, BaseHp = 900 },
                new BuildingDefinition { Type = BuildingType.Kitchen, Key = "kitchen", NameAr = "مطبخ المستوطنة", NameEn = "Settlement Kitchen",
                    FunctionAr = "يقلل استهلاك الطعام ويرفع المعنويات والصحة", Role = BuildingRole.Utility, Width = 3, Depth = 2, UnlockFireLevel = 2,
                    BaseCost = C(80, 40), BaseBuildSeconds = 40, FuelPerHour = 0, BaseHp = 700 },
                new BuildingDefinition { Type = BuildingType.CommandCenter, Key = "command_center", NameAr = "مركز القيادة", NameEn = "Command Center",
                    FunctionAr = "يزيد قوائم البناء المتزامنة وعدد الفرق القتالية", Role = BuildingRole.Military, Width = 4, Depth = 4, UnlockFireLevel = 6,
                    BaseCost = C(400, 300, iron: 120), BaseBuildSeconds = 240, BaseHp = 2500 },
            };

            var dict = new Dictionary<BuildingType, BuildingDefinition>();
            foreach (var d in list) dict.Add(d.Type, d);
            return dict;
        }
    }
}
