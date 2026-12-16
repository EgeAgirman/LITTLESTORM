using System.Collections.Generic;
using LittleStorm.Data;
using LittleStorm.Resources;
using LittleStorm.World;
using UnityEngine;

namespace LittleStorm.Player
{
    /// <summary>
    /// Detects objects genuinely larger/taller than the player (trees, blacksmith, towers, big structures)
    /// that stand between the isometric camera and the player, and applies a refined, smooth
    /// depth-prepass alpha translucency via URP_StylizedOcclusionCutout.
    /// Restores the original opaque URP materials once the player walks out from behind the obstacle.
    /// </summary>
    public class CameraOcclusionFadeController : MonoBehaviour
    {
        [Header("Detection")]
        [SerializeField] private Transform target;
        [SerializeField] private float playerHeightThreshold = 1.55f;
        [SerializeField] private float sightlineProbeRadius = 0.72f;
        [SerializeField] private float maxOcclusionDistance = 4.6f;
        [SerializeField] private float maxPlayerToObstacleDistance = 3.5f;
        [SerializeField] private float canopyProximityRadius = 2.4f;

        [Header("Animation Feel")]
        [SerializeField] private float fadeInSpeed = 6.0f;
        [SerializeField] private float fadeOutSpeed = 5.0f;

        private struct TrackedRenderer
        {
            public float Fade;
            public Material[] OriginalMaterials;
        }

        private Shader occlusionShader;
        private readonly Dictionary<Material, Material> upgradedMaterials = new();
        private readonly Dictionary<Material, Material> originalByUpgraded = new();
        private readonly Dictionary<Renderer, TrackedRenderer> activeFades = new();
        private readonly HashSet<Renderer> hitThisFrame = new();
        private readonly HashSet<Transform> evaluatedRoots = new();
        private readonly List<Renderer> keysBuffer = new(64);
        private readonly Collider[] overlapBuffer = new Collider[64];
        private MaterialPropertyBlock sharedMpb;

        private static readonly int OcclusionPlayerPosId = Shader.PropertyToID("_OcclusionPlayerPos");
        private static readonly int OcclusionCamPosId    = Shader.PropertyToID("_OcclusionCamPos");
        private static readonly int OcclusionFadeId      = Shader.PropertyToID("_OcclusionFade");
        private static readonly int BaseMapId            = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorId          = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId              = Shader.PropertyToID("_Color");
        private static readonly int SmoothnessId         = Shader.PropertyToID("_Smoothness");
        private static readonly int MetallicId           = Shader.PropertyToID("_Metallic");

        public void SetTarget(Transform newTarget) => target = newTarget;

        private void Awake()
        {
            occlusionShader = Shader.Find("LittleStorm/URP_StylizedOcclusionCutout");
            sharedMpb = new MaterialPropertyBlock();
        }

        private void LateUpdate()
        {
            if (target == null)
            {
                var pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) target = pc.transform;
                if (target == null) return;
            }

            if (occlusionShader == null)
            {
                occlusionShader = Shader.Find("LittleStorm/URP_StylizedOcclusionCutout");
                if (occlusionShader == null) return;
            }

            Vector3 camPos = transform.position;
            Vector3 playerPos = target.position + Vector3.up * 1.05f;

            Shader.SetGlobalVector(OcclusionCamPosId, new Vector4(camPos.x, camPos.y, camPos.z, 1f));
            Shader.SetGlobalVector(OcclusionPlayerPosId, new Vector4(playerPos.x, playerPos.y, playerPos.z, 1f));

            Vector3 camToPlayer = playerPos - camPos;
            float distToPlayer = camToPlayer.magnitude;
            if (distToPlayer < 0.25f) return;
            Vector3 rayDir = camToPlayer / distToPlayer;

            hitThisFrame.Clear();
            evaluatedRoots.Clear();

            // 1. Check ONLY objects closely behind the player along the camera->player sightline
            //    Use QueryTriggerInteraction.Collide so structures with trigger interaction zones (e.g. ToolShop/Market) also fade!
            Vector3 probeEnd = playerPos - rayDir * 0.85f;
            Vector3 probeStart = playerPos - rayDir * Mathf.Min(distToPlayer - 0.5f, maxOcclusionDistance);

