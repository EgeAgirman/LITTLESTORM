using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Live cozy campfire & lantern atmosphere for Biome 11's Nordic Log Mountain Cabin.
    /// </summary>
    public class NordicCabinVfx : MonoBehaviour
    {
        private Light campfireLight;
        private float baseIntensity = 18f;

        private void Start()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            // Warm flickering campfire light out front
            var lightGo = new GameObject("NordicCampfireLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = new Vector3(-0.15f, 1.05f, 3.50f);
            campfireLight = lightGo.AddComponent<Light>();
            campfireLight.type = LightType.Point;
            campfireLight.color = new Color(1.00f, 0.58f, 0.16f);
            campfireLight.range = 20f;
            campfireLight.intensity = baseIntensity;

            // Rising campfire sparks & warm embers
            var psGo = new GameObject("NordicCampfireSparks");
            psGo.transform.SetParent(transform, false);
            psGo.transform.localPosition = new Vector3(-0.15f, 0.45f, 3.50f);
            var ps = psGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.duration = 3f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.1f, 2.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.65f, 1.45f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.14f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.00f, 0.72f, 0.18f, 1f),
                new Color(1.00f, 0.34f, 0.08f, 1f));
            main.maxParticles = 24;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 9f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 18f;
            shape.radius = 0.25f;

            var psRend = psGo.GetComponent<ParticleSystemRenderer>();
            if (psRend != null)
            {
                var mat = new Material(urpLit);
                mat.SetColor("_BaseColor", new Color(1.00f, 0.62f, 0.16f));
                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", new Color(1.00f, 0.52f, 0.10f) * 2.4f);
                }
                psRend.sharedMaterial = mat;
                psRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psRend.receiveShadows = false;
            }
            ps.Play();
        }

        private void Update()
        {
            if (campfireLight != null)
            {
                float flicker = 0.88f + 0.12f * Mathf.Sin(Time.time * 7.5f) * Mathf.Cos(Time.time * 3.1f);
                float nightMul = StormController.Instance != null
                    ? Mathf.Lerp(1.0f, 1.75f, StormController.Instance.StormStrength)
                    : 1.0f;
                campfireLight.intensity = baseIntensity * flicker * nightMul;
            }
        }
    }
}
