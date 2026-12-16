using System.Collections.Generic;
using LittleStorm.Core;
using LittleStorm.Player;
using UnityEngine;

namespace LittleStorm.World
{
    public class LightTower : MonoBehaviour, ISaveable
    {
        public static readonly List<LightTower> ActiveTowers = new();

        [Header("Safe Zone")]
        [SerializeField] private string towerId = "Tower_01";
        [SerializeField, Min(2f)] private float safeRadius = 10f;
        [SerializeField] private bool startsActive = true;
        [SerializeField] private Light beaconLight;
        [SerializeField] private Transform safeRingVisual;

        private Renderer glowRenderer;
        private Material glowMaterial;
        private Renderer haloRenderer;
        private Material haloMaterial;
        private Light parcelSpotLight;
        private Light biomeNightFillLight;
        private Transform floatingCore;
        private Transform[] orbitingMotes;
        private Transform[] spinningRings;
        private Vector3 coreBaseLocalPos;
        private Vector3 haloBaseScale;
        private Vector3 orbitCenterLocalPos;
        private Color litColor = new Color(1f, 0.85f, 0.45f);
        private Color unlitColor = new Color(0.20f, 0.22f, 0.25f);
        private float targetIntensity = 6.2f;
        private float baseLightRange = 28f;
        private float baseSpotRange = 28f;
        private float litProgress;
        private float igniteFlareTimer;

        public string TowerId => towerId;
        public float SafeRadius => safeRadius;
        public bool IsActive { get; private set; }

        private void OnEnable()
        {
            if (startsActive)
            {
                ActivateTower();
            }
        }

        private void OnDisable()
        {
            ActiveTowers.Remove(this);
        }

        public void ConfigureVisuals(
            Light light,
            Renderer lanternRenderer,
            Color activeColor,
            float intensity,
            Transform animatedCore = null,
            Renderer auraHalo = null,
            Transform[] motes = null,
            Vector3 orbitCenter = default,
            Transform[] rings = null,
            Light spotLight = null,
            Light nightFillLight = null)
        {
            beaconLight = light;
            if (beaconLight != null) baseLightRange = Mathf.Max(12f, beaconLight.range);
            parcelSpotLight = spotLight;
            if (parcelSpotLight != null) baseSpotRange = Mathf.Max(12f, parcelSpotLight.range);
            biomeNightFillLight = nightFillLight;
            glowRenderer = lanternRenderer;
            if (glowRenderer != null)
            {
                glowMaterial = glowRenderer.material;
                if (glowMaterial != null && glowMaterial.HasProperty("_EmissionColor"))
                    glowMaterial.EnableKeyword("_EMISSION");
            }
            haloRenderer = auraHalo;
            if (haloRenderer != null)
            {
                haloMaterial = haloRenderer.material;
                haloBaseScale = haloRenderer.transform.localScale;
            }
            litColor = activeColor;
            targetIntensity = Mathf.Max(0.5f, intensity);
            floatingCore = animatedCore;
            if (floatingCore != null) coreBaseLocalPos = floatingCore.localPosition;
            orbitingMotes = motes;
            orbitCenterLocalPos = orbitCenter;
            spinningRings = rings;
            litProgress = 0f;
            igniteFlareTimer = 1f;
            ApplyVisualState(0f);
        }

        public void Configure(string id, float radius, bool activeInitially)
        {
            towerId = id;
            safeRadius = Mathf.Max(2f, radius);
            startsActive = activeInitially;
            if (activeInitially) ActivateTower();
            else DeactivateTower();
        }

        private static Camera cachedCam;