            int colCount = Physics.OverlapCapsuleNonAlloc(
                probeStart, probeEnd, sightlineProbeRadius, overlapBuffer, ~0, QueryTriggerInteraction.Collide);
            ProcessColliders(colCount, camPos, rayDir, distToPlayer);

            // Tight forward-only sphere right on the camera side of the player to catch nearby overhanging canopies
            Vector3 cameraSideCenter = playerPos - rayDir * 1.4f;
            int nearCount = Physics.OverlapSphereNonAlloc(
                cameraSideCenter, canopyProximityRadius, overlapBuffer, ~0, QueryTriggerInteraction.Collide);
            ProcessColliders(nearCount, camPos, rayDir, distToPlayer);

            // 2. Smoothly animate _OcclusionFade and restore original opaque materials when fade reaches 0
            keysBuffer.Clear();
            foreach (var kv in activeFades) keysBuffer.Add(kv.Key);

            float dt = Time.deltaTime;
            for (int i = 0; i < keysBuffer.Count; i++)
            {
                Renderer r = keysBuffer[i];
                if (r == null)
                {
                    activeFades.Remove(r);
                    continue;
                }

                TrackedRenderer state = activeFades[r];
                bool occluded = r.enabled && r.gameObject.activeInHierarchy && hitThisFrame.Contains(r);
                float next = occluded
                    ? Mathf.MoveTowards(state.Fade, 1f, dt * fadeInSpeed)
                    : Mathf.MoveTowards(state.Fade, 0f, dt * fadeOutSpeed);

                if ((!r.enabled || !r.gameObject.activeInHierarchy) || (next <= 0.001f && !occluded))
                {
                    r.SetPropertyBlock(null);
                    if (state.OriginalMaterials != null)
                        r.sharedMaterials = state.OriginalMaterials;
                    activeFades.Remove(r);
                }
                else
                {
                    // Smooth Hermite S-curve for gentle, refined fade-in and fade-out
                    float eased = next * next * (3f - 2f * next);
                    ApplyFade(r, eased);
                    state.Fade = next;
                    activeFades[r] = state;
                }
            }
        }

        private void ProcessColliders(int count, Vector3 camPos, Vector3 rayDir, float distToPlayer)
        {
            for (int i = 0; i < count; i++)
            {
                Collider col = overlapBuffer[i];
                if (col == null) continue;

                Transform root = ResolvePropRoot(col.transform);
                if (root == null || root == target || root.IsChildOf(target)) continue;
                if (IsIgnoredGroundOrFog(root.name)) continue;
                if (IsRockOrMineral(root)) continue;
                if (!evaluatedRoots.Add(root)) continue;

                var renderers = root.GetComponentsInChildren<MeshRenderer>(false);
                if (renderers == null || renderers.Length == 0) continue;

                Bounds totalBounds = default;
                bool hasBounds = false;
                for (int rIdx = 0; rIdx < renderers.Length; rIdx++)
                {
                    MeshRenderer mr = renderers[rIdx];
                    if (mr == null || !mr.enabled) continue;
                    if (IsIgnoredGroundOrFog(mr.gameObject.name)) continue;

                    if (!hasBounds)
                    {
                        totalBounds = mr.bounds;
                        hasBounds = true;
                    }
                    else
                    {
                        totalBounds.Encapsulate(mr.bounds);
                    }
                }
                if (!hasBounds) continue;

                bool isTree = IsTreeRoot(root);

                // Objects tall enough to obscure the character (trees, towers, tall landmarks)
                float minH = isTree ? 1.15f : playerHeightThreshold;
                bool tallEnough = totalBounds.size.y >= minH &&
                                  totalBounds.max.y >= target.position.y + (isTree ? 1.05f : 1.35f);
                if (!tallEnough) continue;

                // Only fade objects when the player is actually close behind them (never from far away)
                Vector3 closestPt = totalBounds.ClosestPoint(target.position);
                Vector3 flatDelta = closestPt - target.position;
                flatDelta.y = 0f;
                if (flatDelta.magnitude > (isTree ? maxPlayerToObstacleDistance + 0.8f : maxPlayerToObstacleDistance)) continue;

                // Strictly ignore objects whose base/center is behind the player relative to the camera!
                // (Prevents fading when the player stands IN FRONT of a tree or market)
                float rootDepth = Vector3.Dot(root.position - camPos, rayDir);
                float centerDepth = Vector3.Dot(totalBounds.center - camPos, rayDir);
                if (Mathf.Min(rootDepth, centerDepth) >= distToPlayer - 0.35f) continue;

                if (!BoundsBlockSightline(totalBounds, camPos, rayDir, distToPlayer, isTree ? 0.34f : 0.18f)) continue;

                for (int rIdx = 0; rIdx < renderers.Length; rIdx++)
                {
                    MeshRenderer mr = renderers[rIdx];
                    if (mr == null || !mr.enabled) continue;
                    if (IsIgnoredGroundOrFog(mr.gameObject.name)) continue;

                    if (EnsureOcclusionMaterial(mr))
                    {
                        hitThisFrame.Add(mr);
                    }
                }
            }
        }

