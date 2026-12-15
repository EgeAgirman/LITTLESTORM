using System;
using System.Collections.Generic;
using LittleStorm.Player;
using LittleStorm.World;
using UnityEngine;

namespace LittleStorm.Core
{
    /// <summary>
    /// Tracks story progression across all 50 biomes: repaired Biome Cores,
    /// rescued Master NPCs, unlocked Archive Logs, and permanent stat bonuses.
    /// </summary>
    public class BiomeStoryManager : MonoBehaviour, ISaveable
    {
        public static BiomeStoryManager Instance { get; private set; }

        private readonly HashSet<int> repairedBiomes = new();
        private readonly HashSet<int> rescuedMasters = new();
        private readonly List<int> unlockedLogOrder = new();

        public int CurrentPlayerBiomeIndex { get; private set; }
        public int RepairedBiomeCount => repairedBiomes.Count;
        public int RescuedMasterCount => rescuedMasters.Count;
        public IReadOnlyList<int> UnlockedLogOrder => unlockedLogOrder;

        public string ActiveStoryBannerTitle { get; private set; }
        public string ActiveStoryBannerBody { get; private set; }
        public float StoryBannerTimer { get; private set; }

        public event Action<int> OnBiomeCoreRepaired;
        public event Action<MasterNpcSpec> OnMasterRescued;

        private PlayerStats playerStats;
        private ArchipelagoWorldGenerator worldGenerator;
        private Transform playerTransform;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            worldGenerator = FindAnyObjectByType<ArchipelagoWorldGenerator>();
            var pc = FindAnyObjectByType<PlayerController>();
            if (pc != null)
            {
                playerTransform = pc.transform;
                pc.TryGetComponent(out playerStats);
            }

            RecalculateStoryBonuses();
        }

        private void Update()
        {
            if (StoryBannerTimer > 0f)
            {
                StoryBannerTimer -= Time.deltaTime;
            }

            if (worldGenerator != null && playerTransform != null)
            {
                CurrentPlayerBiomeIndex = worldGenerator.GetBiomeIndexAtPosition(playerTransform.position);
            }
        }

        public bool IsBiomeRepaired(int biomeIndex) => repairedBiomes.Contains(biomeIndex);
        public bool IsMasterRescued(int masterIndex) => rescuedMasters.Contains(masterIndex);

        public void RepairBiomeCore(int biomeIndex)
        {
            int idx = Mathf.Clamp(biomeIndex, 0, BiomeCatalog.TotalBiomes - 1);
            if (!repairedBiomes.Add(idx)) return;

            if (!unlockedLogOrder.Contains(idx))
            {
                unlockedLogOrder.Add(idx);
            }

            string biomeName = BiomeCatalog.GetBiome(idx).BiomeName;
            string log = BiomeStoryData.GetArchiveLog(idx);
            ShowStoryBanner($"ÇEKİRDEK ONARILDI — {biomeName}", log, 6.5f);

            if (BiomeStoryData.TryGetMasterForBiome(idx, out MasterNpcSpec master))
            {
                RescueMaster(master.MasterIndex);
            }

            RecalculateStoryBonuses();
            OnBiomeCoreRepaired?.Invoke(idx);

            if (SaveSystem.Instance != null)
            {
                SaveSystem.Instance.Save();
            }
        }

        public void RescueMaster(int masterIndex)
        {
            int idx = Mathf.Clamp(masterIndex, 0, BiomeStoryData.TotalMasters - 1);
            if (!rescuedMasters.Add(idx)) return;

            MasterNpcSpec master = BiomeStoryData.GetMaster(idx);
            ShowStoryBanner(
                $"USTA KURTARILDI: {master.Name} ({master.Title})",
                $"\"{master.RescueDialogue}\"\nKalıcı Bonus: {master.BuffLabel}",
                7.5f);

            RecalculateStoryBonuses();
            OnMasterRescued?.Invoke(master);
        }

        public void ShowStoryBanner(string title, string body, float duration = 6f)
        {
            ActiveStoryBannerTitle = title;
            ActiveStoryBannerBody = body;
            StoryBannerTimer = duration;
        }

        public void RecalculateStoryBonuses()
        {
            if (playerStats == null)
            {
                var pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) pc.TryGetComponent(out playerStats);
            }
            if (playerStats == null) return;

            float maxHealthBonus = 0f;
            float moveSpeedBonus = 0f;
            float combatDamageBonus = repairedBiomes.Count * 1.5f;
            float anomalyResBonus = repairedBiomes.Count * 0.01f;
            float stormResBonus = repairedBiomes.Count * 0.005f;
            float harvestBonus = 0f;
            float dashCooldownRed = 0f;

            foreach (int mIdx in rescuedMasters)
            {
                MasterNpcSpec m = BiomeStoryData.GetMaster(mIdx);
                switch (m.BuffType)
                {
                    case MasterBuffType.MaxHealth: maxHealthBonus += m.BuffValue; break;
                    case MasterBuffType.MoveSpeed: moveSpeedBonus += m.BuffValue; break;
                    case MasterBuffType.CombatDamage: combatDamageBonus += m.BuffValue; break;
                    case MasterBuffType.AnomalyResistance: anomalyResBonus += m.BuffValue; break;
                    case MasterBuffType.StormResistance: stormResBonus += m.BuffValue; break;
                    case MasterBuffType.HarvestPower: harvestBonus += m.BuffValue; break;
                    case MasterBuffType.DashCooldown: dashCooldownRed += m.BuffValue; break;
                }
            }

            playerStats.ApplyStoryBonuses(
                combatDamageBonus,
                moveSpeedBonus,
                dashCooldownRed,
                stormResBonus,
                maxHealthBonus,
                anomalyResBonus,
                harvestBonus);
        }

        public void CaptureState(GameSaveData data)
        {
            data.repairedBiomeIndices.Clear();
            foreach (int idx in repairedBiomes)
            {
                data.repairedBiomeIndices.Add(idx);
            }

            data.rescuedMasterIndices.Clear();
            foreach (int mIdx in rescuedMasters)
            {
                data.rescuedMasterIndices.Add(mIdx);
            }
        }

        public void RestoreState(GameSaveData data)
        {
            repairedBiomes.Clear();
            unlockedLogOrder.Clear();
            if (data.repairedBiomeIndices != null)
            {
                for (int i = 0; i < data.repairedBiomeIndices.Count; i++)
                {
                    int idx = data.repairedBiomeIndices[i];
                    if (repairedBiomes.Add(idx)) unlockedLogOrder.Add(idx);
                }
            }

            rescuedMasters.Clear();
            if (data.rescuedMasterIndices != null)
            {
                for (int i = 0; i < data.rescuedMasterIndices.Count; i++)
                {
                    rescuedMasters.Add(data.rescuedMasterIndices[i]);
                }
            }

            RecalculateStoryBonuses();
        }
    }
}
