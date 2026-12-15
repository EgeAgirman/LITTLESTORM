using UnityEngine;
using UnityEngine.Rendering;

namespace LittleStorm.World
{
    /// <summary>
    /// Drives live volcanic atmosphere on Biome 10 Volcanoes:
    /// - Billowing dark volcanic smoke plume rising from the crater
    /// - Glowing fiery ember sparks drifting upward
    /// - Warm flickering summit magma point light
    /// </summary>
    public class VolcanoVfxController : MonoBehaviour
    {
        private Light summitLight;
        private float baseLightIntensity = 13.5f;
        private float flickerSeed;

        private static Material sharedSmokeMat;
        private static Material sharedEmberMat;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            sharedSmokeMat = null;
            sharedEmberMat = null;
        }

        public void Initialize(Vector3 craterLocalPos)
        {
            flickerSeed = Random.Range(0f, 100f);
            EnsureParticleMaterials();

            // 1. Flickering fiery crater summit light
            var lightGo = new GameObject("VolcanoCraterLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = craterLocalPos + new Vector3(0f, 1.05f, 0f);
            summitLight = lightGo.AddComponent<Light>();
            summitLight.type = LightType.Point;
            summitLight.color = new Color(1.00f, 0.38f, 0.05f);
            summitLight.intensity = baseLightIntensity;
            summitLight.range = 24f;
            summitLight.shadows = LightShadows.None;

            // 2. Billowing dark volcanic smoke plume rising from the crater
            CreateSmokePlume(craterLocalPos + new Vector3(0f, 0.25f, 0f));

            // 3. Glowing fiery orange-gold ember sparks rising into the sky
            CreateEmberSparks(craterLocalPos + new Vector3(0f, 0.15f, 0f));
        }

        private void Update()
        {
            if (summitLight != null)
            {
                float n = Mathf.PerlinNoise(Time.time * 3.4f + flickerSeed, flickerSeed);
                summitLight.intensity = baseLightIntensity * (0.78f + n * 0.46f);
            }
        }

        private void CreateSmokePlume(Vector3 localPos)
        {
            var go = new GameObject("VolcanoSmokePlume");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(4.2f, 6.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.1f, 2.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(1.4f, 2.4f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new Color(0.14f, 0.12f, 0.13f, 0.62f);
            main.maxParticles = 32;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 5.5f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 16f;
            shape.radius = 0.72f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            var curve = new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.55f, 1.55f),
                new Keyframe(1f, 2.35f));
            sol.size = new ParticleSystem.MinMaxCurve(1f, curve);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.28f, 0.16f, 0.12f), 0f),
                    new GradientColorKey(new Color(0.14f, 0.13f, 0.14f), 0.35f),
                    new GradientColorKey(new Color(0.20f, 0.19f, 0.21f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.68f, 0.18f),
                    new GradientAlphaKey(0.45f, 0.68f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = grad;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.45f, 0.65f);
            vel.y = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.45f, 0.45f);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = sharedSmokeMat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
        }

        private void CreateEmberSparks(Vector3 localPos)
        {
            var go = new GameObject("VolcanoEmberSparks");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.8f, 3.4f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(2.2f, 4.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.14f, 0.30f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.00f, 0.78f, 0.18f, 1f),
                new Color(1.00f, 0.32f, 0.04f, 1f));
            main.gravityModifier = 0.28f;
            main.maxParticles = 48;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 14f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 28f;
            shape.radius = 0.85f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.00f, 0.90f, 0.35f), 0f),
                    new GradientColorKey(new Color(1.00f, 0.36f, 0.04f), 0.6f),
                    new GradientColorKey(new Color(0.50f, 0.08f, 0.02f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.9f, 0.65f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = sharedEmberMat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
        }

        private static void EnsureParticleMaterials()
        {
            if (sharedSmokeMat != null && sharedEmberMat != null) return;

            Texture2D softDisc = BuildSoftDiscTexture(64);
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                     ?? Shader.Find("Particles/Standard Unlit")
                     ?? Shader.Find("Sprites/Default");

            sharedSmokeMat = new Material(sh) { name = "Mat_VolcanoSmoke" };
            if (sharedSmokeMat.HasProperty("_BaseMap")) sharedSmokeMat.SetTexture("_BaseMap", softDisc);
            if (sharedSmokeMat.HasProperty("_MainTex")) sharedSmokeMat.SetTexture("_MainTex", softDisc);
            if (sharedSmokeMat.HasProperty("_Surface")) sharedSmokeMat.SetFloat("_Surface", 1f);
            if (sharedSmokeMat.HasProperty("_Blend")) sharedSmokeMat.SetFloat("_Blend", 0f);
            if (sharedSmokeMat.HasProperty("_SrcBlend")) sharedSmokeMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (sharedSmokeMat.HasProperty("_DstBlend")) sharedSmokeMat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (sharedSmokeMat.HasProperty("_ZWrite")) sharedSmokeMat.SetFloat("_ZWrite", 0f);
            sharedSmokeMat.renderQueue = (int)RenderQueue.Transparent;

            sharedEmberMat = new Material(sh) { name = "Mat_VolcanoEmber" };
            if (sharedEmberMat.HasProperty("_BaseMap")) sharedEmberMat.SetTexture("_BaseMap", softDisc);
            if (sharedEmberMat.HasProperty("_MainTex")) sharedEmberMat.SetTexture("_MainTex", softDisc);
            if (sharedEmberMat.HasProperty("_Surface")) sharedEmberMat.SetFloat("_Surface", 1f);
            if (sharedEmberMat.HasProperty("_Blend")) sharedEmberMat.SetFloat("_Blend", 2f); // Additive glow
            if (sharedEmberMat.HasProperty("_SrcBlend")) sharedEmberMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (sharedEmberMat.HasProperty("_DstBlend")) sharedEmberMat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (sharedEmberMat.HasProperty("_ZWrite")) sharedEmberMat.SetFloat("_ZWrite", 0f);
            sharedEmberMat.renderQueue = (int)RenderQueue.Transparent + 5;
        }

        private static Texture2D BuildSoftDiscTexture(int size)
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
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Pow(Mathf.Clamp01(1f - d), 1.85f);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
