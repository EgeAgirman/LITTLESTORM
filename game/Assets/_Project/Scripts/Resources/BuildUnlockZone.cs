using System;
using System.Collections.Generic;
using System.Text;
using LittleStorm.Core;
using LittleStorm.Data;
using UnityEngine;

namespace LittleStorm.Resources
{
    [Serializable]
    public struct DynamicResourceCost
    {
        public string resourceId;
        public string displayName;
        public int amount;
    }

    [RequireComponent(typeof(Collider))]
    public class BuildUnlockZone : MonoBehaviour
    {
        [Header("Identity")]
        [SerializeField] private string zoneId = "Zone_Land_01";
        [SerializeField] private DynamicResourceCost[] dynamicCosts;

        [Header("Transfer Feel")]
        [SerializeField, Min(0.01f)] private float transferInterval = 0.022f;

        [Header("Unlock Targets")]
        [SerializeField] private GameObject[] objectsToEnableOnUnlock;
        [SerializeField] private GameObject[] objectsToDisableOnUnlock;
        [SerializeField] private Transform diegeticProgressFill;
        [SerializeField] private Transform floatingBeacon;
        [SerializeField] private TextMesh worldCostLabel;

        private readonly Dictionary<string, int> delivered = new();
        private CarryInventory activeInventory;
        private float transferTimer;
        private float absorbPulse;
        private bool isUnlocked;
        private Action onUnlockedCallback;
        private Vector3 beaconBaseLocalPos;

        public string ZoneId => zoneId;
        public bool IsUnlocked => isUnlocked;

        private void Awake()
        {
            if (TryGetComponent<Collider>(out var col)) col.isTrigger = true;
            if (floatingBeacon != null) beaconBaseLocalPos = floatingBeacon.localPosition;
            UpdateDiegeticFill();
            UpdateCostLabel();
        }

        public void ConfigureDynamic(string id, DynamicResourceCost[] costs, Action onUnlocked, Transform progressFill, TextMesh label, Transform beacon = null)
        {
            zoneId = id;
            dynamicCosts = costs;
            onUnlockedCallback = onUnlocked;
            diegeticProgressFill = progressFill;
            worldCostLabel = label;
            floatingBeacon = beacon;
            if (floatingBeacon != null) beaconBaseLocalPos = floatingBeacon.localPosition;
            delivered.Clear();
            isUnlocked = false;
            UpdateDiegeticFill();
            UpdateCostLabel();
        }

        public void Configure(string id, ResourceCost[] requiredCosts, GameObject[] enableTargets, GameObject[] disableTargets = null)
        {
            zoneId = id;
            objectsToEnableOnUnlock = enableTargets;
            objectsToDisableOnUnlock = disableTargets;

            if (requiredCosts != null)
            {
                dynamicCosts = new DynamicResourceCost[requiredCosts.Length];
                for (int i = 0; i < requiredCosts.Length; i++)
                {
                    dynamicCosts[i] = new DynamicResourceCost
                    {
                        resourceId = requiredCosts[i].resourceType.ToString(),
                        displayName = requiredCosts[i].resourceType.ToString(),
                        amount = requiredCosts[i].amount
                    };
                }
            }

            SetTargetStates(false);
            UpdateDiegeticFill();
            UpdateCostLabel();
        }

        private void Update()
        {
            if (worldCostLabel != null && Camera.main != null && worldCostLabel.gameObject.activeSelf)
            {
                worldCostLabel.transform.rotation = Camera.main.transform.rotation;
            }

            if (absorbPulse > 0f)
            {
                absorbPulse = Mathf.MoveTowards(absorbPulse, 0f, Time.deltaTime * 4f);
            }

            if (floatingBeacon != null)
            {
                float spinSpeed = 55f + absorbPulse * 240f;
                floatingBeacon.Rotate(0f, spinSpeed * Time.deltaTime, 0f, Space.Self);
                float bob = Mathf.Sin(Time.time * 2.8f) * 0.12f;
                floatingBeacon.localPosition = beaconBaseLocalPos + new Vector3(0f, bob, 0f);
                float s = 1f + absorbPulse * 0.22f;
                floatingBeacon.localScale = new Vector3(0.42f * s, 0.42f * s, 0.42f * s);
            }

            if (isUnlocked || activeInventory == null || dynamicCosts == null) return;

            transferTimer -= Time.deltaTime;
            if (transferTimer > 0f) return;

            // Fast, smooth batch pull so even high-cost biomes drain in ~1 second
            int totalRemaining = GetTotalRemaining();
            int batchBudget = Mathf.Clamp(Mathf.CeilToInt(totalRemaining / 16f), 2, 6);
            bool pulledAny = false;

            for (int i = 0; i < dynamicCosts.Length && batchBudget > 0; i++)
            {
                string id = dynamicCosts[i].resourceId;
                int current = GetDelivered(id);
                int needed = dynamicCosts[i].amount - current;
                if (needed <= 0) continue;

                int available = activeInventory.GetCountById(id);
                if (available <= 0) continue;

                int take = Mathf.Min(needed, available, batchBudget);
                if (take > 0 && activeInventory.TryConsumeById(id, take))
                {
                    delivered[id] = current + take;
                    batchBudget -= take;
                    pulledAny = true;
                }
            }

            if (pulledAny)
            {
                transferTimer = transferInterval;
                absorbPulse = 1f;
                GameAudioManager.PlayResourceTick();
                UpdateDiegeticFill();
                UpdateCostLabel();

                if (AreAllCostsMet())
                {
                    CompleteUnlock();
                }
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other.TryGetComponent<CarryInventory>(out var inventory))
            {
                activeInventory = inventory;
                transferTimer = 0f;
            }
        }

