using System;
using UnityEngine;

namespace LittleStorm.Data
{
    [Serializable]
    public struct ResourceCost
    {
        public ResourceType resourceType;
        [Min(1)] public int amount;
    }

    [CreateAssetMenu(fileName = "Upgrade_", menuName = "LittleStorm/Data/Upgrade Definition")]
    public class UpgradeDefinition : ScriptableObject
    {
        [Header("Identity")]
        public string upgradeId;
        public string displayName;
        [TextArea] public string description;
        public UpgradeBranch branch;

        [Header("Progression")]
        [Min(1)] public int maxLevel = 3;
        public ResourceCost[] baseCosts;
        [Min(1f)] public float costScalePerLevel = 1.6f;

        [Header("Per-Level Bonuses")]
        public float harvestDamageBonus;
        public float combatDamageBonus;
        public int carryCapacityBonus;
        public float magnetRadiusBonus;
        public float moveSpeedBonus;
        public float dashCooldownReduction;
        public float stormResistanceBonus;
        public float maxHealthBonus;

        public int GetCostAmount(ResourceCost baseCost, int currentLevel)
        {
            return Mathf.RoundToInt(baseCost.amount * Mathf.Pow(costScalePerLevel, currentLevel));
        }
    }
}
