using System;
using UnityEngine;

namespace LittleStorm.World
{
    public enum StormPhase
    {
        Calm = 0,
        Warning = 1,
        ActiveStorm = 2
    }

    public class StormController : MonoBehaviour
    {
        public static StormController Instance { get; private set; }

        [Header("Cycle Timings (Seconds)")]
        [SerializeField, Min(30f)] private float calmDuration = 240f;
        [SerializeField, Min(10f)] private float warningDuration = 25f;
        [SerializeField, Min(20f)] private float stormDuration = 180f;

        [Header("Atmosphere Feedback")]
        [SerializeField] private Light directionalLight;
        [SerializeField] private Color calmLightColor = new Color(1.00f, 0.94f, 0.82f);
        [SerializeField] private Color stormLightColor = new Color(0.36f, 0.48f, 0.84f);
        [SerializeField] private float calmIntensity = 1.48f;
        [SerializeField] private float stormIntensity = 0.72f;

        [Header("Escalating Storm Damage")]
        [SerializeField] private float baseStormDps = 4.5f;

        public StormPhase CurrentPhase { get; private set; } = StormPhase.Calm;
        public float StormStrength { get; private set; }
        public float PhaseTimeRemaining { get; private set; }

        public event Action<StormPhase> OnPhaseChanged;

        public float GetStormDamagePerSecond(int biomeIndex)
        {
            if (CurrentPhase != StormPhase.ActiveStorm) return 0f;
            return Mathf.Min(3.2f, 1.4f + Mathf.Max(0, biomeIndex) * 0.04f);
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            stormDuration = Mathf.Max(stormDuration, 180f);
            SetPhase(StormPhase.Calm);
        }

        public void SetMorningDev()
        {
            SetPhase(StormPhase.Calm);
            StormStrength = 0f;
            UpdateAtmosphere();
        }

        public void SetNightDev()
        {
            SetPhase(StormPhase.ActiveStorm);
            StormStrength = 1f;
            UpdateAtmosphere();
        }

        private void Update()
        {
            PhaseTimeRemaining -= Time.deltaTime;
            if (PhaseTimeRemaining <= 0f)
            {
                AdvancePhase();
            }

            float targetStrength = CurrentPhase switch
            {
                StormPhase.Calm => 0f,
                StormPhase.Warning => 0.35f,
                StormPhase.ActiveStorm => 1f,
                _ => 0f
            };

            StormStrength = Mathf.MoveTowards(StormStrength, targetStrength, Time.deltaTime * 0.12f);
            UpdateAtmosphere();
        }

        private void AdvancePhase()
        {
            StormPhase next = CurrentPhase switch
            {
                StormPhase.Calm => StormPhase.Warning,
                StormPhase.Warning => StormPhase.ActiveStorm,
                _ => StormPhase.Calm
            };
            SetPhase(next);
        }

        private void SetPhase(StormPhase phase)
        {
            CurrentPhase = phase;
            PhaseTimeRemaining = phase switch
            {
                StormPhase.Calm => calmDuration,
                StormPhase.Warning => warningDuration,
                StormPhase.ActiveStorm => stormDuration,
                _ => calmDuration
            };
            OnPhaseChanged?.Invoke(phase);
        }

        private void UpdateAtmosphere()
        {
            if (directionalLight != null)
            {
                directionalLight.color = Color.Lerp(calmLightColor, stormLightColor, StormStrength);
                directionalLight.intensity = Mathf.Lerp(calmIntensity, stormIntensity, StormStrength);
            }

            // Balanced Trilight ambient: rich cool sky shadows + warm sunlit equator without washing out colors
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Color.Lerp(
                new Color(0.36f, 0.64f, 0.92f),
                new Color(0.14f, 0.22f, 0.42f),
                StormStrength);
            RenderSettings.ambientEquatorColor = Color.Lerp(
                new Color(0.30f, 0.42f, 0.48f),
                new Color(0.16f, 0.20f, 0.32f),
                StormStrength);
            RenderSettings.ambientGroundColor = Color.Lerp(
                new Color(0.18f, 0.15f, 0.20f),
                new Color(0.08f, 0.08f, 0.14f),
                StormStrength);
        }
    }
}
