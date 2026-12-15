using System;
using LittleStorm.Data;
using LittleStorm.Resources;
using LittleStorm.World;
using UnityEngine;

namespace LittleStorm.Core
{
    [RequireComponent(typeof(Collider))]
    public class IslandCore : MonoBehaviour, ISaveable
    {
        [Header("Awakening Requirements")]
        [SerializeField] private ResourceCost[] awakeningCosts;
        [SerializeField] private int requiredActiveTowers = 1;
        [SerializeField] private float transferInterval = 0.1f;

        [Header("Awakening Visuals")]
        [SerializeField] private Transform coreCrystalVisual;
        [SerializeField] private Light coreLight;
        [SerializeField] private LightTower coreSafeBeacon;
        [SerializeField] private Color dormantColor = new Color(0.25f, 0.35f, 0.45f);
        [SerializeField] private Color awakenedColor = new Color(0.2f, 0.95f, 1f);

        private int currentDeliveredTotal;
        private int totalRequired;
        private bool isAwakened;
        private CarryInventory nearbyInventory;
        private float transferTimer;
        private int[] deliveredPerCost;

        public bool IsAwakened => isAwakened;
        public float AwakeningProgress => totalRequired > 0 ? Mathf.Clamp01((float)currentDeliveredTotal / totalRequired) : (isAwakened ? 1f : 0f);

        public event Action<IslandCore> OnIslandAwakened;

        private void Awake()
        {
            if (TryGetComponent<Collider>(out var col)) col.isTrigger = true;
            InitializeCosts();
            UpdateVisuals();
        }

        public void Configure(ResourceCost[] costs, int minTowers)
        {
            awakeningCosts = costs;
            requiredActiveTowers = Mathf.Max(0, minTowers);
            InitializeCosts();
            UpdateVisuals();
        }

        private void InitializeCosts()
        {
            totalRequired = 0;
            if (awakeningCosts == null)
            {
                deliveredPerCost = Array.Empty<int>();
                return;
            }

            deliveredPerCost = new int[awakeningCosts.Length];
            for (int i = 0; i < awakeningCosts.Length; i++)
            {
                totalRequired += awakeningCosts[i].amount;
            }
        }

        private void Update()
        {
            if (coreCrystalVisual != null)
            {
                float spinSpeed = isAwakened ? 70f : 15f;
                coreCrystalVisual.Rotate(Vector3.up, spinSpeed * Time.deltaTime, Space.World);
            }

            if (isAwakened || nearbyInventory == null || awakeningCosts == null) return;
            if (LightTower.ActiveTowers.Count < requiredActiveTowers) return;

            transferTimer -= Time.deltaTime;
            if (transferTimer > 0f) return;

            for (int i = 0; i < awakeningCosts.Length; i++)
            {
                if (deliveredPerCost[i] >= awakeningCosts[i].amount) continue;

                if (nearbyInventory.TryConsume(awakeningCosts[i].resourceType, 1))
                {
                    deliveredPerCost[i]++;
                    currentDeliveredTotal++;
                    transferTimer = transferInterval;
                    UpdateVisuals();

                    if (currentDeliveredTotal >= totalRequired)
                    {
                        AwakenCore(saveImmediately: true);
                    }
                    return;
                }
            }
        }

        private void AwakenCore(bool saveImmediately)
        {
            isAwakened = true;
            if (coreSafeBeacon != null) coreSafeBeacon.ActivateTower();
            UpdateVisuals();
            OnIslandAwakened?.Invoke(this);

            if (saveImmediately && SaveSystem.Instance != null)
            {
                SaveSystem.Instance.Save();
            }
        }

        private void UpdateVisuals()
        {
            float progress = AwakeningProgress;
            if (coreLight != null)
            {
                coreLight.color = Color.Lerp(dormantColor, awakenedColor, progress);
                coreLight.intensity = Mathf.Lerp(1.2f, 6f, progress);
                coreLight.range = Mathf.Lerp(8f, 28f, progress);
            }

            if (coreCrystalVisual != null && coreCrystalVisual.TryGetComponent<Renderer>(out var rend))
            {
                rend.material.color = Color.Lerp(dormantColor, awakenedColor, progress);
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other.TryGetComponent<CarryInventory>(out var inv))
            {
                nearbyInventory = inv;
                transferTimer = 0f;
            }
        }

        private void OnTriggerExit(Collider other)
        {
            if (nearbyInventory != null && other.gameObject == nearbyInventory.gameObject)
            {
                nearbyInventory = null;
            }
        }

        public void CaptureState(GameSaveData data)
        {
            data.islandCoreStage = currentDeliveredTotal;
            data.islandCoreAwakened = isAwakened;
        }

        public void RestoreState(GameSaveData data)
        {
            currentDeliveredTotal = data.islandCoreStage;
            if (data.islandCoreAwakened)
            {
                AwakenCore(saveImmediately: false);
            }
            else
            {
                UpdateVisuals();
            }
        }
    }
}
