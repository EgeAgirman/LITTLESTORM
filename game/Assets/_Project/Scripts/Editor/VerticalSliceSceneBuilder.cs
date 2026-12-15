#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using LittleStorm.Core;
using LittleStorm.Player;
using LittleStorm.Progression;
using LittleStorm.Resources;
using LittleStorm.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace LittleStorm.Editor
{
    public static class VerticalSliceSceneBuilder
    {
        private const string ArtRoot = "Assets/_Project/Art";
        private const string ScenePath = "Assets/_Project/Scenes/Island01_VerticalSlice.unity";
        private const string VolumeProfilePath = "Assets/_Project/Art/Island01_VolumeProfile.asset";

        [MenuItem("Tools/LittleStorm/Build First Island Vertical Slice")]
        public static void BuildAll()
        {
            Directory.CreateDirectory("Assets/_Project/Scenes");
            Directory.CreateDirectory(ArtRoot);
            RealisticMaterialLibrary.EnsureFolders();

            // 1. Neutral-Base PBR Noise Template Materials (tinted per biome at runtime!)
            Material groundTemplate = RealisticMaterialLibrary.GetOrCreatePbrMaterial("Template_Ground", new Color(0.85f, 0.85f, 0.85f), new Color(0.58f, 0.58f, 0.58f), 3.6f, 0.0f, 0.16f, 1.1f, 4f);
            Material barkTemplate = RealisticMaterialLibrary.GetOrCreatePbrMaterial("Template_Bark", new Color(0.82f, 0.82f, 0.82f), new Color(0.50f, 0.50f, 0.50f), 5.5f, 0.0f, 0.14f, 1.5f, 2f);
            Material foliageTemplate = RealisticMaterialLibrary.GetOrCreatePbrMaterial("Template_Foliage", new Color(0.85f, 0.85f, 0.85f), new Color(0.55f, 0.55f, 0.55f), 4.6f, 0.0f, 0.18f, 0.9f, 2f);
            Material stoneTemplate = RealisticMaterialLibrary.GetOrCreatePbrMaterial("Template_Stone", new Color(0.86f, 0.86f, 0.86f), new Color(0.58f, 0.58f, 0.58f), 4.4f, 0.06f, 0.26f, 1.4f, 2f);

            Material cliffMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("CliffRock", ArtPalette.CliffRock, new Color(0.21f, 0.22f, 0.24f), 4.2f, 0.04f, 0.22f, 1.6f, 2f);
            Material oceanMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("DeepOcean", ArtPalette.DeepOcean, new Color(0.04f, 0.12f, 0.19f), 6.0f, 0.15f, 0.88f, 0.45f, 22f);
            Material steelMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("IndustrialSteel", ArtPalette.IndustrialSteel, new Color(0.20f, 0.23f, 0.26f), 4.0f, 0.78f, 0.52f, 0.8f, 2f);
            Material brassMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("WeatheredBrass", ArtPalette.BrassAccent, new Color(0.48f, 0.38f, 0.19f), 3.6f, 0.85f, 0.62f, 0.6f, 2f);
            Material suitMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("ExplorerSuit", ArtPalette.ExplorerSuit, new Color(0.55f, 0.26f, 0.12f), 3.2f, 0.12f, 0.38f, 0.7f, 1f);
            Material trimMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("ExplorerTrim", ArtPalette.ExplorerTrim, new Color(0.14f, 0.16f, 0.20f), 3.5f, 0.55f, 0.45f, 0.6f, 1f);
            Material padFrameMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("PadFrame", new Color(0.26f, 0.29f, 0.33f), new Color(0.18f, 0.20f, 0.24f), 3.2f, 0.65f, 0.48f, 0.8f, 1f);
            Material padFillMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("PadFill", ArtPalette.EnergyAmber, new Color(0.85f, 0.55f, 0.12f), 2.0f, 0.2f, 0.75f, 0.3f, 1f, ArtPalette.EnergyAmber, 1.5f);
            Material towerGlowMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("TowerGlow", ArtPalette.CrystalCyan, Color.white, 2.0f, 0.1f, 0.95f, 0.2f, 1f, ArtPalette.CrystalCyan, 2.8f);
            Material oakBarkMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("OakBark", ArtPalette.TreeBark, new Color(0.18f, 0.12f, 0.08f), 5.5f, 0.0f, 0.14f, 1.5f, 2f);
            Material leatherBagMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("LeatherBackpack", new Color(0.45f, 0.26f, 0.13f), new Color(0.25f, 0.13f, 0.06f), 4.0f, 0.05f, 0.28f, 0.9f, 2f);
            Material leatherDarkMat = RealisticMaterialLibrary.GetOrCreatePbrMaterial("LeatherBackpackDark", new Color(0.32f, 0.18f, 0.09f), new Color(0.18f, 0.09f, 0.04f), 4.2f, 0.05f, 0.24f, 0.9f, 2f);

            AssetDatabase.SaveAssets();

            // 3. Create Scene, Lighting, Post-Processing, and Slow Day/Night StormController
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            Light dirLight = ConfigureRealisticLightingAndAtmosphere();

            var systemsRoot = new GameObject("_Systems");
            var saveSys = systemsRoot.AddComponent<SaveSystem>();
            SetPrivateField(saveSys, "autoLoadOnStart", false);

            var storm = systemsRoot.AddComponent<StormController>();
            SetPrivateField(storm, "directionalLight", dirLight);
            SetPrivateField(storm, "calmLightColor", ArtPalette.SunWarm);
            SetPrivateField(storm, "calmIntensity", 1.55f);
            SetPrivateField(storm, "stormIntensity", 0.55f);

            systemsRoot.AddComponent<GameplayHUD>();
            CreatePostProcessVolume(systemsRoot.transform);

            // 4. Player (No health, unlimited bag, Sv.1-50 Axe & Pickaxe, 1.65m close harvest range)
            var playerGo = CreateRealisticPlayer(new Vector3(0f, 0.8f, 0f), suitMat, trimMat, steelMat, brassMat, towerGlowMat, oakBarkMat, leatherBagMat, leatherDarkMat);
            var mainCam = Camera.main;
            if (mainCam != null)
            {
                mainCam.allowHDR = true;
                mainCam.fieldOfView = 44f;
                var urpCam = mainCam.GetComponent<UniversalAdditionalCameraData>() ?? mainCam.gameObject.AddComponent<UniversalAdditionalCameraData>();
                urpCam.renderPostProcessing = true;

                var rig = mainCam.gameObject.AddComponent<IsometricCameraRig>();
                rig.SetTarget(playerGo.transform);
                SetPrivateField(rig, "offset", new Vector3(-11.5f, 16.0f, -11.5f));
                mainCam.transform.position = playerGo.transform.position + new Vector3(-11.5f, 16.0f, -11.5f);
                mainCam.transform.LookAt(playerGo.transform.position + new Vector3(0f, 0.8f, 0f));
                SetPrivateField(playerGo.GetComponent<PlayerHarvester>(), "cameraRig", rig);
            }

            // 5. Ocean & 50-Biome Dynamic Tessellated Polygon Archipelago Generator
            var ocean = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ocean.name = "OceanSurface";
            Object.DestroyImmediate(ocean.GetComponent<Collider>());
            ocean.transform.position = new Vector3(0f, -1.6f, 0f);
            ocean.transform.localScale = new Vector3(36f, 1f, 36f);
            ocean.GetComponent<Renderer>().sharedMaterial = oceanMat;

            var genGo = new GameObject("_Archipelago50Biomes");
            var gen = genGo.AddComponent<ArchipelagoWorldGenerator>();
            SetPrivateField(gen, "groundTemplateMat", groundTemplate);
            SetPrivateField(gen, "cliffMat", cliffMat);
            SetPrivateField(gen, "barkTemplateMat", barkTemplate);
            SetPrivateField(gen, "foliageTemplateMat", foliageTemplate);
            SetPrivateField(gen, "stoneTemplateMat", stoneTemplate);
            SetPrivateField(gen, "padFrameMat", padFrameMat);
            SetPrivateField(gen, "padFillMat", padFillMat);
            SetPrivateField(gen, "steelMat", steelMat);
            SetPrivateField(gen, "brassMat", brassMat);
            SetPrivateField(gen, "towerGlowMat", towerGlowMat);
            SetPrivateField(gen, "oceanPlane", ocean.transform);

            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.Refresh();
            Debug.Log("[LittleStorm] 50-Biome Seamless Tessellated Archipelago ready at: " + ScenePath);
        }

        private static GameObject CreateRealisticPlayer(Vector3 pos, Material suit, Material trim, Material steel, Material brass, Material glow, Material wood, Material leatherBag, Material leatherDark)
        {
            var go = new GameObject("Player");
            go.transform.position = pos;

            var cc = go.AddComponent<CharacterController>();
            cc.height = 1.9f;
            cc.radius = 0.45f;
            cc.center = new Vector3(0f, 0.95f, 0f);

            var visual = new GameObject("Visual").transform;
            visual.SetParent(go.transform, false);

            CreatePart(PrimitiveType.Capsule, "Torso", visual, new Vector3(0f, 1.02f, 0f), new Vector3(0.56f, 0.46f, 0.42f), Vector3.zero, suit);
            CreatePart(PrimitiveType.Sphere, "Head", visual, new Vector3(0f, 1.62f, 0f), new Vector3(0.42f, 0.42f, 0.42f), Vector3.zero, trim);
            CreatePart(PrimitiveType.Cube, "Visor", visual, new Vector3(0f, 1.64f, 0.18f), new Vector3(0.32f, 0.14f, 0.12f), Vector3.zero, glow);

            // Brown leather adventurer backpack
            var bagRoot = new GameObject("BrownBackpack").transform;
            bagRoot.SetParent(visual, false);
            bagRoot.localPosition = new Vector3(0f, 1.06f, -0.31f);
            CreatePart(PrimitiveType.Cube, "BackpackBody", bagRoot, Vector3.zero, new Vector3(0.46f, 0.56f, 0.26f), Vector3.zero, leatherBag);
            CreatePart(PrimitiveType.Cube, "BackpackTopFlap", bagRoot, new Vector3(0f, 0.26f, -0.02f), new Vector3(0.48f, 0.14f, 0.30f), new Vector3(8f, 0f, 0f), leatherDark);
            CreatePart(PrimitiveType.Cube, "BackpackPocket", bagRoot, new Vector3(0f, -0.10f, -0.14f), new Vector3(0.36f, 0.24f, 0.10f), Vector3.zero, leatherDark);
            CreatePart(PrimitiveType.Cube, "BackpackBuckle", bagRoot, new Vector3(0f, 0.12f, -0.16f), new Vector3(0.10f, 0.10f, 0.05f), Vector3.zero, brass);
            CreatePart(PrimitiveType.Cube, "BackpackStrapL", bagRoot, new Vector3(-0.18f, 0.04f, 0.16f), new Vector3(0.08f, 0.48f, 0.12f), Vector3.zero, leatherDark);
            CreatePart(PrimitiveType.Cube, "BackpackStrapR", bagRoot, new Vector3(0.18f, 0.04f, 0.16f), new Vector3(0.08f, 0.48f, 0.12f), Vector3.zero, leatherDark);
            CreatePart(PrimitiveType.Capsule, "LegL", visual, new Vector3(-0.16f, 0.38f, 0f), new Vector3(0.18f, 0.38f, 0.18f), new Vector3(0f, 0f, 3f), trim);
            CreatePart(PrimitiveType.Capsule, "LegR", visual, new Vector3(0.16f, 0.38f, 0f), new Vector3(0.18f, 0.38f, 0.18f), new Vector3(0f, 0f, -3f), trim);
            CreatePart(PrimitiveType.Sphere, "ShoulderL", visual, new Vector3(-0.36f, 1.24f, 0f), new Vector3(0.24f, 0.24f, 0.24f), Vector3.zero, brass);
            CreatePart(PrimitiveType.Sphere, "ShoulderR", visual, new Vector3(0.36f, 1.24f, 0f), new Vector3(0.24f, 0.24f, 0.24f), Vector3.zero, brass);

            var toolPivot = new GameObject("ToolPivot").transform;
            toolPivot.SetParent(visual, false);
            toolPivot.localPosition = new Vector3(0.46f, 1.05f, 0.12f);
            toolPivot.localRotation = Quaternion.Euler(15f, 0f, -8f);

            var axeRoot = new GameObject("AxeVisual");
            axeRoot.transform.SetParent(toolPivot, false);
            var axeModels = BuildToolLevelModels(axeRoot.transform, "Assets/Models/Weapons/Axes", "Axe_Lv", out Renderer fallbackAxeHead, wood, steel, isPickaxe: false);

            var pickaxeRoot = new GameObject("PickaxeVisual");
            pickaxeRoot.transform.SetParent(toolPivot, false);
            var pickaxeModels = BuildToolLevelModels(pickaxeRoot.transform, "Assets/Models/Weapons/Pickaxes", "Pickaxe_Lv", out Renderer fallbackPickHead, wood, steel, isPickaxe: true);
            pickaxeRoot.SetActive(false);

            var stackAnchor = new GameObject("CarryStackAnchor").transform;
            stackAnchor.SetParent(go.transform, false);
            stackAnchor.localPosition = new Vector3(0f, 0.95f, -0.52f);

            go.AddComponent<PlayerStats>();
            go.AddComponent<PlayerInputAdapter>();
            go.AddComponent<PlayerController>();

            var inv = go.AddComponent<CarryInventory>();
            SetPrivateField(inv, "stackAnchor", stackAnchor);

            var toolSys = go.AddComponent<ToolUpgradeSystem>();
            if (axeModels != null && axeModels.Length > 0)
                SetPrivateField(toolSys, "axeLevelModels", axeModels);
            if (fallbackAxeHead != null)
                SetPrivateField(toolSys, "axeHeadRenderer", fallbackAxeHead);
            if (pickaxeModels != null && pickaxeModels.Length > 0)
                SetPrivateField(toolSys, "pickaxeLevelModels", pickaxeModels);
            if (fallbackPickHead != null)
                SetPrivateField(toolSys, "pickaxeHeadRenderer", fallbackPickHead);

            var harvester = go.AddComponent<PlayerHarvester>();
            SetPrivateField(harvester, "toolPivot", toolPivot);
            SetPrivateField(harvester, "axeVisual", axeRoot);
            SetPrivateField(harvester, "pickaxeVisual", pickaxeRoot);
            return go;
        }

        private static GameObject[] BuildToolLevelModels(Transform parent, string folderPath, string prefix, out Renderer fallbackHead, Material fallbackWood, Material fallbackSteel, bool isPickaxe)
        {
            fallbackHead = null;
            if (AssetDatabase.LoadAssetAtPath<GameObject>($"{folderPath}/{prefix}1.fbx") == null)
            {
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }
            var atlasMat = GetOrCreateAxeAtlasMaterial();
            var list = new List<GameObject>();

            for (int lv = 1; lv <= 11; lv++)
            {
                string fbxPath = $"{folderPath}/{prefix}{lv}.fbx";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
                if (prefab == null) continue;

                var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
                instance.name = $"{prefix}{lv}";
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;
                instance.transform.localScale = Vector3.one;

                if (atlasMat != null)
                {
                    foreach (var r in instance.GetComponentsInChildren<Renderer>(true))
                        r.sharedMaterial = atlasMat;
                }

                instance.SetActive(lv == 1);
                list.Add(instance);
            }

            if (list.Count > 0)
                return list.ToArray();

            if (!isPickaxe)
            {
                CreatePart(PrimitiveType.Cylinder, "AxeHandle", parent, new Vector3(0f, 0.42f, 0f), new Vector3(0.08f, 0.52f, 0.08f), Vector3.zero, fallbackWood);
                fallbackHead = CreatePart(PrimitiveType.Cube, "AxeBlade", parent, new Vector3(0f, 0.82f, 0.20f), new Vector3(0.08f, 0.34f, 0.46f), Vector3.zero, fallbackSteel).GetComponent<Renderer>();
            }
            else
            {
                CreatePart(PrimitiveType.Cylinder, "PickaxeHandle", parent, new Vector3(0f, 0.42f, 0f), new Vector3(0.08f, 0.52f, 0.08f), Vector3.zero, fallbackWood);
                fallbackHead = CreatePart(PrimitiveType.Cube, "PickaxeHead", parent, new Vector3(0f, 0.84f, 0.04f), new Vector3(0.10f, 0.14f, 0.72f), new Vector3(12f, 0f, 0f), fallbackSteel).GetComponent<Renderer>();
            }
            return null;
        }

        private static Material GetOrCreateAxeAtlasMaterial()
        {
            const string matPath = "Assets/_Project/Art/Materials/Mat_Axes_Mobile_Atlas.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/_Project/Art/Textures/Axe_Mobile_Atlas.png");
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Simple Lit") ?? Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (shader == null) return null;
                mat = new Material(shader) { name = "Mat_Axes_Mobile_Atlas", enableInstancing = true };
                mat.SetFloat("_Smoothness", 0.35f);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Light ConfigureRealisticLightingAndAtmosphere()
        {
            Light dirLight = Object.FindAnyObjectByType<Light>();
            if (dirLight != null)
            {
                dirLight.type = LightType.Directional;
                dirLight.color = ArtPalette.SunWarm;
                dirLight.intensity = 1.55f;
                dirLight.shadows = LightShadows.Soft;
                dirLight.shadowStrength = 0.72f;
                dirLight.transform.rotation = Quaternion.Euler(42f, -38f, 0f);
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = ArtPalette.SkyAmbient;
            RenderSettings.ambientEquatorColor = ArtPalette.EquatorAmbient;
            RenderSettings.ambientGroundColor = ArtPalette.GroundAmbient;

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = ArtPalette.HorizonFog;
            RenderSettings.fogDensity = 0.0085f;

            Shader skyShader = Shader.Find("Skybox/Procedural");
            if (skyShader != null)
            {
                string skyPath = $"{ArtRoot}/Materials/Mat_RealisticSky.mat";
                var skyMat = AssetDatabase.LoadAssetAtPath<Material>(skyPath);
                if (skyMat == null)
                {
                    skyMat = new Material(skyShader);
                    AssetDatabase.CreateAsset(skyMat, skyPath);
                }
                skyMat.SetFloat("_SunSize", 0.035f);
                skyMat.SetFloat("_AtmosphereThickness", 1.15f);
                skyMat.SetColor("_SkyTint", new Color(0.44f, 0.58f, 0.76f));
                skyMat.SetColor("_GroundColor", ArtPalette.DeepOcean);
                skyMat.SetFloat("_Exposure", 1.1f);
                EditorUtility.SetDirty(skyMat);
                RenderSettings.skybox = skyMat;
            }

            return dirLight;
        }

        private static void CreatePostProcessVolume(Transform parent)
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(VolumeProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, VolumeProfilePath);
            }

            if (!profile.TryGet(out Tonemapping tonemapping)) tonemapping = profile.Add<Tonemapping>(true);
            tonemapping.mode.Override(TonemappingMode.ACES);

            if (!profile.TryGet(out Bloom bloom)) bloom = profile.Add<Bloom>(true);
            bloom.threshold.Override(1.05f);
            bloom.intensity.Override(0.35f);
            bloom.scatter.Override(0.65f);

            if (!profile.TryGet(out Vignette vignette)) vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.22f);
            vignette.smoothness.Override(0.42f);

            if (!profile.TryGet(out ColorAdjustments colorAdj)) colorAdj = profile.Add<ColorAdjustments>(true);
            colorAdj.contrast.Override(10f);
            colorAdj.saturation.Override(8f);

            EditorUtility.SetDirty(profile);

            var volGo = new GameObject("GlobalPostProcessVolume");
            volGo.transform.SetParent(parent);
            var vol = volGo.AddComponent<Volume>();
            vol.isGlobal = true;
            vol.priority = 1f;
            vol.sharedProfile = profile;
        }

        private static GameObject CreatePart(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale, Vector3 localEuler, Material mat)
        {
            var part = GameObject.CreatePrimitive(type);
            part.name = name;
            Object.DestroyImmediate(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localScale = localScale;
            part.transform.localEulerAngles = localEuler;
            part.GetComponent<Renderer>().sharedMaterial = mat;
            return part;
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            field?.SetValue(target, value);
        }
    }
}
#endif
