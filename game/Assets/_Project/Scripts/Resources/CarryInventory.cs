using System;
using System.Collections.Generic;
using LittleStorm.Core;
using LittleStorm.Data;
using UnityEngine;

namespace LittleStorm.Resources
{
    /// <summary>
    /// Unlimited carry inventory supporting both legacy ResourceType enums and 50-biome string IDs.
    /// </summary>
    public class CarryInventory : MonoBehaviour, ISaveable
    {
        [Header("Visual Stack (Purely Cosmetic)")]
        [SerializeField] private Transform stackAnchor;
        [SerializeField] private bool showCarriedStackVisuals = true;
        [SerializeField] private int maxVisibleStackBlocks = 8;
        [SerializeField] private int resourcesPerVisiblePiece = 4;

        private readonly Dictionary<string, int> countsById = new();
        private readonly Dictionary<string, Color> colorById = new();
        private readonly List<GameObject> spawnedStackVisuals = new();
        private Material sharedWoodBarkMat;
        private Material sharedWoodCutMat;
        private Material sharedBasketMat;
        private Material sharedStoneLightMat;
        private Material sharedStoneDarkMat;
        private Material sharedLeatherMat;
        private Material sharedBrassMat;
        private Vector3 anchorBaseLocalPos;
        private float pickupPopTimer;

        private void Awake()
        {
            showCarriedStackVisuals = true;
            maxVisibleStackBlocks = 8;
            resourcesPerVisiblePiece = 4;
            EnsureStackAnchor();
            if (stackAnchor != null)
            {
                stackAnchor.gameObject.SetActive(true);
                anchorBaseLocalPos = new Vector3(0f, 0.86f, -0.26f);
                stackAnchor.localPosition = anchorBaseLocalPos;
                stackAnchor.localRotation = Quaternion.Euler(4f, 0f, 0f);
            }
        }

        private void LateUpdate()
        {
            if (stackAnchor == null || spawnedStackVisuals.Count == 0) return;

            if (pickupPopTimer > 0f)
                pickupPopTimer = Mathf.Max(0f, pickupPopTimer - Time.deltaTime * 5f);

            // Subtle, organic backpack sway & pop when collecting items
            float bob = Mathf.Sin(Time.time * 5.5f) * 0.012f;
            float sway = Mathf.Sin(Time.time * 3.8f) * 1.8f;
            stackAnchor.localPosition = anchorBaseLocalPos + new Vector3(0f, bob, 0f);
            stackAnchor.localRotation = Quaternion.Euler(6f, 0f, sway);

            float popScale = 1f + Mathf.Sin(pickupPopTimer * Mathf.PI) * 0.14f;
            stackAnchor.localScale = Vector3.one * popScale;
        }

        private void EnsureStackAnchor()
        {
            if (stackAnchor != null) return;
            Transform existing = transform.Find("CarryStackAnchor");
            if (existing != null)
            {
                stackAnchor = existing;
                return;
            }
            var anchorGo = new GameObject("CarryStackAnchor");
            anchorGo.transform.SetParent(transform, false);
            anchorBaseLocalPos = new Vector3(0f, 0.94f, -0.23f);
            anchorGo.transform.localPosition = anchorBaseLocalPos;
            anchorGo.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);
            stackAnchor = anchorGo.transform;
        }

