namespace LittleStorm.Data
{
    public enum ResourceType
    {
        // Island 1: Meadow
        Wood = 0,          // Meşe Odunu
        Stone = 1,         // Kireçtaşı

        // Island 2: Highland
        PineWood = 2,      // Kızıl Çam
        Granite = 3,       // Granit

        // Island 3: Storm Basalt
        StormWood = 4,     // Fırtına Ağacı
        BasaltOre = 5,     // Bazalt Cevheri

        // Special / Refined
        Crystal = 6,
        EnergyShard = 7,
        RefinedCore = 8
    }

    public enum HarvestToolType
    {
        Axe = 0,
        Pickaxe = 1
    }

    public enum UpgradeBranch
    {
        HarvestDamage = 0,
        LogisticsCapacity = 1,
        AgilityDefense = 2
    }

    public enum StationKind
    {
        AutoHarvester = 0,
        Converter = 1
    }

    public enum EnemyArchetype
    {
        Melee = 0,
        RangedArea = 1,
        Guardian = 2
    }
}
