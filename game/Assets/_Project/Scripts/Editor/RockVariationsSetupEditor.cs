using System.Collections.Generic;
using LittleStorm.Data;
using LittleStorm.Resources;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace LittleStorm.EditorTools
{
    public static class RockVariationsSetupEditor
    {
        private static readonly string[] VarNames = { "Rock_Var01", "Rock_Var02", "Rock_Var03" };

        [MenuItem("Tools/Rocks/Build 3x4 Rock Prefabs And Update Scene")]
        public static void BuildAndIntegrateRocks()
        {
            // 1. Delete temporary root import GameObjects from the scene
            for (int v = 0; v < VarNames.Length; v++)
            {
                for (int s = 0; s < 4; s++)
                {
                    var tempObj = GameObject.Find($"{VarNames[v]}_Stage{s}");
                    if (tempObj != null) Object.DestroyImmediate(tempObj);
                }
            }

            // Clean up earlier prototype folders if present
            for (int i = 1; i <= 4; i++)
            {
                string oldDir = $"Assets/ExternalModels/LowPoly_Rock_Var0{i}";
                if (AssetDatabase.IsValidFolder(oldDir))
                {
                    AssetDatabase.DeleteAsset(oldDir);
                }
            }

            // 2. Create clean plain low-poly URP stone material (minimal/no heavy texture)
            Material plainRockMat = EnsurePlainRockMaterial();

            // 3. Load all 12 imported meshes and build 3 production 4-stage prefabs in Assets/_Project/Resources/
            var varPrefabs = new GameObject[VarNames.Length];
            var varMeshes = new Mesh[VarNames.Length][];

            for (int v = 0; v < VarNames.Length; v++)
            {
                string varName = VarNames[v];
                varMeshes[v] = new Mesh[4];

                for (int s = 0; s < 4; s++)
                {
                    string fbxPath = $"Assets/ExternalModels/{varName}_Stage{s}/{varName}_Stage{s}.fbx";
                    Mesh mesh = LoadFirstMeshFromAsset(fbxPath);
                    if (mesh == null)
                    {
                        string prefabPath = $"Assets/ExternalModels/{varName}_Stage{s}/{varName}_Stage{s}.prefab";
                        var pf = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                        if (pf != null)
                        {
                            var mf = pf.GetComponentInChildren<MeshFilter>(true);
                            if (mf != null) mesh = mf.sharedMesh;
                        }
                    }

                    if (mesh == null)
                    {
                        Debug.LogError($"[RockSetup] Could not load mesh for {varName}_Stage{s}!");
                        return;
                    }
                    varMeshes[v][s] = mesh;
                }

                // Build clean prefab
                var tempRoot = new GameObject(varName);
                var meshFilter = tempRoot.AddComponent<MeshFilter>();
                meshFilter.sharedMesh = varMeshes[v][0];

                var meshRenderer = tempRoot.AddComponent<MeshRenderer>();
                meshRenderer.sharedMaterial = plainRockMat;
                meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                meshRenderer.receiveShadows = true;

                var stages = tempRoot.AddComponent<RockDestructionStages>();
                stages.InitializeStages(varMeshes[v], meshFilter);

                string targetPrefabPath = $"Assets/_Project/Resources/{varName}.prefab";
                var savedPrefab = PrefabUtility.SaveAsPrefabAsset(tempRoot, targetPrefabPath);
                Object.DestroyImmediate(tempRoot);

                varPrefabs[v] = savedPrefab;
                Debug.Log($"[RockSetup] Built 4-stage prefab: {targetPrefabPath}");
            }

            // 4. Upgrade ALL existing Stone_* ResourceNodes in the open scene!
            int upgradedCount = 0;
            var allNodes = Object.FindObjectsByType<ResourceNode>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (var node in allNodes)
            {
                if (node == null) continue;
                bool isStone = node.RequiredTool == HarvestToolType.Pickaxe || node.gameObject.name.StartsWith("Stone_");
                if (!isStone) continue;

                // Keep existing biome material if it's a non-default colored biome rock
                Material preservedMat = null;
                var existingMr = node.GetComponentInChildren<MeshRenderer>(true);
                if (existingMr != null && existingMr.sharedMaterial != null)
                {
                    string matName = existingMr.sharedMaterial.name;
                    bool isPlainDefault = matName.Contains("LowPoly_Rock_Mat") || matName.Contains("Mat_Rock_01") || matName.Contains("Mat_Limestone") || matName.Contains("Mat_LowPolyRock_Plain");
                    if (!isPlainDefault)
                    {
                        preservedMat = existingMr.sharedMaterial;
                    }
                }

                Transform visual = node.transform.Find("Visual");
                if (visual == null)
                {
                    visual = new GameObject("Visual").transform;
                    visual.SetParent(node.transform, false);
                }

                // Remove old rock visual children
                for (int c = visual.childCount - 1; c >= 0; c--)
                {
                    Object.DestroyImmediate(visual.GetChild(c).gameObject);
                }

                // Deterministically pick one of the 3 variations
                Vector3 p = node.transform.position;
                int varIdx = Mathf.Abs(Mathf.RoundToInt(p.x * 13f + p.z * 29f + upgradedCount * 3)) % varPrefabs.Length;
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(varPrefabs[varIdx], visual);
                instance.name = VarNames[varIdx];
                instance.transform.localPosition = Vector3.zero;
                instance.transform.localRotation = Quaternion.identity;
                instance.transform.localScale = Vector3.one;

                // Clamp Visual scale cleanly near player height (0.88 - 1.02, never exceeding 1.90m player!)
                float clampedScale = Mathf.Clamp(visual.localScale.x, 0.88f, 1.02f);
                visual.localScale = Vector3.one * clampedScale;

                if (preservedMat != null)
                {
                    var newMr = instance.GetComponentInChildren<MeshRenderer>(true);
                    if (newMr != null) newMr.sharedMaterial = preservedMat;
                }

                // Ensure node has at least 4 hits so all 4 stages play out clearly!
                var so = new SerializedObject(node);
                var hitsProp = so.FindProperty("maxHits");
                if (hitsProp != null && hitsProp.floatValue < 4f)
                {
                    hitsProp.floatValue = 4f;
                }
                var visProp = so.FindProperty("visualRoot");
                if (visProp != null) visProp.objectReferenceValue = visual;
                so.ApplyModifiedPropertiesWithoutUndo();

                // Update collider cleanly
                var sc = node.GetComponent<SphereCollider>();
                if (sc != null)
                {
                    sc.center = new Vector3(0f, 0.78f, 0f);
                    sc.radius = 1.05f;
                }

                upgradedCount++;
            }

            // 5. Place a clean 3-rock playable showcase cluster near the Player for immediate inspection & testing!
            PlacePlayableShowcaseNearPlayer(varPrefabs, plainRockMat);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
            EditorSceneManager.SaveOpenScenes();

            Debug.Log($"[RockSetup] COMPLETE! Built 3x4 rock prefabs, upgraded {upgradedCount} scene stones, and saved scene.");
        }

        private static void PlacePlayableShowcaseNearPlayer(GameObject[] varPrefabs, Material plainRockMat)
        {
            var oldGroup = GameObject.Find("NewRocks_ShowcaseCluster");
            if (oldGroup != null) Object.DestroyImmediate(oldGroup);

            var player = GameObject.Find("Player");
            if (player == null) return;

            var group = new GameObject("NewRocks_ShowcaseCluster");
            Vector3 pPos = player.transform.position;

            // 3 distinct variations placed neatly ~3.4m to 5.5m away from the Player on the grass
            Vector3[] offsets =
            {
                new Vector3( 2.8f, 0f,  1.6f),
                new Vector3( 4.6f, 0f, -0.4f),
                new Vector3( 2.4f, 0f, -2.5f)
            };
            float[] yaws = { 18f, -32f, 45f };

            for (int i = 0; i < 3; i++)
            {
                var root = new GameObject($"Stone_Kireçtaşı_Var0{i + 1}");
                root.transform.SetParent(group.transform, false);
                root.transform.position = new Vector3(pPos.x + offsets[i].x, pPos.y, pPos.z + offsets[i].z);
                root.transform.rotation = Quaternion.Euler(0f, yaws[i], 0f);

                var col = root.AddComponent<SphereCollider>();
                col.center = new Vector3(0f, 0.78f, 0f);
                col.radius = 1.05f;

                var visual = new GameObject("Visual").transform;
                visual.SetParent(root.transform, false);
                visual.localScale = Vector3.one;

                var inst = (GameObject)PrefabUtility.InstantiatePrefab(varPrefabs[i], visual);
                inst.name = VarNames[i];
                inst.transform.localPosition = Vector3.zero;
                inst.transform.localRotation = Quaternion.identity;
                inst.transform.localScale = Vector3.one;

                var mr = inst.GetComponentInChildren<MeshRenderer>(true);
                if (mr != null) mr.sharedMaterial = plainRockMat;

                var node = root.AddComponent<ResourceNode>();
                node.ConfigureDynamic(
                    resId: "stone_limestone",
                    displayName: "Kireçtaşı",
                    tool: HarvestToolType.Pickaxe,
                    color: new Color(0.56f, 0.59f, 0.63f, 1f),
                    minToolLevel: 1,
                    hits: 4f,
                    perHit: 1,
                    breakBonus: 2,
                    respawnTime: 8f,
                    visual: visual
                );
            }
        }

        private static Material EnsurePlainRockMaterial()
        {
            const string matPath = "Assets/_Project/Art/Materials/Mat_LowPolyRock_Plain.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                             ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                             ?? Shader.Find("Standard");
                mat = new Material(shader) { name = "Mat_LowPolyRock_Plain" };
                AssetDatabase.CreateAsset(mat, matPath);
            }

            // Clean plain stylized slate-stone color, matte finish, zero heavy texture
            Color stoneCol = new Color(0.52f, 0.54f, 0.58f, 1f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", stoneCol);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", stoneCol);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.08f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static Mesh LoadFirstMeshFromAsset(string assetPath)
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            if (assets == null) return null;
            foreach (var obj in assets)
            {
                if (obj is Mesh m) return m;
            }
            return null;
        }
    }
}
