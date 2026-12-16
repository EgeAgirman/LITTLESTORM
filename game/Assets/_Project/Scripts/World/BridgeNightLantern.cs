using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Keeps bridge corner lanterns & warm deck light unlit during daytime and smoothly ignites them at night.
    /// </summary>
    public class BridgeNightLantern : MonoBehaviour
    {
        private Material lanternMat;
        private Light warmLight;
        private Color litColor = new Color(1.00f, 0.82f, 0.42f);
        private Color unlitColor = new Color(0.26f, 0.24f, 0.22f);
        private float maxLightIntensity = 3.2f;
        private float litProgress;

        public void Configure(Material mat, Light light, Color glowColor, float maxIntensity = 3.2f)
        {
            lanternMat = mat;
            warmLight = light;
            litColor = glowColor;
            maxLightIntensity = maxIntensity;
            litProgress = 0f;
            Apply(0f);
        }

        private void Update()
        {
            float rawNight = StormController.Instance != null ? Mathf.Clamp01(StormController.Instance.StormStrength) : 0f;
            float target = Mathf.InverseLerp(0.08f, 0.35f, rawNight);
            if (!Mathf.Approximately(litProgress, target))
            {
                litProgress = Mathf.MoveTowards(litProgress, target, Time.deltaTime * 1.1f);
                Apply(litProgress);
            }
            else if (litProgress > 0.02f)
            {
                Apply(litProgress);
            }
        }

        private void Apply(float p)
        {
            float eased = p * p * (3f - 2f * p);
            float pulse = eased > 0.02f ? (0.94f + 0.06f * Mathf.Sin(Time.time * 3.1f + transform.position.x)) : 1f;

            if (warmLight != null)
            {
                warmLight.enabled = eased > 0.01f;
                warmLight.color = litColor;
                warmLight.intensity = maxLightIntensity * eased * pulse;
            }

            if (lanternMat != null)
            {
                Color c = Color.Lerp(unlitColor, litColor, eased);
                if (lanternMat.HasProperty("_BaseColor")) lanternMat.SetColor("_BaseColor", c);
                if (lanternMat.HasProperty("_EmissionColor"))
                {
                    lanternMat.SetColor("_EmissionColor", litColor * (eased * pulse * 2.0f));
                }
            }
        }
    }
}