        private void Update()
        {
            if (cachedCam == null) cachedCam = Camera.main;
            if (cachedCam != null)
            {
                Vector3 d = transform.position - cachedCam.transform.position;
                float maxDist = Application.isMobilePlatform ? 56f : 78f;
                if (d.x * d.x + d.z * d.z > maxDist * maxDist)
                {
                    if (beaconLight != null && beaconLight.enabled) beaconLight.enabled = false;
                    if (parcelSpotLight != null && parcelSpotLight.enabled) parcelSpotLight.enabled = false;
                    if (biomeNightFillLight != null && biomeNightFillLight.enabled) biomeNightFillLight.enabled = false;
                    return;
                }
            }

            float rawNight = StormController.Instance != null ? Mathf.Clamp01(StormController.Instance.StormStrength) : 0f;
            float nightActivation = Mathf.InverseLerp(0.08f, 0.35f, rawNight);
            float target = IsActive ? nightActivation : 0f;
            if (!Mathf.Approximately(litProgress, target))
            {
                litProgress = Mathf.MoveTowards(litProgress, target, Time.deltaTime * 0.95f);
            }

            bool isLitNow = IsActive && litProgress > 0.02f;

            if (isLitNow && igniteFlareTimer > 0f)
            {
                igniteFlareTimer = Mathf.Max(0f, igniteFlareTimer - Time.deltaTime * 0.75f);
            }
            else if (!isLitNow)
            {
                igniteFlareTimer = 1f;
            }

            float t = Time.time;

            if (floatingCore != null && isLitNow)
            {
                floatingCore.Rotate(0f, 44f * Time.deltaTime, 0f, Space.Self);
                floatingCore.localPosition = coreBaseLocalPos + new Vector3(0f, Mathf.Sin(t * 2.6f) * 0.11f * litProgress, 0f);
            }

            if (spinningRings != null && isLitNow)
            {
                for (int i = 0; i < spinningRings.Length; i++)
                {
                    if (spinningRings[i] == null) continue;
                    float dir = (i % 2 == 0) ? 1f : -1f;
                    spinningRings[i].Rotate(dir * 26f * Time.deltaTime, dir * 52f * Time.deltaTime, 18f * Time.deltaTime, Space.Self);
                }
            }

            if (orbitingMotes != null)
            {
                bool showMotes = isLitNow && litProgress > 0.15f;
                for (int i = 0; i < orbitingMotes.Length; i++)
                {
                    Transform mote = orbitingMotes[i];
                    if (mote == null) continue;
                    if (mote.gameObject.activeSelf != showMotes) mote.gameObject.SetActive(showMotes);
                    if (!showMotes) continue;

                    float phase = i * (Mathf.PI * 2f / orbitingMotes.Length);
                    float ang = t * (1.25f + (i % 2) * 0.35f) + phase;
                    float rad = 0.85f + 0.25f * Mathf.Sin(t * 1.7f + phase);
                    float bobY = Mathf.Sin(t * 2.4f + phase * 1.7f) * 0.38f;
                    mote.localPosition = orbitCenterLocalPos + new Vector3(Mathf.Cos(ang) * rad, bobY, Mathf.Sin(ang) * rad);
                    float s = (0.09f + 0.04f * Mathf.Sin(t * 5.0f + phase)) * litProgress;
                    mote.localScale = Vector3.one * s;
                }
            }

            ApplyVisualState(litProgress);
        }

