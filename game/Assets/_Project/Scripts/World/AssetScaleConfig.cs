using System.Collections.Generic;
using UnityEngine;

namespace LittleStorm.World
{
    public enum AssetScaleCategory
    {
        Trees,
        Rocks,
        TownHall,
        TownHallInterior,
        ChineseTemple,
        WizardTower,
        SwampHut,
        Pyramid,
        Volcano,
        NordicCabin,
        SunkenShip,
        Windmill,
        LightTower,
        ToolShop,
        MasterStatue
    }

    /// <summary>
    /// Persistent ScriptableObject stored in Resources/AssetScaleConfig.asset
    /// so you can resize all procedurally-spawned assets live in Editor/Play Mode and keep them in builds.
    /// </summary>
    public class AssetScaleConfig : ScriptableObject
    {
        [Header("Genel Doğal Kaynaklar")]
        [Range(0.25f, 3.0f)] public float trees = 1.0f;
        [Range(0.25f, 3.0f)] public float rocks = 1.0f;

        [Header("Büyük Biyom Yapıları (Landmarks)")]
        [Range(0.25f, 3.0f)] public float townHall = 1.0f;
        [Range(0.25f, 3.0f)] public float townHallInterior = 1.0f;
        [Range(0.25f, 3.0f)] public float chineseTemple = 1.0f;
        [Range(0.25f, 3.0f)] public float wizardTower = 1.0f;
        [Range(0.25f, 3.0f)] public float swampHut = 1.0f;
        [Range(0.25f, 3.0f)] public float pyramid = 1.0f;
        [Range(0.25f, 3.0f)] public float volcano = 1.0f;
        [Range(0.25f, 3.0f)] public float nordicCabin = 1.0f;
        [Range(0.25f, 3.0f)] public float sunkenShip = 1.0f;
        [Range(0.25f, 3.0f)] public float windmill = 1.0f;

        [Header("Diğer Dünya Objeleri")]
        [Range(0.25f, 3.0f)] public float lightTower = 1.0f;
        [Range(0.25f, 3.0f)] public float toolShop = 1.0f;
        [Range(0.25f, 3.0f)] public float masterStatue = 1.0f;

        private static AssetScaleConfig cached;
        private static readonly List<(Transform target, Vector3 baseScale, AssetScaleCategory cat)> tracked = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ClearTracked()
        {
            tracked.Clear();
            cached = null;
        }

        public static AssetScaleConfig Current
        {
            get
            {
                if (cached == null)
                {
                    cached = UnityEngine.Resources.Load<AssetScaleConfig>("AssetScaleConfig");
                    if (cached == null)
                    {
                        cached = CreateInstance<AssetScaleConfig>();
                    }
                }
                return cached;
            }
        }

        public float GetMultiplier(AssetScaleCategory cat) => cat switch
        {
            AssetScaleCategory.Trees            => trees,
            AssetScaleCategory.Rocks            => rocks,
            AssetScaleCategory.TownHall         => townHall,
            AssetScaleCategory.TownHallInterior => townHallInterior,
            AssetScaleCategory.ChineseTemple    => chineseTemple,
            AssetScaleCategory.WizardTower      => wizardTower,
            AssetScaleCategory.SwampHut         => swampHut,
            AssetScaleCategory.Pyramid          => pyramid,
            AssetScaleCategory.Volcano          => volcano,
            AssetScaleCategory.NordicCabin      => nordicCabin,
            AssetScaleCategory.SunkenShip       => sunkenShip,
            AssetScaleCategory.Windmill         => windmill,
            AssetScaleCategory.LightTower       => lightTower,
            AssetScaleCategory.ToolShop         => toolShop,
            AssetScaleCategory.MasterStatue     => masterStatue,
            _                                   => 1.0f
        };

        public void ResetAllToOne()
        {
            trees = rocks = townHall = townHallInterior = chineseTemple = wizardTower =
                swampHut = pyramid = volcano = nordicCabin = sunkenShip = windmill =
                lightTower = toolShop = masterStatue = 1.0f;
            ApplyAllLive();
        }

        /// <summary>Registers a spawned transform and immediately applies its configured multiplier.</summary>
        public static void Register(Transform target, AssetScaleCategory cat)
        {
            if (target == null) return;
            Vector3 baseScale = target.localScale;
            tracked.Add((target, baseScale, cat));
            target.localScale = baseScale * Current.GetMultiplier(cat);
        }

        /// <summary>Applies current scale multipliers live to every spawned asset in the scene.</summary>
        public static void ApplyAllLive()
        {
            AssetScaleConfig cfg = Current;
            for (int i = tracked.Count - 1; i >= 0; i--)
            {
                var (t, baseScale, cat) = tracked[i];
                if (t == null)
                {
                    tracked.RemoveAt(i);
                    continue;
                }
                t.localScale = baseScale * cfg.GetMultiplier(cat);
            }
        }

        private void OnValidate()
        {
            ApplyAllLive();
        }
    }
}
