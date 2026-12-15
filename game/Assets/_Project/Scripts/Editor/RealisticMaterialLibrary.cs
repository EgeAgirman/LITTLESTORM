#if UNITY_EDITOR
using System.IO;
using UnityEditor;
using UnityEngine;

namespace LittleStorm.Editor
{
    /// <summary>
    /// Generates tileable procedural PBR albedo + normal map textures and URP Lit materials
    /// so every terrain, rock, bark, steel, water, and crystal surface reads realistically.
    /// </summary>
    public static class RealisticMaterialLibrary
    {
        private const string MatRoot = "Assets/_Project/Art/Materials";
        private const string TexRoot = "Assets/_Project/Art/Textures";

        public static void EnsureFolders()
        {
            Directory.CreateDirectory(MatRoot);
            Directory.CreateDirectory(TexRoot);
        }

        public static Material GetOrCreatePbrMaterial(
            string name,
            Color baseColor,
            Color secondaryColor,
            float noiseScale,
            float metallic,
            float smoothness,
            float bumpStrength = 1.2f,
            float tiling = 2f,
            Color? emissionColor = null,
            float emissionIntensity = 0f)
        {
            EnsureFolders();

            string matPath = $"{MatRoot}/Mat_{name}.mat";
            string albedoPath = $"{TexRoot}/Tex_{name}_Albedo.png";
            string normalPath = $"{TexRoot}/Tex_{name}_Normal.png";

            Texture2D albedoTex = GenerateNoiseAlbedo(albedoPath, baseColor, secondaryColor, noiseScale);
            Texture2D normalTex = GenerateNoiseNormal(normalPath, noiseScale, bumpStrength);

            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            else
            {
                mat.shader = shader;
            }

            mat.SetColor("_BaseColor", Color.white);
            mat.SetTexture("_BaseMap", albedoTex);
            mat.SetTextureScale("_BaseMap", new Vector2(tiling, tiling));

            mat.SetTexture("_BumpMap", normalTex);
            mat.SetTextureScale("_BumpMap", new Vector2(tiling, tiling));
            mat.SetFloat("_BumpScale", bumpStrength);
            mat.EnableKeyword("_NORMALMAP");

            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);

            if (emissionColor.HasValue && emissionIntensity > 0.01f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emissionColor.Value * emissionIntensity);
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", Color.black);
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Texture2D GenerateNoiseAlbedo(string assetPath, Color colorA, Color colorB, float scale)
        {
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            var pixels = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float u = (float)x / size;
                    float v = (float)y / size;
                    float n = TileableFbm(u, v, scale);
                    pixels[y * size + x] = Color.Lerp(colorA, colorB, n);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Texture2D GenerateNoiseNormal(string assetPath, float scale, float strength)
        {
            const int size = 256;
            float[] heights = new float[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    heights[y * size + x] = TileableFbm((float)x / size, (float)y / size, scale);
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true);
            var pixels = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                int yUp = (y + 1) % size;
                int yDown = (y - 1 + size) % size;

                for (int x = 0; x < size; x++)
                {
                    int xRight = (x + 1) % size;
                    int xLeft = (x - 1 + size) % size;

                    float dx = (heights[y * size + xRight] - heights[y * size + xLeft]) * strength * 4f;
                    float dy = (heights[yUp * size + x] - heights[yDown * size + x]) * strength * 4f;

                    Vector3 normal = new Vector3(-dx, -dy, 1f).normalized;
                    pixels[y * size + x] = new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, normal.z * 0.5f + 0.5f, 1f);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Trilinear;
                importer.SaveAndReimport();
            }

            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static float TileableFbm(float u, float v, float scale)
        {
            // Domain-wrapped tileable pseudo-FBM using seamless cosine/sine projection into Perlin noise
            float angleU = u * Mathf.PI * 2f;
            float angleV = v * Mathf.PI * 2f;
            float nx = Mathf.Cos(angleU) * scale + 13.7f;
            float ny = Mathf.Sin(angleU) * scale + 29.3f;
            float nz = Mathf.Cos(angleV) * scale + 47.1f;
            float nw = Mathf.Sin(angleV) * scale + 61.9f;

            float octave1 = Mathf.PerlinNoise(nx + nz * 0.5f, ny + nw * 0.5f);
            float octave2 = Mathf.PerlinNoise(nx * 2.1f - nw, ny * 2.1f + nz) * 0.5f;
            float octave3 = Mathf.PerlinNoise(nx * 4.3f + ny, nz * 4.3f - nw) * 0.25f;

            return Mathf.Clamp01((octave1 + octave2 + octave3) / 1.75f);
        }
    }
}
#endif
