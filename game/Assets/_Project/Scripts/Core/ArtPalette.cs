using UnityEngine;

namespace LittleStorm.Core
{
    /// <summary>
    /// Single source of truth for the realistic coastal-storm art direction.
    /// Style: Grounded PBR coastal archipelago — weathered stone, mossy earth,
    /// brushed steel automation, and glowing cyan/amber energy accents under late-afternoon sun.
    /// </summary>
    public static class ArtPalette
    {
        public static readonly Color SunWarm = new Color(1.00f, 0.93f, 0.80f);        // #FFEDCC
        public static readonly Color SkyAmbient = new Color(0.36f, 0.64f, 0.92f);     // #5CA3EB
        public static readonly Color EquatorAmbient = new Color(0.28f, 0.42f, 0.50f); // #476B80
        public static readonly Color GroundAmbient = new Color(0.16f, 0.14f, 0.20f);  // #292433
        public static readonly Color HorizonFog = new Color(0.30f, 0.54f, 0.78f);     // #4D8AC7

        public static readonly Color MeadowGrass = new Color(0.22f, 0.62f, 0.16f);    // #389E29
        public static readonly Color HighlandGrass = new Color(0.20f, 0.52f, 0.20f);  // #338533
        public static readonly Color CliffRock = new Color(0.34f, 0.35f, 0.36f);      // #57595C
        public static readonly Color BasaltStorm = new Color(0.16f, 0.18f, 0.24f);    // #292E3D
        public static readonly Color SanctuaryStone = new Color(0.29f, 0.33f, 0.38f); // #4A5461
        public static readonly Color DeepOcean = new Color(0.06f, 0.17f, 0.24f);      // #0F2B3D

        public static readonly Color TreeBark = new Color(0.29f, 0.20f, 0.13f);       // #4A3321
        public static readonly Color PineFoliage = new Color(0.16f, 0.30f, 0.15f);    // #294D26
        public static readonly Color GraniteStone = new Color(0.44f, 0.45f, 0.46f);   // #707375
        public static readonly Color CrystalCyan = new Color(0.15f, 0.84f, 0.96f);    // #26D6F5
        public static readonly Color EnergyAmber = new Color(1.00f, 0.68f, 0.18f);    // #FFAD2E
        public static readonly Color RefinedViolet = new Color(0.62f, 0.34f, 0.98f);  // #9E57FA

        public static readonly Color ExplorerSuit = new Color(0.76f, 0.38f, 0.18f);   // #C2612E
        public static readonly Color ExplorerTrim = new Color(0.22f, 0.25f, 0.29f);   // #38404A
        public static readonly Color IndustrialSteel = new Color(0.28f, 0.31f, 0.35f);// #474F59
        public static readonly Color BrassAccent = new Color(0.70f, 0.56f, 0.30f);    // #B38F4D
        public static readonly Color GuardianObsidian = new Color(0.14f, 0.13f, 0.17f);// #24212B
        public static readonly Color DangerCrimson = new Color(0.95f, 0.20f, 0.22f);  // #F23338
    }
}
