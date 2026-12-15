using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Live atmosphere VFX for Biome 6's stilt Swamp Hut:
    /// warm emerald porch glow, bubbling cauldron spores, and drifting swamp fireflies.
    /// </summary>
    public class SwampHutVfx : MonoBehaviour
    {
        private Light porchLight;
        private float baseLightIntensity = 12f;

        private void Start()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            // 1. Warm amber-gold fisherman lantern light on the pier & porch
            var lightGo = new GameObject("SwampHutPorchLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 2.8f, 2.4f);
            porchLight = lightGo.AddComponent<Light>();
            porchLight.type = LightType.Point;
            porchLight.color = new Color(0.98f, 0.72f, 0.24f);
            porchLight.range = 20f;
            porchLight.intensity = 18f;
            baseLightIntensity = 18f;

            // 2. Gentle glowing cauldron steam & swamp fireflies
            var psGo = new GameObject("SwampHutFireflies");
            psGo.transform.SetParent(transform, false);
            psGo.transform.localPosition = new Vector3(0.4f, 1.5f, 1.2f);
            var ps = psGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.duration = 4f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.52f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.24f, 0.98f, 0.68f, 0.95f),
                new Color(0.55f, 1.00f, 0.45f, 0.95f));
            main.maxParticles = 28;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 7f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 2.1f;

            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.45f;
            noise.frequency = 0.6f;

            var psRend = psGo.GetComponent<ParticleSystemRenderer>();
            if (psRend != null)
            {
                var mat = new Material(urpLit);
                mat.SetColor("_BaseColor", new Color(0.32f, 1.0f, 0.72f));
                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", new Color(0.32f, 1.0f, 0.72f) * 2.2f);
                }
                psRend.sharedMaterial = mat;
                psRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psRend.receiveShadows = false;
            }
            ps.Play();
        }

        private void Update()
        {
            if (porchLight != null)
            {
                float pulse = 0.90f + 0.10f * Mathf.Sin(Time.time * 2.6f);
                float nightMul = StormController.Instance != null
                    ? Mathf.Lerp(1.0f, 1.8f, StormController.Instance.StormStrength)
                    : 1.0f;
                porchLight.intensity = baseLightIntensity * pulse * nightMul;
            }
        }
    }
}
