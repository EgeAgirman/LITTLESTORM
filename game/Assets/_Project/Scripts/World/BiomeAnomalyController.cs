using LittleStorm.Core;
using LittleStorm.Player;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Applies per-biome escalating anomaly hazards (DOT + speed shifts) and storm pressure
    /// when outside LightTower safe zones, and grants a Sanctuary Buff inside repaired biomes.
    /// </summary>
    public class BiomeAnomalyController : MonoBehaviour
    {
        public static BiomeAnomalyController Instance { get; private set; }

        public BiomeAnomalyType ActiveAnomaly { get; private set; }
        public bool IsProtectedByTower { get; private set; }
        public bool IsInRepairedSanctuary { get; private set; }
        public float CurrentTotalDps { get; private set; }

        private PlayerController playerController;
        private PlayerHealth playerHealth;
        private PlayerStats playerStats;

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
            playerController = FindAnyObjectByType<PlayerController>();
            if (playerController != null)
            {
                playerController.TryGetComponent(out playerHealth);
                playerController.TryGetComponent(out playerStats);
            }
        }

        private void Update()
        {
            if (!GameplayHUD.IsGameStarted || playerController == null || playerHealth == null) return;

            int biomeIdx = BiomeStoryManager.Instance != null ? BiomeStoryManager.Instance.CurrentPlayerBiomeIndex : 0;
            bool repaired = BiomeStoryManager.Instance != null && BiomeStoryManager.Instance.IsBiomeRepaired(biomeIdx);
            bool protectedByTower = LightTower.IsPositionProtected(playerController.transform.position)
                                    || TownHallPortalTrigger.IsPlayerInsideTownHall;

            IsProtectedByTower = protectedByTower;
            IsInRepairedSanctuary = repaired;
            ActiveAnomaly = BiomeStoryData.GetAnomalyForBiome(biomeIdx);

            // LightTower safe zones always protect and heal
            if (protectedByTower)
            {
                playerHealth.SetSafeZoneStatus(true);
                playerController.SetExternalSpeedMultiplier(repaired ? 1.12f : 1.0f);
                CurrentTotalDps = 0f;
                return;
            }

            // Repaired Biome Core turns that biome's anomaly into a gentle Sanctuary Buff
            if (repaired)
            {
                playerHealth.SetSafeZoneStatus(false);
                playerController.SetExternalSpeedMultiplier(1.15f);
                playerHealth.Heal(4.0f * Time.deltaTime);

                // Even repaired biomes still feel active storms at reduced intensity
                float stormDps = ComputeStormDps(biomeIdx) * 0.35f;
                CurrentTotalDps = stormDps;
                if (stormDps > 0f)
                {
                    playerHealth.TakeDamage(stormDps * Time.deltaTime, ignoreDashInvulnerability: true, isSilentDot: true);
                }
                return;
            }

            playerHealth.SetSafeZoneStatus(biomeIdx == 0 && (StormController.Instance == null || StormController.Instance.CurrentPhase == StormPhase.Calm));

            BiomeDifficultySpec diff = BiomeStoryData.GetDifficulty(biomeIdx);
            float anomalyRes = playerStats != null ? playerStats.AnomalyResistance : 0f;

            // Movement speed modifier
            float speedMult = diff.MoveSpeedMultiplier;
            if (ActiveAnomaly == BiomeAnomalyType.VoidTimeRift)
            {
                // Time Rift pulses between slow and fast bursts
                speedMult = Mathf.Lerp(0.72f, 1.24f, 0.5f + 0.5f * Mathf.Sin(Time.time * 2.2f));
            }
            else if (speedMult < 1f)
            {
                speedMult = Mathf.Lerp(speedMult, 1f, anomalyRes);
            }
            playerController.SetExternalSpeedMultiplier(speedMult);

            // Escalating anomaly DOT + storm DOT
            float anomalyDps = diff.HazardDps * (1f - anomalyRes);
            float activeStormDps = ComputeStormDps(biomeIdx);
            CurrentTotalDps = anomalyDps + activeStormDps;

            if (CurrentTotalDps > 0.01f)
            {
                playerHealth.TakeDamage(CurrentTotalDps * Time.deltaTime, ignoreDashInvulnerability: true, isSilentDot: true);
            }
        }

        private float ComputeStormDps(int biomeIdx)
        {
            if (StormController.Instance == null || StormController.Instance.CurrentPhase != StormPhase.ActiveStorm)
                return 0f;

            float stormRes = playerStats != null ? playerStats.StormResistance : 0f;
            float baseStormDps = StormController.Instance.GetStormDamagePerSecond(biomeIdx);
            return baseStormDps * (1f - stormRes);
        }
    }
}