        private void ApplyVisualState(float progress)
        {
            float eased = progress * progress * (3f - 2f * progress);
            float flare = IsActive ? (1f + Mathf.Sin(igniteFlareTimer * Mathf.PI) * 0.45f) : 1f;
            float pulse = IsActive ? (0.93f + 0.07f * Mathf.Sin(Time.time * 2.8f + transform.position.x)) : 1f;
            float energy = eased * pulse * flare;
            float nightFactor = StormController.Instance != null ? Mathf.Clamp01(StormController.Instance.StormStrength) : 0f;

            if (beaconLight != null)
            {
                beaconLight.enabled = eased > 0.01f;
                beaconLight.color = litColor;
                float dayNightMul = Mathf.Lerp(1.65f, 3.20f, nightFactor);
                beaconLight.intensity = targetIntensity * energy * dayNightMul;
                beaconLight.range = baseLightRange * Mathf.Lerp(0.90f, 1.40f, nightFactor);
            }

            if (parcelSpotLight != null)
            {
                bool allowSpot = !Application.isMobilePlatform && eased > 0.01f;
                parcelSpotLight.enabled = allowSpot;
                if (allowSpot)
                {
                    parcelSpotLight.color = litColor;
                    float spotDayNightMul = Mathf.Lerp(3.00f, 6.20f, nightFactor);
                    parcelSpotLight.intensity = targetIntensity * energy * spotDayNightMul;
                    parcelSpotLight.range = baseSpotRange * Mathf.Lerp(1.00f, 1.55f, nightFactor);
                }
            }

            if (biomeNightFillLight != null)
            {
                bool enableNightFill = eased > 0.02f && nightFactor > 0.02f;
                biomeNightFillLight.enabled = enableNightFill;
                if (enableNightFill)
                {
                    biomeNightFillLight.color = litColor;
                    biomeNightFillLight.intensity = 220f * eased * pulse * nightFactor;
                    biomeNightFillLight.range = 68f;
                }
            }

            if (glowMaterial != null)
            {
                Color c = Color.Lerp(unlitColor, litColor, eased);
                if (glowMaterial.HasProperty("_BaseColor")) glowMaterial.SetColor("_BaseColor", c);
                if (glowMaterial.HasProperty("_Color")) glowMaterial.SetColor("_Color", c);
                if (glowMaterial.HasProperty("_EmissionColor"))
                {
                    glowMaterial.SetColor("_EmissionColor", litColor * (energy * Mathf.Lerp(2.15f, 2.85f, nightFactor)));
                }
            }

            if (haloRenderer != null && haloMaterial != null)
            {
                haloRenderer.enabled = eased > 0.02f;
                float haloDayNightScale = Mathf.Lerp(1.0f, 1.22f, nightFactor);
                haloRenderer.transform.localScale = haloBaseScale * ((0.82f + 0.22f * energy) * haloDayNightScale);
                Color hc = new Color(litColor.r, litColor.g, litColor.b, Mathf.Lerp(0.12f, 0.20f, nightFactor) * eased * pulse);
                if (haloMaterial.HasProperty("_BaseColor")) haloMaterial.SetColor("_BaseColor", hc);
                if (haloMaterial.HasProperty("_Color")) haloMaterial.SetColor("_Color", hc);
            }
        }

        public void ActivateTower()
        {
            IsActive = true;
            if (!ActiveTowers.Contains(this)) ActiveTowers.Add(this);
            UpdateVisuals();
        }

        public void DeactivateTower()
        {
            IsActive = false;
            ActiveTowers.Remove(this);
            UpdateVisuals();
        }

        public bool ContainsPoint(Vector3 point)
        {
            if (!IsActive) return false;
            Vector3 delta = point - transform.position;
            delta.y = 0f;
            return delta.sqrMagnitude <= safeRadius * safeRadius;
        }

        public static bool IsPositionProtected(Vector3 point)
        {
            for (int i = 0; i < ActiveTowers.Count; i++)
            {
                if (ActiveTowers[i] != null && ActiveTowers[i].ContainsPoint(point))
                {
                    return true;
                }
            }
            return false;
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!IsActive) return;
            if (other.TryGetComponent<PlayerHealth>(out var health))
            {
                health.SetSafeRespawnPoint(transform.position + Vector3.back * 2f);
            }
        }

        private void UpdateVisuals()
        {
            if (beaconLight != null) beaconLight.enabled = IsActive;
            if (safeRingVisual != null)
            {
                safeRingVisual.gameObject.SetActive(IsActive);
                safeRingVisual.localScale = new Vector3(safeRadius * 2f, 0.05f, safeRadius * 2f);
            }
        }

        public void CaptureState(GameSaveData data)
        {
            data.activeLightTowerIds.Remove(towerId);
            if (IsActive) data.activeLightTowerIds.Add(towerId);
        }

        public void RestoreState(GameSaveData data)
        {
            if (data.activeLightTowerIds != null && data.activeLightTowerIds.Contains(towerId))
            {
                ActivateTower();
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.4f);
            Gizmos.DrawWireSphere(transform.position, safeRadius);
        }
    }
}
