using UnityEngine;
using UnityEngine.Rendering;

namespace LittleStorm.World
{
    /// <summary>
    /// Atmospheric VFX for Biome 3's Grand Chinese Temple & Paifang Archway:
    /// - Warm glowing crimson-gold lantern light illuminating the temple facade & gateway
    /// - Gentle drifting pink sakura cherry-blossom petals floating lazily through the air
    /// </summary>
    public class SakuraTempleVfx : MonoBehaviour
    {
        private Light templeLight;
        private Light gateLight;
        private Transform priestessTransform;
        private Transform guardianTransform;
        private Vector3 priestessBasePos;
        private Vector3 guardianBasePos;
        private float baseTempleIntensity = 9.5f;
        private float baseGateIntensity = 7.5f;
        private float seed;

        private static Material sharedPetalMat;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            sharedPetalMat = null;
        }

        public void Initialize(Transform priestess = null, Transform guardian = null)
        {
            seed = Random.Range(0f, 100f);
            priestessTransform = priestess;
            guardianTransform = guardian;
            if (priestessTransform != null) priestessBasePos = priestessTransform.localPosition;
            if (guardianTransform != null) guardianBasePos = guardianTransform.localPosition;
            EnsurePetalMaterial();

            // Warm lantern glow under temple veranda (front is -Z in local Unity space!)
            var tLightGo = new GameObject("TempleVerandaLight");
            tLightGo.transform.SetParent(transform, false);
            tLightGo.transform.localPosition = new Vector3(0f, 3.35f, -1.95f);
            templeLight = tLightGo.AddComponent<Light>();
            templeLight.type = LightType.Point;
            templeLight.color = new Color(1.00f, 0.62f, 0.24f);
            templeLight.intensity = baseTempleIntensity;
            templeLight.range = 18f;
            templeLight.shadows = LightShadows.None;

            // Warm red-gold lantern glow under Paifang archway gate
            var gLightGo = new GameObject("PaifangGateLight");
            gLightGo.transform.SetParent(transform, false);
            gLightGo.transform.localPosition = new Vector3(0f, 2.55f, -4.65f);
            gateLight = gLightGo.AddComponent<Light>();
            gateLight.type = LightType.Point;
            gateLight.color = new Color(1.00f, 0.44f, 0.18f);
            gateLight.intensity = baseGateIntensity;
            gateLight.range = 14f;
            gateLight.shadows = LightShadows.None;

            // Gentle drifting pink sakura blossom petals falling around the temple garden
            CreateDriftingPetals();
        }

