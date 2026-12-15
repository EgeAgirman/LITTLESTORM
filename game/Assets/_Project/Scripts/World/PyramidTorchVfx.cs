using UnityEngine;
using UnityEngine.Rendering;

namespace LittleStorm.World
{
    /// <summary>
    /// Flickering desert temple torches flanking Biome 8 Ancient Pyramids:
    /// warm glowing flame particles + rising tiny embers + flickering torchlight.
    /// </summary>
    public class PyramidTorchVfx : MonoBehaviour
    {
        private Light torchLight;
        private float baseIntensity = 8.5f;
        private float flickerSeed;

        private static Material sharedFlameMat;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            sharedFlameMat = null;
        }

        public void Initialize(Vector3 leftTorchLocalPos, Vector3 rightTorchLocalPos)
        {
            flickerSeed = Random.Range(0f, 100f);
            EnsureFlameMaterial();

            CreateTorchFlame("PyramidTorchFlame_L", leftTorchLocalPos);
            CreateTorchFlame("PyramidTorchFlame_R", rightTorchLocalPos);

            // Warm shared flickering golden torchlight illuminating the monumental entrance
            var lightGo = new GameObject("PyramidEntranceTorchLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = (leftTorchLocalPos + rightTorchLocalPos) * 0.5f + new Vector3(0f, 0.75f, 0f);
            torchLight = lightGo.AddComponent<Light>();
            torchLight.type = LightType.Point;
            torchLight.color = new Color(1.00f, 0.62f, 0.16f);
            torchLight.intensity = baseIntensity;
            torchLight.range = 16f;
            torchLight.shadows = LightShadows.None;
        }

        private void Update()
        {
            if (torchLight != null)
            {
                float n = Mathf.PerlinNoise(Time.time * 5.2f + flickerSeed, flickerSeed);
                torchLight.intensity = baseIntensity * (0.82f + n * 0.36f);
            }
        }

        private void CreateTorchFlame(string flameName, Vector3 localPos)
        {
            var go = new GameObject(flameName);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;

            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.45f, 0.85f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.95f, 1.75f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.32f, 0.54f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.00f, 0.90f, 0.32f, 1f),
                new Color(1.00f, 0.44f, 0.06f, 1f));
            main.maxParticles = 24;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 18f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 12f;
            shape.radius = 0.16f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.85f),
                new Keyframe(0.45f, 1.0f),
                new Keyframe(1f, 0.12f)));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1.00f, 0.94f, 0.48f), 0f),
                    new GradientColorKey(new Color(1.00f, 0.42f, 0.05f), 0.55f),
                    new GradientColorKey(new Color(0.55f, 0.10f, 0.02f), 1f)
                },
                new[]
                {
                    new GradientAlphaKey(0.95f, 0f),
                    new GradientAlphaKey(0.85f, 0.55f),
                    new GradientAlphaKey(0f, 1f)
                });
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.sharedMaterial = sharedFlameMat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
        }

        private static void EnsureFlameMaterial()
        {
            if (sharedFlameMat != null) return;
            Texture2D softDisc = BuildSoftFlameTex(48);
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                     ?? Shader.Find("Particles/Standard Unlit")
                     ?? Shader.Find("Sprites/Default");

            sharedFlameMat = new Material(sh) { name = "Mat_PyramidTorchFlame" };
            if (sharedFlameMat.HasProperty("_BaseMap")) sharedFlameMat.SetTexture("_BaseMap", softDisc);
            if (sharedFlameMat.HasProperty("_MainTex")) sharedFlameMat.SetTexture("_MainTex", softDisc);
            if (sharedFlameMat.HasProperty("_Surface")) sharedFlameMat.SetFloat("_Surface", 1f);
            if (sharedFlameMat.HasProperty("_Blend")) sharedFlameMat.SetFloat("_Blend", 2f);
            if (sharedFlameMat.HasProperty("_SrcBlend")) sharedFlameMat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (sharedFlameMat.HasProperty("_DstBlend")) sharedFlameMat.SetFloat("_DstBlend", (float)BlendMode.One);
            if (sharedFlameMat.HasProperty("_ZWrite")) sharedFlameMat.SetFloat("_ZWrite", 0f);
            sharedFlameMat.renderQueue = (int)RenderQueue.Transparent + 5;
        }

        private static Texture2D BuildSoftFlameTex(int size)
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
                    float a = Mathf.Pow(Mathf.Clamp01(1f - d), 1.9f);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }
    }
}
