using UnityEditor;
using UnityEngine;

namespace LittleStorm.Editor
{
    public static class BiomePropsMaterialSetup
    {
        private const string AtlasPath = "Assets/_Project/Art/Textures/BiomeProps_Atlas.png";
        private const string MatPath = "Assets/Resources/BiomeProps/Mat_BiomeProps_Atlas.mat";

        [MenuItem("Tools/LittleStorm/Setup Biome Props Atlas")]
        public static void SetupAtlasMaterial()
        {
            AssetDatabase.Refresh();

            var texImporter = AssetImporter.GetAtPath(AtlasPath) as TextureImporter;
            if (texImporter != null)
            {
                texImporter.filterMode = FilterMode.Point;
                texImporter.mipmapEnabled = false;
                texImporter.textureCompression = TextureImporterCompression.Uncompressed;
                texImporter.wrapMode = TextureWrapMode.Clamp;
                texImporter.SaveAndReimport();
            }

            Texture2D atlasTex = AssetDatabase.LoadAssetAtPath<Texture2D>(AtlasPath);
            if (atlasTex == null)
            {
                Debug.LogError($"[BiomePropsMaterialSetup] Missing atlas texture at {AtlasPath}");
                return;
            }

            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (mat == null)
            {
                mat = new Material(urpLit) { name = "Mat_BiomeProps_Atlas" };
                AssetDatabase.CreateAsset(mat, MatPath);
            }
            else
            {
                mat.shader = urpLit;
            }

            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", atlasTex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", atlasTex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.22f);
            mat.enableInstancing = true;

            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssets();
            Debug.Log($"[BiomePropsMaterialSetup] Ready! Material={MatPath} | GPUInstancing={mat.enableInstancing}");
        }
    }
}
