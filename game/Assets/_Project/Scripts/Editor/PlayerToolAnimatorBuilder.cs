#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace LittleStorm.Editor
{
    public static class PlayerToolAnimatorBuilder
    {
        private const string FbxPath = "Assets/Models/Characters/Character_Tools.fbx";
        private const string ControllerPath = "Assets/_Project/Art/Animations/PlayerToolAnimator.controller";
        private const string CharMatPath = "Assets/_Project/Art/Materials/Mat_Character_01.mat";
        private const string PlayerPrefabPath = "Assets/_Project/Resources/Player_Character.prefab";

        [MenuItem("Tools/LittleStorm/Setup Character Tools Animator")]
        public static void SetupAll()
        {
            AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceUpdate);

            var importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (importer == null)
            {
                Debug.LogError("[PlayerToolAnimatorBuilder] Character_Tools.fbx not found at: " + FbxPath);
                return;
            }

            // 1. Configure Humanoid Rig & Clip Splitting + OnToolHit Animation Events
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.importAnimation = true;

            var defaultClips = importer.defaultClipAnimations;
            var configuredClips = new List<ModelImporterClipAnimation>();

            foreach (var clip in defaultClips)
            {
                string cleanName = NormalizeClipName(clip.name);
                clip.name = cleanName;
                clip.loopTime = (cleanName == "Idle_Tool" || cleanName == "Walk_Tool" || cleanName == "Idle_Pickaxe_Ready");

                if (cleanName == "Chop_Axe")
                {
                    clip.events = new[]
                    {
                        new AnimationEvent { functionName = "OnToolHit", time = 0.53f }
                    };
                }
                else if (cleanName == "Mine_Pickaxe_Heavy")
                {
                    clip.events = new[]
                    {
                        new AnimationEvent { functionName = "OnToolHit", time = 0.515f }
                    };
                }
                else
                {
                    clip.events = new AnimationEvent[0];
                }

                configuredClips.Add(clip);
            }

            if (configuredClips.Count > 0)
                importer.clipAnimations = configuredClips.ToArray();

            importer.SaveAndReimport();

            // 2. Load the 4 AnimationClips from the imported FBX
            var allClips = AssetDatabase.LoadAllAssetsAtPath(FbxPath)
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__"))
                .ToDictionary(c => c.name, c => c);

            allClips.TryGetValue("Idle_Tool", out var idleClip);
            allClips.TryGetValue("Walk_Tool", out var walkClip);
            allClips.TryGetValue("Chop_Axe", out var chopClip);
            allClips.TryGetValue("Mine_Pickaxe_Heavy", out var mineHeavyClip);
            allClips.TryGetValue("Idle_Pickaxe_Ready", out var idlePickClip);

            // 3. Create/Rebuild PlayerToolAnimator.controller
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) != null)
                AssetDatabase.DeleteAsset(ControllerPath);

            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter("IsWalking", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter("TriggerAxe", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("TriggerPickaxe", AnimatorControllerParameterType.Trigger);

            var sm = controller.layers[0].stateMachine;
            var idleState = sm.AddState("Idle_Tool", new Vector3(260, 40, 0));
            idleState.motion = idleClip;
            sm.defaultState = idleState;

            var walkState = sm.AddState("Walk_Tool", new Vector3(520, 40, 0));
            walkState.motion = walkClip;

            var chopState = sm.AddState("Chop_Axe", new Vector3(260, 170, 0));
            chopState.motion = chopClip;
            chopState.speed = 1.6f;

            var mineState = sm.AddState("Mine_Pickaxe_Heavy", new Vector3(520, 170, 0));
            mineState.motion = mineHeavyClip;
            mineState.speed = 1.65f;

            var idlePickState = sm.AddState("Idle_Pickaxe_Ready", new Vector3(260, 260, 0));
            idlePickState.motion = idlePickClip;

            // Idle <-> Walk
            var toWalk = idleState.AddTransition(walkState);
            toWalk.AddCondition(AnimatorConditionMode.If, 0f, "IsWalking");
            toWalk.hasExitTime = false;
            toWalk.duration = 0.10f;

            var toIdle = walkState.AddTransition(idleState);
            toIdle.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsWalking");
            toIdle.hasExitTime = false;
            toIdle.duration = 0.12f;

            // AnyState -> Chop_Axe / Mine_Pickaxe
            var toChop = sm.AddAnyStateTransition(chopState);
            toChop.AddCondition(AnimatorConditionMode.If, 0f, "TriggerAxe");
            toChop.hasExitTime = false;
            toChop.duration = 0.06f;

            var chopExit = chopState.AddTransition(idleState);
            chopExit.hasExitTime = true;
            chopExit.exitTime = 0.90f;
            chopExit.duration = 0.08f;

            var toMine = sm.AddAnyStateTransition(mineState);
            toMine.AddCondition(AnimatorConditionMode.If, 0f, "TriggerPickaxe");
            toMine.hasExitTime = false;
            toMine.duration = 0.06f;

            var mineExit = mineState.AddTransition(idleState);
            mineExit.hasExitTime = true;
            mineExit.exitTime = 0.90f;
            mineExit.duration = 0.08f;

            EditorUtility.SetDirty(controller);

            // 4. Rebuild Player_Character.prefab from Character_Tools.fbx with Mat_Character_01 & PlayerToolAnimator
            var modelPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            var charMat = AssetDatabase.LoadAssetAtPath<Material>(CharMatPath);
            if (modelPrefab != null)
            {
                var temp = (GameObject)PrefabUtility.InstantiatePrefab(modelPrefab);
                temp.name = "Player_Character";
                if (charMat != null)
                {
                    foreach (var r in temp.GetComponentsInChildren<Renderer>(true))
                        r.sharedMaterial = charMat;
                }
                var anim = temp.GetComponent<Animator>() ?? temp.AddComponent<Animator>();
                anim.runtimeAnimatorController = controller;
                anim.applyRootMotion = false;

                PrefabUtility.SaveAsPrefabAsset(temp, PlayerPrefabPath);
                Object.DestroyImmediate(temp);
            }

            AssetDatabase.SaveAssets();
            Debug.Log($"[PlayerToolAnimatorBuilder] Ready! Clips={string.Join(", ", allClips.Keys)} | Controller={ControllerPath}");
        }

        private static string NormalizeClipName(string raw)
        {
            if (raw.Contains("Idle_Pickaxe_Ready")) return "Idle_Pickaxe_Ready";
            if (raw.Contains("Mine_Pickaxe_Heavy")) return "Mine_Pickaxe_Heavy";
            if (raw.Contains("Mine_Pickaxe_Combo")) return "Mine_Pickaxe_Combo";
            if (raw.Contains("Idle_Tool")) return "Idle_Tool";
            if (raw.Contains("Chop_Axe")) return "Chop_Axe";
            if (raw.Contains("Walk_Tool")) return "Walk_Tool";
            int pipe = raw.LastIndexOf('|');
            return pipe >= 0 ? raw.Substring(pipe + 1) : raw;
        }
    }
}
#endif
