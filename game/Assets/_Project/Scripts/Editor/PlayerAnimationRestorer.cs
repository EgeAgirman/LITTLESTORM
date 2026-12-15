#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace LittleStorm.EditorTools
{
    /// <summary>
    /// Integrates the newly modeled, sculpted-hand, Blender-rigged Lumberjack_V2_Rigged.fbx
    /// with its 7 direct Generic-rig AnimationClips (zero Humanoid retargeting distortion!),
    /// builds Mat_Lumberjack_V2.mat, rebuilds PlayerToolAnimator.controller, and updates Player_Character.prefab.
    /// </summary>
    public static class PlayerAnimationRestorer
    {
        private const string FbxPath = "Assets/ExternalModels/Lumberjack_V2_Rigged/Lumberjack_V2_Rigged.fbx";
        private const string TexPath = "Assets/ExternalModels/Lumberjack_V2_Rigged/Lumberjack_V2_Rigged_albedo.png";
        private const string MatPath = "Assets/_Project/Art/Materials/Mat_Lumberjack_V2.mat";
        private const string ControllerPath = "Assets/_Project/Art/Animations/PlayerToolAnimator.controller";
        private const string PlayerPrefabPath = "Assets/_Project/Resources/Player_Character.prefab";

        [MenuItem("Tools/LittleStorm/Restore All Player Animations")]
        public static void RestoreAllAnimations()
        {
            // Clean temporary scene object spawned by ImportExternalModel
            var tempSceneObj = GameObject.Find("Lumberjack_V2_Rigged");
            if (tempSceneObj != null) Object.DestroyImmediate(tempSceneObj);

            // 1. Configure FBX importer as clean Generic Rig with exact 7 clips & OnToolHit events!
            var importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[PlayerAnimationRestorer] Lumberjack_V2_Rigged.fbx not found at: " + FbxPath);
                return;
            }

            importer.animationType = ModelImporterAnimationType.Generic;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = true;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;

            var defaultClips = importer.defaultClipAnimations;
            var configuredClips = new List<ModelImporterClipAnimation>();

            foreach (var clip in defaultClips)
            {
                string cleanName = NormalizeClipName(clip.name);
                clip.name = cleanName;
                clip.loopTime = (cleanName == "Idle_Tool" || cleanName == "Walk_Tool" || cleanName == "Dash");

                if (cleanName == "Chop_Axe")
                    clip.events = new[] { new AnimationEvent { functionName = "OnToolHit", time = 0.50f } };
                else if (cleanName == "Mine_Pickaxe")
                    clip.events = new[] { new AnimationEvent { functionName = "OnToolHit", time = 0.53f } };
                else if (cleanName == "Attack_Combat")
                    clip.events = new[] { new AnimationEvent { functionName = "OnToolHit", time = 0.50f } };
                else if (cleanName == "Break_Smash")
                    clip.events = new[] { new AnimationEvent { functionName = "OnToolHit", time = 0.50f } };
                else
                    clip.events = new AnimationEvent[0];

                configuredClips.Add(clip);
            }

            if (configuredClips.Count > 0)
                importer.clipAnimations = configuredClips.ToArray();

            importer.SaveAndReimport();

            // 2. Load all 7 baked clips from the FBX
            var allClips = AssetDatabase.LoadAllAssetsAtPath(FbxPath)
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__"))
                .ToDictionary(c => c.name, c => c);

            allClips.TryGetValue("Idle_Tool",     out var idleClip);
            allClips.TryGetValue("Walk_Tool",     out var walkClip);
            allClips.TryGetValue("Dash",          out var dashClip);
            allClips.TryGetValue("Chop_Axe",      out var chopClip);
            allClips.TryGetValue("Mine_Pickaxe",  out var mineClip);
            allClips.TryGetValue("Attack_Combat", out var combatClip);
            allClips.TryGetValue("Break_Smash",   out var breakClip);

            Debug.Log($"[PlayerAnimationRestorer] Loaded FBX clips ({allClips.Count}): {string.Join(", ", allClips.Keys)}");

            // 3. Configure crisp URP material with our Lumberjack_Atlas texture
            Material charMat = EnsureCharacterMaterial();

            // 4. Rebuild PlayerToolAnimator.controller
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) != null)
                AssetDatabase.DeleteAsset(ControllerPath);

            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter("IsWalking",      AnimatorControllerParameterType.Bool);
            controller.AddParameter("IsDashing",      AnimatorControllerParameterType.Bool);
            controller.AddParameter("Speed",          AnimatorControllerParameterType.Float);
            controller.AddParameter("TriggerAxe",     AnimatorControllerParameterType.Trigger);
            controller.AddParameter("TriggerPickaxe", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("TriggerCombat",  AnimatorControllerParameterType.Trigger);
            controller.AddParameter("TriggerBreak",   AnimatorControllerParameterType.Trigger);

            var sm = controller.layers[0].stateMachine;
            var idleState   = sm.AddState("Idle_Tool",     new Vector3(260,  40, 0)); idleState.motion   = idleClip;
            var walkState   = sm.AddState("Walk_Tool",     new Vector3(540,  40, 0)); walkState.motion   = walkClip;
            var dashState   = sm.AddState("Dash",          new Vector3(400, -70, 0)); dashState.motion   = dashClip;
            var chopState   = sm.AddState("Chop_Axe",      new Vector3(140, 200, 0)); chopState.motion   = chopClip;
            var mineState   = sm.AddState("Mine_Pickaxe",  new Vector3(340, 200, 0)); mineState.motion   = mineClip;
            var combatState = sm.AddState("Attack_Combat", new Vector3(540, 200, 0)); combatState.motion = combatClip;
            var breakState  = sm.AddState("Break_Smash",   new Vector3(740, 200, 0)); breakState.motion  = breakClip;

            sm.defaultState = idleState;

            var tIdleToWalk = idleState.AddTransition(walkState);
            tIdleToWalk.AddCondition(AnimatorConditionMode.If, 0f, "IsWalking");
            tIdleToWalk.hasExitTime = false;
            tIdleToWalk.duration = 0.08f;

            var tWalkToIdle = walkState.AddTransition(idleState);
            tWalkToIdle.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsWalking");
            tWalkToIdle.hasExitTime = false;
            tWalkToIdle.duration = 0.10f;

            var tToDash = sm.AddAnyStateTransition(dashState);
            tToDash.AddCondition(AnimatorConditionMode.If, 0f, "IsDashing");
            tToDash.hasExitTime = false;
            tToDash.canTransitionToSelf = false;
            tToDash.duration = 0.05f;

            var tDashToWalk = dashState.AddTransition(walkState);
            tDashToWalk.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsDashing");
            tDashToWalk.AddCondition(AnimatorConditionMode.If, 0f, "IsWalking");
            tDashToWalk.hasExitTime = false;
            tDashToWalk.duration = 0.08f;

            var tDashToIdle = dashState.AddTransition(idleState);
            tDashToIdle.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsDashing");
            tDashToIdle.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsWalking");
            tDashToIdle.hasExitTime = false;
            tDashToIdle.duration = 0.10f;

            WireActionState(sm, chopState,   "TriggerAxe",     idleState, walkState);
            WireActionState(sm, mineState,   "TriggerPickaxe", idleState, walkState);
            WireActionState(sm, combatState, "TriggerCombat",  idleState, walkState);
            WireActionState(sm, breakState,  "TriggerBreak",   idleState, walkState);

            EditorUtility.SetDirty(controller);

            // 5. Rebuild Player_Character.prefab from Lumberjack_V2_Rigged.fbx (native 1.90m scale!)
            var modelAsset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (modelAsset != null)
            {
                var temp = (GameObject)PrefabUtility.InstantiatePrefab(modelAsset);
                temp.name = "Player_Character";
                temp.transform.localPosition = Vector3.zero;
                temp.transform.localRotation = Quaternion.identity;
                temp.transform.localScale = Vector3.one;

                if (charMat != null)
                {
                    foreach (var r in temp.GetComponentsInChildren<Renderer>(true))
                        r.sharedMaterial = charMat;
                }

                var anim = temp.GetComponent<Animator>() ?? temp.AddComponent<Animator>();
                anim.runtimeAnimatorController = controller;
                anim.applyRootMotion = false;
                anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                // Log exact WeaponSocket_R world axes at rest for 100% deterministic hand alignment!
                foreach (Transform t in temp.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "WeaponSocket_R")
                    {
                        Debug.Log($"[PlayerAnimationRestorer] WeaponSocket_R world pos={t.position:F3} right={t.right:F3} up={t.up:F3} fwd={t.forward:F3} lossyScale={t.lossyScale:F3}");
                        break;
                    }
                }

                PrefabUtility.SaveAsPrefabAsset(temp, PlayerPrefabPath);
                Object.DestroyImmediate(temp);
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[PlayerAnimationRestorer] COMPLETE! Lumberjack V2 + 7 Generic animations wired into Player_Character.prefab!");
        }

        private static Material EnsureCharacterMaterial()
        {
            // Find imported atlas texture in ExternalModels/Lumberjack_V2_Rigged
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath);
            if (tex == null)
            {
                string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { "Assets/ExternalModels/Lumberjack_V2_Rigged" });
                if (guids.Length > 0)
                    tex = AssetDatabase.LoadAssetAtPath<Texture2D>(AssetDatabase.GUIDToAssetPath(guids[0]));
            }

            if (tex != null)
            {
                string tPath = AssetDatabase.GetAssetPath(tex);
                var ti = AssetImporter.GetAtPath(tPath) as TextureImporter;
                if (ti != null)
                {
                    ti.filterMode = FilterMode.Point;
                    ti.textureCompression = TextureImporterCompression.Uncompressed;
                    ti.mipmapEnabled = false;
                    ti.SaveAndReimport();
                }
            }

            var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
            if (mat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                             ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                             ?? Shader.Find("Standard");
                mat = new Material(shader) { name = "Mat_Lumberjack_V2" };
                AssetDatabase.CreateAsset(mat, MatPath);
            }

            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                mat.mainTexture = tex;
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.12f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static string NormalizeClipName(string raw)
        {
            if (raw.Contains("Idle_Tool"))     return "Idle_Tool";
            if (raw.Contains("Walk_Tool"))     return "Walk_Tool";
            if (raw.Contains("Dash"))          return "Dash";
            if (raw.Contains("Chop_Axe"))      return "Chop_Axe";
            if (raw.Contains("Mine_Pickaxe"))  return "Mine_Pickaxe";
            if (raw.Contains("Attack_Combat")) return "Attack_Combat";
            if (raw.Contains("Break_Smash"))   return "Break_Smash";
            int pipe = raw.LastIndexOf('|');
            return pipe >= 0 ? raw.Substring(pipe + 1) : raw;
        }

        private static void WireActionState(AnimatorStateMachine sm, AnimatorState state, string triggerParam, AnimatorState idleState, AnimatorState walkState)
        {
            var entry = sm.AddAnyStateTransition(state);
            entry.AddCondition(AnimatorConditionMode.If, 0f, triggerParam);
            entry.hasExitTime = false;
            entry.canTransitionToSelf = true;
            entry.duration = 0.05f;

            var exitWalk = state.AddTransition(walkState);
            exitWalk.AddCondition(AnimatorConditionMode.If, 0f, "IsWalking");
            exitWalk.hasExitTime = true;
            exitWalk.exitTime = 0.86f;
            exitWalk.duration = 0.08f;

            var exitIdle = state.AddTransition(idleState);
            exitIdle.hasExitTime = true;
            exitIdle.exitTime = 0.92f;
            exitIdle.duration = 0.08f;
        }
    }
}
#endif
