using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Mobile-optimized player-following atmospheric particle emitter that adapts color,
    /// drift direction, and motion to the player's current biome (pollen, autumn leaves,
    /// sakura petals, sapphire motes, snow, swamp spores, candy sparkles, desert dust, acid bubbles, lava embers).
    /// </summary>
    public class BiomeAtmosphereFX : MonoBehaviour
    {
        private ArchipelagoWorldGenerator worldGen;
        private Transform playerTransform;
        private ParticleSystem ambientPS;
        private int lastBiomeIndex = -1;
        private float checkTimer;

        private void Start()
        {
            worldGen = FindAnyObjectByType<ArchipelagoWorldGenerator>();
            var pc = FindAnyObjectByType<LittleStorm.Player.PlayerController>();
            if (pc != null) playerTransform = pc.transform;
            BuildParticleSystem();
        }

        private void BuildParticleSystem()
        {
            var go = new GameObject("BiomeAmbientParticles");
            go.transform.SetParent(transform, false);
            ambientPS = go.AddComponent<ParticleSystem>();

            var main = ambientPS.main;
            main.loop = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 40;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3.2f, 5.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.65f);
            main.gravityModifier = 0f;

            var emission = ambientPS.emission;
            emission.enabled = true;
            emission.rateOverTime = 8f;

            var shape = ambientPS.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(22f, 4.5f, 22f);

            var vel = ambientPS.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.45f, 0.45f);
            vel.y = new ParticleSystem.MinMaxCurve(-0.25f, 0.35f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.45f, 0.45f);

            var col = ambientPS.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.70f, 0.25f), new GradientAlphaKey(0.70f, 0.75f), new GradientAlphaKey(0f, 1f) }
            );
            col.color = grad;

            var rend = go.GetComponent<ParticleSystemRenderer>();
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                     ?? Shader.Find("Particles/Standard Unlit")
                     ?? Shader.Find("Sprites/Default");
            var mat = new Material(sh) { name = "Mat_BiomeAtmosphereFX" };
            var glowTex = BuildSoftGlowTex(64);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", glowTex);
            mat.mainTexture = glowTex;
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

            rend.sharedMaterial = mat;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rend.receiveShadows = false;
        }

        private void Update()
        {
            if (ambientPS == null) return;

            if (playerTransform == null)
            {
                var pc = FindAnyObjectByType<LittleStorm.Player.PlayerController>();
                if (pc != null) playerTransform = pc.transform;
            }
            if (playerTransform != null)
            {
                ambientPS.transform.position = playerTransform.position + new Vector3(0f, 2.4f, 0f);
            }

            checkTimer -= Time.deltaTime;
            if (checkTimer > 0f) return;
            checkTimer = 0.5f;

            if (worldGen == null || playerTransform == null) return;
            int bIdx = worldGen.GetBiomeIndexAtPosition(playerTransform.position);
            if (bIdx != lastBiomeIndex)
            {
                lastBiomeIndex = bIdx;
                ApplyBiomeStyle(bIdx);
            }
        }

        private void ApplyBiomeStyle(int biomeIdx)
        {
            if (ambientPS == null) return;

            var main = ambientPS.main;
            var vel = ambientPS.velocityOverLifetime;
            int theme = biomeIdx % 10;

            Color cA, cB;
            float vyMin, vyMax;
            switch (theme)
            {
                case 0: // Meadow — warm golden pollen & fireflies
                    cA = new Color(1.00f, 0.94f, 0.52f); cB = new Color(0.74f, 1.00f, 0.56f);
                    vyMin = 0.05f; vyMax = 0.35f; break;
                case 1: // Autumn — drifting orange & gold leaves
                    cA = new Color(0.98f, 0.56f, 0.14f); cB = new Color(0.88f, 0.24f, 0.10f);
                    vyMin = -0.85f; vyMax = -0.35f; break;
                case 2: // Blossom — floating sakura petals
                    cA = new Color(1.00f, 0.56f, 0.78f); cB = new Color(1.00f, 0.86f, 0.94f);
                    vyMin = -0.55f; vyMax = -0.15f; break;
                case 3: // Sapphire Crystal — rising cyan/sapphire motes
                    cA = new Color(0.32f, 0.86f, 1.00f); cB = new Color(0.68f, 0.94f, 1.00f);
                    vyMin = 0.20f; vyMax = 0.75f; break;
                case 4: // Frost — falling snowflakes
                    cA = new Color(0.92f, 0.97f, 1.00f); cB = new Color(0.72f, 0.90f, 1.00f);
                    vyMin = -1.10f; vyMax = -0.55f; break;
                case 5: // Swamp — eerie glowing lime & violet spores
                    cA = new Color(0.56f, 1.00f, 0.28f); cB = new Color(0.74f, 0.36f, 0.96f);
                    vyMin = 0.10f; vyMax = 0.45f; break;
                case 6: // Candy — pastel sparkles
                    cA = new Color(1.00f, 0.42f, 0.72f); cB = new Color(0.45f, 0.92f, 1.00f);
                    vyMin = 0.08f; vyMax = 0.42f; break;
                case 7: // Desert — warm windblown sand motes
                    cA = new Color(0.96f, 0.80f, 0.48f); cB = new Color(0.88f, 0.64f, 0.36f);
                    vyMin = -0.15f; vyMax = 0.25f; break;
                case 8: // Acid — rising toxic bubbles
                    cA = new Color(0.48f, 1.00f, 0.18f); cB = new Color(0.82f, 1.00f, 0.36f);
                    vyMin = 0.35f; vyMax = 0.95f; break;
                default: // Lava — rising molten embers
                    cA = new Color(1.00f, 0.42f, 0.06f); cB = new Color(1.00f, 0.82f, 0.18f);
                    vyMin = 0.45f; vyMax = 1.25f; break;
            }

            main.startColor = new ParticleSystem.MinMaxGradient(cA, cB);
            vel.y = new ParticleSystem.MinMaxCurve(vyMin, vyMax);
        }

        private static Texture2D BuildSoftGlowTex(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - r);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            }
            tex.Apply(false, true);
            return tex;
        }
    }
}
