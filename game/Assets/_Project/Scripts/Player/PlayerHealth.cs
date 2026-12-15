using System;
using LittleStorm.Combat;
using LittleStorm.Core;
using LittleStorm.Resources;
using UnityEngine;
using UnityEngine.Rendering;

namespace LittleStorm.Player
{
    public class PlayerHealth : MonoBehaviour, ISaveable
    {
        [SerializeField] private PlayerStats stats;
        [SerializeField] private PlayerController controller;
        [SerializeField] private CarryInventory inventory;
        [SerializeField] private Transform defaultRespawnPoint;
        [SerializeField] private float safeRegenPerSecond = 3.5f;
        [SerializeField] private float outOfCombatRegenPerSecond = 2.5f;
        [SerializeField] private float regenDelayAfterDamage = 6.0f;

        private float currentHealth;
        private float lastKnownMaxHealth;
        private float regenDelayTimer;
        private Vector3 safeRespawnPosition;
        private bool isInSafeZone = true;

        private Transform worldBarRoot;
        private Transform worldBarTrail;
        private Transform worldBarFill;
        private Material worldBarFillMat;
        private Camera cachedCam;
        private float displayedNorm = 1f;
        private float trailNorm = 1f;

        public float CurrentHealth => currentHealth;
        public float MaxHealth => stats != null ? stats.MaxHealth : 100f;
        public float NormalizedHealth => MaxHealth > 0f ? currentHealth / MaxHealth : 1f;
        public bool IsInSafeZone => isInSafeZone;

        public event Action<float, float> OnHealthChanged;
        public event Action OnRecoveredAtSafePoint;

        private void Awake()
        {
            if (stats == null) TryGetComponent(out stats);
            if (controller == null) TryGetComponent(out controller);
            if (inventory == null) TryGetComponent(out inventory);
            safeRespawnPosition = defaultRespawnPoint != null ? defaultRespawnPoint.position : transform.position;
            safeRegenPerSecond = Mathf.Min(safeRegenPerSecond, 3.5f);
            outOfCombatRegenPerSecond = Mathf.Min(outOfCombatRegenPerSecond, 2.5f);
            regenDelayAfterDamage = Mathf.Max(regenDelayAfterDamage, 6.0f);
            lastKnownMaxHealth = MaxHealth;
            currentHealth = lastKnownMaxHealth;
            displayedNorm = 1f;
            trailNorm = 1f;
            CreateWorldHealthBar();
        }

        private static GameObject CreateBarQuad(string name, Transform parent, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            if (go.TryGetComponent<Collider>(out var col)) Destroy(col);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;
            if (go.TryGetComponent<Renderer>(out var rend))
            {
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }
            return go;
        }

        private static Material CreateUnlitBarMat(Shader shader, Color col)
        {
            var mat = new Material(shader);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
            return mat;
        }

        private void CreateWorldHealthBar()
        {
            if (worldBarRoot != null) return;

            var rootGo = new GameObject("PlayerWorldHealthBar");
            rootGo.transform.SetParent(transform, false);
            rootGo.transform.localPosition = new Vector3(0f, 2.34f, 0f);
            worldBarRoot = rootGo.transform;

            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");

            // Crisp warm-gold outer border, dark recessed track, damage trail, and vibrant HP fill (flat quads, zero Z-fighting, zero shadows)
            CreateBarQuad("HPBarBorder", worldBarRoot, new Vector3(0f, 0f, 0.01f), new Vector3(1.26f, 0.19f, 1f), CreateUnlitBarMat(unlit, new Color(0.58f, 0.40f, 0.18f, 1f)));
            CreateBarQuad("HPBarTrack",  worldBarRoot, new Vector3(0f, 0f, 0.00f), new Vector3(1.18f, 0.13f, 1f), CreateUnlitBarMat(unlit, new Color(0.11f, 0.12f, 0.13f, 1f)));

            var trailGo = CreateBarQuad("HPBarTrail", worldBarRoot, new Vector3(0f, 0f, -0.01f), new Vector3(1.14f, 0.095f, 1f), CreateUnlitBarMat(unlit, new Color(1.00f, 0.92f, 0.62f, 1f)));
            worldBarTrail = trailGo.transform;

            worldBarFillMat = CreateUnlitBarMat(unlit, new Color(0.20f, 0.94f, 0.36f, 1f));
            var fillGo = CreateBarQuad("HPBarFill", worldBarRoot, new Vector3(0f, 0f, -0.02f), new Vector3(1.14f, 0.095f, 1f), worldBarFillMat);
            worldBarFill = fillGo.transform;

            worldBarRoot.gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            if (stats != null) stats.OnStatsChanged += HandleStatsChanged;
        }

        private void OnDisable()
        {
            if (stats != null) stats.OnStatsChanged -= HandleStatsChanged;
        }

        private void HandleStatsChanged()
        {
            float newMax = MaxHealth;
            if (newMax > lastKnownMaxHealth)
            {
                currentHealth = Mathf.Min(newMax, currentHealth + (newMax - lastKnownMaxHealth));
            }
            else
            {
                currentHealth = Mathf.Min(currentHealth, newMax);
            }
            lastKnownMaxHealth = newMax;
            OnHealthChanged?.Invoke(currentHealth, newMax);
        }

