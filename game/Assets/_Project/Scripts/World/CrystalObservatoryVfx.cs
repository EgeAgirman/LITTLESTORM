using UnityEngine;
using UnityEngine.Rendering;

namespace LittleStorm.World
{
    /// <summary>
    /// Live animation & sparkle VFX for Biome 4's Grand Amethyst Crystal Observatory
    /// and sparkling crystal dust around Biome 4 Crystal Trees:
    /// - Levitating & spinning Giant Amethyst Core Crystal inside the observatory arches
    /// - 4 orbiting glowing amethyst crystal shards
    /// - Floating luminous violet-lavender crystal dust sparkles + soft purple point light
    /// </summary>
    public class CrystalObservatoryVfx : MonoBehaviour
    {
        private Transform coreCrystal;
        private Transform[] orbitingShards;
        private Light coreLight;
        private Vector3 coreBasePos;
        private float seed;

        private static Material sharedSparkleMat;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            sharedSparkleMat = null;
        }

        public void Initialize(Material amethystMat)
        {
            seed = Random.Range(0f, 100f);
            EnsureSparkleMaterial();

            // 1. Giant Levitating Amethyst Core Crystal suspended in the center of the Observatory
            var coreGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            coreGo.name = "LevitatingAmethystCore";
            if (coreGo.TryGetComponent<Collider>(out var col)) Destroy(col);
            coreGo.transform.SetParent(transform, false);
            coreBasePos = new Vector3(0f, 9.9f, 0f);
            coreGo.transform.localPosition = coreBasePos;
            coreGo.transform.localScale = new Vector3(0.75f, 1.35f, 0.75f);
            coreGo.transform.localRotation = Quaternion.Euler(22f, 45f, 22f);
            if (coreGo.TryGetComponent<Renderer>(out var cr))
            {
                cr.sharedMaterial = amethystMat;
                cr.shadowCastingMode = ShadowCastingMode.Off;
            }
            coreCrystal = coreGo.transform;

            // 2. 4 Orbiting Glowing Amethyst Crystal Shards circling the Observatory
            orbitingShards = new Transform[4];
            for (int i = 0; i < 4; i++)
            {
                var shard = GameObject.CreatePrimitive(PrimitiveType.Cube);
                shard.name = $"OrbitingAmethystShard_{i}";
                if (shard.TryGetComponent<Collider>(out var sc)) Destroy(sc);
                shard.transform.SetParent(transform, false);
                shard.transform.localScale = new Vector3(0.24f, 0.68f, 0.24f);
                if (shard.TryGetComponent<Renderer>(out var sr))
                {
                    sr.sharedMaterial = amethystMat;
                    sr.shadowCastingMode = ShadowCastingMode.Off;
                }
                orbitingShards[i] = shard.transform;
            }

            // 3. Soft breathing violet-magenta Observatory light
            var lightGo = new GameObject("ObservatoryCrystalLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = coreBasePos;
            coreLight = lightGo.AddComponent<Light>();
            coreLight.type = LightType.Point;
            coreLight.color = new Color(0.78f, 0.34f, 1.00f);
            coreLight.intensity = 18.0f;
            coreLight.range = 30f;
            coreLight.shadows = LightShadows.None;

            // 4. Shimmering violet starlight dust rising around the Observatory
            CreateSparkleEmitter(transform, new Vector3(0f, 3.0f, 0f), radius: 3.4f, rate: 12f, maxParticles: 40);
        }

        public static void AttachTreeCrystalSparkles(Transform treeVisual)
        {
            if (treeVisual == null) return;
            EnsureSparkleMaterial();
            CreateSparkleEmitter(treeVisual, new Vector3(0f, 2.85f, 0f), radius: 1.65f, rate: 2.2f, maxParticles: 12);
        }

        private void Update()
        {
            float t = Time.time;
            if (coreCrystal != null)
            {
                coreCrystal.localPosition = coreBasePos + new Vector3(0f, Mathf.Sin(t * 1.8f + seed) * 0.28f, 0f);
                coreCrystal.Rotate(0f, 28f * Time.deltaTime, 0f, Space.World);
            }

            if (orbitingShards != null)
            {
                for (int i = 0; i < orbitingShards.Length; i++)
                {
                    if (orbitingShards[i] == null) continue;
                    float ang = t * 0.72f + i * (Mathf.PI * 0.5f) + seed;
                    float yBob = Mathf.Sin(t * 2.1f + i * 1.5f) * 0.32f;
                    orbitingShards[i].localPosition = new Vector3(Mathf.Cos(ang) * 3.15f, 5.45f + yBob, Mathf.Sin(ang) * 3.15f);
                    orbitingShards[i].localRotation = Quaternion.Euler(18f, -ang * Mathf.Rad2Deg, 24f);
                }
            }

            if (coreLight != null)
            {
                coreLight.intensity = 17.5f + Mathf.Sin(t * 2.2f + seed) * 3.2f;
            }
        }

        private static void CreateSparkleEmitter(Transform parent, Vector3 localPos, float radius, float rate, int maxParticles)
        {
            var go = new GameObject("CrystalSparkles");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 4.0f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.10f, 0.22f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(0.86f, 0.48f, 1.00f, 1f),
                new Color(0.98f, 0.84f, 1.00f, 1f));
            main.maxParticles = maxParticles;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = rate;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = radius;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.x = new ParticleSystem.MinMaxCurve(-0.20f, 0.20f);
            vel.y = new ParticleSystem.MinMaxCurve(0.18f, 0.55f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.20f, 0.20f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.86f, 0.44f, 1.00f), 0f),
                    new GradientColorKey(new Color(1.00f, 0.90f, 1.00f), 0.5f),
                    new GradientColorKey(new Color(0.65f, 0.24f, 0.96f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.95f, 0.25f),
                    new GradientAlphaKey(0.85f, 0.72f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = sharedSparkleMat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
        }

        private static void EnsureSparkleMaterial()
        {
            if (sharedSparkleMat != null) return;
            Texture2D starTex = BuildSparkleTex(32);
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                     ?? Shader.Find("Particles/Standard Unlit")
                     ?? Shader.Find("Sprites/Default");

            sharedSparkleMat = new Material(sh) { name = "Mat_CrystalSparkle" };
            if (sharedSparkleMat.HasProperty("_BaseMap")) sharedSparkleMat.SetTexture("_BaseMap", starTex);
            if (sharedSparkleMat.HasProperty("_MainTex")) sharedSparkleMat.SetTexture("_MainTex", starTex);
            if (sharedSparkleMat.HasProperty("_Surface")) sharedSparkleMat.SetFloat("_Surface", 1f);
            if (sharedSparkleMat.HasProperty("_Blend")) sharedSparkleMat.SetFloat("_Blend", 2f);
            if (sharedSparkleMat.HasProperty("_SrcBlend")) sharedSparkleMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (sharedSparkleMat.HasProperty("_DstBlend")) sharedSparkleMat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (sharedSparkleMat.HasProperty("_ZWrite")) sharedSparkleMat.SetFloat("_ZWrite", 0f);
            sharedSparkleMat.renderQueue = (int)RenderQueue.Transparent + 5;
        }

        private static Texture2D BuildSparkleTex(int size)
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
                    float star = Mathf.Clamp01(1f - (Mathf.Abs(nx) * 1.15f + Mathf.Abs(ny) * 1.15f));
                    float core = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Sqrt(nx * nx + ny * ny)), 2.2f);
                    px[y * size + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(Mathf.Max(star, core)));
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
