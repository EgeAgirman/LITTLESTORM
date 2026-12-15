using System;
using LittleStorm.Core;
using LittleStorm.Data;
using LittleStorm.Resources;
using LittleStorm.World;
using UnityEngine;

namespace LittleStorm.Progression
{
    /// <summary>
    /// 50-Biome Island-Gated Axe (Balta) and Pickaxe (Kazma) upgrade system.
    /// Level L -> L+1 unlocks once Biome L (index L-1) is active and uses Biome L's Wood & Stone.
    /// </summary>
    public class ToolUpgradeSystem : MonoBehaviour, ISaveable
    {
        public const int MaxToolLevel = BiomeCatalog.TotalBiomes; // 50

        [SerializeField] private CarryInventory inventory;
        [SerializeField] private PlayerStats playerStats;
        [SerializeField] private Renderer axeHeadRenderer;
        [SerializeField] private Renderer pickaxeHeadRenderer;
        [SerializeField] private GameObject[] axeLevelModels;
        [SerializeField] private GameObject[] pickaxeLevelModels;

        public int AxeLevel { get; private set; } = 1;
        public int PickaxeLevel { get; private set; } = 1;
        public int HighestUnlockedBiomeIndex { get; private set; } = 0; // 0..49

        public float AxePower => 1.0f + (AxeLevel - 1) * 1.35f;
        public float PickaxePower => 1.0f + (PickaxeLevel - 1) * 1.35f;

        public event Action OnToolsUpgraded;

        private void Awake()
        {
            if (inventory == null) TryGetComponent(out inventory);
            if (playerStats == null) TryGetComponent(out playerStats);
            ApplyToolVisuals();
            SyncProgressionStats();
        }

        private void SyncProgressionStats()
        {
            if (playerStats == null) TryGetComponent(out playerStats);
            if (playerStats != null)
            {
                playerStats.ApplyProgressionBonuses(HighestUnlockedBiomeIndex, AxeLevel, PickaxeLevel);
            }
        }

        public void NotifyBiomeUnlocked(int biomeIndex)
        {
            if (biomeIndex > HighestUnlockedBiomeIndex)
            {
                HighestUnlockedBiomeIndex = Mathf.Clamp(biomeIndex, 0, BiomeCatalog.TotalBiomes - 1);
                SyncProgressionStats();
            }
        }

        public int GetToolLevel(HarvestToolType tool) => tool == HarvestToolType.Pickaxe ? PickaxeLevel : AxeLevel;
        public float GetPowerForTool(HarvestToolType tool) => tool == HarvestToolType.Pickaxe ? PickaxePower : AxePower;

        public bool IsBiomeUnlockedForUpgrade(int currentLevel)
        {
            int requiredBiomeIndex = currentLevel - 1; // Sv.1->2 needs Biome 0, Sv.2->3 needs Biome 1, etc.
            return HighestUnlockedBiomeIndex >= requiredBiomeIndex;
        }

        public (string woodId, string woodName, int woodCost, string stoneId, string stoneName, int stoneCost) GetNextUpgradeCost(HarvestToolType tool)
        {
            int level = GetToolLevel(tool);
            int biomeIdx = Mathf.Clamp(level - 1, 0, BiomeCatalog.TotalBiomes - 1);
            BiomeSpec biome = BiomeCatalog.GetBiome(biomeIdx);

            // Meaningful, non-trivial upgrade costs that scale steadily across all 50 biomes
            int woodCost = 18 + biomeIdx * 6;
            int stoneCost = 15 + biomeIdx * 5;
            return (biome.WoodId, biome.WoodName, woodCost, biome.StoneId, biome.StoneName, stoneCost);
        }

        public bool CanUpgrade(HarvestToolType tool)
        {
            int level = GetToolLevel(tool);
            if (level >= MaxToolLevel || inventory == null) return false;
            if (!IsBiomeUnlockedForUpgrade(level)) return false;

            var cost = GetNextUpgradeCost(tool);
            return inventory.GetCountById(cost.woodId) >= cost.woodCost &&
                   inventory.GetCountById(cost.stoneId) >= cost.stoneCost;
        }

