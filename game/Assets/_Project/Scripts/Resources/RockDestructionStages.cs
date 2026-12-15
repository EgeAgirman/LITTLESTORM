using System.Collections;
using UnityEngine;

namespace LittleStorm.Resources
{
    /// <summary>
    /// Swaps a rock ResourceNode through 4 sculpted destruction stages as it is mined:
    /// Stage 0 (Full) -> Stage 1 (Chipped) -> Stage 2 (Cracked) -> Stage 3 (Rubble Stump).
    /// Plays a tactile stage-crunch pop animation and triggers stone fracture particle bursts.
    /// </summary>
    public class RockDestructionStages : MonoBehaviour
    {
        [Tooltip("4 progressive rock meshes: [0]=Full, [1]=Chipped, [2]=Cracked, [3]=Rubble")]
        [SerializeField] private Mesh[] stageMeshes = new Mesh[4];

        [SerializeField] private MeshFilter targetMeshFilter;
        [SerializeField] private float transitionPopDuration = 0.16f;

        private int currentStageIndex;
        private Vector3 baseLocalScale = Vector3.one;
        private bool hasCachedBaseScale;
        private Coroutine popCoroutine;

        public int CurrentStageIndex => currentStageIndex;
        public int StageCount => stageMeshes != null ? stageMeshes.Length : 0;

        private void Awake()
        {
            ResolveReferences();
            ApplyStageMesh(0);
        }

        private void ResolveReferences()
        {
            if (targetMeshFilter == null)
            {
                targetMeshFilter = GetComponent<MeshFilter>();
                if (targetMeshFilter == null)
                    targetMeshFilter = GetComponentInChildren<MeshFilter>(true);
            }

            if (!hasCachedBaseScale && targetMeshFilter != null)
            {
                baseLocalScale = targetMeshFilter.transform.localScale;
                hasCachedBaseScale = true;
            }
        }

        public void InitializeStages(Mesh[] meshes, MeshFilter meshFilter = null)
        {
            stageMeshes = meshes;
            if (meshFilter != null)
            {
                targetMeshFilter = meshFilter;
                baseLocalScale = targetMeshFilter.transform.localScale;
                hasCachedBaseScale = true;
            }
            ResolveReferences();
            ResetToFull();
        }

        public void ResetToFull()
        {
            ResolveReferences();
            if (popCoroutine != null)
            {
                StopCoroutine(popCoroutine);
                popCoroutine = null;
            }

            currentStageIndex = 0;
            ApplyStageMesh(0);
            if (targetMeshFilter != null && hasCachedBaseScale)
            {
                targetMeshFilter.transform.localScale = baseLocalScale;
            }
        }

        /// <summary>
        /// Updates the rock mesh stage based on normalized remaining health [0..1].
        /// Returns true if a stage transition occurred.
        /// </summary>
        public bool UpdateStageByHealthRatio(float normalizedHealth, Vector3 effectOrigin, Color stoneColor)
        {
            ResolveReferences();
            if (stageMeshes == null || stageMeshes.Length < 2) return false;

            int desiredStage = ComputeStageIndex(normalizedHealth, stageMeshes.Length);
            if (desiredStage <= currentStageIndex) return false;

            currentStageIndex = desiredStage;
            ApplyStageMesh(currentStageIndex);

            // Spawn juicy rock-fracture VFX (3D chunks + sparks + dust cloud) on every break stage!
            HarvestParticlePool.PlayStoneStageBreak(effectOrigin, stoneColor, currentStageIndex);

            if (isActiveAndEnabled && targetMeshFilter != null)
            {
                if (popCoroutine != null) StopCoroutine(popCoroutine);
                popCoroutine = StartCoroutine(StagePopRoutine());
            }

            return true;
        }

        private static int ComputeStageIndex(float hpRatio, int totalStages)
        {
            float clamped = Mathf.Clamp01(hpRatio);
            if (totalStages == 4)
            {
                if (clamped > 0.75f) return 0;
                if (clamped > 0.50f) return 1;
                if (clamped > 0.25f) return 2;
                return 3;
            }

            int idx = Mathf.FloorToInt((1f - clamped) * totalStages);
            return Mathf.Clamp(idx, 0, totalStages - 1);
        }

        private void ApplyStageMesh(int index)
        {
            if (targetMeshFilter == null || stageMeshes == null || stageMeshes.Length == 0) return;
            int safeIndex = Mathf.Clamp(index, 0, stageMeshes.Length - 1);
            if (stageMeshes[safeIndex] != null)
            {
                targetMeshFilter.sharedMesh = stageMeshes[safeIndex];
            }
        }

        private IEnumerator StagePopRoutine()
        {
            Transform tr = targetMeshFilter.transform;
            Vector3 squash = new Vector3(baseLocalScale.x * 1.14f, baseLocalScale.y * 0.84f, baseLocalScale.z * 1.14f);
            float half = Mathf.Max(0.03f, transitionPopDuration * 0.5f);

            float t = 0f;
            while (t < half)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / half);
                tr.localScale = Vector3.Lerp(baseLocalScale, squash, k);
                yield return null;
            }

            t = 0f;
            while (t < half)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / half);
                float easeOut = 1f - (1f - k) * (1f - k);
                tr.localScale = Vector3.Lerp(squash, baseLocalScale, easeOut);
                yield return null;
            }

            tr.localScale = baseLocalScale;
            popCoroutine = null;
        }
    }
}