        /// <summary>
        /// Attaches a lightweight falling cherry-blossom petal emitter to an individual Sakura tree.
        /// </summary>
        public static void AttachTreeFallingPetals(Transform treeVisual)
        {
            if (treeVisual == null) return;
            EnsurePetalMaterial();

            var go = new GameObject("SakuraTreeFallingPetals");
            go.transform.SetParent(treeVisual, false);
            go.transform.localPosition = new Vector3(0f, 3.35f, 0f);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3.4f, 5.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.18f, 0.42f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.11f, 0.20f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.00f, 0.70f, 0.84f, 0.95f),
                new Color(1.00f, 0.90f, 0.95f, 0.95f));
            main.gravityModifier = 0.042f;
            main.maxParticles = 14;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 2.4f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 1.65f;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(0.22f, 0.65f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.55f, -0.22f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.28f, 0.32f);

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-2.2f, 2.2f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.00f, 0.76f, 0.88f), 0f),
                    new GradientColorKey(new Color(1.00f, 0.90f, 0.95f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.95f, 0.14f),
                    new GradientAlphaKey(0.88f, 0.80f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = sharedPetalMat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
        }

        /// <summary>
        /// Attaches a lightweight falling autumn maple leaf emitter (crimson, orange, gold) to a Biome 2 Maple tree.
        /// </summary>
        public static void AttachAutumnFallingLeaves(Transform treeVisual)
        {
            if (treeVisual == null) return;
            EnsurePetalMaterial();

            var go = new GameObject("AutumnMapleFallingLeaves");
            go.transform.SetParent(treeVisual, false);
            go.transform.localPosition = new Vector3(0f, 3.65f, 0f);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3.6f, 5.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.20f, 0.45f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.24f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.92f, 0.24f, 0.08f, 0.96f),
                new Color(1.00f, 0.74f, 0.14f, 0.96f));
            main.gravityModifier = 0.045f;
            main.maxParticles = 14;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 2.2f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 1.75f;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(0.24f, 0.68f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.56f, -0.22f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.30f, 0.34f);

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-2.4f, 2.4f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.00f, 0.56f, 0.12f), 0f),
                    new GradientColorKey(new Color(0.86f, 0.20f, 0.08f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.95f, 0.14f),
                    new GradientAlphaKey(0.88f, 0.80f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = sharedPetalMat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
        }

        private void Update()
        {
            float t = Time.time;
            float pulse = 0.90f + 0.10f * Mathf.Sin(t * 2.4f + seed);
            if (templeLight != null) templeLight.intensity = baseTempleIntensity * pulse;
            if (gateLight != null) gateLight.intensity = baseGateIntensity * (1.85f - pulse);

            // Gentle serene breathing & sway on the two Temple NPC characters
            if (priestessTransform != null)
            {
                priestessTransform.localPosition = priestessBasePos + new Vector3(0f, Mathf.Sin(t * 1.9f) * 0.03f, 0f);
                priestessTransform.localRotation = Quaternion.Euler(0f, 180f + Mathf.Sin(t * 1.1f) * 5f, 0f);
            }
            if (guardianTransform != null)
            {
                guardianTransform.localPosition = guardianBasePos + new Vector3(0f, Mathf.Sin(t * 1.6f + 1.2f) * 0.025f, 0f);
                guardianTransform.localRotation = Quaternion.Euler(0f, 180f - Mathf.Sin(t * 0.9f + 0.8f) * 4f, 0f);
            }
        }

        private void CreateDriftingPetals()
        {
            var go = new GameObject("SakuraDriftingPetals");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 6.2f, 1.2f);

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(5.5f, 8.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.24f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.00f, 0.62f, 0.82f, 0.95f),
                new Color(1.00f, 0.86f, 0.94f, 0.95f));
            main.gravityModifier = 0.045f;
            main.maxParticles = 45;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 7.5f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(11f, 1.2f, 11f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(0.35f, 0.85f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.55f, -0.25f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.35f, 0.45f);

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-1.8f, 1.8f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.00f, 0.72f, 0.88f), 0f),
                    new GradientColorKey(new Color(1.00f, 0.86f, 0.94f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.95f, 0.15f),
                    new GradientAlphaKey(0.90f, 0.82f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = sharedPetalMat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
        }

        private static void EnsurePetalMaterial()
        {
            if (sharedPetalMat != null) return;
            Texture2D petalTex = BuildPetalTex(32);
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                     ?? Shader.Find("Particles/Standard Unlit")
                     ?? Shader.Find("Sprites/Default");

            sharedPetalMat = new Material(sh) { name = "Mat_SakuraPetalParticle" };
            if (sharedPetalMat.HasProperty("_BaseMap")) sharedPetalMat.SetTexture("_BaseMap", petalTex);
            if (sharedPetalMat.HasProperty("_MainTex")) sharedPetalMat.SetTexture("_MainTex", petalTex);
            if (sharedPetalMat.HasProperty("_Surface")) sharedPetalMat.SetFloat("_Surface", 1f);
            if (sharedPetalMat.HasProperty("_Blend")) sharedPetalMat.SetFloat("_Blend", 0f);
            if (sharedPetalMat.HasProperty("_SrcBlend")) sharedPetalMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (sharedPetalMat.HasProperty("_DstBlend")) sharedPetalMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (sharedPetalMat.HasProperty("_ZWrite")) sharedPetalMat.SetFloat("_ZWrite", 0f);
            sharedPetalMat.renderQueue = (int)RenderQueue.Transparent + 2;
        }

        private static Texture2D BuildPetalTex(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    // Soft oval cherry-blossom petal shape
                    float d = Mathf.Sqrt((nx * 1.45f) * (nx * 1.45f) + (ny * 0.95f) * (ny * 0.95f));
                    float a = 1f - Mathf.SmoothStep(0.55f, 0.98f, d);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