        public bool TryUpgrade(HarvestToolType tool)
        {
            if (!CanUpgrade(tool)) return false;

            var cost = GetNextUpgradeCost(tool);
            inventory.TryConsumeById(cost.woodId, cost.woodCost);
            inventory.TryConsumeById(cost.stoneId, cost.stoneCost);

            if (tool == HarvestToolType.Pickaxe) PickaxeLevel++;
            else AxeLevel++;

            ApplyToolVisuals();
            SyncProgressionStats();
            GameAudioManager.PlayToolUpgrade();
            OnToolsUpgraded?.Invoke();
            return true;
        }

        public void SetToolLevelsDev(int axeLevel, int pickaxeLevel)
        {
            AxeLevel = Mathf.Clamp(axeLevel, 1, MaxToolLevel);
            PickaxeLevel = Mathf.Clamp(pickaxeLevel, 1, MaxToolLevel);
            ApplyToolVisuals();
            SyncProgressionStats();
            OnToolsUpgraded?.Invoke();
        }

        public static int GetAxeModelIndex(int level, int modelCount)
        {
            if (modelCount <= 0) return -1;
            // Sv.1-5 -> 0 (Axe_Lv1), Sv.6-10 -> 1 (Axe_Lv2), ..., Sv.46-50 -> 9 (Axe_Lv10), Sv.51+ -> 10 (Axe_Lv11)
            return Mathf.Clamp((level - 1) / 5, 0, modelCount - 1);
        }

        private void ApplyToolVisuals()
        {
            if (axeLevelModels != null && axeLevelModels.Length > 0)
            {
                int activeIdx = GetAxeModelIndex(AxeLevel, axeLevelModels.Length);
                for (int i = 0; i < axeLevelModels.Length; i++)
                {
                    if (axeLevelModels[i] != null)
                        axeLevelModels[i].SetActive(i == activeIdx);
                }
            }
            else if (axeHeadRenderer != null)
            {
                axeHeadRenderer.material.color = GetColorForLevel(AxeLevel);
            }

            if (pickaxeLevelModels != null && pickaxeLevelModels.Length > 0)
            {
                int activePickIdx = GetAxeModelIndex(PickaxeLevel, pickaxeLevelModels.Length);
                for (int i = 0; i < pickaxeLevelModels.Length; i++)
                {
                    if (pickaxeLevelModels[i] != null)
                        pickaxeLevelModels[i].SetActive(i == activePickIdx);
                }
            }
            else if (pickaxeHeadRenderer != null)
            {
                pickaxeHeadRenderer.material.color = GetColorForLevel(PickaxeLevel);
            }
        }

        private static Color GetColorForLevel(int level)
        {
            if (level == 1) return new Color(0.56f, 0.59f, 0.63f);
            float hue = ((level - 2) * 0.11f) % 1f;
            return Color.HSVToRGB(hue, 0.65f, 0.88f);
        }

        public void CaptureState(GameSaveData data)
        {
            if (data == null) return;
            data.axeLevel = AxeLevel;
            data.pickaxeLevel = PickaxeLevel;
            data.highestUnlockedBiomeIndex = HighestUnlockedBiomeIndex;
        }

        public void RestoreState(GameSaveData data)
        {
            if (data == null) return;
            AxeLevel = Mathf.Clamp(data.axeLevel > 0 ? data.axeLevel : 1, 1, MaxToolLevel);
            PickaxeLevel = Mathf.Clamp(data.pickaxeLevel > 0 ? data.pickaxeLevel : 1, 1, MaxToolLevel);
            HighestUnlockedBiomeIndex = Mathf.Clamp(data.highestUnlockedBiomeIndex, 0, BiomeCatalog.TotalBiomes - 1);
            ApplyToolVisuals();
            SyncProgressionStats();
            OnToolsUpgraded?.Invoke();
        }
    }
}
