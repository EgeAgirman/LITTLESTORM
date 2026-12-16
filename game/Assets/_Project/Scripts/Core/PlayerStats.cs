using System;
using UnityEngine;

namespace LittleStorm.Core
{
    public class PlayerStats : MonoBehaviour
    {
        [Header("Base Stats - Harvest & Combat")]
        [SerializeField] private float baseHarvestDamage = 1f;
        [SerializeField] private float baseCombatDamage = 18f;

        [Header("Base Stats - Logistics")]
        [SerializeField] private int baseCarryCapacity = 16;
        [SerializeField] private float baseMagnetRadius = 3.2f;

        [Header("Base Stats - Agility & Defense")]
        [SerializeField] private float baseMoveSpeed = 6.5f;
        [SerializeField] private float baseDashCooldown = 1.6f;
        [SerializeField] private float baseMaxHealth = 100f;
        [SerializeField, Range(0f, 0.8f)] private float baseStormResistance = 0f;

        public float HarvestDamage { get; private set; }
        public float CombatDamage { get; private set; }
        public int CarryCapacity { get; private set; }
        public float MagnetRadius { get; private set; }
        public float MoveSpeed { get; private set; }
        public float DashCooldown { get; private set; }
        public float MaxHealth { get; private set; }
        public float StormResistance { get; private set; }
        public float AnomalyResistance { get; private set; }
        public float HarvestPowerMultiplier { get; private set; } = 1f;

        private float upgradeHarvestDamage;
        private float upgradeCombatDamage;
        private int upgradeCarryCapacity;
        private float upgradeMagnetRadius;
        private float upgradeMoveSpeed;
        private float upgradeDashCooldownReduction;
        private float upgradeStormResistance;
        private float upgradeMaxHealth;

        private float storyCombatDamage;
        private float storyMoveSpeed;
        private float storyDashCooldownReduction;
        private float storyStormResistance;
        private float storyMaxHealth;
        private float storyAnomalyResistance;
        private float storyHarvestMultiplierBonus;
        private float progressionMaxHealth;

        private float templeCombatDamage;
        private float templeMoveSpeed;
        private float templeDashReduction;
        private float templeStormResistance;
        private float templeHarvestBonus;

        private float altarMaxHealth;
        private float altarCombatDamage;

        public event Action OnStatsChanged;

        private void Awake()
        {
            ResetToBase();
        }

        public void ResetToBase()
        {
            upgradeHarvestDamage = 0f;
            upgradeCombatDamage = 0f;
            upgradeCarryCapacity = 0;
            upgradeMagnetRadius = 0f;
            upgradeMoveSpeed = 0f;
            upgradeDashCooldownReduction = 0f;
            upgradeStormResistance = 0f;
            upgradeMaxHealth = 0f;

            storyCombatDamage = 0f;
            storyMoveSpeed = 0f;
            storyDashCooldownReduction = 0f;
            storyStormResistance = 0f;
            storyMaxHealth = 0f;
            storyAnomalyResistance = 0f;
            storyHarvestMultiplierBonus = 0f;
            progressionMaxHealth = 0f;
            templeCombatDamage = 0f;
            templeMoveSpeed = 0f;
            templeDashReduction = 0f;
            templeStormResistance = 0f;
            templeHarvestBonus = 0f;
            altarMaxHealth = 0f;
            altarCombatDamage = 0f;

            RecalculateTotals();
        }

        public void ApplyUpgradeBonuses(
            float harvestDamageBonus,
            float combatDamageBonus,
            int carryCapacityBonus,
            float magnetRadiusBonus,
            float moveSpeedBonus,
            float dashCooldownReduction,
            float stormResistanceBonus,
            float maxHealthBonus)
        {
            upgradeHarvestDamage = harvestDamageBonus;
            upgradeCombatDamage = combatDamageBonus;
            upgradeCarryCapacity = carryCapacityBonus;
            upgradeMagnetRadius = magnetRadiusBonus;
            upgradeMoveSpeed = moveSpeedBonus;
            upgradeDashCooldownReduction = dashCooldownReduction;
            upgradeStormResistance = stormResistanceBonus;
            upgradeMaxHealth = maxHealthBonus;
            RecalculateTotals();
        }

        public void ApplyStoryBonuses(
            float combatDamageBonus,
            float moveSpeedBonus,
            float dashCooldownReduction,
            float stormResistanceBonus,
            float maxHealthBonus,
            float anomalyResistanceBonus,
            float harvestMultiplierBonus)
        {
            storyCombatDamage = combatDamageBonus;
            storyMoveSpeed = moveSpeedBonus;
            storyDashCooldownReduction = dashCooldownReduction;
            storyStormResistance = stormResistanceBonus;
            storyMaxHealth = maxHealthBonus;
            storyAnomalyResistance = anomalyResistanceBonus;
            storyHarvestMultiplierBonus = harvestMultiplierBonus;
            RecalculateTotals();
        }

        public void ApplyProgressionBonuses(int highestUnlockedBiomeIndex, int axeLevel, int pickaxeLevel)
        {
            progressionMaxHealth = 0f;
            RecalculateTotals();
        }

        public void AddTempleBlessing(
            float combatDamageBonus,
            float moveSpeedBonus,
            float dashCooldownReduction,
            float stormResistanceBonus,
            float harvestMultiplierBonus)
        {
            templeCombatDamage += combatDamageBonus;
            templeMoveSpeed += moveSpeedBonus;
            templeDashReduction += dashCooldownReduction;
            templeStormResistance += stormResistanceBonus;
            templeHarvestBonus += harvestMultiplierBonus;
            RecalculateTotals();
        }

        public void ApplyRunicAltarBonuses(float maxHealthBonus, float combatDamageBonus)
        {
            altarMaxHealth = Mathf.Max(0f, maxHealthBonus);
            altarCombatDamage = Mathf.Max(0f, combatDamageBonus);
            RecalculateTotals();
        }

        private void RecalculateTotals()
        {
            HarvestDamage = baseHarvestDamage + upgradeHarvestDamage;
            CombatDamage = baseCombatDamage + upgradeCombatDamage + storyCombatDamage + templeCombatDamage + altarCombatDamage;
            CarryCapacity = Mathf.Max(4, baseCarryCapacity + upgradeCarryCapacity);
            MagnetRadius = Mathf.Max(1.5f, baseMagnetRadius + upgradeMagnetRadius);
            MoveSpeed = Mathf.Max(3f, baseMoveSpeed + upgradeMoveSpeed + storyMoveSpeed + templeMoveSpeed);
            DashCooldown = Mathf.Max(0.45f, baseDashCooldown - upgradeDashCooldownReduction - storyDashCooldownReduction - templeDashReduction);
            StormResistance = Mathf.Clamp(baseStormResistance + upgradeStormResistance + storyStormResistance + templeStormResistance, 0f, 0.85f);
            AnomalyResistance = Mathf.Clamp(storyAnomalyResistance, 0f, 0.78f);
            HarvestPowerMultiplier = 1f + Mathf.Max(0f, storyHarvestMultiplierBonus + templeHarvestBonus);
            MaxHealth = Mathf.Clamp(baseMaxHealth + upgradeMaxHealth + storyMaxHealth + progressionMaxHealth, 50f, 100f) + altarMaxHealth;
            OnStatsChanged?.Invoke();
        }
    }
}
