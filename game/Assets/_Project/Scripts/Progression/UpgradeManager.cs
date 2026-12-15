using System;
using System.Collections.Generic;
using LittleStorm.Core;
using LittleStorm.Data;
using LittleStorm.Resources;
using UnityEngine;

namespace LittleStorm.Progression
{
    public class UpgradeManager : MonoBehaviour, ISaveable
    {
        [SerializeField] private PlayerStats playerStats;
        [SerializeField] private CarryInventory inventory;
        [SerializeField] private UpgradeDefinition[] availableUpgrades;

        private readonly Dictionary<string, int> upgradeLevels = new();

        public event Action<UpgradeDefinition, int> OnUpgradePurchased;

        private void Awake()
        {
            if (playerStats == null) TryGetComponent(out playerStats);
            if (inventory == null) TryGetComponent(out inventory);
        }

        public void SetUpgrades(UpgradeDefinition[] definitions)
        {
            availableUpgrades = definitions;
            RecalculatePlayerStats();
        }

        public int GetLevel(UpgradeDefinition upgrade)
        {
            if (upgrade == null) return 0;
            return upgradeLevels.TryGetValue(upgrade.upgradeId, out int lvl) ? lvl : 0;
        }

        public bool CanPurchase(UpgradeDefinition upgrade)
        {
            if (upgrade == null || inventory == null) return false;

            int currentLevel = GetLevel(upgrade);
            if (currentLevel >= upgrade.maxLevel) return false;

            if (upgrade.baseCosts != null)
            {
                for (int i = 0; i < upgrade.baseCosts.Length; i++)
                {
                    var cost = upgrade.baseCosts[i];
                    int required = upgrade.GetCostAmount(cost, currentLevel);
                    if (inventory.GetCount(cost.resourceType) < required) return false;
                }
            }

            return true;
        }

        public bool TryPurchase(UpgradeDefinition upgrade)
        {
            if (!CanPurchase(upgrade)) return false;

            int currentLevel = GetLevel(upgrade);
            if (upgrade.baseCosts != null)
            {
                for (int i = 0; i < upgrade.baseCosts.Length; i++)
                {
                    var cost = upgrade.baseCosts[i];
                    int required = upgrade.GetCostAmount(cost, currentLevel);
                    inventory.TryConsume(cost.resourceType, required);
                }
            }

            int nextLevel = currentLevel + 1;
            upgradeLevels[upgrade.upgradeId] = nextLevel;
            RecalculatePlayerStats();
            OnUpgradePurchased?.Invoke(upgrade, nextLevel);

            if (SaveSystem.Instance != null) SaveSystem.Instance.Save();
            return true;
        }

        private void RecalculatePlayerStats()
        {
            if (playerStats == null || availableUpgrades == null) return;

            float harvestDmg = 0f;
            float combatDmg = 0f;
            int carryCap = 0;
            float magnet = 0f;
            float moveSpd = 0f;
            float dashRed = 0f;
            float stormRes = 0f;
            float maxHp = 0f;

            for (int i = 0; i < availableUpgrades.Length; i++)
            {
                var def = availableUpgrades[i];
                if (def == null) continue;
                int lvl = GetLevel(def);
                if (lvl <= 0) continue;

                harvestDmg += def.harvestDamageBonus * lvl;
                combatDmg += def.combatDamageBonus * lvl;
                carryCap += def.carryCapacityBonus * lvl;
                magnet += def.magnetRadiusBonus * lvl;
                moveSpd += def.moveSpeedBonus * lvl;
                dashRed += def.dashCooldownReduction * lvl;
                stormRes += def.stormResistanceBonus * lvl;
                maxHp += def.maxHealthBonus * lvl;
            }

            playerStats.ApplyUpgradeBonuses(harvestDmg, combatDmg, carryCap, magnet, moveSpd, dashRed, stormRes, maxHp);
        }

        public void CaptureState(GameSaveData data)
        {
            data.upgrades.Clear();
            foreach (var kvp in upgradeLevels)
            {
                data.upgrades.Add(new UpgradeSaveEntry
                {
                    upgradeId = kvp.Key,
                    level = kvp.Value
                });
            }
        }

        public void RestoreState(GameSaveData data)
        {
            upgradeLevels.Clear();
            if (data.upgrades != null)
            {
                for (int i = 0; i < data.upgrades.Count; i++)
                {
                    upgradeLevels[data.upgrades[i].upgradeId] = data.upgrades[i].level;
                }
            }
            RecalculatePlayerStats();
        }
    }
}
