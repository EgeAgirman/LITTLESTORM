using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace LittleStorm.EditorTools
{
    public static class CharacterRigAndToolDiagnostic
    {
        [MenuItem("Tools/LittleStorm/Diagnose Rig And Tools")]
        public static void Diagnose()
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== ANIMATION CURVE BASELINE ===");

            var clips = AssetDatabase.LoadAllAssetsAtPath("Assets/Models/Characters/Character_Tools.fbx")
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__"))
                .ToArray();

            foreach (var clip in clips)
            {
                if (clip.name != "Idle_Tool" && clip.name != "Chop_Axe" && clip.name != "Mine_Pickaxe_Heavy") continue;
                sb.AppendLine($"--- CLIP '{clip.name}' len={clip.length:F3}s ---");
                var bindings = AnimationUtility.GetCurveBindings(clip);
                foreach (var b in bindings)
                {
                    if (b.propertyName.Contains("RootT") || b.propertyName.Contains("Spine") || b.propertyName.Contains("Chest") ||
                        b.propertyName.Contains("Right Arm") || b.propertyName.Contains("Right Forearm") || b.propertyName.Contains("Right Hand") || b.propertyName.Contains("Right Upper Leg"))
                    {
                        var curve = AnimationUtility.GetEditorCurve(clip, b);
                        if (curve != null && curve.length > 0)
                        {
                            float v0 = curve.Evaluate(0f);
                            float vm = curve.Evaluate(clip.length * 0.5f);
                            float v1 = curve.Evaluate(clip.length);
                            sb.AppendLine($"  {b.propertyName}: t0={v0:F2} tMid={vm:F2} tEnd={v1:F2}");
                        }
                    }
                }
            }

            Debug.Log(sb.ToString());
        }
    }
}
