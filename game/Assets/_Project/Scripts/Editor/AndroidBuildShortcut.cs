using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LittleStorm.EditorTools
{
    /// <summary>
    /// One-click Android APK / AAB build shortcuts & automatic pre-build Android readiness
    /// (IL2CPP + ARM64, Landscape orientation, and AlwaysIncludedShaders protection).
    /// </summary>
    public class AndroidBuildShortcut : IPreprocessBuildWithReport
    {
        private const string OutputDir = "Builds/Android";
        private static readonly string[] RequiredShaderNames =
        {
            "Universal Render Pipeline/Lit",
            "Universal Render Pipeline/Simple Lit",
            "Universal Render Pipeline/Unlit",
            "Universal Render Pipeline/Particles/Lit",
            "Universal Render Pipeline/Particles/SimpleLit",
            "Universal Render Pipeline/Particles/Unlit",
            "Sprites/Default",
            "LittleStorm/URP_StylizedArtLit",
            "LittleStorm/URP_GroundVertexTint",
            "LittleStorm/URP_FlowingLava",
            "LittleStorm/URP_FlowingAcid",
            "LittleStorm/URP_DesertSandstone",
            "LittleStorm/URP_VolcanicObsidianRock",
            "LittleStorm/URP_AmethystCrystal",
            "LittleStorm/URP_CrystalFoliageLeaf",
            "LittleStorm/URP_SakuraBlossomLeaf",
            "LittleStorm/URP_AutumnMapleLeaf",
            "LittleStorm/URP_StylizedOcclusionCutout",
            "LittleStorm/URP_StylizedCloudSprite",
            "LittleStorm/URP_CloudShadowSweep"
        };

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            if (report.summary.platform == BuildTarget.Android)
            {
                EnsureAndroidPlayerSettings();
                EnsureAlwaysIncludedShaders();
            }
        }

        [MenuItem("Tools/LittleStorm/Prepare Android Build Settings", priority = 99)]
        public static void PrepareAndroidSettingsMenu()
        {
            EnsureAndroidPlayerSettings();
            int added = EnsureAlwaysIncludedShaders();
            AssetDatabase.SaveAssets();
            Debug.Log($"[AndroidBuildShortcut] Android ayarları hazırlandı (IL2CPP + ARM64, MinSDK 26, +{added} shader eklendi).");
        }

        [MenuItem("Tools/LittleStorm/Build Android APK %&a", priority = 100)]
        public static void BuildAndroidApk()
        {
            RunAndroidBuild(buildAppBundle: false, autoRun: false);
        }

        [MenuItem("Tools/LittleStorm/Build Android AAB (Play Store)", priority = 101)]
        public static void BuildAndroidAab()
        {
            RunAndroidBuild(buildAppBundle: true, autoRun: false);
        }

        [MenuItem("Tools/LittleStorm/Build And Run Android", priority = 102)]
        public static void BuildAndRunAndroid()
        {
            RunAndroidBuild(buildAppBundle: false, autoRun: true);
        }

        private static void RunAndroidBuild(bool buildAppBundle, bool autoRun)
        {
            string[] scenes = GetBuildScenes();
            if (scenes.Length == 0)
            {
                EditorUtility.DisplayDialog(
                    "Android Build",
                    "Build Settings içinde aktif sahne bulunamadı ve açık sahne kaydedilmemiş.",
                    "Tamam");
                return;
            }

            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
            {
                bool switched = EditorUserBuildSettings.SwitchActiveBuildTarget(
                    BuildTargetGroup.Android,
                    BuildTarget.Android);
                if (!switched)
                {
                    Debug.LogError("[AndroidBuildShortcut] Android build target'a geçilemedi. Unity Hub'dan Android Build Support modülünün kurulu olduğundan emin ol.");
                    return;
                }
            }

            EnsureAndroidPlayerSettings();
            EnsureAlwaysIncludedShaders();
            EditorUserBuildSettings.buildAppBundle = buildAppBundle;
            AssetDatabase.SaveAssets();

            Directory.CreateDirectory(OutputDir);
            string ext = buildAppBundle ? "aab" : "apk";
            string fileName = $"LittleStorm.{ext}";
            string outputPath = Path.Combine(OutputDir, fileName);

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.Android,
                options = autoRun ? BuildOptions.AutoRunPlayer : BuildOptions.None
            };

            Debug.Log($"[AndroidBuildShortcut] Android build başlatılıyor → {outputPath} ({scenes.Length} sahne)");
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                double sizeMb = summary.totalSize / (1024.0 * 1024.0);
                Debug.Log($"[AndroidBuildShortcut] Build BAŞARILI ({sizeMb:0.0} MB, {summary.totalTime.TotalSeconds:0.0}s): {outputPath}");
                if (!autoRun && File.Exists(outputPath))
                {
                    EditorUtility.RevealInFinder(outputPath);
                }
            }
            else
            {
                Debug.LogError($"[AndroidBuildShortcut] Build başarısız: {summary.result} (Hata: {summary.totalErrors})");
            }
        }

        private static string[] GetBuildScenes()
        {
            const string mainScenePath = "Assets/_Project/Scenes/Island01_VerticalSlice.unity";
            if (File.Exists(mainScenePath))
            {
                EditorBuildSettings.scenes = new[]
                {
                    new EditorBuildSettingsScene(mainScenePath, true)
                };
                return new[] { mainScenePath };
            }

            string[] enabled = EditorBuildSettings.scenes
                .Where(s => s.enabled && !string.IsNullOrEmpty(s.path) && !s.path.EndsWith("SampleScene.unity"))
                .Select(s => s.path)
                .ToArray();

            if (enabled.Length > 0) return enabled;

            Scene active = SceneManager.GetActiveScene();
            if (active.IsValid() && !string.IsNullOrEmpty(active.path))
            {
                return new[] { active.path };
            }

            return Array.Empty<string>();
        }

        private static void EnsureAndroidPlayerSettings()
        {
            NamedBuildTarget androidTarget = NamedBuildTarget.Android;
            string pkg = PlayerSettings.GetApplicationIdentifier(androidTarget);
            if (string.IsNullOrEmpty(pkg) || pkg.Contains("DefaultCompany") || pkg.Contains("UnityTechnologies"))
            {
                PlayerSettings.SetApplicationIdentifier(androidTarget, "com.LittleStorm.Game");
            }

            if (string.IsNullOrEmpty(PlayerSettings.productName) || PlayerSettings.productName == "game")
            {
                PlayerSettings.productName = "Little Storm";
            }

            PlayerSettings.SetScriptingBackend(androidTarget, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;

            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        }

        private static int EnsureAlwaysIncludedShaders()
        {
            var graphicsSettingsObj = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.GraphicsSettings>("ProjectSettings/GraphicsSettings.asset");
            if (graphicsSettingsObj == null) return 0;

            var serialized = new SerializedObject(graphicsSettingsObj);
            SerializedProperty prop = serialized.FindProperty("m_AlwaysIncludedShaders");
            if (prop == null) return 0;

            var existing = new HashSet<Shader>();
            for (int i = 0; i < prop.arraySize; i++)
            {
                if (prop.GetArrayElementAtIndex(i).objectReferenceValue is Shader s)
                    existing.Add(s);
            }

            int added = 0;

            // Add all named runtime-loaded shaders
            foreach (string shaderName in RequiredShaderNames)
            {
                Shader sh = Shader.Find(shaderName);
                if (sh != null && existing.Add(sh))
                {
                    int idx = prop.arraySize;
                    prop.InsertArrayElementAtIndex(idx);
                    prop.GetArrayElementAtIndex(idx).objectReferenceValue = sh;
                    added++;
                }
            }

            // Also scan Assets/_Project/Art/Shaders for any additional custom shaders
            string[] guids = AssetDatabase.FindAssets("t:Shader", new[] { "Assets/_Project/Art/Shaders" });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                Shader sh = AssetDatabase.LoadAssetAtPath<Shader>(path);
                if (sh != null && existing.Add(sh))
                {
                    int idx = prop.arraySize;
                    prop.InsertArrayElementAtIndex(idx);
                    prop.GetArrayElementAtIndex(idx).objectReferenceValue = sh;
                    added++;
                }
            }

            if (added > 0)
            {
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            return added;
        }
    }
}