        private static Material CreateLitMat(Shader shader, string matName, Color col, float smoothness)
        {
            var m = new Material(shader) { name = matName };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", col);
            if (m.HasProperty("_Color")) m.SetColor("_Color", col);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0f);
            return m;
        }

        private void EnsureStackMaterials()
        {
            if (sharedWoodBarkMat != null && sharedStoneLightMat != null) return;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit")
                      ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                      ?? Shader.Find("Standard");

            sharedWoodBarkMat   = CreateLitMat(lit, "Carry_WoodBark",   new Color(0.46f, 0.26f, 0.11f, 1f), 0.12f);
            sharedWoodCutMat    = CreateLitMat(lit, "Carry_WoodCut",    new Color(0.88f, 0.70f, 0.44f, 1f), 0.14f);
            sharedBasketMat     = CreateLitMat(lit, "Carry_Basket",     new Color(0.62f, 0.40f, 0.19f, 1f), 0.15f);
            sharedStoneLightMat = CreateLitMat(lit, "Carry_StoneLight", new Color(0.64f, 0.67f, 0.70f, 1f), 0.20f);
            sharedStoneDarkMat  = CreateLitMat(lit, "Carry_StoneDark",  new Color(0.45f, 0.48f, 0.52f, 1f), 0.16f);
            sharedLeatherMat    = CreateLitMat(lit, "Carry_Leather",    new Color(0.28f, 0.15f, 0.08f, 1f), 0.24f);
            sharedBrassMat      = CreateLitMat(lit, "Carry_Brass",      new Color(0.92f, 0.74f, 0.28f, 1f), 0.55f);
        }

        public int CurrentLoad { get; private set; }
        public bool IsFull => false; // Unlimited carry

        public event Action<string, int> OnInventoryChanged;

        public void SetCatalog(ResourceDefinition[] definitions)
        {
            if (definitions == null) return;
            for (int i = 0; i < definitions.Length; i++)
            {
                if (definitions[i] != null)
                {
                    colorById[definitions[i].type.ToString()] = definitions[i].accentColor;
                }
            }
        }

        public int GetCount(ResourceType type) => GetCountById(type.ToString());
        public int TryAdd(ResourceType type, int amount) => TryAddById(type.ToString(), amount, Color.gray);
        public bool TryConsume(ResourceType type, int amount) => TryConsumeById(type.ToString(), amount);

        public int GetCountById(string id)
        {
            if (string.IsNullOrEmpty(id)) return 0;
            return countsById.TryGetValue(id, out int value) ? value : 0;
        }

        public int TryAddById(string id, int amount, Color visualColor)
        {
            if (string.IsNullOrEmpty(id) || amount <= 0) return 0;

            countsById[id] = GetCountById(id) + amount;
            colorById[id] = visualColor;
            CurrentLoad += amount;
            pickupPopTimer = 1f;
            RebuildVisualStack();
            OnInventoryChanged?.Invoke(id, countsById[id]);
            LittleStorm.Progression.RunicAltarManager.NotifyResourceGathered(amount);
            return amount;
        }

        public bool TryConsumeById(string id, int amount)
        {
            if (amount <= 0) return true;
            if (string.IsNullOrEmpty(id)) return false;

            int current = GetCountById(id);
            if (current < amount) return false;

            countsById[id] = current - amount;
            CurrentLoad = Mathf.Max(0, CurrentLoad - amount);
            RebuildVisualStack();
            OnInventoryChanged?.Invoke(id, countsById[id]);
            return true;
        }

        public void SetCountById(string id, int amount, Color visualColor)
        {
            if (string.IsNullOrEmpty(id)) return;
            int clamped = Mathf.Max(0, amount);
            int previous = GetCountById(id);
            countsById[id] = clamped;
            colorById[id] = visualColor;
            CurrentLoad = Mathf.Max(0, CurrentLoad + (clamped - previous));
            RebuildVisualStack();
            OnInventoryChanged?.Invoke(id, clamped);
        }

        public void ClearAll()
        {
            countsById.Clear();
            CurrentLoad = 0;
            RebuildVisualStack();
            OnInventoryChanged?.Invoke(string.Empty, 0);
        }

        private static bool IsWoodResourceId(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            string lower = id.ToLowerInvariant();
            return lower.Contains("wood") || lower.Contains("log") || lower.Contains("odun") || lower.Contains("timber") || lower.Contains("tree");
        }

        private void RebuildVisualStack()
        {
            EnsureStackAnchor();
            if (stackAnchor == null) return;

            for (int i = 0; i < spawnedStackVisuals.Count; i++)
            {
                if (spawnedStackVisuals[i] != null) Destroy(spawnedStackVisuals[i]);
            }
            spawnedStackVisuals.Clear();

            if (!showCarriedStackVisuals) return;

            // Aggregate all biomes' resources into ONLY two universal visual categories: Brown Wood & Gray Stone
            int totalWood = 0;
            int totalStone = 0;
            foreach (var kvp in countsById)
            {
                if (kvp.Value <= 0) continue;
                if (IsWoodResourceId(kvp.Key)) totalWood += kvp.Value;
                else totalStone += kvp.Value;
            }

            int totalItems = totalWood + totalStone;
            if (totalItems <= 0) return;

            EnsureStackMaterials();

            int step = Mathf.Max(1, resourcesPerVisiblePiece);
            int cap = Mathf.Clamp(maxVisibleStackBlocks, 4, 8);
            int totalPieces = Mathf.Clamp(Mathf.CeilToInt(totalItems / (float)step), 1, cap);

            int woodPieces;
            int stonePieces;
            if (totalWood > 0 && totalStone > 0 && totalPieces >= 2)
            {
                woodPieces = Mathf.Clamp(Mathf.RoundToInt(totalPieces * (totalWood / (float)totalItems)), 1, totalPieces - 1);
                stonePieces = totalPieces - woodPieces;
            }
            else if (totalWood > 0)
            {
                woodPieces = totalPieces;
                stonePieces = 0;
            }
            else
            {
                woodPieces = 0;
                stonePieces = totalPieces;
            }

            // 1. Neat, compact stack of Brown Cut Wood Logs (bark + creamy cut ends, NO bag/basket!)
            Vector3[] logSlots =
            {
                new Vector3(0f, 0.00f,  0.00f),
                new Vector3(0f, 0.00f, -0.11f),
                new Vector3(0f, 0.095f, -0.055f),
                new Vector3(0f, 0.19f,  0.00f),
                new Vector3(0f, 0.19f, -0.11f),
                new Vector3(0f, 0.285f, -0.055f),
                new Vector3(0f, 0.38f, -0.01f),
                new Vector3(0f, 0.38f, -0.10f),
            };

            float highestLogY = 0f;
            for (int i = 0; i < woodPieces && i < logSlots.Length; i++)
            {
                Vector3 pos = logSlots[i];
                highestLogY = Mathf.Max(highestLogY, pos.y + 0.075f);
                float yaw = (i % 2 == 0) ? 4f : -4f;
                SpawnVisualPart(PrimitiveType.Cylinder, $"CarryLogBark_{i}", pos, new Vector3(0.105f, 0.22f, 0.105f), new Vector3(0f, yaw, 90f), sharedWoodBarkMat);
                SpawnVisualPart(PrimitiveType.Cylinder, $"CarryLogCore_{i}", pos, new Vector3(0.076f, 0.226f, 0.076f), new Vector3(0f, yaw, 90f), sharedWoodCutMat);
            }

            // 2. Sculpted rounded Gray Stones balanced cleanly on top of the logs (or directly behind the back if only stones)
            float stoneBaseY = woodPieces > 0 ? highestLogY + 0.025f : 0.04f;
            Vector3[] stoneOffsets =
            {
                new Vector3(-0.09f, 0.00f, -0.04f),
                new Vector3( 0.09f, 0.01f, -0.05f),
                new Vector3( 0.00f, 0.02f, -0.12f),
                new Vector3(-0.05f, 0.095f, -0.06f),
                new Vector3( 0.06f, 0.105f, -0.06f),
                new Vector3( 0.00f, 0.175f, -0.07f),
                new Vector3(-0.07f, 0.185f, -0.03f),
                new Vector3( 0.07f, 0.195f, -0.09f),
            };

            for (int i = 0; i < stonePieces && i < stoneOffsets.Length; i++)
            {
                Vector3 pos = new Vector3(stoneOffsets[i].x, stoneBaseY + stoneOffsets[i].y, stoneOffsets[i].z);
                Material sMat = (i % 2 == 0) ? sharedStoneLightMat : sharedStoneDarkMat;
                Vector3 rot = new Vector3(14f * (i % 3 - 1), 28f * i, 10f * (i % 2 == 0 ? 1 : -1));
                Vector3 scale = (i % 2 == 0)
                    ? new Vector3(0.18f, 0.115f, 0.15f)
                    : new Vector3(0.15f, 0.105f, 0.17f);

                SpawnVisualPart(PrimitiveType.Sphere, $"CarryStone_{i}", pos, scale, rot, sMat);
            }
        }

        private void SpawnVisualPart(PrimitiveType type, string partName, Vector3 localPos, Vector3 localScale, Vector3 localEuler, Material mat)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            part.name = partName;
            if (part.TryGetComponent<Collider>(out var c)) Destroy(c);
            if (part.TryGetComponent<Renderer>(out var r)) r.sharedMaterial = mat;
            part.transform.SetParent(stackAnchor, false);
            part.transform.localPosition = localPos;
            part.transform.localRotation = Quaternion.Euler(localEuler);
            part.transform.localScale = localScale;
            spawnedStackVisuals.Add(part);
        }

        public void CaptureState(GameSaveData data)
        {
            if (data == null) return;
            data.dynamicResources.Clear();
            foreach (var kvp in countsById)
            {
                if (kvp.Value > 0)
                {
                    data.dynamicResources.Add(new StringResourceAmountEntry
                    {
                        resourceId = kvp.Key,
                        amount = kvp.Value
                    });
                }
            }
        }

        public void RestoreState(GameSaveData data)
        {
            if (data == null || data.dynamicResources == null) return;
            countsById.Clear();
            int total = 0;
            for (int i = 0; i < data.dynamicResources.Count; i++)
            {
                var entry = data.dynamicResources[i];
                if (!string.IsNullOrEmpty(entry.resourceId) && entry.amount > 0)
                {
                    countsById[entry.resourceId] = entry.amount;
                    total += entry.amount;
                }
            }
            CurrentLoad = total;
            RebuildVisualStack();
            OnInventoryChanged?.Invoke(string.Empty, CurrentLoad);
        }
    }
}