        /// <summary>
        /// Walks up from a child collider (e.g., StoneBase inside LightTower or counter inside ToolShop)
        /// to the logical prop root right under the parcel container, so the whole structure fades as one unit.
        /// </summary>
        private static Transform ResolvePropRoot(Transform t)
        {
            Transform cur = t;
            while (cur.parent != null)
            {
                string parentName = cur.parent.name;
                if (parentName.StartsWith("Biyom") ||
                    parentName.StartsWith("_Archipelago") ||
                    parentName.StartsWith("Parcel") ||
                    parentName.StartsWith("_Systems"))
                {
                    return cur;
                }
                cur = cur.parent;
            }
            return cur;
        }

        private static bool IsTreeRoot(Transform root)
        {
            if (root == null) return false;
            if (root.name.StartsWith("Tree_")) return true;
            if (root.TryGetComponent<ResourceNode>(out var node) && node.RequiredTool == HarvestToolType.Axe)
                return true;
            return false;
        }

        private static bool BoundsBlockSightline(Bounds b, Vector3 camPos, Vector3 rayDir, float distToPlayer, float expandAmount = 0.18f)
        {
            Bounds expanded = b;
            expanded.Expand(expandAmount);

            Ray ray = new Ray(camPos, rayDir);
            if (!expanded.IntersectRay(ray, out float hitDist))
            {
                return false;
            }

            return hitDist > 0.35f && hitDist < distToPlayer - 0.45f;
        }

        private static bool IsRockOrMineral(Transform root)
        {
            if (root == null) return false;
            // Trees in EVERY biome (including Crystal/Stone/Mineral named woods) must ALWAYS fade!
            if (IsTreeRoot(root)) return false;

            if (root.TryGetComponent<ToolShopStation>(out _)) return true;
            if (root.GetComponentInChildren<ToolShopStation>(true) != null) return true;
            if (root.TryGetComponent<RockDestructionStages>(out _)) return true;
            if (root.TryGetComponent<ResourceNode>(out var node) && node.RequiredTool == HarvestToolType.Pickaxe)
                return true;
            if (root.GetComponentInChildren<RockDestructionStages>(true) != null) return true;

            string n = root.name;
            return n.Contains("Rock") || n.Contains("Stone") || n.Contains("Boulder") ||
                   n.Contains("Ore") || n.Contains("Crystal") || n.Contains("Mineral") ||
                   n.Contains("Pebble") || n.Contains("Cliff") || n.Contains("ToolShop") ||
                   n.Contains("Shop") || n.Contains("Market") || n.Contains("Blacksmith") ||
                   n.Contains("Pyramid") || n.Contains("Volcano") || n.Contains("LavaPond") ||
                   n.Contains("AcidLake") || n.Contains("SwampPond") || n.Contains("LagoonPool") || n.Contains("Temple") || n.Contains("Pagoda") ||
                   n.Contains("MasterStatue") || n.Contains("Observatory") || n.Contains("SwampHut") || n.Contains("NordicCabin") || n.Contains("SunkenShip") || n.Contains("Windmill") || n.Contains("TownHall");
        }

