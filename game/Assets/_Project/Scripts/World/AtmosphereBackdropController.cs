using LittleStorm.Core;
using LittleStorm.Player;
using UnityEngine;
using UnityEngine.Rendering;

namespace LittleStorm.World
{
    /// <summary>
    /// Creates a completely map-static (independent of player movement), lighter atmospheric
    /// mist sea and distant horizon ring that transitions from airy sky (Act 1) to cosmic void (Act 5).
    /// </summary>
    public class AtmosphereBackdropController : MonoBehaviour
    {
        private const float UpperMistY = -1.65f;
        private const float MidMistY = -3.35f;
        private const float LowerMistY = -5.4f;
        private const float DeepFloorY = -13.0f;
        private const float StaticWorldPlaneScale = 160f; // 1600m x 1600m fixed in world space (never follows player!)
        private const float MistTiling = 46f;

        private Camera mainCamera;

        private GameObject upperMistPlane;
        private GameObject midMistPlane;
        private GameObject lowerMistPlane;
        private GameObject deepFloorPlane;

        private Material upperMistMat;
        private Material midMistMat;
        private Material lowerMistMat;
        private Material ridgeMat;
        private Material deepFloorMat;

        private Texture2D tileableMistTex;
        private Color currentSkyColor = new Color(0.28f, 0.64f, 0.94f);
        private Color currentMistUpperColor = new Color(0.92f, 0.96f, 1.00f);
        private Color currentMistLowerColor = new Color(0.68f, 0.84f, 0.98f);
        private Color currentRidgeColor = new Color(0.22f, 0.48f, 0.76f);

        private void Start()
        {
            mainCamera = Camera.main;

            if (mainCamera != null)
            {
                mainCamera.clearFlags = CameraClearFlags.SolidColor;
                mainCamera.backgroundColor = currentSkyColor;
            }

            // Lush, silky atmospheric horizon fog (nearby islands stay crisp & vivid)
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 36f;
            RenderSettings.fogEndDistance = 122f;
            RenderSettings.fogColor = currentSkyColor;

            tileableMistTex = BuildTileableMistSeaTexture();

            upperMistMat = CreateMistSeaMaterial(currentMistUpperColor, 0.68f, MistTiling);
            midMistMat   = CreateMistSeaMaterial(Color.Lerp(currentMistUpperColor, currentMistLowerColor, 0.45f), 0.74f, MistTiling * 0.82f);
            lowerMistMat = CreateMistSeaMaterial(currentMistLowerColor, 0.82f, MistTiling * 0.62f);
            ridgeMat = CreateOpaqueUnlitMat(currentRidgeColor);
            deepFloorMat = CreateOpaqueUnlitMat(Color.Lerp(currentSkyColor, currentMistLowerColor, 0.35f));

            // Anchored strictly at world origin (0, y, 0) — NEVER moves with the character
            deepFloorPlane = CreateStaticWorldPlane("AtmosphereDeepFloor", DeepFloorY, StaticWorldPlaneScale, deepFloorMat);
            lowerMistPlane = CreateStaticWorldPlane("OuterMistSea_Lower", LowerMistY, StaticWorldPlaneScale, lowerMistMat);
            midMistPlane   = CreateStaticWorldPlane("OuterMistSea_Mid",   MidMistY,   StaticWorldPlaneScale, midMistMat);
            upperMistPlane = CreateStaticWorldPlane("OuterMistSea_Upper", UpperMistY, StaticWorldPlaneScale, upperMistMat);
        }

        private void LateUpdate()
        {
            // Gentle 3-layer parallax ambient wind drift — completely independent of player position
            float t = Time.time;
            ApplyUvOffset(upperMistMat, new Vector2(t * 0.0050f,  t * 0.0028f));
            ApplyUvOffset(midMistMat,   new Vector2(t * 0.0022f, -t * 0.0034f));
            ApplyUvOffset(lowerMistMat, new Vector2(-t * 0.0032f, t * 0.0018f));

            UpdateAtmosphereColors();
        }

