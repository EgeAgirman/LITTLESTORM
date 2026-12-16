using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace LittleStorm.Core
{
    /// <summary>
    /// High-quality AAA stylized graphics controller:
    /// 1. Configures Ultra URP quality (4x MSAA, forced Anisotropic Filtering, soft shadows, crisp render scale).
    /// 2. Applies a cinematic Filmic ACES post-processing stack (balanced vibrance, warm/cool split-toning,
    ///    dreamy bloom, subtle vignette) so colors feel rich & painterly rather than artificial neon.
    /// 3. Automatically upgrades opaque default URP Lit materials (character, trees, rocks, props, bridges, enemies)
    ///    to LittleStorm/URP_StylizedArtLit (Fresnel rim light, sky-bounce shadows, 3D painterly grain).
    /// </summary>
    public class VibrantColorGrading : MonoBehaviour
    {
        private const float Saturation = 24f;
        private const float Contrast = 12f;
        private const float PostExposure = 0.10f;

        private static VibrantColorGrading instance;
        private readonly HashSet<Material> upgradedMats = new();
        private Shader stylizedArtShader;
        private bool sceneDirty = true;
        private float dirtyDelayTimer;

        /// <summary>Notifies VibrantColorGrading to upgrade newly spawned parcel materials once (avoids periodic FindObjectsByType spikes).</summary>
        public static void MarkSceneDirty()
        {
            if (instance != null)
            {
                instance.sceneDirty = true;
                instance.dirtyDelayTimer = 0.35f;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (FindAnyObjectByType<VibrantColorGrading>() != null) return;
            var go = new GameObject("VibrantColorGrading");
            DontDestroyOnLoad(go);
            go.AddComponent<VibrantColorGrading>();
        }

        private void Awake()
        {
            instance = this;
            ApplyUltraQualitySettings();
            SetupCinematicVolume();
            stylizedArtShader = Shader.Find("LittleStorm/URP_StylizedArtLit");

            EnablePostOnCameras();
            UpgradeSceneMaterialsToStylizedArt();
            SceneManager.sceneLoaded += (_, _) =>
            {
                upgradedMats.Clear();
                EnablePostOnCameras();
                UpgradeSceneMaterialsToStylizedArt();
            };
        }

        private static void ApplyUltraQualitySettings()
        {
            bool isMobile = Application.isMobilePlatform;
            QualitySettings.anisotropicFiltering = isMobile ? AnisotropicFiltering.Disable : AnisotropicFiltering.ForceEnable;
            QualitySettings.shadows = UnityEngine.ShadowQuality.All;
            QualitySettings.shadowResolution = isMobile ? UnityEngine.ShadowResolution.High : UnityEngine.ShadowResolution.VeryHigh;
            QualitySettings.antiAliasing = isMobile ? 0 : 4;

            if (GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset urp)
            {
                urp.msaaSampleCount = isMobile ? 1 : 4;
                urp.renderScale = isMobile ? 0.85f : 1.0f;
                // Isometric camera sits ~18m from player: 1-2 cascades with 0.60 split puts entire gameplay area in Cascade 0 (zero seam!)
                urp.shadowDistance = isMobile ? 46f : 55f;
                urp.shadowCascadeCount = isMobile ? 1 : 2;
                urp.cascade2Split = 0.60f;
                urp.shadowDepthBias = 0.35f;
                urp.shadowNormalBias = 0.65f;
            }
        }

        private void SetupCinematicVolume()
        {
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.name = "HighQualityStylizedProfile";

            // Filmic ACES tonemapping prevents blown-out plastic highlights while keeping colors deep & rich
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.ACES);

            var adj = profile.Add<ColorAdjustments>(true);
            adj.saturation.Override(Saturation);
            adj.contrast.Override(Contrast);
            adj.postExposure.Override(PostExposure);

            // Subtle sunlit warmth in highlights & rich cool depth in shadows (Zelda / Ghibli aesthetic)
            var split = profile.Add<SplitToning>(true);
            split.shadows.Override(new Color(0.42f, 0.54f, 0.78f, 1f));
            split.highlights.Override(new Color(1.00f, 0.94f, 0.80f, 1f));
            split.balance.Override(8f);

            var wb = profile.Add<WhiteBalance>(true);
            wb.temperature.Override(4f);
            wb.tint.Override(2f);

            if (!Application.isMobilePlatform)
            {
                var bloom = profile.Add<Bloom>(true);
                bloom.threshold.Override(0.92f);
                bloom.intensity.Override(0.42f);
                bloom.scatter.Override(0.72f);
            }

            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.16f);
            vignette.smoothness.Override(0.48f);

            var vol = gameObject.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 100f;
            vol.weight = 1f;
            vol.sharedProfile = profile;
        }

        private static void EnablePostOnCameras()
        {
            bool isMobile = Application.isMobilePlatform;
            foreach (var cam in Camera.allCameras)
            {
                var data = cam.GetUniversalAdditionalCameraData();
                if (data != null)
                {
                    data.renderPostProcessing = true;
                    data.antialiasing = isMobile
                        ? AntialiasingMode.None
                        : AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                    data.antialiasingQuality = AntialiasingQuality.High;
                }
            }
        }

        private void LateUpdate()
        {
            if (!sceneDirty) return;
            dirtyDelayTimer -= Time.unscaledDeltaTime;
            if (dirtyDelayTimer <= 0f)
            {
                sceneDirty = false;
                EnablePostOnCameras();
                UpgradeSceneMaterialsToStylizedArt();
            }
        }

        private void UpgradeSceneMaterialsToStylizedArt()
        {
            if (stylizedArtShader == null)
                stylizedArtShader = Shader.Find("LittleStorm/URP_StylizedArtLit");
            if (stylizedArtShader == null) return;

            var renderers = FindObjectsByType<Renderer>(FindObjectsInactive.Exclude);
            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null || r is SpriteRenderer || r is ParticleSystemRenderer) continue;

                var mats = r.sharedMaterials;
                if (mats == null) continue;

                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || mat.shader == null) continue;

                    if (!upgradedMats.Add(mat)) continue;

                    // Preserve special textured materials like Biome 7 red-white Candy stripe rocks
                    if (mat.name.Contains("Candy")) continue;

                    // Only upgrade opaque default URP Lit / Simple Lit materials; preserve custom, transparent & UI shaders
                    string shName = mat.shader.name;
                    if (shName != "Universal Render Pipeline/Lit" && shName != "Universal Render Pipeline/Simple Lit")
                        continue;

                    if (mat.HasProperty("_Surface") && mat.GetFloat("_Surface") > 0.5f)
                        continue;
                    if (mat.renderQueue >= (int)RenderQueue.Transparent)
                        continue;

                    Texture baseMap = mat.HasProperty("_BaseMap") ? mat.GetTexture("_BaseMap") : null;
                    Vector2 mapScale = mat.HasProperty("_BaseMap") ? mat.GetTextureScale("_BaseMap") : Vector2.one;
                    Vector2 mapOffset = mat.HasProperty("_BaseMap") ? mat.GetTextureOffset("_BaseMap") : Vector2.zero;
                    Color baseCol = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : Color.white;
                    float smoothness = mat.HasProperty("_Smoothness") ? mat.GetFloat("_Smoothness") : 0.22f;
                    float metallic = mat.HasProperty("_Metallic") ? mat.GetFloat("_Metallic") : 0f;
                    Color emission = (mat.IsKeywordEnabled("_EMISSION") && mat.HasProperty("_EmissionColor"))
                        ? mat.GetColor("_EmissionColor")
                        : Color.black;

                    mat.shader = stylizedArtShader;
                    if (baseMap != null)
                    {
                        mat.SetTexture("_BaseMap", baseMap);
                        mat.SetTextureScale("_BaseMap", mapScale);
                        mat.SetTextureOffset("_BaseMap", mapOffset);
                    }
                    mat.SetColor("_BaseColor", baseCol);
                    mat.SetFloat("_Smoothness", Mathf.Clamp(smoothness, 0.12f, 0.85f));
                    mat.SetFloat("_Metallic", metallic);
                    mat.SetColor("_EmissionColor", emission);
                    mat.SetFloat("_RimStrength", 0.34f);
                    mat.SetFloat("_GrainStrength", 0.08f);
                    mat.enableInstancing = true;
                }
            }
        }
    }
}
