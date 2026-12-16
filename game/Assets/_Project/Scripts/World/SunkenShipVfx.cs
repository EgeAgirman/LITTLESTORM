using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Live atmosphere VFX for Biome 12's Coral-Encrusted Sunken Shipwreck:
    /// warm golden stern lantern/treasure glow and rising turquoise reef bubbles.
    /// </summary>
    public class SunkenShipVfx : MonoBehaviour
    {
        private Light treasureLight;
        private float baseIntensity = 16f;

        private void Start()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            // Warm golden lantern & treasure glow on deck
            var lightGo = new GameObject("ShipTreasureLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = new Vector3(0.2f, 2.5f, -1.6f);
            treasureLight = lightGo.AddComponent<Light>();
            treasureLight.type = LightType.Point;
            treasureLight.color = new Color(1.00f, 0.78f, 0.24f);
            treasureLight.range = 20f;
            treasureLight.intensity = baseIntensity;

            // Rising shimmering turquoise sea bubbles around the wreck
            var psGo = new GameObject("ReefShipBubbles");
            psGo.transform.SetParent(transform, false);
            psGo.transform.localPosition = new Vector3(0f, 1.2f, 0f);
            var ps = psGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.duration = 4f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 1.05f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.18f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.32f, 0.98f, 0.96f, 0.85f),
                new Color(0.84f, 1.00f, 1.00f, 0.85f));
            main.maxParticles = 28;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 8f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(3.2f, 0.5f, 5.2f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.18f, 0.18f);
            vel.y = new ParticleSystem.MinMaxCurve(0.55f, 1.15f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.18f, 0.18f);

            var psRend = psGo.GetComponent<ParticleSystemRenderer>();
            if (psRend != null)
            {
                var mat = new Material(urpLit);
                mat.SetColor("_BaseColor", new Color(0.42f, 0.98f, 0.96f));
                if (mat.HasProperty("_EmissionColor"))
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", new Color(0.24f, 0.94f, 0.92f) * 1.9f);
                }
                psRend.sharedMaterial = mat;
                psRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                psRend.receiveShadows = false;
            }
            ps.Play();
        }

        private void Update()
        {
            if (treasureLight != null)
            {
                float pulse = 0.90f + 0.10f * Mathf.Sin(Time.time * 2.8f);
                float nightMul = StormController.Instance != null
                    ? Mathf.Lerp(1.0f, 1.80f, StormController.Instance.StormStrength)
                    : 1.0f;
                treasureLight.intensity = baseIntensity * pulse * nightMul;
            }
        }
    }
}