        private void UpdateAtmosphereColors()
        {
            int biomeIdx = BiomeStoryManager.Instance != null ? BiomeStoryManager.Instance.CurrentPlayerBiomeIndex : 0;
            float t = Mathf.Clamp01(biomeIdx / 45f);

            GetPaletteForProgress(t, out Color targetSky, out Color targetUpper, out Color targetLower, out Color targetRidge);

            if (StormController.Instance != null && StormController.Instance.StormStrength > 0.01f)
            {
                float storm = StormController.Instance.StormStrength;
                targetSky = Color.Lerp(targetSky, new Color(0.09f, 0.13f, 0.28f), storm * 0.65f);
                targetUpper = Color.Lerp(targetUpper, new Color(0.28f, 0.36f, 0.56f), storm * 0.58f);
                targetLower = Color.Lerp(targetLower, new Color(0.16f, 0.22f, 0.38f), storm * 0.60f);
                targetRidge = Color.Lerp(targetRidge, new Color(0.06f, 0.09f, 0.20f), storm * 0.70f);
            }

            float dt = Time.deltaTime * 1.4f;
            currentSkyColor = Color.Lerp(currentSkyColor, targetSky, dt);
            currentMistUpperColor = Color.Lerp(currentMistUpperColor, targetUpper, dt);
            currentMistLowerColor = Color.Lerp(currentMistLowerColor, targetLower, dt);
            currentRidgeColor = Color.Lerp(currentRidgeColor, targetRidge, dt);

            if (mainCamera != null) mainCamera.backgroundColor = currentSkyColor;
            RenderSettings.fogColor = currentSkyColor;

            Color midMistCol = Color.Lerp(currentMistUpperColor, currentMistLowerColor, 0.45f);
            SetMatColor(upperMistMat, new Color(currentMistUpperColor.r, currentMistUpperColor.g, currentMistUpperColor.b, 0.68f));
            SetMatColor(midMistMat,   new Color(midMistCol.r, midMistCol.g, midMistCol.b, 0.74f));
            SetMatColor(lowerMistMat, new Color(currentMistLowerColor.r, currentMistLowerColor.g, currentMistLowerColor.b, 0.82f));
            SetMatColor(ridgeMat, currentRidgeColor);
            SetMatColor(deepFloorMat, Color.Lerp(currentSkyColor, currentMistLowerColor, 0.35f));
        }

        private static void GetPaletteForProgress(float t, out Color sky, out Color upper, out Color lower, out Color ridge)
        {
            if (t < 0.25f)
            {
                float k = t / 0.25f;
                sky = Color.Lerp(new Color(0.26f, 0.64f, 0.94f), new Color(0.18f, 0.52f, 0.86f), k);
                upper = Color.Lerp(new Color(0.94f, 0.97f, 1.00f), new Color(0.82f, 0.92f, 1.00f), k);
                lower = Color.Lerp(new Color(0.66f, 0.84f, 0.98f), new Color(0.50f, 0.72f, 0.92f), k);
                ridge = Color.Lerp(new Color(0.18f, 0.46f, 0.72f), new Color(0.14f, 0.36f, 0.64f), k);
            }
            else if (t < 0.55f)
            {
                float k = (t - 0.25f) / 0.30f;
                sky = Color.Lerp(new Color(0.18f, 0.52f, 0.86f), new Color(0.18f, 0.12f, 0.38f), k);
                upper = Color.Lerp(new Color(0.82f, 0.92f, 1.00f), new Color(0.42f, 0.28f, 0.70f), k);
                lower = Color.Lerp(new Color(0.50f, 0.72f, 0.92f), new Color(0.24f, 0.16f, 0.48f), k);
                ridge = Color.Lerp(new Color(0.14f, 0.36f, 0.64f), new Color(0.11f, 0.08f, 0.26f), k);
            }
            else if (t < 0.80f)
            {
                float k = (t - 0.55f) / 0.25f;
                sky = Color.Lerp(new Color(0.18f, 0.12f, 0.38f), new Color(0.12f, 0.09f, 0.28f), k);
                upper = Color.Lerp(new Color(0.42f, 0.28f, 0.70f), new Color(0.32f, 0.22f, 0.52f), k);
                lower = Color.Lerp(new Color(0.24f, 0.16f, 0.48f), new Color(0.16f, 0.12f, 0.34f), k);
                ridge = Color.Lerp(new Color(0.11f, 0.08f, 0.26f), new Color(0.08f, 0.06f, 0.18f), k);
            }
            else
            {
                float k = (t - 0.80f) / 0.20f;
                sky = Color.Lerp(new Color(0.12f, 0.09f, 0.28f), new Color(0.03f, 0.04f, 0.12f), k);
                upper = Color.Lerp(new Color(0.32f, 0.22f, 0.52f), new Color(0.14f, 0.14f, 0.38f), k);
                lower = Color.Lerp(new Color(0.16f, 0.12f, 0.34f), new Color(0.06f, 0.07f, 0.20f), k);
                ridge = Color.Lerp(new Color(0.08f, 0.06f, 0.18f), new Color(0.04f, 0.05f, 0.14f), k);
            }
        }