        private void OnTriggerExit(Collider other)
        {
            if (activeInventory != null && other.gameObject == activeInventory.gameObject)
            {
                activeInventory = null;
            }
        }

        private int GetDelivered(string id) => delivered.TryGetValue(id, out int v) ? v : 0;

        private int GetTotalRemaining()
        {
            if (dynamicCosts == null) return 0;
            int rem = 0;
            for (int i = 0; i < dynamicCosts.Length; i++)
            {
                rem += Mathf.Max(0, dynamicCosts[i].amount - GetDelivered(dynamicCosts[i].resourceId));
            }
            return rem;
        }

        private bool AreAllCostsMet()
        {
            if (dynamicCosts == null || dynamicCosts.Length == 0) return true;
            for (int i = 0; i < dynamicCosts.Length; i++)
            {
                if (GetDelivered(dynamicCosts[i].resourceId) < dynamicCosts[i].amount) return false;
            }
            return true;
        }

        private float CalculateProgressNormalized()
        {
            if (isUnlocked) return 1f;
            if (dynamicCosts == null || dynamicCosts.Length == 0) return 0f;

            int totalRequired = 0;
            int totalDelivered = 0;
            for (int i = 0; i < dynamicCosts.Length; i++)
            {
                totalRequired += dynamicCosts[i].amount;
                totalDelivered += Mathf.Min(dynamicCosts[i].amount, GetDelivered(dynamicCosts[i].resourceId));
            }
            return totalRequired > 0 ? (float)totalDelivered / totalRequired : 0f;
        }

        private void CompleteUnlock()
        {
            isUnlocked = true;
            GameAudioManager.PlayIslandUnlock();
            SetTargetStates(true);
            UpdateDiegeticFill();
            UpdateCostLabel();
            onUnlockedCallback?.Invoke();

            // Vanish this unlock pad completely once unlocked
            gameObject.SetActive(false);
        }

        private void SetTargetStates(bool unlocked)
        {
            if (objectsToEnableOnUnlock != null)
            {
                for (int i = 0; i < objectsToEnableOnUnlock.Length; i++)
                {
                    if (objectsToEnableOnUnlock[i] != null) objectsToEnableOnUnlock[i].SetActive(unlocked);
                }
            }
            if (objectsToDisableOnUnlock != null)
            {
                for (int i = 0; i < objectsToDisableOnUnlock.Length; i++)
                {
                    if (objectsToDisableOnUnlock[i] != null) objectsToDisableOnUnlock[i].SetActive(!unlocked);
                }
            }
        }

        private void UpdateDiegeticFill()
        {
            if (diegeticProgressFill == null) return;
            float progress = CalculateProgressNormalized();
            float diameter = Mathf.Lerp(0.32f, 2.08f, progress);
            diegeticProgressFill.localScale = new Vector3(diameter, 0.08f, diameter);
        }

        private void UpdateCostLabel()
        {
            if (worldCostLabel == null) return;

            if (isUnlocked || dynamicCosts == null || dynamicCosts.Length == 0)
            {
                worldCostLabel.gameObject.SetActive(false);
                return;
            }

            worldCostLabel.gameObject.SetActive(true);
            var sb = new StringBuilder();
            sb.Append("YENİ ADA\n");
            for (int i = 0; i < dynamicCosts.Length; i++)
            {
                int remaining = Mathf.Max(0, dynamicCosts[i].amount - GetDelivered(dynamicCosts[i].resourceId));
                if (remaining <= 0) continue;
                if (sb.Length > 9) sb.Append("  |  ");
                sb.Append(dynamicCosts[i].displayName);
                sb.Append(": ");
                sb.Append(remaining);
            }
            worldCostLabel.text = sb.ToString();
        }
    }
}