        private void Update()
        {
            if (regenDelayTimer > 0f)
            {
                regenDelayTimer = Mathf.Max(0f, regenDelayTimer - Time.deltaTime);
                return;
            }

            if (currentHealth < MaxHealth)
            {
                // Percentage-based regen scaled to MaxHealth so recovery stays fair from Biome 1 to Biome 50
                float pctRate = isInSafeZone ? 0.035f : 0.022f;
                float flatFloor = isInSafeZone ? safeRegenPerSecond : outOfCombatRegenPerSecond;
                float rate = Mathf.Max(flatFloor, MaxHealth * pctRate);
                Heal(rate * Time.deltaTime);
            }
        }

        public void NotifyCombatActivity()
        {
            regenDelayTimer = Mathf.Max(regenDelayTimer, regenDelayAfterDamage);
        }

        private void LateUpdate()
        {
            if (worldBarRoot == null || worldBarFill == null) return;

            bool shouldShow = GameplayHUD.IsGameStarted;
            if (worldBarRoot.gameObject.activeSelf != shouldShow)
            {
                worldBarRoot.gameObject.SetActive(shouldShow);
            }
            if (!shouldShow) return;

            if (cachedCam == null) cachedCam = Camera.main;
            if (cachedCam != null)
            {
                worldBarRoot.rotation = cachedCam.transform.rotation;
            }

            float targetNorm = Mathf.Clamp01(NormalizedHealth);
            displayedNorm = Mathf.Lerp(displayedNorm, targetNorm, Time.deltaTime * 14f);
            if (trailNorm < displayedNorm) trailNorm = displayedNorm;
            else trailNorm = Mathf.Lerp(trailNorm, displayedNorm, Time.deltaTime * 3.8f);

            const float fullW = 1.14f;
            if (worldBarTrail != null)
            {
                bool showTrail = trailNorm > 0.005f;
                worldBarTrail.gameObject.SetActive(showTrail);
                if (showTrail)
                {
                    float tw = fullW * trailNorm;
                    worldBarTrail.localScale = new Vector3(tw, 0.095f, 1f);
                    worldBarTrail.localPosition = new Vector3(-(fullW - tw) * 0.5f, 0f, -0.01f);
                }
            }

            bool showFill = displayedNorm > 0.005f;
            worldBarFill.gameObject.SetActive(showFill);
            if (showFill)
            {
                float w = fullW * displayedNorm;
                worldBarFill.localScale = new Vector3(w, 0.095f, 1f);
                worldBarFill.localPosition = new Vector3(-(fullW - w) * 0.5f, 0f, -0.02f);
            }

            if (worldBarFillMat != null)
            {
                Color c = displayedNorm > 0.50f
                    ? new Color(0.20f, 0.94f, 0.36f, 1f)
                    : (displayedNorm > 0.25f ? new Color(1.00f, 0.76f, 0.12f, 1f) : new Color(0.98f, 0.24f, 0.22f, 1f));
                if (worldBarFillMat.HasProperty("_BaseColor")) worldBarFillMat.SetColor("_BaseColor", c);
                if (worldBarFillMat.HasProperty("_Color")) worldBarFillMat.SetColor("_Color", c);
            }
        }

        public void SetSafeZoneStatus(bool inSafeZone)
        {
            isInSafeZone = inSafeZone;
        }

        public void SetSafeRespawnPoint(Vector3 position)
        {
            safeRespawnPosition = position;
        }

        public void TakeDamage(float amount, bool ignoreDashInvulnerability = false, bool isSilentDot = false)
        {
            if (amount <= 0f) return;
            if (!ignoreDashInvulnerability && controller != null && controller.IsDashing) return;

            currentHealth = Mathf.Max(0f, currentHealth - amount);
            regenDelayTimer = regenDelayAfterDamage;
            if (!isSilentDot)
            {
                CombatFeedbackManager.ShowDamageNumber(transform.position, amount, isPlayerHit: true);
                CombatFeedbackManager.TriggerPlayerDamageFlash(Mathf.Clamp(amount / MaxHealth * 2.2f, 0.32f, 0.65f));
                GameAudioManager.PlayPlayerHurt();
            }
            OnHealthChanged?.Invoke(currentHealth, MaxHealth);

            if (currentHealth <= 0f)
            {
                RecoverAtSafePoint();
            }
        }

        public void Heal(float amount)
        {
            if (amount <= 0f) return;
            currentHealth = Mathf.Min(MaxHealth, currentHealth + amount);
            OnHealthChanged?.Invoke(currentHealth, MaxHealth);
        }

        private void RecoverAtSafePoint()
        {
            // High-stakes defeat: lose all carried resources and return to last LightTower safe point.
            int lostCount = inventory != null ? inventory.CurrentLoad : 0;
            if (inventory != null)
            {
                inventory.ClearAll();
            }

            currentHealth = MaxHealth;
            OnHealthChanged?.Invoke(currentHealth, MaxHealth);

            if (controller != null)
            {
                controller.TeleportTo(safeRespawnPosition);
            }
            else
            {
                transform.position = safeRespawnPosition;
            }

            string msg = lostCount > 0
                ? $"DÜŞTÜN! Üstündeki {lostCount} kaynağın hepsi fırtınada kayboldu!"
                : "DÜŞTÜN! Son Işık Kulesi'ne geri döndün.";
            GameplayHUD.ShowNotice(msg, 3.6f);

            OnRecoveredAtSafePoint?.Invoke();
        }

        public void CaptureState(GameSaveData data)
        {
            data.safeRespawnPosition = safeRespawnPosition;
            data.hasSafeRespawn = true;
        }

        public void RestoreState(GameSaveData data)
        {
            if (data.hasSafeRespawn)
            {
                safeRespawnPosition = data.safeRespawnPosition;
            }
        }
    }
}