        private GameObject CreateStaticWorldPlane(string objName, float y, float scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Plane);
            go.name = objName;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.position = new Vector3(0f, y, 0f);
            go.transform.localScale = new Vector3(scale, 1f, scale);
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            return go;
        }

        private static Texture2D BuildTileableMistSeaTexture()
        {
            const int size = 256;
            var pixels = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float n1 = TileableNoise(u, v, 4, 101);
                    float n2 = TileableNoise(u, v, 8, 211);
                    float n3 = TileableNoise(u, v, 16, 307);
                    float fbm = n1 * 0.54f + n2 * 0.30f + n3 * 0.16f;

                    float lum = Mathf.Lerp(0.80f, 1.00f, fbm);
                    float alpha = Mathf.SmoothStep(0.24f, 0.86f, fbm);
                    pixels[y * size + x] = new Color(lum, lum, lum, alpha);
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "ProcOuterMistSeaTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear
            };
            tex.SetPixels(pixels);
            tex.Apply(true, true);
            return tex;
        }

        private static float TileableNoise(float u, float v, int period, int seed)
        {
            float fx = u * period;
            float fy = v * period;
            int x0 = Mathf.FloorToInt(fx) % period;
            int y0 = Mathf.FloorToInt(fy) % period;
            if (x0 < 0) x0 += period;
            if (y0 < 0) y0 += period;
            int x1 = (x0 + 1) % period;
            int y1 = (y0 + 1) % period;

            float tx = fx - Mathf.Floor(fx);
            float ty = fy - Mathf.Floor(fy);
            float sx = tx * tx * (3f - 2f * tx);
            float sy = ty * ty * (3f - 2f * ty);

            float h00 = Hash01(x0, y0, seed);
            float h10 = Hash01(x1, y0, seed);
            float h01 = Hash01(x0, y1, seed);
            float h11 = Hash01(x1, y1, seed);

            return Mathf.Lerp(Mathf.Lerp(h00, h10, sx), Mathf.Lerp(h01, h11, sx), sy);
        }

        private static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFu) / 65535f;
            }
        }

        private Material CreateMistSeaMaterial(Color color, float alpha, float tiling)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                            ?? Shader.Find("Sprites/Default")
                            ?? Shader.Find("Standard");
            var mat = new Material(shader);

            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_SrcBlendAlpha")) mat.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            if (mat.HasProperty("_DstBlendAlpha")) mat.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent - 10;

            if (mat.HasProperty("_BaseMap"))
            {
                mat.SetTexture("_BaseMap", tileableMistTex);
                mat.SetTextureScale("_BaseMap", new Vector2(tiling, tiling));
            }
            if (mat.HasProperty("_MainTex"))
            {
                mat.SetTexture("_MainTex", tileableMistTex);
                mat.SetTextureScale("_MainTex", new Vector2(tiling, tiling));
            }

            SetMatColor(mat, new Color(color.r, color.g, color.b, alpha));
            return mat;
        }

        private static Material CreateOpaqueUnlitMat(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                            ?? Shader.Find("Unlit/Color")
                            ?? Shader.Find("Standard");
            var mat = new Material(shader);
            SetMatColor(mat, color);
            return mat;
        }

        private static void ApplyUvOffset(Material mat, Vector2 offset)
        {
            if (mat == null) return;
            if (mat.HasProperty("_BaseMap")) mat.SetTextureOffset("_BaseMap", offset);
            if (mat.HasProperty("_MainTex")) mat.SetTextureOffset("_MainTex", offset);
        }

        private static void SetMatColor(Material mat, Color color)
        {
            if (mat == null) return;
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        }
    }
}
