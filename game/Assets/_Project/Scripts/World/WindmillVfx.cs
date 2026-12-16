using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Live animation & Provencal atmosphere for Biome 13's Rotating Windmill:
    /// continuously spins the wooden sail blades, adds a warm golden cottage lantern light,
    /// and drifts purple lavender petals & golden pollen in the breeze.
    /// </summary>
    public class WindmillVfx : MonoBehaviour
    {
        private Transform bladesPivot;
        private Light cottageLight;
        private float baseIntensity = 15f;

        private void Start()
        {
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t.name.Contains("Blades"))
                {
                    bladesPivot = t;
                    break;
                }
            }

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            // Warm golden cottage lantern light
            var lightGo = new GameObject("WindmillLanternLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = new Vector3(0.65f, 2.2f, 2.5f);
            cottageLight = lightGo.AddComponent<Light>();
            cottageLight.type = LightType.Point;
            cottageLight.color = new Color(1.00f, 0.78f, 0.28f);
            cottageLight.range = 19f;
            cottageLight.intensity = baseIntensity;

            // Drifting purple lavender petals & golden pollen
            var psGo = new GameObject("LavenderPollenBreeze");
            psGo.transform.SetParent(transform, false);
            psGo.transform.localPosition = new Vector3(0f, 3.2f, 0f);
            var ps = psGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.duration = 4f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3.0f, 5.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.65f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.68f, 0.40f, 0.96f, 0.92f),
                new Color(1.00f, 0.84f, 0.28f, 0.92f));
            main.maxParticles = 30;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 7f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 3.8f;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.18f, 0.14f);
            vel.z = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);

            var psRend = psGo.GetComponent<ParticleSystemRenderer>();
            if (psRend != null)
            {
                var mat = new Material(urpLit);
                mat.SetColor("_BaseColor", new Color(0.76f, 0.50f, 0.98f));
                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", new Color(0.70f, 0.44f, 0.94f) * 1.35f);
                }
                psRend.sharedMaterial = mat;
                psRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psRend.receiveShadows = false;
            }
            ps.Play();
        }

        private void Update()
        {
            if (bladesPivot != null)
            {
                // Spin wooden sail blades smoothly (slightly faster during wind/storm!)
                float stormBoost = StormController.Instance != null
                    ? Mathf.Lerp(1.0f, 2.2f, StormController.Instance.StormStrength)
                    : 1.0f;
                bladesPivot.Rotate(Vector3.forward, -38f * stormBoost * Time.deltaTime, Space.Self);
            }

            if (cottageLight != null)
            {
                float pulse = 0.92f + 0.08f * Mathf.Sin(Time.time * 2.4f);
                float nightMul = StormController.Instance != null
                    ? Mathf.Lerp(1.0f, 1.80f, StormController.Instance.StormStrength)
                    : 1.0f;
                cottageLight.intensity = baseIntensity * pulse * nightMul;
            }
        }
    }
}