        private static bool IsIgnoredGroundOrFog(string objName)
        {
            if (string.IsNullOrEmpty(objName)) return true;
            return objName.Contains("Ground") || objName.Contains("Water") || objName.Contains("Ocean") ||
                   objName.Contains("Parcel") || objName.Contains("Terrain") || objName.Contains("Fog") ||
                   objName.Contains("Cloud") || objName.Contains("Pad") || objName.Contains("Bridge") ||
                   objName.Contains("Barrier") || objName.Contains("Phantom") || objName.Contains("Unlock_") ||
                   objName.Contains("EnergyZone");
        }

        private bool EnsureOcclusionMaterial(MeshRenderer mr)
        {
            if (activeFades.ContainsKey(mr))
                return true;

            var origMats = mr.sharedMaterials;
            if (origMats == null || origMats.Length == 0) return false;

            var trueOrigMats = new Material[origMats.Length];
            var swappedMats = new Material[origMats.Length];
            bool anyUpgraded = false;

            for (int i = 0; i < origMats.Length; i++)
            {
                Material src = origMats[i];
                trueOrigMats[i] = src;
                swappedMats[i] = src;
                if (src == null) continue;

                // Never accidentally store an occlusion material as the original material!
                if (src.shader == occlusionShader)
                {
                    if (originalByUpgraded.TryGetValue(src, out Material realOrig) && realOrig != null)
                        trueOrigMats[i] = realOrig;
                    anyUpgraded = true;
                    continue;
                }

                // Custom leaf shaders (Autumn Maple, Sakura, Crystal Foliage) natively support _OcclusionFade via MPB!
                if (src.HasProperty(OcclusionFadeId))
                {
                    swappedMats[i] = src;
                    anyUpgraded = true;
                    continue;
                }

                // Skip already-transparent VFX / UI / glass materials and custom procedural shaders without _BaseColor
                if (src.renderQueue >= 2900) continue;
                if (!src.HasProperty(BaseColorId) && !src.HasProperty(ColorId)) continue;

                if (!upgradedMaterials.TryGetValue(src, out Material upgraded) || upgraded == null)
                {
                    upgraded = new Material(occlusionShader)
                    {
                        name = src.name + "_SmoothOcclusion"
                    };

                    if (src.HasProperty(BaseMapId))
                    {
                        upgraded.SetTexture(BaseMapId, src.GetTexture(BaseMapId));
                        upgraded.SetTextureScale(BaseMapId, src.GetTextureScale(BaseMapId));
                        upgraded.SetTextureOffset(BaseMapId, src.GetTextureOffset(BaseMapId));
                    }
                    else if (src.mainTexture != null)
                    {
                        upgraded.SetTexture(BaseMapId, src.mainTexture);
                    }

                    if (src.HasProperty(BaseColorId))
                        upgraded.SetColor(BaseColorId, src.GetColor(BaseColorId));
                    else if (src.HasProperty(ColorId))
                        upgraded.SetColor(BaseColorId, src.GetColor(ColorId));

                    if (src.HasProperty(SmoothnessId))
                        upgraded.SetFloat(SmoothnessId, src.GetFloat(SmoothnessId));
                    if (src.HasProperty(MetallicId))
                        upgraded.SetFloat(MetallicId, src.GetFloat(MetallicId));

                    upgradedMaterials[src] = upgraded;
                    originalByUpgraded[upgraded] = src;
                }

                swappedMats[i] = upgraded;
                anyUpgraded = true;
            }

            if (!anyUpgraded) return false;

            activeFades[mr] = new TrackedRenderer
            {
                Fade = 0f,
                OriginalMaterials = trueOrigMats
            };
            mr.sharedMaterials = swappedMats;
            ApplyFade(mr, 0f);
            return true;
        }

        private void ApplyFade(Renderer r, float fadeValue)
        {
            if (r == null) return;
            if (sharedMpb == null) sharedMpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(sharedMpb);
            sharedMpb.SetFloat(OcclusionFadeId, fadeValue);
            r.SetPropertyBlock(sharedMpb);
        }
    }
}
