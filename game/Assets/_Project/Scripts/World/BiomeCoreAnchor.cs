using LittleStorm.Combat;
using LittleStorm.Core;
using LittleStorm.Resources;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// 8th-parcel Biome Core monument. Defeat the guarding enemy (if present) and deliver
    /// the biome's wood & stone to repair the Core, purify the biome's anomaly into a buff,
    /// unlock its Archive Log, and rescue any trapped Master NPC.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class BiomeCoreAnchor : MonoBehaviour
    {
        private int biomeIndex;
        private string woodId;
        private string woodName;
        private int woodRequired;
        private int woodDelivered;
        private string stoneId;
        private string stoneName;
        private int stoneRequired;
        private int stoneDelivered;

        private EnemyAI guardian;
        private Transform crystalVisual;
        private Renderer crystalRenderer;
        private Light coreLight;
        private LightTower safeTower;
        private TextMesh statusLabel;
        private GameObject trappedMasterCage;

        private CarryInventory nearbyInventory;
        private float transferTimer;
        private bool isRepaired;

        private static readonly Color CorruptedColor = new Color(0.95f, 0.22f, 0.34f);
        private static readonly Color RepairedColor = new Color(0.24f, 0.96f, 0.92f);

        public bool IsRepaired => isRepaired;

        public void Configure(
            int index,
            string wId,
            string wName,
            int wCost,
            string sId,
            string sName,
            int sCost,
            EnemyAI guardianEnemy,
            Transform crystal,
            Light lightComp,
            LightTower tower,
            TextMesh label,
            GameObject masterCage)
        {
            biomeIndex = index;
            woodId = wId;
            woodName = wName;
            woodRequired = Mathf.Max(1, wCost);
            stoneId = sId;
            stoneName = sName;
            stoneRequired = Mathf.Max(1, sCost);

            guardian = guardianEnemy;
            crystalVisual = crystal;
            crystalRenderer = crystal != null ? crystal.GetComponent<Renderer>() : null;
            coreLight = lightComp;
            safeTower = tower;
            statusLabel = label;
            trappedMasterCage = masterCage;

            if (TryGetComponent<Collider>(out var col)) col.isTrigger = true;
            if (safeTower != null) safeTower.DeactivateTower();

            if (BiomeStoryManager.Instance != null && BiomeStoryManager.Instance.IsBiomeRepaired(biomeIndex))
            {
                CompleteRepair(notifyStory: false);
            }
            else
            {
                RefreshVisuals();
            }
        }

        private void Update()
        {
            if (crystalVisual != null)
            {
                float spin = isRepaired ? 65f : 22f;
                crystalVisual.Rotate(Vector3.up, spin * Time.deltaTime, Space.World);
                Vector3 pos = crystalVisual.localPosition;
                pos.y = 1.85f + Mathf.Sin(Time.time * 2.6f) * 0.16f;
                crystalVisual.localPosition = pos;
            }

            if (statusLabel != null && Camera.main != null)
            {
                statusLabel.transform.rotation = Quaternion.LookRotation(
                    statusLabel.transform.position - Camera.main.transform.position);
            }

            if (isRepaired) return;

            bool guardianAlive = guardian != null && guardian.IsAlive;
            if (guardianAlive)
            {
                RefreshLabel(guardianAlive: true);
                return;
            }

            if (nearbyInventory == null)
            {
                RefreshLabel(guardianAlive: false);
                return;
            }

            transferTimer -= Time.deltaTime;
            if (transferTimer > 0f) return;

            bool consumed = false;
            if (woodDelivered < woodRequired && nearbyInventory.TryConsumeById(woodId, 1))
            {
                woodDelivered++;
                consumed = true;
            }
            else if (stoneDelivered < stoneRequired && nearbyInventory.TryConsumeById(stoneId, 1))
            {
                stoneDelivered++;
                consumed = true;
            }

            if (consumed)
            {
                transferTimer = 0.055f;
                RefreshVisuals();

                if (woodDelivered >= woodRequired && stoneDelivered >= stoneRequired)
                {
                    CompleteRepair(notifyStory: true);
                }
            }
        }

        private void CompleteRepair(bool notifyStory)
        {
            isRepaired = true;
            woodDelivered = woodRequired;
            stoneDelivered = stoneRequired;

            if (safeTower != null) safeTower.ActivateTower();
            if (trappedMasterCage != null) trappedMasterCage.SetActive(false);

            RefreshVisuals();

            if (notifyStory)
            {
                GameAudioManager.PlayToolUpgrade();
                if (BiomeStoryManager.Instance != null)
                {
                    BiomeStoryManager.Instance.RepairBiomeCore(biomeIndex);
                }
            }
        }

        private void RefreshVisuals()
        {
            float progress = (woodRequired + stoneRequired) > 0
                ? Mathf.Clamp01((float)(woodDelivered + stoneDelivered) / (woodRequired + stoneRequired))
                : 1f;

            Color c = isRepaired ? RepairedColor : Color.Lerp(CorruptedColor, RepairedColor, progress);
            if (crystalRenderer != null) crystalRenderer.material.SetColor("_BaseColor", c);
            if (coreLight != null)
            {
                coreLight.color = c;
                coreLight.intensity = isRepaired ? 6.0f : Mathf.Lerp(2.4f, 4.8f, progress);
            }

            bool guardianAlive = guardian != null && guardian.IsAlive;
            RefreshLabel(guardianAlive);
        }

        private void RefreshLabel(bool guardianAlive)
        {
            if (statusLabel == null) return;

            if (isRepaired)
            {
                statusLabel.text = $"BİYOM {biomeIndex + 1} ÇEKİRDEĞİ\n[ONARILDI]";
                statusLabel.color = RepairedColor;
                return;
            }

            if (guardianAlive)
            {
                statusLabel.text = $"BİYOM {biomeIndex + 1} ÇEKİRDEĞİ\nÖnce Muhafızı Yen!";
                statusLabel.color = new Color(1f, 0.42f, 0.36f);
                return;
            }

            int remW = Mathf.Max(0, woodRequired - woodDelivered);
            int remS = Mathf.Max(0, stoneRequired - stoneDelivered);
            statusLabel.text = $"ÇEKİRDEĞİ ONAR\n{woodName}: {remW} | {stoneName}: {remS}";
            statusLabel.color = new Color(1f, 0.90f, 0.50f);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other.TryGetComponent<CarryInventory>(out var inv))
            {
                nearbyInventory = inv;
            }
        }

        private void OnTriggerExit(Collider other)
        {
            if (nearbyInventory != null && other.gameObject == nearbyInventory.gameObject)
            {
                nearbyInventory = null;
            }
        }
    }
}
