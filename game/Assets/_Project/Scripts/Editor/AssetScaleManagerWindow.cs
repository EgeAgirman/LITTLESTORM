using System.IO;
using LittleStorm.World;
using UnityEditor;
using UnityEngine;

namespace LittleStorm.EditorTools
{
    /// <summary>
    /// Easy visual slider window under Tools -> LittleStorm -> Asset Boyut Ayarları
    /// to scale any procedurally spawned asset category live in Play Mode or Edit Mode,
    /// saved permanently to Resources/AssetScaleConfig.asset (included in Android/PC builds!).
    /// </summary>
    public class AssetScaleManagerWindow : EditorWindow
    {
        private const string AssetPath = "Assets/_Project/Resources/AssetScaleConfig.asset";
        private AssetScaleConfig config;
        private Vector2 scrollPos;

        [MenuItem("Tools/LittleStorm/Asset Boyut Ayarları", priority = 10)]
        public static void OpenWindow()
        {
            var win = GetWindow<AssetScaleManagerWindow>("Asset Boyutları");
            win.minSize = new Vector2(360f, 460f);
            win.EnsureConfigAsset();
            win.Show();
        }

        private void OnEnable()
        {
            EnsureConfigAsset();
        }

        private void EnsureConfigAsset()
        {
            if (config != null) return;
            config = AssetDatabase.LoadAssetAtPath<AssetScaleConfig>(AssetPath);
            if (config == null)
            {
                string dir = Path.GetDirectoryName(AssetPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                config = CreateInstance<AssetScaleConfig>();
                AssetDatabase.CreateAsset(config, AssetPath);
                AssetDatabase.SaveAssets();
            }
        }

        private void OnGUI()
        {
            EnsureConfigAsset();
            if (config == null) return;

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Little Storm — Asset Boyut Ayarları", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "Kaydırıcıları değiştirerek scriptle oluşturulan tüm ağaç, taş ve binaları CANLI olarak (Play Mode'da bile) büyütüp küçültebilirsin. Ayarlar otomatik kaydedilir ve Android build'e dahil edilir.",
                MessageType.Info);

            EditorGUILayout.Space(6);
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);

            EditorGUI.BeginChangeCheck();

            EditorGUILayout.LabelField("Genel Doğal Kaynaklar", EditorStyles.boldLabel);
            config.trees = EditorGUILayout.Slider("Ağaçlar (Tümü)", config.trees, 0.25f, 3.0f);
            config.rocks = EditorGUILayout.Slider("Taşlar / Kayalar (Tümü)", config.rocks, 0.25f, 3.0f);

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Büyük Biyom Yapıları", EditorStyles.boldLabel);
            config.townHall = EditorGUILayout.Slider("1. Biyom — Belediye Binası", config.townHall, 0.25f, 3.0f);
            config.townHallInterior = EditorGUILayout.Slider("1. Biyom — Belediye İçi", config.townHallInterior, 0.25f, 3.0f);
            config.chineseTemple = EditorGUILayout.Slider("3. Biyom — Çin Tapınağı", config.chineseTemple, 0.25f, 3.0f);
            config.wizardTower = EditorGUILayout.Slider("4. Biyom — Büyücü Kulesi", config.wizardTower, 0.25f, 3.0f);
            config.swampHut = EditorGUILayout.Slider("6. Biyom — Balıkçı-Cadı Kulübesi", config.swampHut, 0.25f, 3.0f);
            config.pyramid = EditorGUILayout.Slider("8. Biyom — Piramitler", config.pyramid, 0.25f, 3.0f);
            config.volcano = EditorGUILayout.Slider("10. Biyom — Yanardağlar", config.volcano, 0.25f, 3.0f);
            config.nordicCabin = EditorGUILayout.Slider("11. Biyom — Dağ Kulübesi", config.nordicCabin, 0.25f, 3.0f);
            config.sunkenShip = EditorGUILayout.Slider("12. Biyom — Batık Gemi", config.sunkenShip, 0.25f, 3.0f);
            config.windmill = EditorGUILayout.Slider("13. Biyom — Yel Değirmeni", config.windmill, 0.25f, 3.0f);

            EditorGUILayout.Space(8);
            EditorGUILayout.LabelField("Diğer Dünya Objeleri", EditorStyles.boldLabel);
            config.lightTower = EditorGUILayout.Slider("Biyom Lambaları", config.lightTower, 0.25f, 3.0f);
            config.toolShop = EditorGUILayout.Slider("Demirci Tezgâhları", config.toolShop, 0.25f, 3.0f);
            config.masterStatue = EditorGUILayout.Slider("Usta Heykelleri", config.masterStatue, 0.25f, 3.0f);

            if (EditorGUI.EndChangeCheck())
            {
                EditorUtility.SetDirty(config);
                AssetScaleConfig.ApplyAllLive();
            }

            EditorGUILayout.EndScrollView();
            EditorGUILayout.Space(8);

            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("Kaydet", GUILayout.Height(30f)))
            {
                EditorUtility.SetDirty(config);
                AssetDatabase.SaveAssets();
                AssetScaleConfig.ApplyAllLive();
            }
            if (GUILayout.Button("Hepsini 1.0'a Sıfırla", GUILayout.Height(30f)))
            {
                config.ResetAllToOne();
                EditorUtility.SetDirty(config);
                AssetDatabase.SaveAssets();
            }
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.Space(6);
        }
    }
}
