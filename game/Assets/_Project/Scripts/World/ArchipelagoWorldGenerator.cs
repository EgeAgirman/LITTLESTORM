using System.Collections.Generic;
using LittleStorm.Combat;
using LittleStorm.Core;
using LittleStorm.Data;
using LittleStorm.Progression;
using LittleStorm.Resources;
using UnityEngine;
using UnityEngine.Rendering;

namespace LittleStorm.World
{
    /// <summary>
    /// Dynamically streams up to 50 distinct biomes (8 tessellated polygon parcels each = 400 parcels)
    /// locked edge-to-edge on an axial hex mosaic with deterministic vertex jitter,
    /// zero gaps, zero overlaps, exact topological edge barriers, and biome-scaled resources.
    /// </summary>
    public class ArchipelagoWorldGenerator : MonoBehaviour, ISaveable
    {
        public const float HexRadius = 10.5f;
        private const float MaxVertexJitter = 1.55f;
        private const float TopHeight = 1.4f;
        private const float CliffHeight = 2.6f;
        public const int ParcelsPerBiome = 8;

        // Sparse terrace plateaus: groups of 2-3 biomes share the same elevation so stairs stay rare & meaningful
        private static readonly float[] BiomeTerracePattern =
        {
            0.00f, 0.00f, 0.62f, 0.62f, 0.62f, 1.18f, 1.18f, 0.62f, 0.62f, 0.00f
        };

        private static float GetParcelElevation(int biomeIndex, int parcelInBiome)
        {
            if (biomeIndex <= 0 && parcelInBiome == 0) return 0f;

            int act = Mathf.Max(0, biomeIndex) / 10;
            int inAct = Mathf.Max(0, biomeIndex) % 10;
            float biomeBase = biomeIndex <= 0 ? 0f : (act * 0.42f + BiomeTerracePattern[inAct]);

            // Keep most parcels flat; only Parcel 7 (Biome Core sanctuary) and occasional scenic overlook rise up
            float localOffset = 0f;
            if (parcelInBiome == ParcelsPerBiome - 1)
            {
                localOffset = 0.68f;
            }
            else if (parcelInBiome == 5 && (biomeIndex % 3 == 1))
            {
                localOffset = 0.52f;
            }

            return biomeBase + localOffset;
        }

        private class PlannedParcel
        {
            public int OrderIndex;
            public int BiomeIndex;
            public int ParcelInBiome;
            public Vector2Int Coord;
            public int ParentOrderIndex;
            public int ParentEdgeIndex;
            public bool UsesBridgeFromParent;
            public Transform SpawnedRoot;
            public Vector3[] WorldCorners;
        }

        [Header("Tessellation Settings")]
        [SerializeField] private int worldSeed = 1337;

        [Header("PBR Template Materials")]
        [SerializeField] private Material groundTemplateMat;
        [SerializeField] private Material cliffMat;
        [SerializeField] private Material barkTemplateMat;
        [SerializeField] private Material foliageTemplateMat;
        [SerializeField] private Material stoneTemplateMat;
        [SerializeField] private Material padFrameMat;
        [SerializeField] private Material padFillMat;
        [SerializeField] private Material steelMat;
        [SerializeField] private Material brassMat;
        [SerializeField] private Material towerGlowMat;
        [SerializeField] private Transform oceanPlane;

        private readonly List<PlannedParcel> parcelPlan = new();
        private readonly Dictionary<Vector2Int, PlannedParcel> spawnedByCoord = new();
        private readonly Dictionary<int, (Material ground, Material bark, Material foliage, Material stone)> biomeMaterials = new();
        private Material shopWoodMat;
        private Material shopCanopyMat;
        private Material npcTunicMat;
        private Material npcSkinMat;
        private ToolUpgradeSystem toolUpgrades;
        private BiomeDistanceCuller distanceCuller;
        private Transform playerTransform;
        private int highestSpawnedOrderIndex = -1;
        private GameObject activeUnlockPadGo;
        private Transform hubParcelRoot;
        private ParcelFogOfWarController fogOfWar;
        private readonly HashSet<int> spawnedHubMasterIndices = new();
        private readonly Dictionary<int, Material> biomeFlowerMaterials = new();
        private readonly Dictionary<string, GameObject> biomePropPrefabCache = new();
        private Material biomePropsAtlasMat;
        private Material dangerMat;

        public int UnlockedParcelCount => highestSpawnedOrderIndex + 1;
        public int HighestSpawnedBiomeIndex => highestSpawnedOrderIndex >= 0 && highestSpawnedOrderIndex < parcelPlan.Count
            ? parcelPlan[highestSpawnedOrderIndex].BiomeIndex
            : 0;

        public Transform ActiveUnlockPadTransform => activeUnlockPadGo != null ? activeUnlockPadGo.transform : null;

        public int GetBiomeIndexAtPosition(Vector3 worldPos)
        {
            int bestBiome = 0;
            float bestSqrDist = float.MaxValue;
            foreach (var kvp in spawnedByCoord)
            {
                PlannedParcel p = kvp.Value;
                if (p.SpawnedRoot == null) continue;
                Vector3 d = p.SpawnedRoot.position - worldPos;
                d.y = 0f;
                float sqr = d.sqrMagnitude;
                if (sqr < bestSqrDist)
                {
                    bestSqrDist = sqr;
                    bestBiome = p.BiomeIndex;
                }
            }
            return bestBiome;
        }

        private void Start()
        {
            toolUpgrades = FindAnyObjectByType<ToolUpgradeSystem>();
            var pc = FindAnyObjectByType<LittleStorm.Player.PlayerController>();
            if (pc != null) playerTransform = pc.transform;

            if (FindAnyObjectByType<BiomeStoryManager>() == null)
                gameObject.AddComponent<BiomeStoryManager>();
            if (FindAnyObjectByType<BiomeAnomalyController>() == null)
                gameObject.AddComponent<BiomeAnomalyController>();
            if (FindAnyObjectByType<AtmosphereBackdropController>() == null)
                gameObject.AddComponent<AtmosphereBackdropController>();
            if (FindAnyObjectByType<BiomeAtmosphereFX>() == null)
                gameObject.AddComponent<BiomeAtmosphereFX>();
            fogOfWar = FindAnyObjectByType<ParcelFogOfWarController>() ?? gameObject.AddComponent<ParcelFogOfWarController>();

            if (oceanPlane != null)
            {
                oceanPlane.gameObject.SetActive(false);
            }

            BuildRegionClusterPlan();

            // Spawn Biome 0, Parcel 0 at the center of the starting region
            if (parcelPlan.Count > 0)
            {
                SpawnParcel(0);
            }

            if (BiomeStoryManager.Instance != null)
            {
                BiomeStoryManager.Instance.OnMasterRescued += HandleMasterRescued;
                for (int i = 0; i < BiomeStoryData.TotalMasters; i++)
                {
                    if (BiomeStoryManager.Instance.IsMasterRescued(i))
                    {
                        SpawnHubMasterNpc(BiomeStoryData.GetMaster(i));
                    }
                }
            }
        }

        private void OnDestroy()
        {
            if (BiomeStoryManager.Instance != null)
            {
                BiomeStoryManager.Instance.OnMasterRescued -= HandleMasterRescued;
            }
        }

        private void HandleMasterRescued(MasterNpcSpec master)
        {
            SpawnHubMasterNpc(master);
        }

        private void LateUpdate()
        {
            // Ocean replaced by AtmosphereBackdropController (world-anchored clouds & cosmic void)
        }

        private void BuildRegionClusterPlan()
        {
            parcelPlan.Clear();
            int totalBiomes = BiomeCatalog.TotalBiomes;
            int totalParcels = totalBiomes * ParcelsPerBiome;

            var placedIndexByCoord = new Dictionary<Vector2Int, int>(totalParcels);
            var prevBiomeCoords = new List<Vector2Int>(ParcelsPerBiome);
            var currentBiomeCoords = new List<Vector2Int>(ParcelsPerBiome);
            var rng = new System.Random(worldSeed * 31 + 17);

            Vector3 prevBiomeCentroid = Vector3.zero;
            int orderIndex = 0;

            for (int b = 0; b < totalBiomes; b++)
            {
                currentBiomeCoords.Clear();

                // 1. Choose Entry Parcel (ParcelInBiome = 0) for this biome island
                Vector2Int seedCoord;
                int seedParentIdx = -1;
                int seedParentEdge = 0;
                bool usesBridge = false;

                if (b == 0)
                {
                    seedCoord = Vector2Int.zero;
                }
                else
                {
                    Vector3 prevCorePos = prevBiomeCoords.Count > 0
                        ? AxialToWorld(prevBiomeCoords[prevBiomeCoords.Count - 1])
                        : prevBiomeCentroid;

                    seedCoord = PickRegionSeed(
                        prevBiomeCoords,
                        placedIndexByCoord,
                        prevBiomeCentroid,
                        prevCorePos,
                        b,
                        rng,
                        out seedParentIdx,
                        out seedParentEdge,
                        out usesBridge);
                }

                AddPlannedParcel(
                    orderIndex++,
                    b,
                    0,
                    seedCoord,
                    seedParentIdx,
                    seedParentEdge,
                    usesBridge,
                    placedIndexByCoord,
                    currentBiomeCoords);

                Vector3 entryWorldPos = AxialToWorld(seedCoord);

                // 2. Grow remaining 7 parcels into a chunky, whole, cohesive island
                for (int p = 1; p < ParcelsPerBiome; p++)
                {
                    Vector3 currentCentroid = ComputeCentroid(currentBiomeCoords);
                    bool isCoreParcel = (p == ParcelsPerBiome - 1);

                    Vector2Int nextCoord = PickNextRegionParcel(
                        currentBiomeCoords,
                        placedIndexByCoord,
                        currentCentroid,
                        prevBiomeCentroid,
                        entryWorldPos,
                        isCoreParcel,
                        b,
                        rng,
                        out int parentIdx,
                        out int parentEdge);

                    AddPlannedParcel(
                        orderIndex++,
                        b,
                        p,
                        nextCoord,
                        parentIdx,
                        parentEdge,
                        false,
                        placedIndexByCoord,
                        currentBiomeCoords);
                }

                prevBiomeCentroid = ComputeCentroid(currentBiomeCoords);
                prevBiomeCoords.Clear();
                prevBiomeCoords.AddRange(currentBiomeCoords);
            }
        }

        private void AddPlannedParcel(
            int orderIndex,
            int biomeIndex,
            int parcelInBiome,
            Vector2Int coord,
            int parentOrderIndex,
            int parentEdgeIndex,
            bool usesBridgeFromParent,
            Dictionary<Vector2Int, int> placedIndexByCoord,
            List<Vector2Int> currentBiomeCoords)
        {
            parcelPlan.Add(new PlannedParcel
            {
                OrderIndex = orderIndex,
                BiomeIndex = biomeIndex,
                ParcelInBiome = parcelInBiome,
                Coord = coord,
                ParentOrderIndex = parentOrderIndex,
                ParentEdgeIndex = parentEdgeIndex,
                UsesBridgeFromParent = usesBridgeFromParent
            });
            placedIndexByCoord[coord] = orderIndex;
            currentBiomeCoords.Add(coord);
        }

        private static Vector2Int PickRegionSeed(
            List<Vector2Int> prevBiomeCoords,
            Dictionary<Vector2Int, int> placedIndexByCoord,
            Vector3 prevBiomeCentroid,
            Vector3 prevCorePos,
            int biomeIndex,
            System.Random rng,
            out int parentOrderIdx,
            out int parentEdgeIdx,
            out bool usesBridge)
        {
            // Scatter whole biome islands across the archipelago with a clean 1-hex misty gap
            // bridged by a wide stone arch bridge (anchor -> 1 empty gap hex -> entryCoord).
            float scatterAngle = biomeIndex * 1.42f;
            Vector3 scatterDir = new Vector3(Mathf.Cos(scatterAngle), 0f, Mathf.Sin(scatterAngle));

            Vector2Int bestEntry = Vector2Int.zero;
            int bestAnchorOrder = -1;
            int bestDir = 0;
            float bestScore = float.NegativeInfinity;

            // Search bridge departures from previous biome first, then any placed island if needed
            void EvaluateAnchors(IEnumerable<Vector2Int> anchors, float priorityBonus)
            {
                foreach (Vector2Int anchor in anchors)
                {
                    if (!placedIndexByCoord.TryGetValue(anchor, out int anchorOrder)) continue;
                    for (int d = 0; d < PentagonParcelZone.HexDirs.Length; d++)
                    {
                        Vector2Int gapCoord = anchor + PentagonParcelZone.HexDirs[d];
                        Vector2Int entryCoord = anchor + PentagonParcelZone.HexDirs[d] * 2;

                        if (placedIndexByCoord.ContainsKey(gapCoord) || placedIndexByCoord.ContainsKey(entryCoord))
                            continue;

                        // Ensure entryCoord doesn't touch any existing island directly (true separated island!)
                        int adjacentOccupied = 6 - CountFreeNeighbors(entryCoord, placedIndexByCoord);
                        if (adjacentOccupied > 0) continue;

                        // Count open space within radius 2 around entryCoord so a chunky 8-hex whole island fits cleanly
                        int openRadius2 = CountFreeInRadius2(entryCoord, placedIndexByCoord);
                        Vector3 wEntry = AxialToWorld(entryCoord);
                        float distFromOrigin = wEntry.magnitude;
                        Vector3 outDir = wEntry - prevBiomeCentroid;
                        outDir.y = 0f;
                        float dirDot = outDir.sqrMagnitude > 0.01f ? Vector3.Dot(outDir.normalized, scatterDir) : 0f;

                        float score = priorityBonus
                                      + openRadius2 * 1.35f
                                      + dirDot * 3.2f
                                      - distFromOrigin * 0.04f
                                      + (float)rng.NextDouble() * 0.8f;

                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestEntry = entryCoord;
                            bestAnchorOrder = anchorOrder;
                            bestDir = d;
                        }
                    }
                }
            }

            EvaluateAnchors(prevBiomeCoords, priorityBonus: 6.0f);
            if (bestAnchorOrder < 0)
            {
                EvaluateAnchors(placedIndexByCoord.Keys, priorityBonus: 0f);
            }

            if (bestAnchorOrder >= 0)
            {
                parentOrderIdx = bestAnchorOrder;
                parentEdgeIdx = bestDir;
                usesBridge = true;
                return bestEntry;
            }

            // Ultra-rare fallback: direct adjacency if no 1-hex gap exists
            usesBridge = false;
            var fallbackSet = new HashSet<Vector2Int>();
            foreach (var kvp in placedIndexByCoord)
            {
                for (int d = 0; d < PentagonParcelZone.HexDirs.Length; d++)
                {
                    Vector2Int nb = kvp.Key + PentagonParcelZone.HexDirs[d];
                    if (!placedIndexByCoord.ContainsKey(nb)) fallbackSet.Add(nb);
                }
            }
            Vector2Int fb = Vector2Int.zero;
            foreach (var c in fallbackSet) { fb = c; break; }
            FindBestParentEdge(fb, null, placedIndexByCoord, out parentOrderIdx, out parentEdgeIdx);
            return fb;
        }

        private static int CountFreeInRadius2(Vector2Int center, Dictionary<Vector2Int, int> placed)
        {
            int free = 0;
            for (int dq = -2; dq <= 2; dq++)
            {
                for (int dr = -2; dr <= 2; dr++)
                {
                    if (Mathf.Abs(dq + dr) > 2) continue;
                    if (!placed.ContainsKey(new Vector2Int(center.x + dq, center.y + dr))) free++;
                }
            }
            return free;
        }

        private static Vector2Int PickNextRegionParcel(
            List<Vector2Int> currentBiomeCoords,
            Dictionary<Vector2Int, int> placedIndexByCoord,
            Vector3 currentCentroid,
            Vector3 prevBiomeCentroid,
            Vector3 entryWorldPos,
            bool isCoreParcel,
            int biomeIndex,
            System.Random rng,
            out int parentOrderIdx,
            out int parentEdgeIdx)
        {
            var currentSet = new HashSet<Vector2Int>(currentBiomeCoords);
            var candidateSet = new HashSet<Vector2Int>();

            for (int i = 0; i < currentBiomeCoords.Count; i++)
            {
                Vector2Int c = currentBiomeCoords[i];
                for (int d = 0; d < PentagonParcelZone.HexDirs.Length; d++)
                {
                    Vector2Int nb = c + PentagonParcelZone.HexDirs[d];
                    if (!placedIndexByCoord.ContainsKey(nb)) candidateSet.Add(nb);
                }
            }

            bool connectedToCurrent = candidateSet.Count > 0;
            if (!connectedToCurrent)
            {
                foreach (var kvp in placedIndexByCoord)
                {
                    for (int d = 0; d < PentagonParcelZone.HexDirs.Length; d++)
                    {
                        Vector2Int nb = kvp.Key + PentagonParcelZone.HexDirs[d];
                        if (!placedIndexByCoord.ContainsKey(nb)) candidateSet.Add(nb);
                    }
                }
            }

            Vector3 regionGrowthDir = currentCentroid - prevBiomeCentroid;
            regionGrowthDir.y = 0f;
            if (regionGrowthDir.sqrMagnitude > 0.01f) regionGrowthDir.Normalize();

            Vector2Int bestCoord = Vector2Int.zero;
            float bestScore = float.NegativeInfinity;

            foreach (Vector2Int cand in candidateSet)
            {
                int sameBiomeNeighbors = 0;
                int otherBiomeNeighbors = 0;
                int freeNeighbors = 0;
                for (int d = 0; d < PentagonParcelZone.HexDirs.Length; d++)
                {
                    Vector2Int nb = cand + PentagonParcelZone.HexDirs[d];
                    if (currentSet.Contains(nb)) sameBiomeNeighbors++;
                    else if (placedIndexByCoord.ContainsKey(nb)) otherBiomeNeighbors++;
                    else freeNeighbors++;
                }

                Vector3 wPos = AxialToWorld(cand);
                float distToCentroid = Vector3.Distance(wPos, currentCentroid);
                float distToEntry = Vector3.Distance(wPos, entryWorldPos);

                float score;
                if (isCoreParcel)
                {
                    // Place Biome Core tightly integrated into the far side of this whole island (never touching other biomes)
                    score = sameBiomeNeighbors * 4.6f
                            - otherBiomeNeighbors * 18.0f
                            + distToEntry * 0.16f
                            - distToCentroid * 0.12f
                            + (float)rng.NextDouble() * 0.35f;
                }
                else
                {
                    // Chunky, cohesive whole island: strongly prefer compact hex clusters while staying separated from other biomes
                    score = sameBiomeNeighbors * 5.8f
                            - otherBiomeNeighbors * 18.0f
                            - distToCentroid * 0.24f
                            + freeNeighbors * 0.30f
                            + (float)rng.NextDouble() * 0.35f;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    bestCoord = cand;
                }
            }

            FindBestParentEdge(bestCoord, connectedToCurrent ? currentBiomeCoords : null, placedIndexByCoord, out parentOrderIdx, out parentEdgeIdx);
            return bestCoord;
        }

        private static int CountFreeNeighbors(Vector2Int coord, Dictionary<Vector2Int, int> placedIndexByCoord)
        {
            int count = 0;
            for (int d = 0; d < PentagonParcelZone.HexDirs.Length; d++)
            {
                if (!placedIndexByCoord.ContainsKey(coord + PentagonParcelZone.HexDirs[d])) count++;
            }
            return count;
        }

        private static void FindBestParentEdge(
            Vector2Int coord,
            List<Vector2Int> preferredParents,
            Dictionary<Vector2Int, int> placedIndexByCoord,
            out int parentOrderIdx,
            out int parentEdgeIdx)
        {
            HashSet<Vector2Int> prefSet = preferredParents != null ? new HashSet<Vector2Int>(preferredParents) : null;
            parentOrderIdx = -1;
            parentEdgeIdx = 0;
            bool foundPreferred = false;

            for (int dir = 0; dir < PentagonParcelZone.HexDirs.Length; dir++)
            {
                Vector2Int neighbor = coord + PentagonParcelZone.HexDirs[dir];
                if (!placedIndexByCoord.TryGetValue(neighbor, out int idx)) continue;

                bool isPref = prefSet != null && prefSet.Contains(neighbor);
                if (isPref && !foundPreferred)
                {
                    foundPreferred = true;
                    parentOrderIdx = idx;
                    parentEdgeIdx = (dir + 3) % 6;
                }
                else if (isPref == foundPreferred && idx > parentOrderIdx)
                {
                    parentOrderIdx = idx;
                    parentEdgeIdx = (dir + 3) % 6;
                }
            }
        }

        private static Vector3 ComputeCentroid(List<Vector2Int> coords)
        {
            if (coords.Count == 0) return Vector3.zero;
            Vector3 sum = Vector3.zero;
            for (int i = 0; i < coords.Count; i++) sum += AxialToWorld(coords[i]);
            return sum / coords.Count;
        }

        private void SpawnParcel(int orderIndex)
        {
            PlannedParcel planned = parcelPlan[orderIndex];
            int biomeIndex = planned.BiomeIndex;
            int parcelIndexInBiome = planned.ParcelInBiome;
            Vector2Int coord = planned.Coord;

            if (toolUpgrades != null) toolUpgrades.NotifyBiomeUnlocked(biomeIndex);

            BiomeSpec biome = BiomeCatalog.GetBiome(biomeIndex);
            var mats = GetOrCreateBiomeMaterials(biome);

            float biomeY = GetParcelElevation(biomeIndex, parcelIndexInBiome);
            Vector3 origin = AxialToWorld(coord);
            origin.y = biomeY;
            Vector3[] worldCorners = GetParcelWorldCorners(coord);
            Vector3[] localCorners = new Vector3[6];
            Vector3 localCentroid = Vector3.zero;
            for (int i = 0; i < 6; i++)
            {
                worldCorners[i].y = biomeY;
                localCorners[i] = worldCorners[i] - origin;
                localCentroid += localCorners[i];
            }
            localCentroid /= 6f;

            var root = new GameObject($"Biyom{biomeIndex + 1:00}_Parsel{parcelIndexInBiome + 1}_{biome.BiomeName}");
            root.transform.SetParent(transform);
            root.transform.position = origin;
            root.transform.rotation = Quaternion.identity;

            planned.SpawnedRoot = root.transform;
            if (biomeIndex > 0)
            {
                if (distanceCuller == null)
                {
                    distanceCuller = GetComponent<BiomeDistanceCuller>() ?? gameObject.AddComponent<BiomeDistanceCuller>();
                    distanceCuller.Configure(null, 70f);
                }
                distanceCuller.RegisterParcel(root.transform, origin + localCentroid);
            }
            planned.WorldCorners = worldCorners;
            spawnedByCoord[coord] = planned;
            if (orderIndex > highestSpawnedOrderIndex) highestSpawnedOrderIndex = orderIndex;

            if (fogOfWar != null)
            {
                Vector3? revealFrom = (planned.ParentOrderIndex >= 0 && planned.ParentOrderIndex < parcelPlan.Count)
                    ? AxialToWorld(parcelPlan[planned.ParentOrderIndex].Coord)
                    : (Vector3?)null;
                fogOfWar.RevealParcel(coord, revealFrom, instant: isRestoringSave);
                if (!isRestoringSave)
                {
                    RefreshFrontierFogOfWar(orderIndex);
                }
            }

            // Seamless tessellated polygon top prism with ±0.60m faceted organic relief & elevation vertex tint
            bool isHubParcel = (biome.Index == 0 && parcelIndexInBiome == 0);
            Mesh topMesh = BuildPolygonPrismMesh($"ParcelTop_{coord.x}_{coord.y}", localCorners, localCentroid, origin, TopHeight, 1.0f, true, isHubParcel);
            var top = new GameObject("ParcelTop");
            top.transform.SetParent(root.transform, false);
            top.AddComponent<MeshFilter>().sharedMesh = topMesh;
            top.AddComponent<MeshRenderer>().sharedMaterial = mats.ground;
            top.AddComponent<MeshCollider>().sharedMesh = topMesh;

            // Tapered rocky cliff foundation flush with the bottom of the top prism
            Mesh cliffMesh = BuildPolygonPrismMesh($"ParcelCliff_{coord.x}_{coord.y}", localCorners, localCentroid, origin, CliffHeight, 0.82f, false);
            var cliff = new GameObject("ParcelCliff");
            cliff.transform.SetParent(root.transform, false);
            cliff.transform.localPosition = new Vector3(0f, -(TopHeight + CliffHeight) * 0.5f, 0f);
            cliff.AddComponent<MeshFilter>().sharedMesh = cliffMesh;
            cliff.AddComponent<MeshRenderer>().sharedMaterial = cliffMat;

            // 6 exact invisible edge barrier colliders matching the jittered polygon edges
            var barriersRoot = new GameObject("InvisibleEdgeBarriers");
            barriersRoot.transform.SetParent(root.transform, false);
            var barriers = new GameObject[6];
            for (int i = 0; i < 6; i++)
            {
                Vector3 a = localCorners[i];
                Vector3 b = localCorners[(i + 1) % 6];
                Vector3 edgeVec = b - a;
                edgeVec.y = 0f;
                float edgeLen = edgeVec.magnitude;
                Vector3 edgeDir = edgeVec / Mathf.Max(edgeLen, 0.001f);
                Vector3 outwardNormal = new Vector3(-edgeDir.z, 0f, edgeDir.x);
                Vector3 edgeMid = (a + b) * 0.5f;

                var seg = new GameObject($"EdgeBarrier_{i}");
                seg.transform.SetParent(barriersRoot.transform, false);
                seg.transform.localPosition = new Vector3(edgeMid.x, 2.4f, edgeMid.z) + outwardNormal * 0.25f;
                seg.transform.localRotation = Quaternion.LookRotation(outwardNormal, Vector3.up);

                var box = seg.AddComponent<BoxCollider>();
                box.size = new Vector3(edgeLen + 0.35f, 4.5f, 0.7f);
                barriers[i] = seg;
            }

            var zone = root.AddComponent<PentagonParcelZone>();
            zone.Configure(coord, barriers);

            // Track reserved world positions (pos, clearance) so resources frame structures cleanly
            var blockedSpots = new List<(Vector3 pos, float clearance)>();
            if (biomeIndex == 0 && parcelIndexInBiome == 0)
            {
                hubParcelRoot = root.transform;
                blockedSpots.Add((Vector3.zero, 2.6f));
            }

            // Connect separated biome islands with a wide, biome-themed Stone Arch Bridge
            if (planned.UsesBridgeFromParent && planned.ParentOrderIndex >= 0 && planned.ParentOrderIndex < parcelPlan.Count)
            {
                PlannedParcel parentParcel = parcelPlan[planned.ParentOrderIndex];
                if (parentParcel.SpawnedRoot != null && parentParcel.WorldCorners != null)
                {
                    int parentEdge = planned.ParentEdgeIndex;
                    int arrivalEdge = (parentEdge + 3) % 6;

                    if (parentParcel.SpawnedRoot.TryGetComponent<PentagonParcelZone>(out var parentZone))
                    {
                        parentZone.OpenBridgeEdge(parentEdge);
                    }
                    zone.OpenBridgeEdge(arrivalEdge);

                    Vector3 startA = parentParcel.WorldCorners[parentEdge];
                    Vector3 startB = parentParcel.WorldCorners[(parentEdge + 1) % 6];
                    Vector3 startMid = (startA + startB) * 0.5f;
                    startMid.y = GetParcelElevation(parentParcel.BiomeIndex, parentParcel.ParcelInBiome) + TopHeight * 0.5f;

                    Vector3 endA = worldCorners[arrivalEdge];
                    Vector3 endB = worldCorners[(arrivalEdge + 1) % 6];
                    Vector3 endMid = (endA + endB) * 0.5f;
                    endMid.y = biomeY + TopHeight * 0.5f;

                    SpawnBiomeArchBridge(root.transform, startMid, endMid, startA, startB, endA, endB, biome, mats);

                    Vector3 bridgeDir = endMid - startMid;
                    bridgeDir.y = 0f;
                    if (bridgeDir.sqrMagnitude > 0.01f)
                    {
                        blockedSpots.Add((endMid + bridgeDir.normalized * 2.2f, 3.8f));
                    }
                }
            }

            // Light beacon & Blacksmith Tool Shop on every biome's Entry parcel (parcel 0)
            if (parcelIndexInBiome == 0)
            {
                Vector3 worldCentroidPos = origin + localCentroid;
                float surfaceY = origin.y + TopHeight * 0.5f;

                // Tuck LightTower toward the SW corner (corner 4) so the center stays wide open
                Vector3 towerCorner = worldCorners[4];
                Vector3 towerPos = Vector3.Lerp(worldCentroidPos, towerCorner, 0.54f);
                towerPos.y = surfaceY;
                SpawnLightTower(root.transform, towerPos, worldCentroidPos, $"tower_b{biomeIndex}", biome);
                blockedSpots.Add((towerPos, 3.8f));

                // Tuck Blacksmith Tool Shop snugly into the SE corner (corner 2), facing inward toward the center
                Vector3 shopCorner = worldCorners[2];
                Vector3 shopPos = Vector3.Lerp(worldCentroidPos, shopCorner, 0.64f);
                shopPos.y = surfaceY;
                SpawnToolShop(root.transform, shopPos, worldCentroidPos, $"shop_b{biomeIndex}", biome);
                blockedSpots.Add((shopPos, 3.1f));

                Vector3 shopFrontDir = worldCentroidPos - shopPos;
                shopFrontDir.y = 0f;
                if (shopFrontDir.sqrMagnitude > 0.01f)
                {
                    blockedSpots.Add((shopPos + shopFrontDir.normalized * 2.25f, 2.6f));
                }
            }

            // 8th parcel of every biome hosts the Biome Core Monument, Guardian, and optional trapped Master NPC
            if (parcelIndexInBiome == ParcelsPerBiome - 1)
            {
                Vector3 worldCentroidPos = origin + localCentroid;
                float surfaceY = origin.y + TopHeight * 0.5f;
                worldCentroidPos.y = surfaceY;
                SpawnBiomeCore(root.transform, worldCentroidPos, biome, mats, blockedSpots);
            }

            // Spawn Biome Transition Gate (Stone Archway + Steps) and Soft Border Decor along inter-biome edges
            SpawnBiomeTransitionElements(planned, biome, mats, blockedSpots);

            // Spawn the single next unlock pad in sequential elliptical spiral order
            SpawnNextUnlockPadInSequence(orderIndex, blockedSpots);

            // Master Statue Construction Site: each of the 10 Lost Masters has their own Statue Construction Pad
            // inside THEIR OWN story biome (Biomes 5, 10, 15, ..., 50), built using that biome's Wood & Stone!
            if (parcelIndexInBiome == 4 && BiomeStoryData.TryGetMasterForBiome(biomeIndex, out MasterNpcSpec biomeMaster))
            {
                SpawnStoryBiomeMasterStatueSite(root.transform, origin + localCentroid, worldCorners, biome, biomeMaster, blockedSpots);
            }
            // Natural biome terrain pools & volcanoes (all buildings/temples/houses removed; only Tool Shops remain)
            if (ShouldBiomeHaveRunicAltar(biomeIndex, out int altarParcelIdx) && parcelIndexInBiome == altarParcelIdx)
            {
                SpawnRunicAltar(root.transform, origin + localCentroid, worldCorners, biome, blockedSpots);
            }
            if (biomeIndex == 5)
            {
                SpawnBiome6LilypadPonds(root.transform, origin + localCentroid, worldCorners, orderIndex, planned.Coord, blockedSpots);
            }
            if (biomeIndex == 8)
            {
                SpawnBiomeAcidLakes(root.transform, origin + localCentroid, worldCorners, orderIndex, planned.Coord, blockedSpots);
            }
            if (biomeIndex == 9)
            {
                if (parcelIndexInBiome == 2 || parcelIndexInBiome == 5)
                {
                    SpawnBiome10Volcano(root.transform, origin + localCentroid, worldCorners, parcelIndexInBiome, blockedSpots);
                }
                SpawnBiome10LavaPonds(root.transform, origin + localCentroid, worldCorners, orderIndex, planned.Coord, blockedSpots);
            }
            if (biomeIndex == 11)
            {
                SpawnBiome12LagoonPools(root.transform, origin + localCentroid, worldCorners, orderIndex, planned.Coord, blockedSpots);
            }

            // Populate parcel with organic tree groves & rocky outcrops safely inside the polygon
            PopulateParcelResources(root.transform, origin + localCentroid, worldCorners, biome, parcelIndexInBiome, mats, blockedSpots);

            // Scatter non-blocking biome-appropriate ground details (grass tufts, pebbles, wildflowers, bushes, twigs)
            PopulateParcelGroundDetails(root.transform, origin + localCentroid, worldCorners, biome, parcelIndexInBiome, mats, blockedSpots);

            // Biome 3 (Sakura Biome): rich scattered 3D pink sakura flower beds & fallen blossom clusters across every parcel!
            if (biomeIndex == 2)
            {
                SpawnBiome3SakuraFlowers(root.transform, origin + localCentroid, worldCorners, orderIndex, planned.Coord, blockedSpots);
            }
            // Biome 13 (Zümrüt Bambu Vadisi): jade ponds, fireflies, Zen lanterns, stepping paths & drifting leaves!
            if (biomeIndex == 12)
            {
                SpawnBiome13LavenderBushes(root.transform, origin + localCentroid, worldCorners, orderIndex, planned.Coord, blockedSpots);
            }
            // Biome 14 (Çark Vadisi): giant embedded rotating bronze gears & copper steam vents!
            if (biomeIndex == 13)
            {
                SpawnBiome14SteamAndGears(root.transform, origin + localCentroid, worldCorners, orderIndex, planned.Coord, blockedSpots);
            }

            // Interactive Biome Mini-Mechanics (Bounce Mushrooms, Turbo Speed Pads, Paired Warp Crystals, Tactical Geysers)
            SpawnBiomeParcelMechanic(root.transform, origin + localCentroid, worldCorners, biome, parcelIndexInBiome, blockedSpots);

            // Populate outer parcels of Biome >= 1 with progressively tougher biome enemies
            if (biomeIndex >= 1 && parcelIndexInBiome >= 2 && parcelIndexInBiome < ParcelsPerBiome - 1)
            {
                SpawnBiomeRoamers(root.transform, origin + localCentroid, worldCorners, biome, parcelIndexInBiome, blockedSpots);
            }

            VibrantColorGrading.MarkSceneDirty();
        }

        private void SpawnNextUnlockPadInSequence(int unlockedOrderIndex, List<(Vector3 pos, float clearance)> currentParcelBlockedSpots)
        {
            int nextOrderIdx = unlockedOrderIndex + 1;
            if (nextOrderIdx >= parcelPlan.Count) return;

            PlannedParcel nextParcel = parcelPlan[nextOrderIdx];
            if (nextParcel.ParentOrderIndex < 0 || nextParcel.ParentOrderIndex >= parcelPlan.Count) return;

            PlannedParcel hostParcel = parcelPlan[nextParcel.ParentOrderIndex];
            if (hostParcel.SpawnedRoot == null || hostParcel.WorldCorners == null) return;

            // Pay with the current active biome's wood & stone (previous parcel's biome)
            int payBiomeIdx = parcelPlan[unlockedOrderIndex].BiomeIndex;
            BiomeSpec payBiome = BiomeCatalog.GetBiome(payBiomeIdx);

            bool opensNewBiome = nextParcel.BiomeIndex > payBiomeIdx;
            int scaleW = payBiomeIdx * 5;
            int scaleS = payBiomeIdx * 4;

            int woodCost;
            int stoneCost;
            if (opensNewBiome)
            {
                woodCost = 45 + payBiomeIdx * 10;
                stoneCost = 38 + payBiomeIdx * 8;
            }
            else if (nextParcel.ParcelInBiome == 1)
            {
                woodCost = 16 + scaleW;
                stoneCost = 14 + scaleS;
            }
            else if (nextParcel.ParcelInBiome == 2)
            {
                woodCost = 22 + scaleW;
                stoneCost = 18 + scaleS;
            }
            else
            {
                woodCost = 28 + scaleW;
                stoneCost = 24 + scaleS;
            }

            string zoneId = $"b{nextParcel.BiomeIndex}_p{nextParcel.ParcelInBiome}";
            int capturedNextIdx = nextOrderIdx;
            int capturedBiomeIdx = nextParcel.BiomeIndex;
            bool capturedOpensNewBiome = opensNewBiome;

            BiomeSpec targetBiome = BiomeCatalog.GetBiome(nextParcel.BiomeIndex);
            Vector3 padPos = CreateUnlockPad(
                hostParcel.SpawnedRoot,
                hostParcel.WorldCorners,
                nextParcel.ParentEdgeIndex,
                zoneId,
                targetBiome,
                payBiome.WoodId,
                payBiome.WoodName,
                woodCost,
                payBiome.StoneId,
                payBiome.StoneName,
                stoneCost,
                () =>
                {
                    SpawnParcel(capturedNextIdx);
                    if (capturedOpensNewBiome)
                    {
                        var nextSpec = BiomeCatalog.GetBiome(capturedBiomeIdx);
                        GameplayHUD.ShowNotice($"BİYOM {capturedBiomeIdx + 1}: {nextSpec.BiomeName} AÇILDI!", 3.2f);
                    }
                    RunicAltarManager.NotifyParcelUnlocked();
                    SaveSystem.Instance?.Save();
                });

            if (hostParcel.OrderIndex == unlockedOrderIndex)
            {
                currentParcelBlockedSpots.Add((padPos, 2.8f));
            }
        }

        private void SpawnBiomeTransitionElements(
            PlannedParcel planned,
            BiomeSpec biome,
            (Material ground, Material bark, Material foliage, Material stone) mats,
            List<(Vector3 pos, float clearance)> blockedSpots)
        {
            if (planned.SpawnedRoot == null || planned.WorldCorners == null) return;

            for (int dir = 0; dir < PentagonParcelZone.HexDirs.Length; dir++)
            {
                Vector2Int neighborCoord = planned.Coord + PentagonParcelZone.HexDirs[dir];
                if (!spawnedByCoord.TryGetValue(neighborCoord, out PlannedParcel neighbor)) continue;

                bool isCrossBiome = neighbor.BiomeIndex != planned.BiomeIndex;
                BiomeSpec neighborBiome = BiomeCatalog.GetBiome(neighbor.BiomeIndex);
                Vector3 a = planned.WorldCorners[dir];
                Vector3 b = planned.WorldCorners[(dir + 1) % 6];
                Vector3 edgeVec = b - a;
                edgeVec.y = 0f;
                float edgeLen = edgeVec.magnitude;
                if (edgeLen < 0.1f) continue;

                Vector3 edgeDir = edgeVec / edgeLen;
                Vector3 outwardNormal = new Vector3(-edgeDir.z, 0f, edgeDir.x);
                Vector3 edgeMid = (a + b) * 0.5f;
                float plannedY = GetParcelElevation(planned.BiomeIndex, planned.ParcelInBiome) + TopHeight * 0.5f;
                float neighborY = GetParcelElevation(neighbor.BiomeIndex, neighbor.ParcelInBiome) + TopHeight * 0.5f;
                float lowerY = Mathf.Min(plannedY, neighborY);
                float higherY = Mathf.Max(plannedY, neighborY);
                float midY = (lowerY + higherY) * 0.5f;

                if (higherY - lowerY > 0.04f)
                {
                    float runLen = SpawnWalkableBiomeStairs(
                        planned.SpawnedRoot,
                        edgeMid,
                        outwardNormal,
                        edgeLen,
                        plannedY,
                        neighborY,
                        biome,
                        neighborBiome,
                        mats);

                    // Keep trees/rocks off the stairs when the staircase descends onto this newly spawned parcel
                    if (plannedY < neighborY)
                    {
                        blockedSpots.Add((new Vector3(edgeMid.x, plannedY, edgeMid.z) - outwardNormal * (runLen * 0.55f), runLen * 0.72f));
                    }
                    else
                    {
                        // Also keep the top landing clear for smooth stair entry
                        blockedSpots.Add((new Vector3(edgeMid.x, plannedY, edgeMid.z) - outwardNormal * 1.15f, 2.2f));
                    }
                }
                else if (isCrossBiome)
                {
                    // Soft feathered organic ground-texture blending across flat biome borders
                    SpawnCrossBiomeGroundBlend(planned.SpawnedRoot, edgeMid, outwardNormal, edgeLen, midY, biome, neighborBiome);
                }

                if (!isCrossBiome) continue;

                // Also softly blend ground textures at the top/bottom landings of cross-biome stairs
                if (higherY - lowerY > 0.04f)
                {
                    Vector3 downDir = plannedY > neighborY ? outwardNormal : -outwardNormal;
                    SpawnCrossBiomeGroundBlend(planned.SpawnedRoot, edgeMid - downDir * 0.9f, outwardNormal, edgeLen * 0.86f, higherY, biome, neighborBiome);
                }

                bool isBiomeEntryGate = planned.ParcelInBiome == 0 && planned.OrderIndex > 0 && neighbor.OrderIndex == planned.ParentOrderIndex;
                if (isBiomeEntryGate)
                {
                    SpawnBiomeGate(planned.SpawnedRoot, edgeMid, edgeDir, outwardNormal, lowerY, higherY, biome, neighborBiome, mats);
                    blockedSpots.Add((new Vector3(edgeMid.x, higherY, edgeMid.z) - outwardNormal * 1.8f, 3.6f));
                }
                else
                {
                    SpawnBiomeBorderDecor(planned.SpawnedRoot, edgeMid, edgeDir, outwardNormal, edgeLen, midY, biome, neighborBiome, mats);
                }
            }
        }

        private void SpawnCrossBiomeGroundBlend(
            Transform parent,
            Vector3 edgeMid,
            Vector3 outwardNormal,
            float edgeLen,
            float surfaceY,
            BiomeSpec plannedBiome,
            BiomeSpec neighborBiome)
        {
            var blendRoot = new GameObject($"BiomeGroundBlend_{plannedBiome.Index + 1}_{neighborBiome.Index + 1}");
            blendRoot.transform.SetParent(parent, true);
            blendRoot.transform.position = new Vector3(edgeMid.x, surfaceY + 0.018f, edgeMid.z);
            blendRoot.transform.rotation = Quaternion.LookRotation(outwardNormal, Vector3.up);

            float width = Mathf.Max(4.5f, edgeLen * 0.96f);
            float bleedDepth = 3.8f;

            // Neighbor biome's feathered ground texture bleeding softly onto this parcel (-Z)
            CreateFeatheredGroundDecal(
                blendRoot.transform,
                "BlendOntoPlanned",
                new Vector3(0f, 0f, -0.75f),
                width,
                bleedDepth,
                neighborBiome);

            // This parcel's feathered ground texture bleeding softly onto the neighbor parcel (+Z)
            CreateFeatheredGroundDecal(
                blendRoot.transform,
                "BlendOntoNeighbor",
                new Vector3(0f, 0.004f, 0.75f),
                width,
                bleedDepth,
                plannedBiome);
        }

        private static void CreateFeatheredGroundDecal(
            Transform parent,
            string name,
            Vector3 localPos,
            float width,
            float depth,
            BiomeSpec sourceBiome)
        {
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = name;
            Destroy(quad.GetComponent<Collider>());
            quad.transform.SetParent(parent, false);
            quad.transform.localPosition = localPos;
            quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3(width, depth, 1f);

            Shader shader = Shader.Find("Universal Render Pipeline/Lit")
                            ?? Shader.Find("Universal Render Pipeline/Unlit")
                            ?? Shader.Find("Standard");
            var mat = new Material(shader);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.16f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent - 50;

            Texture2D tex = ProceduralGroundTextureFactory.GetOrCreateFeatheredBlendTexture(sourceBiome);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", tex);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);

            var mr = quad.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = true;
        }

        private float SpawnWalkableBiomeStairs(
            Transform parent,
            Vector3 edgeMid,
            Vector3 outwardNormal,
            float edgeLen,
            float plannedY,
            float neighborY,
            BiomeSpec plannedBiome,
            BiomeSpec neighborBiome,
            (Material ground, Material bark, Material foliage, Material stone) mats)
        {
            float lowerY = Mathf.Min(plannedY, neighborY);
            float higherY = Mathf.Max(plannedY, neighborY);
            float deltaY = Mathf.Max(0.06f, higherY - lowerY);

            // Gentle slope (~18-20 deg) so CharacterController glides effortlessly over the hidden collider
            float runLen = Mathf.Clamp(deltaY * 2.85f, 2.0f, 5.2f);
            float fullWidth = Mathf.Max(4.2f, edgeLen * 0.88f);
            float stairWidth = Mathf.Max(3.4f, edgeLen * 0.74f);

            // +Z of stairRoot always points downhill onto the lower parcel
            Vector3 downDir = plannedY > neighborY ? outwardNormal : -outwardNormal;

            var stairRoot = new GameObject($"BiomeStairs_{plannedBiome.Index + 1}_{neighborBiome.Index + 1}");
            stairRoot.transform.SetParent(parent, true);
            stairRoot.transform.position = new Vector3(edgeMid.x, lowerY, edgeMid.z);
            stairRoot.transform.rotation = Quaternion.LookRotation(downDir, Vector3.up);

            // 1. Hidden smooth sloped ramp collider underneath the stairs (zero step-bumping or snagging!)
            Mesh colliderMesh = BuildRampWedgeMesh($"StairCollider_{plannedBiome.Index}_{neighborBiome.Index}", fullWidth, deltaY, runLen);
            var colGo = new GameObject("SmoothRampCollider");
            colGo.transform.SetParent(stairRoot.transform, false);
            var mc = colGo.AddComponent<MeshCollider>();
            mc.sharedMesh = colliderMesh;

            // 2. Blended ground wedge flanks on the narrow sides outside the stair curbs so zero cracks appear
            var blendMat = new Material(groundTemplateMat);
            blendMat.SetColor("_BaseColor", Color.Lerp(plannedBiome.GroundColor, neighborBiome.GroundColor, 0.5f));
            var baseVisualGo = new GameObject("StairBaseFoundation");
            baseVisualGo.transform.SetParent(stairRoot.transform, false);
            baseVisualGo.transform.localPosition = new Vector3(0f, -0.05f, 0f);
            baseVisualGo.AddComponent<MeshFilter>().sharedMesh = colliderMesh;
            baseVisualGo.AddComponent<MeshRenderer>().sharedMaterial = blendMat;

            // 3. Crisp 3D biome-styled staircase steps descending from upper edge (z=0) to lower surface (z=runLen)
            GroundTextureStyle style = ProceduralGroundTextureFactory.GetStyleForBiome(plannedBiome);
            Material stepMat = style == GroundTextureStyle.GrassEarth ? mats.stone : (style == GroundTextureStyle.CrystalCosmic ? mats.foliage : mats.stone);
            Material curbMat = cliffMat != null ? cliffMat : mats.stone;

            int stepCount = Mathf.Clamp(Mathf.RoundToInt(deltaY / 0.16f), 3, 10);
            float stepRise = deltaY / stepCount;
            float stepDepth = runLen / stepCount;

            for (int i = 0; i < stepCount; i++)
            {
                float topY = deltaY - i * stepRise;
                float stepHeight = topY + 0.14f;
                float zCenter = (i + 0.5f) * stepDepth;

                CreatePart(
                    PrimitiveType.Cube,
                    $"Step_{i}",
                    stairRoot.transform,
                    new Vector3(0f, topY - stepHeight * 0.5f, zCenter),
                    new Vector3(stairWidth, stepHeight, stepDepth + 0.08f),
                    Vector3.zero,
                    stepMat);
            }

            // 4. Stepped stone cheek curbs flanking left & right sides of the staircase
            float curbX = stairWidth * 0.5f + 0.24f;
            float curbSlopeAngle = Mathf.Atan2(deltaY, runLen) * Mathf.Rad2Deg;
            float curbLen = Mathf.Sqrt(runLen * runLen + deltaY * deltaY) + 0.3f;
            for (int side = -1; side <= 1; side += 2)
            {
                CreatePart(
                    PrimitiveType.Cube,
                    $"StairCurb_{side}",
                    stairRoot.transform,
                    new Vector3(side * curbX, deltaY * 0.5f + 0.06f, runLen * 0.5f),
                    new Vector3(0.46f, 0.34f, curbLen),
                    new Vector3(curbSlopeAngle, 0f, 0f),
                    curbMat);
            }

            return runLen;
        }

        private static Mesh BuildRampWedgeMesh(string meshName, float width, float deltaY, float runLen)
        {
            float hw = width * 0.5f;
            float zBack = -0.22f;
            float zLip = 0.0f;
            float zFront = runLen;
            float yTop = deltaY + 0.015f;
            float yLow = -0.02f;
            float yBot = -0.35f;

            var verts = new Vector3[]
            {
                new Vector3(-hw, yTop, zBack),  // 0: back-left top
                new Vector3( hw, yTop, zBack),  // 1: back-right top
                new Vector3(-hw, yTop, zLip),   // 2: edge-left top
                new Vector3( hw, yTop, zLip),   // 3: edge-right top
                new Vector3(-hw, yLow, zFront), // 4: front-left low
                new Vector3( hw, yLow, zFront), // 5: front-right low
                new Vector3(-hw, yBot, zBack),  // 6: back-left base
                new Vector3( hw, yBot, zBack),  // 7: back-right base
                new Vector3(-hw, yBot, zFront), // 8: front-left base
                new Vector3( hw, yBot, zFront), // 9: front-right base
            };

            var uvs = new Vector2[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(0f, 0.1f), new Vector2(1f, 0.1f),
                new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(0f, 1f), new Vector2(1f, 1f),
            };

            var tris = new int[]
            {
                // Top flat landing lip
                0, 2, 3,  0, 3, 1,
                // Main walkable slope
                2, 4, 5,  2, 5, 3,
                // Left side
                0, 6, 8,  0, 8, 4,  0, 4, 2,
                // Right side
                1, 3, 5,  1, 5, 9,  1, 9, 7,
                // Back cap
                1, 7, 6,  1, 6, 0,
                // Front toe cap
                4, 8, 9,  4, 9, 5
            };

            var mesh = new Mesh { name = meshName };
            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void SpawnBiomeGate(
            Transform parent,
            Vector3 edgeMid,
            Vector3 edgeDir,
            Vector3 outwardNormal,
            float lowerY,
            float higherY,
            BiomeSpec newBiome,
            BiomeSpec prevBiome,
            (Material ground, Material bark, Material foliage, Material stone) mats)
        {
            var gateRoot = new GameObject($"BiomeGate_{newBiome.Index + 1}");
            gateRoot.transform.SetParent(parent, true);
            gateRoot.transform.position = new Vector3(edgeMid.x, higherY, edgeMid.z);
            gateRoot.transform.rotation = Quaternion.LookRotation(outwardNormal, Vector3.up);

            // Blended stone/ground threshold framing the top of the walkable ramp
            var blendMat = new Material(groundTemplateMat);
            blendMat.SetColor("_BaseColor", Color.Lerp(prevBiome.GroundColor, newBiome.GroundColor, 0.5f) * 1.45f);
            CreatePart(PrimitiveType.Cube, "ThresholdBlend", gateRoot.transform, new Vector3(0f, 0.01f, -0.55f), new Vector3(4.8f, 0.04f, 1.0f), Vector3.zero, blendMat);

            // Glowing biome crystal lantern material
            var beaconMat = new Material(towerGlowMat != null ? towerGlowMat : mats.foliage);
            Color glowCol = Color.Lerp(newBiome.FoliageColor, Color.white, 0.35f);
            beaconMat.SetColor("_BaseColor", glowCol);

            // Left & Right Stone Pillars (wide 4.7m clear walkway in center)
            float halfSpan = 2.45f;
            for (int side = -1; side <= 1; side += 2)
            {
                float px = side * halfSpan;
                CreatePart(PrimitiveType.Cube, $"PillarBase_{side}", gateRoot.transform, new Vector3(px, 0.30f, 0f), new Vector3(1.15f, 0.65f, 1.15f), Vector3.zero, cliffMat);
                CreatePart(PrimitiveType.Cube, $"PillarShaft_{side}", gateRoot.transform, new Vector3(px, 2.05f, 0f), new Vector3(0.78f, 3.0f, 0.78f), Vector3.zero, mats.stone);
                CreatePart(PrimitiveType.Cube, $"PillarCap_{side}", gateRoot.transform, new Vector3(px, 3.65f, 0f), new Vector3(1.08f, 0.35f, 1.08f), Vector3.zero, cliffMat);
                CreatePart(PrimitiveType.Sphere, $"GateLantern_{side}", gateRoot.transform, new Vector3(px, 4.10f, 0f), new Vector3(0.42f, 0.50f, 0.42f), Vector3.zero, beaconMat);

                // Flanking decorative border rocks & shrubs outside each pillar
                CreatePart(PrimitiveType.Sphere, $"FlankRock_{side}", gateRoot.transform, new Vector3(px + side * 0.95f, 0.32f, 0.25f), new Vector3(0.95f, 0.65f, 0.85f), new Vector3(8f, side * 25f, 0f), mats.stone);
                CreatePart(PrimitiveType.Sphere, $"FlankBush_{side}", gateRoot.transform, new Vector3(px + side * 1.15f, 0.42f, -0.35f), new Vector3(0.85f, 0.72f, 0.85f), Vector3.zero, mats.foliage);
            }

            // Overhead Stone Arch / Lintel Beam spanning both pillars
            CreatePart(PrimitiveType.Cube, "ArchLintel", gateRoot.transform, new Vector3(0f, 3.85f, 0f), new Vector3(halfSpan * 2f + 0.9f, 0.48f, 0.82f), Vector3.zero, cliffMat);
            CreatePart(PrimitiveType.Cube, "ArchKeystone", gateRoot.transform, new Vector3(0f, 4.18f, 0f), new Vector3(1.15f, 0.42f, 0.95f), Vector3.zero, beaconMat);
        }

        private void SpawnBiomeBorderDecor(
            Transform parent,
            Vector3 edgeMid,
            Vector3 edgeDir,
            Vector3 outwardNormal,
            float edgeLen,
            float midY,
            BiomeSpec biomeA,
            BiomeSpec biomeB,
            (Material ground, Material bark, Material foliage, Material stone) mats)
        {
            var borderRoot = new GameObject($"BiomeBorder_{biomeA.Index + 1}_{biomeB.Index + 1}");
            borderRoot.transform.SetParent(parent, true);
            borderRoot.transform.position = new Vector3(edgeMid.x, midY, edgeMid.z);
            borderRoot.transform.rotation = Quaternion.LookRotation(outwardNormal, Vector3.up);

            // Soft ground-color blend strip along the seam
            var blendMat = new Material(groundTemplateMat);
            blendMat.SetColor("_BaseColor", Color.Lerp(biomeA.GroundColor, biomeB.GroundColor, 0.5f) * 1.45f);

            var rng = new System.Random((biomeA.Index + 1) * 733 + (biomeB.Index + 1) * 191 + Mathf.RoundToInt(edgeMid.x * 7f + edgeMid.z * 13f));
            float halfLen = Mathf.Max(2.2f, edgeLen * 0.42f);

            // Subtle blended ground patches across the seam
            for (int i = -2; i <= 2; i++)
            {
                float sx = i * (halfLen * 0.45f);
                float sz = (float)(rng.NextDouble() * 0.5 - 0.25);
                float w = 1.6f + (float)rng.NextDouble() * 0.7f;
                float d = 1.15f + (float)rng.NextDouble() * 0.45f;
                CreatePart(PrimitiveType.Cube, $"BlendPatch_{i}", borderRoot.transform, new Vector3(sx, 0.03f, sz), new Vector3(w, 0.07f, d), new Vector3(0f, (float)rng.Next(-14, 15), 0f), blendMat);
            }

            // Border stones & shrubs along outer thirds (leaving center 3.4m wide open for walking)
            for (int side = -1; side <= 1; side += 2)
            {
                float bx = side * Mathf.Lerp(2.3f, halfLen, 0.55f);
                float bz = (float)(rng.NextDouble() * 0.4 - 0.2);
                CreatePart(PrimitiveType.Sphere, $"BorderStone_{side}", borderRoot.transform, new Vector3(bx, 0.26f, bz), new Vector3(0.85f, 0.52f, 0.75f), new Vector3(6f, rng.Next(0, 180), -5f), mats.stone);
                CreatePart(PrimitiveType.Sphere, $"BorderShrub_{side}", borderRoot.transform, new Vector3(bx + side * 0.65f, 0.36f, bz - 0.25f), new Vector3(0.78f, 0.64f, 0.78f), Vector3.zero, mats.foliage);
            }
        }

        private static Vector3 AxialToWorld(Vector2Int coord)
        {
            float x = HexRadius * Mathf.Sqrt(3f) * (coord.x + coord.y * 0.5f);
            float z = HexRadius * 1.5f * coord.y;
            return new Vector3(x, 0f, z);
        }

        private Vector3[] GetParcelWorldCorners(Vector2Int coord)
        {
            Vector3 center = AxialToWorld(coord);
            var corners = new Vector3[6];
            for (int i = 0; i < 6; i++)
            {
                float rad = (i * 60f) * Mathf.Deg2Rad;
                Vector3 rawCorner = center + new Vector3(Mathf.Sin(rad) * HexRadius, 0f, Mathf.Cos(rad) * HexRadius);
                corners[i] = GetJitteredCornerWorld(rawCorner);
            }
            return corners;
        }

        private Vector3 GetJitteredCornerWorld(Vector3 rawCorner)
        {
            // Quantize to 1cm integer grid so all 3 neighboring parcels sharing this corner
            // compute the exact same canonical key and bit-identical jittered world position.
            int kx = Mathf.RoundToInt(rawCorner.x * 100f);
            int kz = Mathf.RoundToInt(rawCorner.z * 100f);
            Vector3 canonical = new Vector3(kx * 0.01f, 0f, kz * 0.01f);

            unchecked
            {
                uint h = (uint)(kx * 374761393) ^ (uint)(kz * 668265263) ^ (uint)(worldSeed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;

                float tAngle = (h & 0xFFFFu) / 65536f;
                float tRadius = ((h >> 16) & 0xFFFFu) / 65536f;

                float angle = tAngle * Mathf.PI * 2f;
                float radius = (0.35f + 0.65f * tRadius) * MaxVertexJitter;
                return canonical + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
            }
        }

        private const float MaxTerrainRelief = 0.60f;

        private static float SampleTerrainReliefOffset(
            float worldX,
            float worldZ,
            Vector3[] worldCorners,
            Vector3 worldCentroid,
            bool flattenCenter)
        {
            float minEdgeDist = ComputeMinEdgeDistance(new Vector3(worldX, 0f, worldZ), worldCorners);
            float edgeMask = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((minEdgeDist - 0.55f) / 2.35f));
            if (edgeMask <= 0.001f) return 0f;

            float centerMask = 1f;
            if (flattenCenter)
            {
                float dx = worldX - worldCentroid.x;
                float dz = worldZ - worldCentroid.z;
                float distFromCenter = Mathf.Sqrt(dx * dx + dz * dz);
                centerMask = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((distFromCenter - 4.2f) / 2.2f));
                if (centerMask <= 0.001f) return 0f;
            }

            // Two-octave world-space Perlin noise for organic hills & gentle dips
            float n1 = Mathf.PerlinNoise(worldX * 0.145f + 37.3f, worldZ * 0.145f + 91.7f) * 2f - 1f;
            float n2 = Mathf.PerlinNoise(worldX * 0.31f + 113.1f, worldZ * 0.31f + 19.4f) * 2f - 1f;
            float combined = Mathf.Clamp(n1 * 0.72f + n2 * 0.28f, -1f, 1f);
            return combined * MaxTerrainRelief * edgeMask * centerMask;
        }

        private static Mesh BuildPolygonPrismMesh(
            string meshName,
            Vector3[] localCorners,
            Vector3 localCentroid,
            Vector3 worldOrigin,
            float height,
            float bottomScale,
            bool includeTopCap,
            bool flattenCenter = false)
        {
            var mesh = new Mesh { name = meshName };
            int count = localCorners.Length;
            float halfH = height * 0.5f;
            float uvScale = 1f / (HexRadius * 2f);

            var verts = new List<Vector3>();
            var uvs = new List<Vector2>();
            var colors = new List<Color>();
            var tris = new List<int>();

            var topRing = new Vector3[count];
            var botRing = new Vector3[count];
            var worldCorners = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                Vector3 c = localCorners[i];
                topRing[i] = new Vector3(c.x, halfH, c.z);
                Vector3 scaled = localCentroid + (c - localCentroid) * bottomScale;
                botRing[i] = new Vector3(scaled.x, -halfH, scaled.z);
                worldCorners[i] = worldOrigin + c;
            }
            Vector3 worldCentroid = worldOrigin + localCentroid;

            if (includeTopCap)
            {
                // Subdivide hex perimeter (2 segments per edge = 12 angular steps) x 4 concentric rings
                const int subPerEdge = 2;
                int angCount = count * subPerEdge;
                const int ringCount = 4;

                var outerPerimeter = new Vector3[angCount];
                for (int i = 0; i < count; i++)
                {
                    Vector3 a = topRing[i];
                    Vector3 b = topRing[(i + 1) % count];
                    for (int s = 0; s < subPerEdge; s++)
                    {
                        float t = s / (float)subPerEdge;
                        outerPerimeter[i * subPerEdge + s] = Vector3.Lerp(a, b, t);
                    }
                }

                float centerRelief = SampleTerrainReliefOffset(worldCentroid.x, worldCentroid.z, worldCorners, worldCentroid, flattenCenter);
                Vector3 centerPt = new Vector3(localCentroid.x, halfH + centerRelief, localCentroid.z);

                var rings = new Vector3[ringCount, angCount];
                var ringReliefs = new float[ringCount, angCount];
                for (int r = 0; r < ringCount; r++)
                {
                    float frac = (r + 1) / (float)ringCount;
                    for (int a = 0; a < angCount; a++)
                    {
                        Vector3 p = Vector3.Lerp(new Vector3(localCentroid.x, halfH, localCentroid.z), outerPerimeter[a], frac);
                        float wx = worldOrigin.x + p.x;
                        float wz = worldOrigin.z + p.z;
                        float ry = (r == ringCount - 1)
                            ? 0f
                            : SampleTerrainReliefOffset(wx, wz, worldCorners, worldCentroid, flattenCenter);
                        p.y = halfH + ry;
                        rings[r, a] = p;
                        ringReliefs[r, a] = ry;
                    }
                }

                Color TroughTint = new Color(0.83f, 0.85f, 0.90f, 1f);
                Color PeakTint = new Color(1.13f, 1.11f, 1.04f, 1f);

                void EmitFacetTri(Vector3 p0, float r0, Vector3 p1, float r1, Vector3 p2, float r2)
                {
                    int idx = verts.Count;
                    verts.Add(p0);
                    verts.Add(p1);
                    verts.Add(p2);

                    Vector3 w0 = worldOrigin + p0;
                    Vector3 w1 = worldOrigin + p1;
                    Vector3 w2 = worldOrigin + p2;
                    uvs.Add(new Vector2(w0.x * uvScale, w0.z * uvScale));
                    uvs.Add(new Vector2(w1.x * uvScale, w1.z * uvScale));
                    uvs.Add(new Vector2(w2.x * uvScale, w2.z * uvScale));

                    float avgR = (r0 + r1 + r2) / 3f;
                    float tCol = Mathf.InverseLerp(-MaxTerrainRelief, MaxTerrainRelief, avgR);
                    Color facetCol = Color.Lerp(TroughTint, PeakTint, tCol);
                    colors.Add(facetCol);
                    colors.Add(facetCol);
                    colors.Add(facetCol);

                    tris.Add(idx);
                    tris.Add(idx + 1);
                    tris.Add(idx + 2);
                }

                // Inner fan (center -> ring 0)
                for (int a = 0; a < angCount; a++)
                {
                    int next = (a + 1) % angCount;
                    EmitFacetTri(centerPt, centerRelief, rings[0, a], ringReliefs[0, a], rings[0, next], ringReliefs[0, next]);
                }

                // Concentric quads (ring r -> ring r+1)
                for (int r = 0; r < ringCount - 1; r++)
                {
                    for (int a = 0; a < angCount; a++)
                    {
                        int next = (a + 1) % angCount;
                        Vector3 p00 = rings[r, a];
                        Vector3 p01 = rings[r, next];
                        Vector3 p10 = rings[r + 1, a];
                        Vector3 p11 = rings[r + 1, next];
                        float r00 = ringReliefs[r, a];
                        float r01 = ringReliefs[r, next];
                        float r10 = ringReliefs[r + 1, a];
                        float r11 = ringReliefs[r + 1, next];

                        EmitFacetTri(p00, r00, p10, r10, p11, r11);
                        EmitFacetTri(p00, r00, p11, r11, p01, r01);
                    }
                }
            }

            for (int i = 0; i < count; i++)
            {
                int next = (i + 1) % count;
                int baseIdx = verts.Count;
                verts.Add(topRing[i]);
                verts.Add(topRing[next]);
                verts.Add(botRing[next]);
                verts.Add(botRing[i]);

                uvs.Add(new Vector2(0f, 1f));
                uvs.Add(new Vector2(1f, 1f));
                uvs.Add(new Vector2(1f, 0f));
                uvs.Add(new Vector2(0f, 0f));

                Color sideCol = new Color(0.88f, 0.88f, 0.90f, 1f);
                colors.Add(sideCol);
                colors.Add(sideCol);
                colors.Add(sideCol);
                colors.Add(sideCol);

                tris.Add(baseIdx);
                tris.Add(baseIdx + 3);
                tris.Add(baseIdx + 2);
                tris.Add(baseIdx);
                tris.Add(baseIdx + 2);
                tris.Add(baseIdx + 1);
            }

            mesh.SetVertices(verts);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float ComputeMinEdgeDistance(Vector3 point, Vector3[] worldCorners)
        {
            float minDist = float.MaxValue;
            int count = worldCorners.Length;
            for (int i = 0; i < count; i++)
            {
                Vector3 a = worldCorners[i];
                Vector3 b = worldCorners[(i + 1) % count];
                Vector3 ab = b - a;
                ab.y = 0f;
                float len = ab.magnitude;
                if (len < 0.001f) continue;

                Vector3 edgeDir = ab / len;
                Vector3 inwardNormal = new Vector3(edgeDir.z, 0f, -edgeDir.x);
                Vector3 ap = point - a;
                ap.y = 0f;
                float d = Vector3.Dot(ap, inwardNormal);
                if (d < minDist) minDist = d;
            }
            return minDist;
        }

        private void PopulateParcelResources(
            Transform parent,
            Vector3 worldCentroid,
            Vector3[] worldCorners,
            BiomeSpec biome,
            int parcelIdx,
            (Material ground, Material bark, Material foliage, Material stone) mats,
            List<(Vector3 pos, float clearance)> blockedSpots)
        {
            int seed = (biome.Index + 1) * 193 + parcelIdx * 53 + worldSeed;
            var rng = new System.Random(seed);

            // Rich, balanced counts: entry parcels stay open around tower/shop/spawn; outer parcels feel lush
            int treeCount = parcelIdx == 0 ? 5 : (parcelIdx == 2 ? 7 : 6);
            int stoneCount = parcelIdx == 0 ? 4 : (parcelIdx == 2 ? 6 : 5);
            float surfaceY = worldCentroid.y + TopHeight * 0.5f;

            bool isHub = (biome.Index == 0 && parcelIdx == 0);
            float centerClearance = parcelIdx == 0 ? 3.2f : 2.1f;

            // Keep parcel center breathable so player paths & spawn points stay clean
            var placementBlocked = new List<(Vector3 pos, float clearance)>(blockedSpots);
            placementBlocked.Add((new Vector3(worldCentroid.x, surfaceY, worldCentroid.z), centerClearance));

            // Use Mitchell's Best-Candidate (blue-noise) distribution so trees frame the island evenly without clumping or overlapping
            float startSectorDeg = (float)rng.NextDouble() * 360f;
            for (int i = 0; i < treeCount; i++)
            {
                float preferredAngle = startSectorDeg + (360f / treeCount) * i + (float)(rng.NextDouble() * 36.0 - 18.0);
                if (TryPickBestCandidateSpot(
                        worldCentroid, worldCorners, preferredAngle,
                        minRadius: parcelIdx == 0 ? 3.8f : 2.9f,
                        maxRadius: HexRadius * 0.78f,
                        minEdgeMargin: 1.85f,
                        selfClearance: 3.15f,
                        rng: rng,
                        blockedSpots: placementBlocked,
                        surfaceY: surfaceY,
                        out Vector3 pos))
                {
                    pos.y = surfaceY + SampleTerrainReliefOffset(pos.x, pos.z, worldCorners, worldCentroid, isHub) - 0.08f;
                    blockedSpots.Add((pos, 3.15f));
                    placementBlocked.Add((pos, 3.15f));
                    bool isHero = (i % 3 == 0);
                    float scale = isHero
                        ? 1.04f + (float)rng.NextDouble() * 0.16f
                        : 0.84f + (float)rng.NextDouble() * 0.18f;
                    float yaw = (float)rng.NextDouble() * 360f;
                    SpawnTree(parent, pos, biome, mats.bark, mats.foliage, scale, yaw);
                }
            }

            // Offset rock sectors halfway between tree sectors for natural visual rhythm
            float rockStartDeg = startSectorDeg + (180f / Mathf.Max(1, stoneCount));
            for (int i = 0; i < stoneCount; i++)
            {
                float preferredAngle = rockStartDeg + (360f / stoneCount) * i + (float)(rng.NextDouble() * 42.0 - 21.0);
                if (TryPickBestCandidateSpot(
                        worldCentroid, worldCorners, preferredAngle,
                        minRadius: parcelIdx == 0 ? 3.4f : 2.4f,
                        maxRadius: HexRadius * 0.76f,
                        minEdgeMargin: 1.65f,
                        selfClearance: 2.55f,
                        rng: rng,
                        blockedSpots: placementBlocked,
                        surfaceY: surfaceY,
                        out Vector3 pos))
                {
                    pos.y = surfaceY + SampleTerrainReliefOffset(pos.x, pos.z, worldCorners, worldCentroid, isHub) - 0.06f;
                    blockedSpots.Add((pos, 2.55f));
                    placementBlocked.Add((pos, 2.55f));
                    bool isBoulder = (i % 3 == 0);
                    float scale = isBoulder
                        ? 1.02f + (float)rng.NextDouble() * 0.16f
                        : 0.78f + (float)rng.NextDouble() * 0.20f;
                    float yaw = (float)rng.NextDouble() * 360f;
                    SpawnStone(parent, pos, biome, mats.stone, scale, yaw);
                }
            }
        }

        private static bool TryPickBestCandidateSpot(
            Vector3 centroid,
            Vector3[] worldCorners,
            float preferredAngleDeg,
            float minRadius,
            float maxRadius,
            float minEdgeMargin,
            float selfClearance,
            System.Random rng,
            List<(Vector3 pos, float clearance)> blockedSpots,
            float surfaceY,
            out Vector3 result)
        {
            const int candidateCount = 18;
            bool found = false;
            float bestScore = -1f;
            Vector3 bestPos = Vector3.zero;

            for (int attempt = 0; attempt < candidateCount; attempt++)
            {
                // First half softly biases toward the assigned angular sector; second half explores the whole parcel
                float angleRad;
                if (attempt < 10)
                {
                    float jitterDeg = (float)(rng.NextDouble() * 68.0 - 34.0);
                    angleRad = (preferredAngleDeg + jitterDeg) * Mathf.Deg2Rad;
                }
                else
                {
                    angleRad = (float)rng.NextDouble() * Mathf.PI * 2f;
                }

                float t = Mathf.Sqrt((float)rng.NextDouble());
                float r = Mathf.Lerp(minRadius, maxRadius, t);
                Vector3 candidate = new Vector3(
                    centroid.x + Mathf.Cos(angleRad) * r,
                    surfaceY,
                    centroid.z + Mathf.Sin(angleRad) * r);

                float edgeDist = ComputeMinEdgeDistance(candidate, worldCorners);
                if (edgeDist < minEdgeMargin) continue;

                float minDistToAny = float.MaxValue;
                bool tooClose = false;
                for (int b = 0; b < blockedSpots.Count; b++)
                {
                    Vector3 d = candidate - blockedSpots[b].pos;
                    d.y = 0f;
                    float dist = d.magnitude;
                    float requiredDist = Mathf.Max(selfClearance, blockedSpots[b].clearance);
                    if (dist < requiredDist)
                    {
                        tooClose = true;
                        break;
                    }
                    if (dist < minDistToAny) minDistToAny = dist;
                }
                if (tooClose) continue;

                // Score rewards generous spacing from neighbors and clean margin from cliff edges
                float score = minDistToAny + Mathf.Min(edgeDist, 3.0f) * 0.25f;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestPos = candidate;
                    found = true;
                }
            }

            result = bestPos;
            return found;
        }

        private static Vector3 MakeAnchor(Vector3 centroid, float angleDeg, float dist, float y)
        {
            float rad = angleDeg * Mathf.Deg2Rad;
            return new Vector3(centroid.x + Mathf.Cos(rad) * dist, y, centroid.z + Mathf.Sin(rad) * dist);
        }

        private static bool TryPickClusteredSpot(
            Vector3 clusterAnchor,
            Vector3 centroid,
            Vector3[] worldCorners,
            float clusterSpread,
            float minEdgeMargin,
            float selfClearance,
            System.Random rng,
            List<(Vector3 pos, float clearance)> blockedSpots,
            float surfaceY,
            out Vector3 result)
        {
            for (int attempt = 0; attempt < 26; attempt++)
            {
                bool useCluster = attempt < 18;
                Vector3 candidate;
                if (useCluster)
                {
                    float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                    float r = ((float)rng.NextDouble() + (float)rng.NextDouble()) * 0.5f * clusterSpread;
                    candidate = new Vector3(
                        clusterAnchor.x + Mathf.Cos(angle) * r,
                        surfaceY,
                        clusterAnchor.z + Mathf.Sin(angle) * r);
                }
                else
                {
                    float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                    float r = Mathf.Sqrt((float)rng.NextDouble()) * (HexRadius * 0.72f);
                    candidate = new Vector3(
                        centroid.x + Mathf.Cos(angle) * r,
                        surfaceY,
                        centroid.z + Mathf.Sin(angle) * r);
                }

                if (ComputeMinEdgeDistance(candidate, worldCorners) < minEdgeMargin) continue;

                bool tooClose = false;
                for (int b = 0; b < blockedSpots.Count; b++)
                {
                    Vector3 d = candidate - blockedSpots[b].pos;
                    d.y = 0f;
                    float requiredDist = Mathf.Max(selfClearance, blockedSpots[b].clearance);
                    if (d.magnitude < requiredDist)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose) continue;

                result = candidate;
                return true;
            }

            result = Vector3.zero;
            return false;
        }

        private void SpawnTree(Transform parent, Vector3 pos, BiomeSpec biome, Material barkMat, Material foliageMat, float scale, float yawDeg)
        {
            var root = new GameObject($"Tree_{biome.WoodName}");
            root.transform.SetParent(parent);
            root.transform.position = pos;
            root.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

            var col = root.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 1.4f, 0f);
            col.radius = 0.72f;
            col.height = 3.0f;

            var visual = new GameObject("Visual").transform;
            visual.SetParent(root.transform, false);
            visual.localScale = Vector3.one * scale;
            AssetScaleConfig.Register(root.transform, AssetScaleCategory.Trees);

            if (biome.Index == 1)
            {
                // Biome 2: Realistic Autumn Maple Tree (alpha-cutout 5-lobed maple leaf cards + wind flutter + falling autumn leaves!)
                BuildBiome2AutumnMapleTree(visual, pos);
            }
            else if (biome.Index == 2)
            {
                // Biome 3: Lush, ultra-leafy pink Sakura Cherry Blossom Tree (Blender sculpted)
                BuildBiome3PinkSakuraTree(visual, pos);
            }
            else if (biome.Index == 3)
            {
                // Biome 4: Custom Low-Poly Purple Sakura Tree
                BuildLowPolyPurpleSakuraTree(visual, pos);
            }
            else if (biome.Index == 5)
            {
                // Biome 6: Blender-sculpted Weeping Mossy Swamp Tree with roots & glowing mushrooms
                BuildBiome6SwampTree(visual, pos);
            }
            else if (biome.Index == 8)
            {
                // Biome 9: Custom Rotted Green-Brown Decayed Tree with Hanging Vines
                BuildRottedAcidTreeWithVines(visual, pos);
            }
            else if (biome.Index == 9)
            {
                // Biome 10: Pitch-Black Leafless Charred Tree with Visible Gnarled Branches
                BuildBiome10BlackLeaflessTree(visual, pos);
            }
            else if (biome.Index == 11)
            {
                // Biome 12 (Mercan Resifi): Blender-sculpted Giant Branching Coral Trees
                BuildBiome12CoralTree(visual, pos);
            }
            else if (biome.Index == 12)
            {
                // Biome 13 (Zümrüt Bambu Vadisi): Blender-sculpted Authentic Multi-Stalk Bamboo Groves
                BuildBiome13CypressTree(visual, pos);
            }
            else if (biome.Index == 13)
            {
                // Biome 14 (Çark Vadisi): Blender-sculpted Clockwork Brass Gear Trees with spinning cogwheel!
                BuildBiome14GearTree(visual, pos);
            }
            else
            {
                string treeResName = GetTreeResourceName(biome);
                var treePrefab = UnityEngine.Resources.Load<GameObject>(treeResName)
                                 ?? UnityEngine.Resources.Load<GameObject>("LowPoly_Tree");
                if (treePrefab != null)
                {
                    var treeObj = Instantiate(treePrefab, visual);
                    treeObj.name = "LowPoly_Tree";
                    treeObj.transform.localPosition = Vector3.zero;
                    treeObj.transform.localRotation = Quaternion.identity;
                    var colToRemove = treeObj.GetComponent<Collider>();
                    if (colToRemove != null) Destroy(colToRemove);
                }
                else
                {
                    // Vary tree silhouette by biome index (Oak / Conifer Pine / Tall Crystal-Canopy)
                    int shape = biome.Index % 3;
                    CreatePart(PrimitiveType.Cylinder, "Trunk", visual, new Vector3(0f, 1.05f, 0f), new Vector3(0.40f, 1.05f, 0.40f), Vector3.zero, barkMat);

                    if (shape == 0)
                    {
                        CreatePart(PrimitiveType.Sphere, "CanopyA", visual, new Vector3(0f, 2.3f, 0f), new Vector3(2.0f, 1.5f, 2.0f), Vector3.zero, foliageMat);
                        CreatePart(PrimitiveType.Sphere, "CanopyB", visual, new Vector3(0.2f, 3.05f, -0.1f), new Vector3(1.3f, 1.0f, 1.3f), Vector3.zero, foliageMat);
                    }
                    else if (shape == 1)
                    {
                        CreatePart(PrimitiveType.Cylinder, "Tier1", visual, new Vector3(0f, 1.85f, 0f), new Vector3(1.9f, 0.45f, 1.9f), Vector3.zero, foliageMat);
                        CreatePart(PrimitiveType.Cylinder, "Tier2", visual, new Vector3(0f, 2.60f, 0f), new Vector3(1.3f, 0.45f, 1.3f), Vector3.zero, foliageMat);
                        CreatePart(PrimitiveType.Sphere, "Top", visual, new Vector3(0f, 3.25f, 0f), new Vector3(0.8f, 0.9f, 0.8f), Vector3.zero, foliageMat);
                    }
                    else
                    {
                        CreatePart(PrimitiveType.Sphere, "Crown", visual, new Vector3(0f, 2.55f, 0f), new Vector3(1.75f, 1.3f, 1.75f), Vector3.zero, foliageMat);
                        CreatePart(PrimitiveType.Cube, "Spire", visual, new Vector3(-0.35f, 2.9f, 0.25f), new Vector3(0.42f, 0.95f, 0.42f), new Vector3(15f, 35f, -12f), foliageMat);
                    }
                }
            }

            var node = root.AddComponent<ResourceNode>();
            node.ConfigureDynamic(biome.WoodId, biome.WoodName, HarvestToolType.Axe, biome.BarkColor, biome.RequiredToolLevel, biome.NodeDurability, 1, 2, biome.TreeRespawnSeconds, visual);
        }

        private static string GetTreeResourceName(BiomeSpec biome)
        {
            if (biome.Index == 0) return "LowPoly_Tree";
            if (biome.Index == 3) return "LowPoly_Tree_Blue";
            if (biome.Index == 4) return "LowPoly_Tree_Winter";
            if (biome.Index == 5) return "LowPoly_Tree_Swamp";
            if (biome.Index == 6) return "LowPoly_Tree_Lollipop";
            if (biome.Index == 7) return "LowPoly_Tree_Dead";
            if (biome.Index == 8) return "LowPoly_Tree_Toxic";
            if (biome.Index == 9) return "LowPoly_Tree_Charred";
            if (biome.Index == 10) return "LowPoly_Tree_Spruce";

            string n = biome.BiomeName ?? string.Empty;
            if (n.Contains("Buz") || n.Contains("Tundra") || n.Contains("Donmuş"))
                return "LowPoly_Tree_Winter";
            if (n.Contains("Kehribar") || n.Contains("Altın") || n.Contains("Kızıl") || n.Contains("Bakır") || n.Contains("Güneş") || n.Contains("Sülfür") || n.Contains("Lav"))
                return "LowPoly_Tree_Autumn";
            if (n.Contains("Kristal") || n.Contains("Ametist") || n.Contains("Mistik") || n.Contains("Gölge") || n.Contains("Karanlık") ||
                n.Contains("Eter") || n.Contains("Nebula") || n.Contains("Kuantum") || n.Contains("Zaman") || n.Contains("Hiper") ||
                n.Contains("Hiçlik") || n.Contains("Kozmik") || n.Contains("Obsidyen"))
                return "LowPoly_Tree_Mystic";
            if (n.Contains("Mercan") || n.Contains("Kuvars") || n.Contains("Ay Taşı") || n.Contains("Mantar"))
                return "LowPoly_Tree_Spring";

            return (biome.Index % 5) switch
            {
                1 => "LowPoly_Tree_Autumn",
                2 => "LowPoly_Tree_Spring",
                3 => "LowPoly_Tree_Mystic",
                4 => "LowPoly_Tree_Winter",
                _ => "LowPoly_Tree"
            };
        }

        private static Mesh sharedLowPolyIcoMesh;
        private Material b1StatueDormantStoneMat;
        private Material b1StatueDormantMossMat;
        private Material b1StatueDormantEmblemMat;
        private Material b1StatueAwakenedMarbleMat;
        private Material b1StatueAwakenedGoldMat;

        private void EnsureBiome1StatueMaterials()
        {
            if (b1StatueDormantStoneMat != null) return;
            b1StatueDormantStoneMat  = MakeInstancedMat(stoneTemplateMat,   new Color(0.46f, 0.48f, 0.46f), 0.12f);
            b1StatueDormantMossMat   = MakeInstancedMat(foliageTemplateMat, new Color(0.24f, 0.50f, 0.18f), 0.08f);
            b1StatueDormantEmblemMat = MakeInstancedMat(stoneTemplateMat,   new Color(0.56f, 0.46f, 0.30f), 0.42f);

            b1StatueAwakenedMarbleMat = MakeInstancedMat(stoneTemplateMat, new Color(0.95f, 0.92f, 0.84f), 0.34f);
            b1StatueAwakenedGoldMat   = MakeInstancedMat(stoneTemplateMat, new Color(1.00f, 0.80f, 0.22f), 0.82f, new Color(0.32f, 0.22f, 0.03f));
            if (b1StatueAwakenedGoldMat.HasProperty("_Metallic")) b1StatueAwakenedGoldMat.SetFloat("_Metallic", 0.85f);
        }

        /// <summary>
        /// Spawns a Master Statue Construction Site inside that Master's own story biome (Biomes 5, 10, ..., 50).
        /// Initially only the biome-themed Construction Pad appears; once the player feeds that biome's Wood & Stone,
        /// the glowing golden Master Statue rises from the earth and grants the Master's permanent buff!
        /// </summary>
        private void SpawnStoryBiomeMasterStatueSite(
            Transform parent,
            Vector3 centroid,
            Vector3[] worldCorners,
            BiomeSpec biome,
            MasterNpcSpec master,
            List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome1StatueMaterials();
            // Load this biome Master's OWN unique Blender-sculpted statue silhouette (MasterStatue_0..9)!
            var statuePrefab = UnityEngine.Resources.Load<GameObject>($"MasterStatue_{master.MasterIndex}")
                            ?? UnityEngine.Resources.Load<GameObject>("Biome1_MasterStatue");
            float surfaceY = centroid.y + TopHeight * 0.5f;
            var rng = new System.Random(5051 + biome.Index * 193);

            if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.40f, 3.0f, 2.8f, rng, blockedSpots, surfaceY, out Vector3 sitePos))
            {
                sitePos = new Vector3(centroid.x, surfaceY, centroid.z);
            }

            var root = new GameObject($"MasterStatue_{master.MasterIndex + 1}_{master.Name}");
            root.transform.SetParent(parent, true);
            root.transform.position = sitePos;
            // Face the camera (-X, -Z) cleanly so the Master Statue looks majestic when built!
            root.transform.rotation = Quaternion.Euler(0f, 45f, 0f);

            var col = root.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 1.35f, 0f);
            col.radius = 0.80f;
            col.height = 2.8f;

            var visualHolder = new GameObject("StatueVisualHolder").transform;
            visualHolder.SetParent(root.transform, false);

            MeshRenderer[] mrs;
            if (statuePrefab != null)
            {
                var obj = Instantiate(statuePrefab, visualHolder);
                obj.name = $"MasterStatue_{master.MasterIndex}_FBX";
                obj.transform.localPosition = Vector3.zero;
                obj.transform.localRotation = Quaternion.identity;
                obj.transform.localScale = Vector3.one;
                foreach (var c in obj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                mrs = obj.GetComponentsInChildren<MeshRenderer>(true);
            }
            else
            {
                var p = CreatePart(PrimitiveType.Cylinder, "StatueFallback", visualHolder, new Vector3(0f, 1.1f, 0f), new Vector3(0.8f, 1.1f, 0.8f), Vector3.zero, b1StatueDormantStoneMat);
                mrs = new[] { p.GetComponent<MeshRenderer>() };
            }

            // Biome-tailored sculpted materials for THIS specific biome's Master Statue!
            Color bodyCol = Color.Lerp(biome.StoneColor, biome.GroundColor, 0.28f);
            Color trimCol = Color.Lerp(master.RobeColor, new Color(1.00f, 0.82f, 0.30f), 0.45f);
            Color auraCol = Color.Lerp(master.RobeColor, GetBiomeSignatureLightColor(biome), 0.45f);
            Material biomeBodyMat = MakeInstancedMat(stoneTemplateMat, bodyCol, 0.36f);
            Material biomeTrimMat = MakeInstancedMat(stoneTemplateMat, trimCol, 0.72f, trimCol * 0.25f);
            if (biomeTrimMat.HasProperty("_Metallic")) biomeTrimMat.SetFloat("_Metallic", 0.75f);
            Material biomeAuraMat = MakeInstancedMat(stoneTemplateMat, auraCol, 0.84f, auraCol * 2.1f);

            bool alreadyBuilt = BiomeStoryManager.Instance != null && BiomeStoryManager.Instance.IsMasterRescued(master.MasterIndex);

            var monument = root.AddComponent<MasterStatueMonument>();
            AssetScaleConfig.Register(root.transform, AssetScaleCategory.MasterStatue);
            monument.Configure(
                master,
                mrs,
                b1StatueDormantStoneMat,
                b1StatueDormantMossMat,
                b1StatueDormantEmblemMat,
                biomeBodyMat,
                biomeTrimMat,
                biomeAuraMat);
            monument.PrepareForConstruction(visualHolder, col, alreadyBuilt);

            blockedSpots.Add((sitePos, 2.55f));

            if (!alreadyBuilt)
            {
                int woodCost = 18 + biome.Index * 3;
                int stoneCost = 24 + biome.Index * 4;
                int capturedMasterIdx = master.MasterIndex;
                MasterStatueMonument capturedMonument = monument;
                MasterNpcSpec capturedMaster = master;

                GameObject padObj = CreateStatueUnlockPad(
                    parent,
                    sitePos + new Vector3(0f, 0.04f, 0f),
                    -root.transform.forward,
                    $"BuildStatue_B{biome.Index + 1}_{master.Name}",
                    biome,
                    biome.WoodId, biome.WoodName, woodCost,
                    biome.StoneId, biome.StoneName, stoneCost,
                    () =>
                    {
                        GameAudioManager.PlayIslandUnlock();
                        if (BiomeStoryManager.Instance != null)
                        {
                            BiomeStoryManager.Instance.RescueMaster(capturedMasterIdx);
                        }
                        if (capturedMonument != null)
                        {
                            capturedMonument.BuildAndAwakenWithAnimation();
                        }
                        GameplayHUD.ShowNotice($"🗿 {capturedMaster.Name} ({capturedMaster.Title}) Heykeli İnşa Edildi!  +{capturedMaster.BuffLabel}");
                    });

                monument.SetLinkedUnlockPad(padObj);
            }
        }

        private GameObject CreateStatueUnlockPad(
            Transform parent,
            Vector3 padPos,
            Vector3 facingDir,
            string zoneId,
            BiomeSpec biome,
            string woodId, string woodName, int woodAmt,
            string stoneId, string stoneName, int stoneAmt,
            System.Action onUnlocked)
        {
            var go = new GameObject($"Unlock_{zoneId}");
            go.transform.SetParent(parent, true);
            go.transform.position = padPos;
            go.transform.rotation = Quaternion.LookRotation(facingDir.sqrMagnitude > 0.01f ? facingDir.normalized : Vector3.forward, Vector3.up);
            go.transform.localScale = Vector3.one * 0.90f;

            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 1.0f, 0f);
            col.size = new Vector3(3.1f, 2.4f, 3.1f);

            GroundTextureStyle style = ProceduralGroundTextureFactory.GetStyleForBiome(biome);
            Color sigLight = GetBiomeSignatureLightColor(biome);
            Material baseStoneMat = MakeInstancedMat(stoneTemplateMat, Color.Lerp(new Color(0.46f, 0.50f, 0.48f), biome.StoneColor, 0.45f), 0.16f);
            Material trimMat      = MakeInstancedMat(barkTemplateMat,  Color.Lerp(new Color(0.56f, 0.36f, 0.18f), biome.BarkColor, 0.45f), 0.18f);
            Material innerBedMat  = MakeInstancedMat(stoneTemplateMat, biome.GroundColor * 0.45f, 0.12f);
            Material accentMat    = MakeInstancedMat(foliageTemplateMat, biome.FoliageColor, 0.16f);
            Material fillMat      = MakeInstancedMat(padFillMat != null ? padFillMat : stoneTemplateMat, sigLight, 0.65f, sigLight * 0.95f);
            Material beaconMat    = MakeInstancedMat(padFillMat != null ? padFillMat : stoneTemplateMat, new Color(1.00f, 0.86f, 0.30f), 0.78f, new Color(1.00f, 0.86f, 0.30f) * 1.25f);

            CreatePart(PrimitiveType.Cylinder, "OuterBase", go.transform, Vector3.zero, new Vector3(3.05f, 0.08f, 3.05f), Vector3.zero, baseStoneMat);
            CreatePart(PrimitiveType.Cylinder, "TrimRing", go.transform, new Vector3(0f, 0.05f, 0f), new Vector3(2.68f, 0.07f, 2.68f), Vector3.zero, trimMat);
            CreatePart(PrimitiveType.Cylinder, "InnerBed", go.transform, new Vector3(0f, 0.09f, 0f), new Vector3(2.34f, 0.06f, 2.34f), Vector3.zero, innerBedMat);
            var fill = CreatePart(PrimitiveType.Cylinder, "ProgressFill", go.transform, new Vector3(0f, 0.13f, 0f), new Vector3(0.32f, 0.05f, 0.32f), Vector3.zero, fillMat);

            GameObject beacon = BuildBiomeSpecificUnlockGate(go.transform, style, baseStoneMat, trimMat, accentMat, fillMat, beaconMat);

            var labelGo = new GameObject("CostLabel");
            labelGo.transform.SetParent(go.transform, false);
            labelGo.transform.localPosition = new Vector3(0f, 2.80f, 0.15f);
            var textMesh = labelGo.AddComponent<TextMesh>();
            textMesh.alignment = TextAlignment.Center;
            textMesh.anchor = TextAnchor.MiddleCenter;
            textMesh.fontSize = 36;
            textMesh.characterSize = 0.11f;
            textMesh.color = new Color(1.00f, 0.96f, 0.82f);

            var zone = go.AddComponent<BuildUnlockZone>();
            zone.ConfigureDynamic(zoneId, new[]
            {
                new DynamicResourceCost { resourceId = woodId, displayName = woodName, amount = woodAmt },
                new DynamicResourceCost { resourceId = stoneId, displayName = stoneName, amount = stoneAmt }
            }, onUnlocked, fill.transform, textMesh, beacon.transform);

            return go;
        }

        private Material b2MapleBarkMat;
        private Material b2MapleLeafMat;

        private void EnsureBiome2AutumnMaterials()
        {
            if (b2MapleBarkMat != null) return;
            b2MapleBarkMat = MakeInstancedMat(barkTemplateMat, new Color(0.28f, 0.16f, 0.09f), 0.10f);
            Shader leafSh = Shader.Find("LittleStorm/URP_AutumnMapleLeaf");
            if (leafSh != null)
            {
                b2MapleLeafMat = new Material(leafSh) { name = "Mat_B2_AutumnMapleLeaves", enableInstancing = true };
                b2MapleLeafMat.SetColor("_CrimsonLeaf", new Color(0.78f, 0.14f, 0.08f, 1f));
                b2MapleLeafMat.SetColor("_OrangeLeaf",  new Color(0.96f, 0.42f, 0.08f, 1f));
                b2MapleLeafMat.SetColor("_GoldenLeaf",  new Color(1.00f, 0.78f, 0.18f, 1f));
            }
            else
            {
                b2MapleLeafMat = MakeInstancedMat(foliageTemplateMat, new Color(0.95f, 0.42f, 0.08f), 0.14f);
            }
        }

        private void BuildBiome2AutumnMapleTree(Transform visual, Vector3 worldPos)
        {
            EnsureBiome2AutumnMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 31f + worldPos.z * 59f));
            int variant = seed % 3;

            var maplePrefab = UnityEngine.Resources.Load<GameObject>($"Biome2_AutumnMaple_{variant}");
            if (maplePrefab != null)
            {
                var treeObj = Instantiate(maplePrefab, visual);
                treeObj.name = $"AutumnMapleTree_{variant}";
                treeObj.transform.localPosition = Vector3.zero;
                treeObj.transform.localRotation = Quaternion.identity;
                treeObj.transform.localScale = Vector3.one * 1.04f;
                foreach (var c in treeObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in treeObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.sharedMaterials.Length >= 2)
                        mr.sharedMaterials = new[] { b2MapleBarkMat, b2MapleLeafMat };
                    else
                        mr.sharedMaterial = b2MapleLeafMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                SakuraTempleVfx.AttachAutumnFallingLeaves(visual);
                return;
            }

            CreatePart(PrimitiveType.Cylinder, "MapleTrunk", visual, new Vector3(0f, 1.0f, 0f), new Vector3(0.40f, 1.0f, 0.40f), Vector3.zero, b2MapleBarkMat);
            CreateFacetedPart("MapleCanopy", visual, new Vector3(0f, 2.8f, 0f), new Vector3(2.8f, 1.5f, 2.8f), Vector3.zero, b2MapleLeafMat);
        }

        private Material b3SakuraBarkMat;
        private Material b3SakuraBlossomLeafMat;
        private Material b3SakuraDeepPinkMat;
        private Material b3SakuraMidPinkMat;
        private Material b3SakuraBlushMat;
        private Material b3FlowerStemMat;
        private Material b3FlowerCenterMat;
        private Material b3TempleStoneMat;
        private Material b3TempleCrimsonMat;
        private Material b3TempleRoofMat;
        private Material b3TempleGoldMat;
        private Material b3TemplePlasterMat;
        private Material b3TempleLanternMat;

        private Material b4SakuraBarkMat;
        private Material b4AmethystCrystalMat;
        private Material b4CrystalLeafMat;
        private Material b4ObsStoneMat;
        private Material b4ObsSilverMat;
        private Material b4SakuraDeepPurpleMat;
        private Material b4SakuraMidPurpleMat;
        private Material b4SakuraLightLavenderMat;
        private Material b4StoneDeepBlueMat;
        private Material b4StoneBrightBlueMat;
        private Material b4StonePurpleCrystalMat;

        private Material b6SwampBarkMat;
        private Material b6SwampFoliageMat;
        private Material b6SwampMossDrapeMat;
        private Material b6SwampStoneMat;
        private Material b6SwampGlowShroomMat;
        private Material b6SwampWaterMat;
        private Material b6SwampHutWoodMat;
        private Material b6SwampHutWoodWarmMat;
        private Material b6SwampHutRoofMat;
        private Material b6SwampHutGlowMat;
        private Material b6SwampHutIronMat;

        private Material b9RottedBarkDarkMat;
        private Material b11AlpineGraniteMat;
        private Material b11AlpineMossMat;
        private Material b11CabinLogMat;
        private Material b11CabinRoofMat;
        private Material b11CabinGlowMat;

        private Material b12ReefStoneMat;
        private Material b12CoralPinkMat;
        private Material b12CoralOrangeMat;
        private Material b12CoralGlowMat;
        private Material b12LagoonWaterMat;
        private Material b12ShipHullMat;
        private Material b12ShipDeckMat;
        private Material b12ShipSailMat;
        private Material b12ShipGoldMat;

        private Material b13BarkMat;
        private Material b13CypressFolMat;
        private Material b13LavenderMat;
        private Material b13GoldFlowerMat;
        private Material b13LimestoneMat;
        private Material b13PlasterMat;
        private Material b13RoofMat;
        private Material b13SailMat;
        private Material b13GlowMat;
        private Material b9RottedBarkMossMat;
        private Material b9RottedFoliageBrownMat;
        private Material b9RottedFoliageGreenMat;
        private Material b9HangingVineMat;
        private Material b9AcidLiquidMat;
        private Material b9AcidRimMat;
        private Material b9AcidBubbleMat;

        private Material b8SandstoneRockMat;
        private Material b8PyramidMasonryMat;
        private Material b8PyramidDarkInteriorMat;
        private Material b8PyramidGoldMat;
        private Material b8SandstoneDarkMat;
        private Material b8SandstoneMidMat;
        private Material b8SandstoneLightMat;
        private Material b8CopperVeinMat;

        private Material b10CharredBlackMat;
        private Material b10ObsidianMat;
        private Material b10VolcanoRockMat;
        private Material b10BasaltAshMat;
        private Material b10MagmaCoreMat;
        private Material b10LavaFlowMat;
        private Material b10VolcanoSmokeMat;

        private static Mesh GetOrCreateLowPolyFacetedMesh()
        {
            if (sharedLowPolyIcoMesh != null) return sharedLowPolyIcoMesh;

            // True flat-shaded 20-face low-poly icosahedron (crisp hard facets, never smooth spheres)
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            Vector3[] rawVerts =
            {
                new Vector3(-1,  t,  0).normalized, new Vector3( 1,  t,  0).normalized,
                new Vector3(-1, -t,  0).normalized, new Vector3( 1, -t,  0).normalized,
                new Vector3( 0, -1,  t).normalized, new Vector3( 0,  1,  t).normalized,
                new Vector3( 0, -1, -t).normalized, new Vector3( 0,  1, -t).normalized,
                new Vector3( t,  0, -1).normalized, new Vector3( t,  0,  1).normalized,
                new Vector3(-t,  0, -1).normalized, new Vector3(-t,  0,  1).normalized
            };

            int[] faces =
            {
                0,11,5,  0,5,1,   0,1,7,   0,7,10,  0,10,11,
                1,5,9,   5,11,4,  11,10,2, 10,7,6,  7,1,8,
                3,9,4,   3,4,2,   3,2,6,   3,6,8,   3,8,9,
                4,9,5,   2,4,11,  6,2,10,  8,6,7,   9,8,1
            };

            var verts = new Vector3[faces.Length];
            var tris = new int[faces.Length];
            for (int i = 0; i < faces.Length; i++)
            {
                verts[i] = rawVerts[faces[i]] * 0.5f;
                tris[i] = i;
            }

            var mesh = new Mesh { name = "LowPolyFacetedIco" };
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            sharedLowPolyIcoMesh = mesh;
            return sharedLowPolyIcoMesh;
        }

        private GameObject CreateFacetedPart(string partName, Transform parent, Vector3 localPos, Vector3 localScale, Vector3 localEuler, Material mat)
        {
            var go = new GameObject(partName);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            go.transform.localScale = localScale;
            go.AddComponent<MeshFilter>().sharedMesh = GetOrCreateLowPolyFacetedMesh();
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
            return go;
        }

        private Material MakeInstancedMat(Material template, Color col, float smoothness = 0.14f, Color? emission = null)
        {
            var mat = new Material(template != null ? template : stoneTemplateMat);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
            if (emission.HasValue && mat.HasProperty("_EmissionColor"))
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission.Value);
            }
            mat.enableInstancing = true;
            return mat;
        }

        private void EnsureBiome3SakuraMaterials()
        {
            if (b3SakuraBarkMat != null) return;
            b3SakuraBarkMat     = MakeInstancedMat(barkTemplateMat,    new Color(0.30f, 0.17f, 0.16f), 0.10f);
            // 100% harmonious cohesive sakura pink palette (soft petal rose -> classic sakura -> sunlit blush)
            b3SakuraDeepPinkMat = MakeInstancedMat(foliageTemplateMat, new Color(0.90f, 0.50f, 0.68f), 0.14f);
            b3SakuraMidPinkMat  = MakeInstancedMat(foliageTemplateMat, new Color(1.00f, 0.72f, 0.85f), 0.16f);
            b3SakuraBlushMat    = MakeInstancedMat(foliageTemplateMat, new Color(1.00f, 0.88f, 0.94f), 0.18f);
            b3FlowerStemMat     = MakeInstancedMat(foliageTemplateMat, new Color(0.28f, 0.70f, 0.28f), 0.12f);
            b3FlowerCenterMat   = MakeInstancedMat(foliageTemplateMat, new Color(1.00f, 0.90f, 0.36f), 0.22f);

            Shader leafSh = Shader.Find("LittleStorm/URP_SakuraBlossomLeaf");
            if (leafSh != null)
            {
                b3SakuraBlossomLeafMat = new Material(leafSh) { name = "Mat_B3_SakuraBlossomLeaves", enableInstancing = true };
                b3SakuraBlossomLeafMat.SetColor("_ShadowPink",    new Color(0.88f, 0.48f, 0.68f, 1f));
                b3SakuraBlossomLeafMat.SetColor("_MainPink",      new Color(1.00f, 0.72f, 0.85f, 1f));
                b3SakuraBlossomLeafMat.SetColor("_HighlightPink", new Color(1.00f, 0.91f, 0.96f, 1f));
            }
            else
            {
                b3SakuraBlossomLeafMat = b3SakuraMidPinkMat;
            }

            b3TempleStoneMat   = MakeInstancedMat(stoneTemplateMat, new Color(0.76f, 0.74f, 0.72f), 0.14f);
            b3TempleCrimsonMat = MakeInstancedMat(barkTemplateMat,  new Color(0.80f, 0.10f, 0.12f), 0.38f);
            b3TempleRoofMat    = MakeInstancedMat(stoneTemplateMat, new Color(0.11f, 0.21f, 0.26f), 0.34f);
            b3TempleGoldMat    = MakeInstancedMat(stoneTemplateMat, new Color(1.00f, 0.78f, 0.18f), 0.80f, new Color(0.28f, 0.18f, 0.02f));
            if (b3TempleGoldMat.HasProperty("_Metallic")) b3TempleGoldMat.SetFloat("_Metallic", 0.85f);
            b3TemplePlasterMat = MakeInstancedMat(stoneTemplateMat, new Color(0.96f, 0.92f, 0.84f), 0.10f);
            b3TempleLanternMat = MakeInstancedMat(stoneTemplateMat, new Color(1.00f, 0.42f, 0.10f), 0.70f, new Color(1.00f, 0.38f, 0.08f) * 1.85f);
        }

        /// <summary>
        /// Biome 3 (Sakura Biome): 1 Grand Main Chinese Temple + Crimson Paifang Archway Gate + Stone Staircase,
        /// oriented directly toward the player's main isometric camera, flanked by 2 themed Temple characters!
        /// </summary>
        private void SpawnBiome3ChineseTemple(Transform parent, Vector3 centroid, Vector3[] worldCorners, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome3SakuraMaterials();
            float surfaceY = centroid.y + TopHeight * 0.5f;

            // Offset slightly toward back-right (+X, +Z) so the front Paifang gate & staircase open grandly toward the camera (-X, -Z)!
            Vector3 templePos = new Vector3(centroid.x + 1.1f, surfaceY, centroid.z + 1.1f);
            var tRoot = new GameObject("Biome3_GrandChineseTemple").transform;
            tRoot.SetParent(parent, true);
            AssetScaleConfig.Register(tRoot, AssetScaleCategory.ChineseTemple);
            tRoot.position = templePos;
            // FBX front is local -Z; rotating +45 deg around Y aligns local -Z to (-0.707, 0, -0.707) = directly facing main camera!
            tRoot.rotation = Quaternion.Euler(0f, 45f, 0f);

            // Solid hall collider (keeps player outside walls while allowing walking under the Paifang gate!)
            var hallCol = tRoot.gameObject.AddComponent<BoxCollider>();
            hallCol.center = new Vector3(0f, 2.2f, 0.35f);
            hallCol.size = new Vector3(5.9f, 4.4f, 4.9f);

            var templePrefab = UnityEngine.Resources.Load<GameObject>("Biome3_ChineseTemple");
            if (templePrefab != null)
            {
                var templeObj = Instantiate(templePrefab, tRoot);
                templeObj.name = "ChineseTemple_FBX";
                templeObj.transform.localPosition = Vector3.zero;
                templeObj.transform.localRotation = Quaternion.identity;
                templeObj.transform.localScale = Vector3.one * 1.06f;
                foreach (var c in templeObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in templeObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.sharedMaterials.Length >= 6)
                        mr.sharedMaterials = new[] { b3TempleStoneMat, b3TempleCrimsonMat, b3TempleRoofMat, b3TempleGoldMat, b3TemplePlasterMat, b3TempleLanternMat };
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            // Spawn 2 themed East Asian Temple Characters flanking the front entrance facing the player's screen!
            Transform priestess = SpawnTempleShrineCharacter(tRoot, new Vector3(-2.35f, 0f, -3.55f), isPriestess: true);
            Transform guardian  = SpawnTempleShrineCharacter(tRoot, new Vector3( 2.35f, 0f, -3.55f), isPriestess: false);

            var vfx = tRoot.gameObject.AddComponent<SakuraTempleVfx>();
            vfx.Initialize(priestess, guardian);

            // Hidden Separate Sakura Zen Dojo & Healing Sanctuary (far off map at 14000, 50, 14000!)
            Vector3 hiddenOrigin = new Vector3(14000f, 50f, 14000f);
            Vector3 exteriorReturnPos = tRoot.TransformPoint(new Vector3(0f, 0.25f, -6.15f));
            Vector3 interiorSpawnPos = SpawnHiddenSakuraTempleInterior(hiddenOrigin, exteriorReturnPos, 225f);

            // Glowing Crimson-Gold Entrance Portal Circle right in front of the 2 Shrine Guardians (local -Z)
            var enterGo = new GameObject("SakuraTempleEntrancePortal");
            enterGo.transform.SetParent(tRoot, false);
            enterGo.transform.localPosition = new Vector3(0f, 0.04f, -4.75f);

            var enterRing = CreatePart(PrimitiveType.Cylinder, "TemplePortalRing", enterGo.transform, Vector3.zero, new Vector3(2.85f, 0.03f, 2.85f), Vector3.zero, b3TempleGoldMat);
            if (enterRing.TryGetComponent<Collider>(out var erc)) Destroy(erc);
            if (enterRing.TryGetComponent<Renderer>(out var err)) err.shadowCastingMode = ShadowCastingMode.Off;

            var enterInner = CreatePart(PrimitiveType.Cylinder, "TemplePortalInner", enterGo.transform, new Vector3(0f, 0.015f, 0f), new Vector3(2.38f, 0.032f, 2.38f), Vector3.zero, b3TempleLanternMat);
            if (enterInner.TryGetComponent<Collider>(out var eic)) Destroy(eic);
            if (enterInner.TryGetComponent<Renderer>(out var eir)) eir.shadowCastingMode = ShadowCastingMode.Off;

            var enterTrigger = enterGo.AddComponent<SphereCollider>();
            enterTrigger.isTrigger = true;
            enterTrigger.radius = 1.65f;

            var enterPortal = enterGo.AddComponent<TownHallPortalTrigger>();
            enterPortal.Configure(interiorSpawnPos, 45f, toInterior: true, "⛩  SAKURA DOJO & ZEN TAPINAĞI", enterRing.transform);

            // Reserve space around both the main temple hall and the front Paifang archway (local -Z direction)
            blockedSpots.Add((templePos, 4.7f));
            blockedSpots.Add((templePos - tRoot.forward * 4.5f, 3.6f));
        }

        private Vector3 SpawnHiddenSakuraTempleInterior(Vector3 origin, Vector3 exteriorReturnPos, float exteriorReturnYaw)
        {
            var intRoot = new GameObject("HiddenRealm_SakuraTempleInterior").transform;
            intRoot.position = origin;
            // Face isometric camera (rotY = 45 deg):
            //   local +X = Screen RIGHT (Sauna / Jacuzzi Room!)
            //   local -X = Screen LEFT  (Dojo Training Room!)
            //   local +Z = Back Shoji Wall | local -Z = Open Camera Front & Exit Portal
            intRoot.rotation = Quaternion.Euler(0f, 45f, 0f);

            Material tatamiMat     = MakeInstancedMat(stoneTemplateMat,   new Color(0.78f, 0.70f, 0.46f), 0.14f);
            Material plankBoardMat = MakeInstancedMat(barkTemplateMat,    new Color(0.74f, 0.52f, 0.28f), 0.16f);
            Material waterMat      = MakeInstancedMat(foliageTemplateMat, new Color(0.18f, 0.88f, 0.92f), 0.80f);
            if (waterMat.HasProperty("_EmissionColor"))
            {
                waterMat.EnableKeyword("_EMISSION");
                waterMat.SetColor("_EmissionColor", new Color(0.14f, 0.82f, 0.88f) * 1.45f);
            }

            var intPrefab = UnityEngine.Resources.Load<GameObject>("Biome3_SakuraTempleInterior");
            if (intPrefab != null)
            {
                var intObj = Instantiate(intPrefab, intRoot);
                intObj.name = "SakuraTempleInterior_FBX";
                intObj.transform.localPosition = Vector3.zero;
                intObj.transform.localRotation = Quaternion.identity;
                foreach (var c in intObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in intObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Wood")) mr.sharedMaterial = b3SakuraBarkMat;
                    else if (n.Contains("Red")) mr.sharedMaterial = b3TempleCrimsonMat;
                    else if (n.Contains("Shoji")) mr.sharedMaterial = b3TemplePlasterMat;
                    else if (n.Contains("Gold")) mr.sharedMaterial = b3TempleGoldMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            // Solid interior floor & invisible perimeter + center divider walls (open doorway between Left Dojo & Right Jacuzzi!)
            var floorCol = intRoot.gameObject.AddComponent<BoxCollider>();
            floorCol.center = new Vector3(0f, -0.22f, 0f);
            floorCol.size = new Vector3(20.4f, 0.44f, 15.6f);

            AddBoundaryWall(intRoot, "WallBack",    new Vector3(0f, 2.2f, 7.5f),   new Vector3(20.4f, 4.4f, 0.8f));
            AddBoundaryWall(intRoot, "WallFront",   new Vector3(0f, 2.2f, -7.6f),  new Vector3(20.4f, 4.4f, 0.8f));
            AddBoundaryWall(intRoot, "WallLeft",    new Vector3(-9.8f, 2.2f, 0f),  new Vector3(0.8f, 4.4f, 15.6f));
            AddBoundaryWall(intRoot, "WallRight",   new Vector3(9.8f, 2.2f, 0f),   new Vector3(0.8f, 4.4f, 15.6f));
            AddBoundaryWall(intRoot, "WallDivider", new Vector3(0f, 2.1f, 4.2f),   new Vector3(0.45f, 4.2f, 6.4f));

            // Warm interior lighting for BOTH rooms
            var rightLightGo = new GameObject("TempleJacuzziLight");
            rightLightGo.transform.SetParent(intRoot, false);
            rightLightGo.transform.localPosition = new Vector3(5.0f, 4.8f, 2.4f);
            var rightLight = rightLightGo.AddComponent<Light>();
            rightLight.type = LightType.Point;
            rightLight.color = new Color(0.95f, 0.90f, 0.82f);
            rightLight.range = 24f;
            rightLight.intensity = 34f;

            var leftLightGo = new GameObject("TempleDojoLight");
            leftLightGo.transform.SetParent(intRoot, false);
            leftLightGo.transform.localPosition = new Vector3(-5.0f, 5.0f, 2.0f);
            var leftLight = leftLightGo.AddComponent<Light>();
            leftLight.type = LightType.Point;
            leftLight.color = new Color(1.00f, 0.86f, 0.64f);
            leftLight.range = 24f;
            leftLight.intensity = 34f;

            // =========================================================================
            // 1. RIGHT ROOM (+X = SCREEN RIGHT): BUBBLING SAUNA JACUZZI + 2 ANIME GIRLS
            // =========================================================================
            Vector3 poolCenter = new Vector3(5.0f, 0f, 2.65f);
            // Smooth stone jacuzzi rim ring (18 boulders around the tub!)
            for (int i = 0; i < 18; i++)
            {
                float ang = (i / 18f) * Mathf.PI * 2f;
                Vector3 rp = poolCenter + new Vector3(Mathf.Cos(ang) * 3.15f, 0.36f, Mathf.Sin(ang) * 2.75f);
                var rock = CreatePart(PrimitiveType.Sphere, $"JacuzziRim_{i}", intRoot, rp, new Vector3(1.15f, 0.72f, 1.05f), new Vector3(0f, ang * Mathf.Rad2Deg, 0f), b3TempleStoneMat);
                if (rock.TryGetComponent<Collider>(out var rc)) Destroy(rc);
            }
            // Glowing bubbling turquoise jacuzzi water surface
            var waterMesh = CreatePart(PrimitiveType.Cylinder, "JacuzziWaterSurface", intRoot, poolCenter + new Vector3(0f, 0.42f, 0f), new Vector3(6.1f, 0.36f, 5.3f), Vector3.zero, waterMat);
            if (waterMesh.TryGetComponent<Collider>(out var wc)) Destroy(wc);
            // Decorative indoor Sakura Bonsai overlooking the jacuzzi
            var bonsaiTrunk = CreatePart(PrimitiveType.Cylinder, "JacuzziBonsaiTrunk", intRoot, new Vector3(8.2f, 1.15f, 5.4f), new Vector3(0.45f, 1.15f, 0.45f), new Vector3(0f, 0f, 16f), b3SakuraBarkMat);
            if (bonsaiTrunk.TryGetComponent<Collider>(out var btc)) Destroy(btc);
            var bonsaiTop = CreatePart(PrimitiveType.Sphere, "JacuzziBonsaiBlossom", intRoot, new Vector3(7.4f, 2.45f, 5.0f), new Vector3(2.4f, 1.45f, 2.2f), Vector3.zero, b3SakuraMidPinkMat);
            if (bonsaiTop.TryGetComponent<Collider>(out var bbc)) Destroy(bbc);

            // Rising white sauna steam & jacuzzi bubbles!
            SpawnSaunaSteamParticles(intRoot, poolCenter + new Vector3(0f, 0.65f, 0f));

            // 2 Cute Anime Girls sitting WAIST-DEEP INSIDE THE JACUZZI!
            Transform girlLeft  = SpawnSaunaAnimeGirl(intRoot, poolCenter + new Vector3(-1.35f, 0.08f, 0.70f), isPinkHair: true);
            Transform girlRight = SpawnSaunaAnimeGirl(intRoot, poolCenter + new Vector3( 1.35f, 0.08f, 0.70f), isPinkHair: false);

            var jacuzziSeatAnchor = new GameObject("JacuzziPlayerSeatAnchor").transform;
            jacuzziSeatAnchor.SetParent(intRoot, false);
            jacuzziSeatAnchor.localPosition = poolCenter + new Vector3(0f, -0.18f, 0.78f);
            jacuzziSeatAnchor.localRotation = Quaternion.Euler(0f, 180f, 0f); // Facing camera in the hot tub!

            var jacuzziExitAnchor = new GameObject("JacuzziExitSpot").transform;
            jacuzziExitAnchor.SetParent(intRoot, false);
            jacuzziExitAnchor.localPosition = new Vector3(5.0f, 0.12f, -3.4f);

            // Glowing Entrance Ground Ring RIGHT IN FRONT of the Jacuzzi Pool!
            var jacuzziZoneGo = new GameObject("JacuzziEntranceRingZone");
            jacuzziZoneGo.transform.SetParent(intRoot, false);
            jacuzziZoneGo.transform.localPosition = new Vector3(5.0f, 0.06f, -1.65f);

            var jacuzziRing = CreatePart(PrimitiveType.Cylinder, "JacuzziRing", jacuzziZoneGo.transform, Vector3.zero, new Vector3(2.90f, 0.03f, 2.90f), Vector3.zero, waterMat);
            if (jacuzziRing.TryGetComponent<Collider>(out var jrc)) Destroy(jrc);
            if (jacuzziRing.TryGetComponent<Renderer>(out var jrr)) jrr.shadowCastingMode = ShadowCastingMode.Off;

            var jacuzziInner = CreatePart(PrimitiveType.Cylinder, "JacuzziRingInner", jacuzziZoneGo.transform, new Vector3(0f, 0.015f, 0f), new Vector3(2.40f, 0.032f, 2.40f), Vector3.zero, b3SakuraMidPinkMat);
            if (jacuzziInner.TryGetComponent<Collider>(out var jic)) Destroy(jic);
            if (jacuzziInner.TryGetComponent<Renderer>(out var jir)) jir.shadowCastingMode = ShadowCastingMode.Off;

            var jacuzziStation = jacuzziZoneGo.AddComponent<SakuraTempleInteriorStation>();
            jacuzziStation.ConfigureJacuzzi(jacuzziRing.transform, jacuzziSeatAnchor, jacuzziExitAnchor, girlLeft, girlRight);

            // =========================================================================
            // 2. LEFT ROOM (-X = SCREEN LEFT): DOJO TRAINING ROOM + OLD SENSEI + BOARDS
            // =========================================================================
            var tatamiFloor = CreatePart(PrimitiveType.Cube, "DojoTatamiFloor", intRoot, new Vector3(-5.0f, 0.03f, 2.2f), new Vector3(8.2f, 0.06f, 9.8f), Vector3.zero, tatamiMat);
            if (tatamiFloor.TryGetComponent<Collider>(out var tfc)) Destroy(tfc);

            // 2 Wooden Striking Boards / Target Stands for the player & Old Sensei to hit together!
            Transform boardPlayer = SpawnWoodenTrainingBoard(intRoot, new Vector3(-5.8f, 0.06f, 4.4f), plankBoardMat);
            Transform boardSensei = SpawnWoodenTrainingBoard(intRoot, new Vector3(-3.8f, 0.06f, 4.4f), plankBoardMat);

            // Old White-Bearded Sensei standing beside the player, facing the wooden boards (+Z) to strike alongside you!
            Transform senseiRoot = SpawnOldDojoSensei(intRoot, new Vector3(-3.8f, 0.08f, 2.65f), out Transform senseiStaff);
            senseiRoot.localRotation = Quaternion.identity; // Face +Z directly toward the wooden training board!

            var dojoTrainAnchor = new GameObject("DojoPlayerTrainAnchor").transform;
            dojoTrainAnchor.SetParent(intRoot, false);
            dojoTrainAnchor.localPosition = new Vector3(-5.8f, 0.08f, 2.65f);
            dojoTrainAnchor.localRotation = Quaternion.identity; // Face +Z directly toward the wooden board beside Sensei!

            var dojoExitAnchor = new GameObject("DojoExitSpot").transform;
            dojoExitAnchor.SetParent(intRoot, false);
            dojoExitAnchor.localPosition = new Vector3(-5.0f, 0.12f, -3.4f);

            // Glowing Dojo Entrance Ring right in front of the Training Area!
            var dojoGo = new GameObject("SakuraDojoTrainingZone");
            dojoGo.transform.SetParent(intRoot, false);
            dojoGo.transform.localPosition = new Vector3(-5.0f, 0.06f, -1.65f);

            var dojoRing = CreatePart(PrimitiveType.Cylinder, "DojoRing", dojoGo.transform, Vector3.zero, new Vector3(2.90f, 0.03f, 2.90f), Vector3.zero, b3TempleGoldMat);
            if (dojoRing.TryGetComponent<Collider>(out var drc)) Destroy(drc);
            if (dojoRing.TryGetComponent<Renderer>(out var drr)) drr.shadowCastingMode = ShadowCastingMode.Off;

            var dojoInner = CreatePart(PrimitiveType.Cylinder, "DojoRingInner", dojoGo.transform, new Vector3(0f, 0.015f, 0f), new Vector3(2.40f, 0.032f, 2.40f), Vector3.zero, b3TempleCrimsonMat);
            if (dojoInner.TryGetComponent<Collider>(out var dic)) Destroy(dic);
            if (dojoInner.TryGetComponent<Renderer>(out var dir)) dir.shadowCastingMode = ShadowCastingMode.Off;

            var dojoStation = dojoGo.AddComponent<SakuraTempleInteriorStation>();
            dojoStation.ConfigureDojo(dojoRing.transform, dojoTrainAnchor, dojoExitAnchor, senseiRoot, senseiStaff, new[] { boardPlayer, boardSensei });

            // =========================================================================
            // 3. FRONT DOORWAY EXIT PORTAL -> RETURNS TO BIOME 3 SAKURA TEMPLE!
            // =========================================================================
            var exitGo = new GameObject("SakuraTempleExitPortal");
            exitGo.transform.SetParent(intRoot, false);
            exitGo.transform.localPosition = new Vector3(0f, 0.04f, -6.20f);

            var exitRing = CreatePart(PrimitiveType.Cylinder, "TempleExitRing", exitGo.transform, Vector3.zero, new Vector3(2.75f, 0.03f, 2.75f), Vector3.zero, b3TempleGoldMat);
            if (exitRing.TryGetComponent<Collider>(out var xrc)) Destroy(xrc);
            if (exitRing.TryGetComponent<Renderer>(out var xrr)) xrr.shadowCastingMode = ShadowCastingMode.Off;

            var exitInner = CreatePart(PrimitiveType.Cylinder, "TempleExitInner", exitGo.transform, new Vector3(0f, 0.015f, 0f), new Vector3(2.30f, 0.032f, 2.30f), Vector3.zero, b3TempleLanternMat);
            if (exitInner.TryGetComponent<Collider>(out var xic)) Destroy(xic);
            if (exitInner.TryGetComponent<Renderer>(out var xir)) xir.shadowCastingMode = ShadowCastingMode.Off;

            var exitTrigger = exitGo.AddComponent<SphereCollider>();
            exitTrigger.isTrigger = true;
            exitTrigger.radius = 1.55f;

            var exitPortal = exitGo.AddComponent<TownHallPortalTrigger>();
            exitPortal.Configure(exteriorReturnPos, exteriorReturnYaw, toInterior: false, "🌸  SAKURA BİYOMU", exitRing.transform);

            return intRoot.TransformPoint(new Vector3(0f, 0.25f, -3.4f));
        }

        private Transform SpawnWoodenTrainingBoard(Transform parent, Vector3 localPos, Material plankMat)
        {
            var stand = new GameObject("WoodenTrainingBoard").transform;
            stand.SetParent(parent, false);
            stand.localPosition = localPos;

            // Sturdy wooden A-frame base
            CreatePart(PrimitiveType.Cube, "StandBase",  stand, new Vector3(0f, 0.08f, 0f), new Vector3(1.15f, 0.16f, 0.72f), Vector3.zero, b3SakuraBarkMat);
            CreatePart(PrimitiveType.Cube, "PostL",      stand, new Vector3(-0.46f, 0.95f, 0f), new Vector3(0.14f, 1.80f, 0.14f), Vector3.zero, b3SakuraBarkMat);
            CreatePart(PrimitiveType.Cube, "PostR",      stand, new Vector3( 0.46f, 0.95f, 0f), new Vector3(0.14f, 1.80f, 0.14f), Vector3.zero, b3SakuraBarkMat);
            CreatePart(PrimitiveType.Cube, "CrossTop",   stand, new Vector3(0f, 1.82f, 0f), new Vector3(1.12f, 0.14f, 0.16f), Vector3.zero, b3TempleCrimsonMat);
            // Thick wooden breaking plank + red martial-arts target center
            CreatePart(PrimitiveType.Cube, "StrikePlank", stand, new Vector3(0f, 1.18f, 0f), new Vector3(0.84f, 0.95f, 0.10f), Vector3.zero, plankMat);
            CreatePart(PrimitiveType.Cylinder, "TargetDot", stand, new Vector3(0f, 1.18f, -0.06f), new Vector3(0.38f, 0.02f, 0.38f), new Vector3(90f, 0f, 0f), b3TempleCrimsonMat);

            foreach (var c in stand.GetComponentsInChildren<Collider>(true)) Destroy(c);
            return stand;
        }

        private Transform SpawnSaunaAnimeGirl(Transform parent, Vector3 localPos, bool isPinkHair)
        {
            Material skinMat  = MakeInstancedMat(stoneTemplateMat,   new Color(0.98f, 0.84f, 0.76f), 0.14f);
            Material hairMat  = MakeInstancedMat(foliageTemplateMat, isPinkHair ? new Color(1.00f, 0.48f, 0.74f) : new Color(0.28f, 0.84f, 0.96f), 0.28f);
            Material towelMat = MakeInstancedMat(stoneTemplateMat,   isPinkHair ? new Color(1.00f, 0.86f, 0.92f) : new Color(0.84f, 0.96f, 0.98f), 0.16f);
            Material eyeMat   = MakeInstancedMat(barkTemplateMat,    isPinkHair ? new Color(0.36f, 0.14f, 0.56f) : new Color(0.10f, 0.42f, 0.68f), 0.40f);
            Material blushMat = MakeInstancedMat(foliageTemplateMat, new Color(1.00f, 0.48f, 0.54f), 0.12f);

            var root = new GameObject(isPinkHair ? "SaunaAnimeGirl_Sakura" : "SaunaAnimeGirl_Aqua").transform;
            root.SetParent(parent, false);
            root.localPosition = localPos;
            root.localRotation = Quaternion.Euler(0f, 180f, 0f); // Facing forward toward camera!

            // Seated sauna towel/yukata body + tucked seated legs
            CreatePart(PrimitiveType.Cylinder, "TorsoTowel", root, new Vector3(0f, 0.40f, 0f), new Vector3(0.46f, 0.36f, 0.42f), Vector3.zero, towelMat);
            CreatePart(PrimitiveType.Capsule,  "LegL",       root, new Vector3(-0.14f, 0.12f, 0.28f), new Vector3(0.16f, 0.24f, 0.16f), new Vector3(82f, 0f, 0f), skinMat);
            CreatePart(PrimitiveType.Capsule,  "LegR",       root, new Vector3( 0.14f, 0.12f, 0.28f), new Vector3(0.16f, 0.24f, 0.16f), new Vector3(82f, 0f, 0f), skinMat);
            CreatePart(PrimitiveType.Capsule,  "ArmL",       root, new Vector3(-0.28f, 0.42f, 0.06f), new Vector3(0.12f, 0.24f, 0.12f), new Vector3(24f, 0f, 14f), skinMat);
            CreatePart(PrimitiveType.Capsule,  "ArmR",       root, new Vector3( 0.28f, 0.42f, 0.06f), new Vector3(0.12f, 0.24f, 0.12f), new Vector3(24f, 0f, -14f), skinMat);

            // Stylized big anime head, bangs, expressive eyes, blush & twin-tails / bob!
            CreatePart(PrimitiveType.Sphere, "Head",   root, new Vector3(0f, 0.96f, 0f), new Vector3(0.50f, 0.50f, 0.48f), Vector3.zero, skinMat);
            CreatePart(PrimitiveType.Sphere, "HairTop", root, new Vector3(0f, 1.04f, -0.04f), new Vector3(0.55f, 0.44f, 0.54f), Vector3.zero, hairMat);
            CreatePart(PrimitiveType.Sphere, "EyeL",   root, new Vector3(-0.12f, 0.94f, 0.21f), new Vector3(0.10f, 0.13f, 0.05f), Vector3.zero, eyeMat);
            CreatePart(PrimitiveType.Sphere, "EyeR",   root, new Vector3( 0.12f, 0.94f, 0.21f), new Vector3(0.10f, 0.13f, 0.05f), Vector3.zero, eyeMat);
            CreatePart(PrimitiveType.Sphere, "BlushL", root, new Vector3(-0.17f, 0.86f, 0.19f), new Vector3(0.08f, 0.04f, 0.04f), Vector3.zero, blushMat);
            CreatePart(PrimitiveType.Sphere, "BlushR", root, new Vector3( 0.17f, 0.86f, 0.19f), new Vector3(0.08f, 0.04f, 0.04f), Vector3.zero, blushMat);
            // Folded white sauna head towel perched cute on top!
            CreatePart(PrimitiveType.Cube, "HeadTowel", root, new Vector3(0f, 1.28f, 0.02f), new Vector3(0.28f, 0.08f, 0.20f), new Vector3(0f, 0f, isPinkHair ? 8f : -8f), towelMat);

            if (isPinkHair)
            {
                // Cute twin-tails
                CreatePart(PrimitiveType.Capsule, "TwinTailL", root, new Vector3(-0.34f, 0.86f, -0.06f), new Vector3(0.16f, 0.34f, 0.16f), new Vector3(0f, 0f, 16f), hairMat);
                CreatePart(PrimitiveType.Capsule, "TwinTailR", root, new Vector3( 0.34f, 0.86f, -0.06f), new Vector3(0.16f, 0.34f, 0.16f), new Vector3(0f, 0f, -16f), hairMat);
            }
            else
            {
                // Long flowing turquoise side locks
                CreatePart(PrimitiveType.Capsule, "BackHair", root, new Vector3(0f, 0.78f, -0.22f), new Vector3(0.46f, 0.38f, 0.22f), Vector3.zero, hairMat);
            }

            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Destroy(c);
            return root;
        }

        private Transform SpawnOldDojoSensei(Transform parent, Vector3 localPos, out Transform staffPivot)
        {
            Material skinMat  = MakeInstancedMat(stoneTemplateMat, new Color(0.92f, 0.76f, 0.64f), 0.14f);
            Material whiteMat = MakeInstancedMat(stoneTemplateMat, new Color(0.96f, 0.96f, 0.98f), 0.16f);
            Material robeMat  = MakeInstancedMat(stoneTemplateMat, new Color(0.94f, 0.90f, 0.82f), 0.16f);

            var root = new GameObject("DojoOldSensei").transform;
            root.SetParent(parent, false);
            root.localPosition = localPos;
            root.localRotation = Quaternion.Euler(0f, 180f, 0f); // Facing forward toward the training mat!

            CreatePart(PrimitiveType.Cylinder, "SenseiRobe",  root, new Vector3(0f, 0.54f, 0f), new Vector3(0.58f, 0.54f, 0.54f), Vector3.zero, robeMat);
            CreatePart(PrimitiveType.Cylinder, "SenseiBelt",  root, new Vector3(0f, 0.78f, 0f), new Vector3(0.56f, 0.09f, 0.52f), Vector3.zero, b3TempleCrimsonMat);
            CreatePart(PrimitiveType.Sphere,   "SenseiHead",  root, new Vector3(0f, 1.38f, 0f), new Vector3(0.42f, 0.44f, 0.42f), Vector3.zero, skinMat);
            // Long flowing white beard & bushy white eyebrows!
            CreatePart(PrimitiveType.Capsule,  "WhiteBeard",  root, new Vector3(0f, 1.04f, 0.18f), new Vector3(0.24f, 0.34f, 0.16f), new Vector3(-10f, 0f, 0f), whiteMat);
            CreatePart(PrimitiveType.Cube,     "BrowL",       root, new Vector3(-0.10f, 1.46f, 0.20f), new Vector3(0.14f, 0.05f, 0.06f), new Vector3(0f, 0f, -12f), whiteMat);
            CreatePart(PrimitiveType.Cube,     "BrowR",       root, new Vector3( 0.10f, 1.46f, 0.20f), new Vector3(0.14f, 0.05f, 0.06f), new Vector3(0f, 0f, 12f), whiteMat);
            CreatePart(PrimitiveType.Sphere,   "WhiteHair",   root, new Vector3(0f, 1.50f, -0.06f), new Vector3(0.44f, 0.26f, 0.44f), Vector3.zero, whiteMat);

            // Pivoted right arm + wooden training bo-staff for lively coaching animation!
            var staffGo = new GameObject("SenseiStaffPivot").transform;
            staffGo.SetParent(root, false);
            staffGo.localPosition = new Vector3(0.42f, 1.02f, 0.16f);
            CreatePart(PrimitiveType.Cylinder, "BoStaff", staffGo, new Vector3(0f, 0.12f, 0.12f), new Vector3(0.06f, 1.15f, 0.06f), new Vector3(14f, 0f, 0f), b3SakuraBarkMat);
            staffPivot = staffGo;

            foreach (var c in root.GetComponentsInChildren<Collider>(true)) Destroy(c);
            return root;
        }

        private static void SpawnSaunaSteamParticles(Transform parent, Vector3 localPos)
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var psGo = new GameObject("SaunaSteamVfx");
            psGo.transform.SetParent(parent, false);
            psGo.transform.localPosition = localPos;
            var ps = psGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.duration = 4f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(2.2f, 3.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.35f, 0.75f);
            main.startColor = new Color(1f, 1f, 1f, 0.35f);
            main.maxParticles = 24;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var em = ps.emission;
            em.rateOverTime = 6f;

            var sh = ps.shape;
            sh.shapeType = ParticleSystemShapeType.Sphere;
            sh.radius = 0.55f;

            var rend = psGo.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                var mat = new Material(urpLit);
                if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
                mat.SetColor("_BaseColor", new Color(0.96f, 0.98f, 1f, 0.32f));
                rend.sharedMaterial = mat;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }
            ps.Play();
        }

        private Transform SpawnTempleShrineCharacter(Transform templeRoot, Vector3 localPos, bool isPriestess)
        {
            Material skinMat = MakeInstancedMat(stoneTemplateMat, new Color(0.96f, 0.80f, 0.68f), 0.14f);
            Material hairMat = MakeInstancedMat(barkTemplateMat,  new Color(0.08f, 0.07f, 0.09f), 0.25f);
            Material jadeMat = MakeInstancedMat(stoneTemplateMat, new Color(0.14f, 0.46f, 0.42f), 0.28f);

            var ch = new GameObject(isPriestess ? "TempleCharacter_SakuraPriestess" : "TempleCharacter_ImperialGuardian").transform;
            ch.SetParent(templeRoot, false);
            ch.localPosition = localPos;
            ch.localRotation = Quaternion.Euler(0f, 180f, 0f); // Face local -Z (directly toward player screen!)

            if (isPriestess)
            {
                // Sakura Temple Priestess (Miko / Hanfu Shrine Maiden) with crimson-ivory silk robe & glowing lantern staff
                CreatePart(PrimitiveType.Cylinder, "RobeSkirt",  ch, new Vector3(0f, 0.46f, 0f), new Vector3(0.56f, 0.46f, 0.56f), Vector3.zero, b3TempleCrimsonMat);
                CreatePart(PrimitiveType.Cylinder, "UpperTunic", ch, new Vector3(0f, 1.05f, 0f), new Vector3(0.42f, 0.30f, 0.36f), Vector3.zero, b3TemplePlasterMat);
                CreatePart(PrimitiveType.Cylinder, "GoldSash",   ch, new Vector3(0f, 0.84f, 0f), new Vector3(0.46f, 0.08f, 0.40f), Vector3.zero, b3TempleGoldMat);
                // Flowing wide silk sleeves
                CreatePart(PrimitiveType.Cube, "SleeveL", ch, new Vector3(-0.34f, 0.96f, 0.05f), new Vector3(0.22f, 0.44f, 0.24f), new Vector3(12f, 0f, 16f), b3TemplePlasterMat);
                CreatePart(PrimitiveType.Cube, "SleeveR", ch, new Vector3( 0.34f, 0.96f, 0.08f), new Vector3(0.22f, 0.44f, 0.24f), new Vector3(-18f, 0f, -14f), b3TemplePlasterMat);
                // Head, dark chignon bun + pink sakura hair ornament
                CreatePart(PrimitiveType.Sphere, "Head",       ch, new Vector3(0f, 1.54f, 0f), new Vector3(0.38f, 0.40f, 0.38f), Vector3.zero, skinMat);
                CreatePart(PrimitiveType.Sphere, "HairCap",    ch, new Vector3(0f, 1.60f, -0.04f), new Vector3(0.41f, 0.34f, 0.40f), Vector3.zero, hairMat);
                CreatePart(PrimitiveType.Sphere, "HairBun",    ch, new Vector3(0f, 1.84f, -0.10f), new Vector3(0.22f, 0.20f, 0.22f), Vector3.zero, hairMat);
                CreatePart(PrimitiveType.Sphere, "SakuraPin",  ch, new Vector3(0.14f, 1.78f, 0.06f), new Vector3(0.14f, 0.14f, 0.10f), Vector3.zero, b3SakuraMidPinkMat);
                // Ceremonial wooden staff holding a glowing warm red paper lantern!
                CreatePart(PrimitiveType.Cylinder, "LanternStaff", ch, new Vector3(0.46f, 1.05f, 0.22f), new Vector3(0.05f, 1.05f, 0.05f), new Vector3(6f, 0f, -4f), b3SakuraBarkMat);
                CreatePart(PrimitiveType.Cube,     "StaffArm",     ch, new Vector3(0.46f, 2.02f, 0.38f), new Vector3(0.05f, 0.05f, 0.36f), Vector3.zero, b3TempleGoldMat);
                CreatePart(PrimitiveType.Cylinder, "HandLantern",  ch, new Vector3(0.46f, 1.78f, 0.52f), new Vector3(0.22f, 0.18f, 0.22f), Vector3.zero, b3TempleLanternMat);
            }
            else
            {
                // Imperial Temple Guardian Warrior with crimson-gold armor, jade robe, conical bamboo-gold hat & golden halberd
                CreatePart(PrimitiveType.Cylinder, "WarriorRobe",  ch, new Vector3(0f, 0.46f, 0f), new Vector3(0.54f, 0.46f, 0.50f), Vector3.zero, jadeMat);
                CreatePart(PrimitiveType.Cube,     "ChestArmor",   ch, new Vector3(0f, 1.06f, 0f), new Vector3(0.56f, 0.56f, 0.38f), Vector3.zero, b3TempleCrimsonMat);
                CreatePart(PrimitiveType.Cube,     "GoldChest",    ch, new Vector3(0f, 1.08f, 0.20f), new Vector3(0.36f, 0.32f, 0.06f), Vector3.zero, b3TempleGoldMat);
                CreatePart(PrimitiveType.Sphere,   "PauldronL",    ch, new Vector3(-0.36f, 1.24f, 0f), new Vector3(0.26f, 0.22f, 0.28f), Vector3.zero, b3TempleGoldMat);
                CreatePart(PrimitiveType.Sphere,   "PauldronR",    ch, new Vector3( 0.36f, 1.24f, 0f), new Vector3(0.26f, 0.22f, 0.28f), Vector3.zero, b3TempleGoldMat);
                CreatePart(PrimitiveType.Cylinder, "ArmL",         ch, new Vector3(-0.36f, 0.92f, 0.04f), new Vector3(0.14f, 0.32f, 0.14f), new Vector3(0f, 0f, 10f), b3TempleCrimsonMat);
                CreatePart(PrimitiveType.Cylinder, "ArmR",         ch, new Vector3( 0.38f, 0.96f, 0.14f), new Vector3(0.14f, 0.32f, 0.14f), new Vector3(-22f, 0f, -10f), b3TempleCrimsonMat);
                // Head & iconic conical East Asian straw/gold temple guardian hat!
                CreatePart(PrimitiveType.Sphere,   "Head",         ch, new Vector3(0f, 1.56f, 0f), new Vector3(0.38f, 0.40f, 0.38f), Vector3.zero, skinMat);
                CreatePart(PrimitiveType.Cylinder, "ConicalHatA",  ch, new Vector3(0f, 1.78f, 0f), new Vector3(0.92f, 0.05f, 0.92f), Vector3.zero, b3TempleGoldMat);
                CreatePart(PrimitiveType.Cylinder, "ConicalHatB",  ch, new Vector3(0f, 1.88f, 0f), new Vector3(0.58f, 0.07f, 0.58f), Vector3.zero, b3TempleCrimsonMat);
                CreatePart(PrimitiveType.Sphere,   "HatFinial",    ch, new Vector3(0f, 2.00f, 0f), new Vector3(0.16f, 0.16f, 0.16f), Vector3.zero, b3TempleGoldMat);
                // Tall ceremonial Temple Guan Dao / Golden Halberd held at attention
                CreatePart(PrimitiveType.Cylinder, "HalberdShaft", ch, new Vector3(0.48f, 1.25f, 0.24f), new Vector3(0.055f, 1.25f, 0.055f), Vector3.zero, b3TempleCrimsonMat);
                CreatePart(PrimitiveType.Cube,     "HalberdBlade", ch, new Vector3(0.48f, 2.62f, 0.28f), new Vector3(0.06f, 0.56f, 0.22f), new Vector3(8f, 0f, 0f), b3TempleGoldMat);
                CreatePart(PrimitiveType.Sphere,   "HalberdTassel",ch, new Vector3(0.48f, 2.28f, 0.24f), new Vector3(0.14f, 0.20f, 0.14f), Vector3.zero, b3TempleLanternMat);
            }

            return ch;
        }

        /// <summary>
        /// Biome 3 (Sakura Biome): Realistic leafy cherry-blossom tree (alpha-cutout 5-petal blossom leaf cards + wind flutter + falling petals!).
        /// </summary>
        private void BuildBiome3PinkSakuraTree(Transform visual, Vector3 worldPos)
        {
            EnsureBiome3SakuraMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 41f + worldPos.z * 67f));
            int variant = seed % 3;

            var sakuraPrefab = UnityEngine.Resources.Load<GameObject>($"Biome3_SakuraTree_{variant}");
            if (sakuraPrefab != null)
            {
                var treeObj = Instantiate(sakuraPrefab, visual);
                treeObj.name = $"LeafySakuraTree_{variant}";
                treeObj.transform.localPosition = Vector3.zero;
                treeObj.transform.localRotation = Quaternion.identity;
                treeObj.transform.localScale = Vector3.one * 1.04f;
                foreach (var c in treeObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in treeObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.sharedMaterials.Length >= 2)
                        mr.sharedMaterials = new[] { b3SakuraBarkMat, b3SakuraBlossomLeafMat };
                    else
                        mr.sharedMaterial = b3SakuraBlossomLeafMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                // Live falling pink sakura petals drifting down from the branches!
                SakuraTempleVfx.AttachTreeFallingPetals(visual);
                return;
            }

            // Fallback if FBX hasn't imported yet
            CreatePart(PrimitiveType.Cylinder, "SakuraTrunk", visual, new Vector3(0f, 1.0f, 0f), new Vector3(0.38f, 1.0f, 0.38f), Vector3.zero, b3SakuraBarkMat);
            CreateFacetedPart("SakuraCanopy", visual, new Vector3(0f, 2.75f, 0f), new Vector3(2.8f, 1.4f, 2.8f), Vector3.zero, b3SakuraMidPinkMat);
        }

        /// <summary>
        /// Biome 3 (Sakura Biome): Scatters organic 3D pink cherry-blossom flower clusters & fallen petals
        /// unevenly across every parcel so the meadow is overflowing with pink flowers.
        /// </summary>
        private void SpawnBiome3SakuraFlowers(Transform parent, Vector3 centroid, Vector3[] worldCorners, int orderIndex, Vector2Int coord, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome3SakuraMaterials();
            int seed = (orderIndex + 11) * 49157 ^ (coord.x + 19) * 98317 ^ (coord.y + 37) * 196613;
            var rng = new System.Random(seed);
            float surfaceY = centroid.y + TopHeight * 0.5f;

            var flowerGroup = new GameObject($"SakuraFlowers_P{orderIndex}").transform;
            flowerGroup.SetParent(parent, true);
            flowerGroup.position = Vector3.zero;

            // 16 scattered organic flower patches per parcel (each patch has 3-5 tiny 3D pink blossoms + fallen petals)
            int patchCount = 16;
            for (int p = 0; p < patchCount; p++)
            {
                float ang = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float dist = Mathf.Sqrt((float)rng.NextDouble()) * (HexRadius * 0.80f);
                Vector3 patchPos = new Vector3(centroid.x + Mathf.Cos(ang) * dist, surfaceY, centroid.z + Mathf.Sin(ang) * dist);
                if (ComputeMinEdgeDistance(patchPos, worldCorners) < 0.85f) continue;

                int blossoms = 3 + (rng.Next(3));
                for (int b = 0; b < blossoms; b++)
                {
                    float ba = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    float bd = (float)rng.NextDouble() * 0.85f;
                    Vector3 bPos = patchPos + new Vector3(Mathf.Cos(ba) * bd, 0f, Mathf.Sin(ba) * bd);
                    float h = 0.14f + (float)rng.NextDouble() * 0.16f;
                    float r = 0.13f + (float)rng.NextDouble() * 0.11f;
                    Material petalMat = (b % 3 == 0) ? b3SakuraDeepPinkMat : ((b % 3 == 1) ? b3SakuraMidPinkMat : b3SakuraBlushMat);

                    // Tiny green stem + sculpted 3D pink blossom head + warm golden pollen center
                    CreatePart(PrimitiveType.Cylinder, $"Stem_{p}_{b}", flowerGroup, bPos + new Vector3(0f, h * 0.5f, 0f), new Vector3(0.035f, h * 0.5f, 0.035f), Vector3.zero, b3FlowerStemMat);
                    CreatePart(PrimitiveType.Sphere, $"Blossom_{p}_{b}", flowerGroup, bPos + new Vector3(0f, h + 0.02f, 0f), new Vector3(r * 1.45f, r * 0.52f, r * 1.45f), new Vector3(0f, (float)rng.NextDouble() * 180f, 0f), petalMat);
                    if (b == 0)
                    {
                        CreatePart(PrimitiveType.Sphere, $"Center_{p}", flowerGroup, bPos + new Vector3(0f, h + 0.055f, 0f), new Vector3(r * 0.45f, r * 0.35f, r * 0.45f), Vector3.zero, b3FlowerCenterMat);
                    }
                }
            }
        }

        private void EnsureBiome4SakuraMaterials()
        {
            if (b4SakuraBarkMat != null) return;
            b4SakuraBarkMat          = MakeInstancedMat(barkTemplateMat,    new Color(0.20f, 0.14f, 0.28f), 0.22f);
            b4SakuraDeepPurpleMat    = MakeInstancedMat(foliageTemplateMat, new Color(0.46f, 0.14f, 0.72f), 0.12f);
            b4SakuraMidPurpleMat     = MakeInstancedMat(foliageTemplateMat, new Color(0.68f, 0.24f, 0.90f), 0.14f);
            b4SakuraLightLavenderMat = MakeInstancedMat(foliageTemplateMat, new Color(0.86f, 0.52f, 1.00f), 0.16f);
            b4StoneDeepBlueMat       = MakeInstancedMat(stoneTemplateMat,   new Color(0.16f, 0.14f, 0.28f), 0.28f);
            b4StoneBrightBlueMat     = MakeInstancedMat(stoneTemplateMat,   new Color(0.28f, 0.54f, 0.96f), 0.35f);
            b4StonePurpleCrystalMat  = MakeInstancedMat(stoneTemplateMat,   new Color(0.62f, 0.24f, 0.94f), 0.45f, new Color(0.26f, 0.08f, 0.45f));

            b4ObsStoneMat  = MakeInstancedMat(stoneTemplateMat, new Color(0.17f, 0.14f, 0.28f), 0.22f);
            b4ObsSilverMat = MakeInstancedMat(stoneTemplateMat, new Color(0.86f, 0.80f, 0.98f), 0.84f, new Color(0.14f, 0.10f, 0.24f));
            if (b4ObsSilverMat.HasProperty("_Metallic")) b4ObsSilverMat.SetFloat("_Metallic", 0.85f);

            Shader crySh = Shader.Find("LittleStorm/URP_AmethystCrystal");
            b4AmethystCrystalMat = crySh != null
                ? new Material(crySh) { name = "Mat_B4_AmethystCrystal", enableInstancing = true }
                : b4StonePurpleCrystalMat;

            Shader leafSh = Shader.Find("LittleStorm/URP_CrystalFoliageLeaf");
            b4CrystalLeafMat = leafSh != null
                ? new Material(leafSh) { name = "Mat_B4_CrystalFoliageLeaves", enableInstancing = true }
                : b4SakuraMidPurpleMat;
        }

        /// <summary>
        /// Biome 4 (Purple Crystalline Realm): Grand Amethyst Crystal Observatory with carved runic arches,
        /// levitating spinning crystal core, 4 orbiting shards, and violet starlight sparkles.
        /// </summary>
        private void SpawnBiome4CrystalObservatory(Transform parent, Vector3 centroid, Vector3[] worldCorners, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome4SakuraMaterials();
            float surfaceY = centroid.y + TopHeight * 0.5f;
            Vector3 obsPos = new Vector3(centroid.x, surfaceY, centroid.z);

            var oRoot = new GameObject("Biome4_CrystalObservatory").transform;
            oRoot.SetParent(parent, true);
            AssetScaleConfig.Register(oRoot, AssetScaleCategory.WizardTower);
            oRoot.position = obsPos;
            oRoot.rotation = Quaternion.Euler(0f, 45f, 0f);

            var col = oRoot.gameObject.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 2.5f, 0f);
            col.radius = 2.65f;
            col.height = 5.4f;

            var obsPrefab = UnityEngine.Resources.Load<GameObject>("Biome4_CrystalObservatory");
            if (obsPrefab != null)
            {
                var obsObj = Instantiate(obsPrefab, oRoot);
                obsObj.name = "CrystalObservatory_FBX";
                obsObj.transform.localPosition = Vector3.zero;
                obsObj.transform.localRotation = Quaternion.identity;
                obsObj.transform.localScale = Vector3.one * 1.08f;
                foreach (var c in obsObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in obsObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Stone")) mr.sharedMaterial = b4ObsStoneMat;
                    else if (n.Contains("Trim")) mr.sharedMaterial = b4ObsSilverMat;
                    else if (n.Contains("Crystal")) mr.sharedMaterial = b4AmethystCrystalMat;
                    else if (mr.sharedMaterials.Length >= 3)
                        mr.sharedMaterials = new[] { b4ObsStoneMat, b4ObsSilverMat, b4AmethystCrystalMat };
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            var vfx = oRoot.gameObject.AddComponent<CrystalObservatoryVfx>();
            vfx.Initialize(b4AmethystCrystalMat);

            blockedSpots.Add((obsPos, 4.45f));
        }

        private void EnsureBiome9AcidMaterials()
        {
            if (b9RottedBarkDarkMat != null) return;
            b9RottedBarkDarkMat    = MakeInstancedMat(barkTemplateMat,    new Color(0.24f, 0.17f, 0.10f), 0.06f);
            b9RottedBarkMossMat    = MakeInstancedMat(barkTemplateMat,    new Color(0.22f, 0.30f, 0.12f), 0.08f);
            b9RottedFoliageBrownMat = MakeInstancedMat(foliageTemplateMat, new Color(0.32f, 0.26f, 0.11f), 0.08f);
            b9RottedFoliageGreenMat = MakeInstancedMat(foliageTemplateMat, new Color(0.26f, 0.48f, 0.13f), 0.10f);
            b9HangingVineMat       = MakeInstancedMat(foliageTemplateMat, new Color(0.30f, 0.58f, 0.14f), 0.12f);
            b9AcidRimMat           = MakeInstancedMat(stoneTemplateMat,   new Color(0.16f, 0.15f, 0.10f), 0.08f);
            Shader acidSh          = Shader.Find("LittleStorm/URP_FlowingAcid");
            b9AcidLiquidMat        = acidSh != null
                ? new Material(acidSh) { name = "Mat_B9_FlowingAcid", enableInstancing = true }
                : MakeInstancedMat(stoneTemplateMat, new Color(0.28f, 0.72f, 0.08f), 0.75f, new Color(0.22f, 0.68f, 0.06f) * 1.25f);
            b9AcidBubbleMat        = MakeInstancedMat(stoneTemplateMat,   new Color(0.76f, 1.00f, 0.32f), 0.85f, new Color(0.55f, 1.00f, 0.18f) * 1.6f);
        }

        private void EnsureBiome8DesertMaterials()
        {
            if (b8SandstoneDarkMat != null) return;
            b8SandstoneDarkMat  = MakeInstancedMat(stoneTemplateMat, new Color(0.58f, 0.28f, 0.14f), 0.14f);
            b8SandstoneMidMat   = MakeInstancedMat(stoneTemplateMat, new Color(0.80f, 0.48f, 0.22f), 0.16f);
            b8SandstoneLightMat = MakeInstancedMat(stoneTemplateMat, new Color(0.94f, 0.72f, 0.40f), 0.18f);
            b8CopperVeinMat     = MakeInstancedMat(stoneTemplateMat, new Color(0.88f, 0.44f, 0.12f), 0.48f);

            b8PyramidDarkInteriorMat = MakeInstancedMat(stoneTemplateMat, new Color(0.035f, 0.025f, 0.025f), 0.05f);
            b8PyramidGoldMat         = MakeInstancedMat(stoneTemplateMat, new Color(1.00f, 0.78f, 0.20f), 0.78f, new Color(0.28f, 0.18f, 0.02f));
            if (b8PyramidGoldMat.HasProperty("_Metallic")) b8PyramidGoldMat.SetFloat("_Metallic", 0.85f);

            Shader sandSh = Shader.Find("LittleStorm/URP_DesertSandstone");
            if (sandSh != null)
            {
                b8SandstoneRockMat = new Material(sandSh) { name = "Mat_B8_DesertSandstoneRock", enableInstancing = true };
                b8SandstoneRockMat.SetColor("_SandRed",   new Color(0.68f, 0.36f, 0.18f, 1f));
                b8SandstoneRockMat.SetColor("_SandOchre", new Color(0.82f, 0.56f, 0.28f, 1f));
                b8SandstoneRockMat.SetColor("_SandBeige", new Color(0.90f, 0.72f, 0.44f, 1f));
                b8SandstoneRockMat.SetFloat("_StrataScale", 1.75f);
                b8SandstoneRockMat.SetFloat("_BumpStrength", 0.92f);
                b8SandstoneRockMat.SetFloat("_BlockGridStrength", 0.0f);

                b8PyramidMasonryMat = new Material(sandSh) { name = "Mat_B8_AncientPyramidMasonry", enableInstancing = true };
                b8PyramidMasonryMat.SetColor("_SandRed",   new Color(0.76f, 0.52f, 0.26f, 1f));
                b8PyramidMasonryMat.SetColor("_SandOchre", new Color(0.88f, 0.68f, 0.36f, 1f));
                b8PyramidMasonryMat.SetColor("_SandBeige", new Color(0.95f, 0.82f, 0.52f, 1f));
                b8PyramidMasonryMat.SetFloat("_StrataScale", 1.8f);
                b8PyramidMasonryMat.SetFloat("_BumpStrength", 0.62f);
                b8PyramidMasonryMat.SetFloat("_BlockGridStrength", 0.85f);
            }
            else
            {
                b8SandstoneRockMat = b8SandstoneMidMat;
                b8PyramidMasonryMat = b8SandstoneLightMat;
            }
        }

        /// <summary>
        /// Biome 8 (Desert): Blender-sculpted realistic wind-carved horizontal-strata desert sandstone rocks.
        /// </summary>
        private void BuildBiome8DesertCanyonStone(Transform visual, Vector3 worldPos)
        {
            EnsureBiome8DesertMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 47f + worldPos.z * 61f));
            int variant = seed % 3;

            var rockPrefab = UnityEngine.Resources.Load<GameObject>($"Biome8_DesertRock_{variant}");
            if (rockPrefab != null)
            {
                var mainObj = Instantiate(rockPrefab, visual);
                mainObj.name = $"DesertSandstoneRock_{variant}";
                mainObj.transform.localPosition = Vector3.zero;
                mainObj.transform.localRotation = Quaternion.Euler(0f, (seed * 41) % 360, 0f);
                mainObj.transform.localScale = Vector3.one * 0.94f;
                foreach (var c in mainObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in mainObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.sharedMaterial = b8SandstoneRockMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            // Fallback if FBX hasn't imported yet
            CreateFacetedPart("DesertRockFallback", visual, new Vector3(0f, 0.58f, 0f), new Vector3(1.65f, 1.15f, 1.45f), Vector3.zero, b8SandstoneRockMat);
        }

        /// <summary>
        /// Biome 8 (Desert): Monumental 7-tier Stepped Ancient Pyramid with grand entrance portal,
        /// golden summit pyramidion, stone staircase, and twin flickering desert torches (2 parcels in Biome 8).
        /// </summary>
        private void SpawnBiome8Pyramid(Transform parent, Vector3 centroid, Vector3[] worldCorners, int parcelIndexInBiome, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome8DesertMaterials();
            var rng = new System.Random(8001 + parcelIndexInBiome * 149);
            float surfaceY = centroid.y + TopHeight * 0.5f;

            float clearanceRadius = 4.25f;
            if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.38f, 4.0f, clearanceRadius, rng, blockedSpots, surfaceY, out Vector3 pyrPos))
            {
                pyrPos = new Vector3(centroid.x, surfaceY, centroid.z);
            }

            var pRoot = new GameObject($"Biome8_AncientPyramid_P{parcelIndexInBiome}").transform;
            pRoot.SetParent(parent, true);
            AssetScaleConfig.Register(pRoot, AssetScaleCategory.Pyramid);
            pRoot.position = new Vector3(pyrPos.x, surfaceY, pyrPos.z);
            // Face the entrance gracefully toward the parcel center / player approach
            Vector3 toCenter = centroid - pyrPos;
            toCenter.y = 0f;
            float faceYaw = toCenter.sqrMagnitude > 0.25f ? Mathf.Atan2(toCenter.x, toCenter.z) * Mathf.Rad2Deg : (parcelIndexInBiome == 2 ? 155f : 210f);
            pRoot.rotation = Quaternion.Euler(0f, faceYaw, 0f);

            var col = pRoot.gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 2.3f, 0f);
            col.size = new Vector3(5.8f, 4.6f, 5.8f);

            int variant = parcelIndexInBiome == 2 ? 0 : 1;
            float baseHalf = variant == 0 ? 3.25f : 3.05f;
            var pyrPrefab = UnityEngine.Resources.Load<GameObject>($"Biome8_Pyramid_{variant}");
            if (pyrPrefab != null)
            {
                var pyrObj = Instantiate(pyrPrefab, pRoot);
                pyrObj.name = $"SteppedPyramid_FBX_{variant}";
                pyrObj.transform.localPosition = Vector3.zero;
                pyrObj.transform.localRotation = Quaternion.identity;
                pyrObj.transform.localScale = Vector3.one;
                foreach (var c in pyrObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in pyrObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    int matCount = mr.sharedMaterials.Length;
                    if (matCount >= 3)
                        mr.sharedMaterials = new[] { b8PyramidMasonryMat, b8PyramidDarkInteriorMat, b8PyramidGoldMat };
                    else if (matCount == 2)
                        mr.sharedMaterials = new[] { b8PyramidMasonryMat, b8PyramidGoldMat };
                    else
                        mr.sharedMaterial = b8PyramidMasonryMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            // Twin flickering temple torches atop the carved entrance torch pedestals
            float torchZ = baseHalf * 0.94f + 1.45f;
            var vfx = pRoot.gameObject.AddComponent<PyramidTorchVfx>();
            vfx.Initialize(new Vector3(-1.55f, 1.46f, torchZ), new Vector3(1.55f, 1.46f, torchZ));

            blockedSpots.Add((pyrPos, clearanceRadius + 0.85f));
        }

        private void EnsureBiome10VolcanicMaterials()
        {
            if (b10CharredBlackMat != null) return;
            b10CharredBlackMat = MakeInstancedMat(barkTemplateMat,  new Color(0.045f, 0.042f, 0.050f), 0.08f);
            b10BasaltAshMat    = MakeInstancedMat(stoneTemplateMat, new Color(0.15f,  0.135f, 0.145f), 0.14f);
            b10MagmaCoreMat    = MakeInstancedMat(stoneTemplateMat, new Color(1.00f,  0.42f,  0.04f),  0.80f, new Color(1.00f, 0.36f, 0.02f) * 2.1f);
            b10VolcanoSmokeMat = MakeInstancedMat(stoneTemplateMat, new Color(0.24f,  0.21f,  0.22f),  0.04f);

            // Custom AAA Volcanic Obsidian Rock shader (dark fractured rock with pulsing glowing lava cracks!)
            Shader rockSh = Shader.Find("LittleStorm/URP_VolcanicObsidianRock");
            if (rockSh != null)
            {
                b10ObsidianMat = new Material(rockSh) { name = "Mat_B10_ObsidianLavaRock", enableInstancing = true };
                b10ObsidianMat.SetFloat("_CrackScale", 1.85f);
                b10ObsidianMat.SetFloat("_CrackWidth", 0.11f);
                b10ObsidianMat.SetFloat("_CrackGlow", 1.55f);
                b10ObsidianMat.SetFloat("_Smoothness", 0.50f);

                b10VolcanoRockMat = new Material(rockSh) { name = "Mat_B10_VolcanoMountainRock", enableInstancing = true };
                b10VolcanoRockMat.SetFloat("_CrackScale", 0.68f);
                b10VolcanoRockMat.SetFloat("_CrackWidth", 0.075f);
                b10VolcanoRockMat.SetFloat("_CrackGlow", 0.55f);
                b10VolcanoRockMat.SetFloat("_Smoothness", 0.24f);
            }
            else
            {
                b10ObsidianMat = MakeInstancedMat(stoneTemplateMat, new Color(0.07f, 0.065f, 0.085f), 0.46f);
                b10VolcanoRockMat = b10ObsidianMat;
            }

            // Custom AAA Animated Flowing Molten Lava shader (volcano rivers, crater lake, and organic lava ponds!)
            Shader lavaSh = Shader.Find("LittleStorm/URP_FlowingLava");
            if (lavaSh != null)
            {
                b10LavaFlowMat = new Material(lavaSh) { name = "Mat_B10_FlowingLava", enableInstancing = true };
            }
            else
            {
                b10LavaFlowMat = MakeInstancedMat(stoneTemplateMat, new Color(1.00f, 0.28f, 0.02f), 0.72f, new Color(1.00f, 0.28f, 0.02f) * 1.75f);
            }
        }

        /// <summary>
        /// Biome 10 (Volcanic Ash & Lava): Organic tapered curved pitch-black leafless charred tree
        /// (continuous Bezier spline mesh — zero Lego cylinders!).
        /// </summary>
        private void BuildBiome10BlackLeaflessTree(Transform visual, Vector3 worldPos)
        {
            EnsureBiome10VolcanicMaterials();
            int variant = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 19f + worldPos.z * 37f)) % 4;
            var treeGo = new GameObject("SculptedCharredTree");
            treeGo.transform.SetParent(visual, false);
            treeGo.AddComponent<MeshFilter>().sharedMesh = Biome10VolcanicMeshFactory.GetOrCreateCharredTreeMesh(variant);
            var mr = treeGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = b10CharredBlackMat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
        }

        /// <summary>
        /// Biome 10: Blender-sculpted realistic dark obsidian/basalt boulder with glowing molten lava cracks.
        /// </summary>
        private void BuildBiome10VolcanicPrismStone(Transform visual, Vector3 worldPos)
        {
            EnsureBiome10VolcanicMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 67f + worldPos.z * 41f));
            int variant = seed % 3;

            var rockPrefab = UnityEngine.Resources.Load<GameObject>($"Biome10_ObsidianRock_{variant}");
            if (rockPrefab != null)
            {
                var mainObj = Instantiate(rockPrefab, visual);
                mainObj.name = $"ObsidianLavaRock_{variant}";
                mainObj.transform.localPosition = Vector3.zero;
                mainObj.transform.localRotation = Quaternion.Euler(0f, (seed * 37) % 360, 0f);
                mainObj.transform.localScale = Vector3.one * 0.92f;
                foreach (var c in mainObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in mainObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.sharedMaterial = b10ObsidianMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }

                // Smaller companion sculpted obsidian boulder nestled organically beside it
                var sidePrefab = UnityEngine.Resources.Load<GameObject>($"Biome10_ObsidianRock_{(variant + 1) % 3}") ?? rockPrefab;
                var sideObj = Instantiate(sidePrefab, visual);
                sideObj.name = "ObsidianLavaRock_Side";
                sideObj.transform.localPosition = new Vector3(0.72f, -0.04f, 0.34f);
                sideObj.transform.localRotation = Quaternion.Euler(6f, (seed * 73) % 360, -8f);
                sideObj.transform.localScale = Vector3.one * 0.52f;
                foreach (var c in sideObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in sideObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.sharedMaterial = b10ObsidianMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            // Fallback to procedural sculpted mesh if FBX hasn't imported yet
            var mainRock = new GameObject("SculptedVolcanicRockMain");
            mainRock.transform.SetParent(visual, false);
            mainRock.transform.localRotation = Quaternion.Euler(0f, (seed * 37) % 360, 0f);
            mainRock.AddComponent<MeshFilter>().sharedMesh = Biome10VolcanicMeshFactory.GetOrCreateVolcanicRockMesh(variant);
            var fallbackMr = mainRock.AddComponent<MeshRenderer>();
            fallbackMr.sharedMaterials = new[] { b10ObsidianMat, b10LavaFlowMat };
        }

        /// <summary>
        /// Biome 10: Spawns scattered, uniquely shaped organic glowing lava ponds on every parcel
        /// (seeded per parcel coord & orderIndex so no two parcels look alike).
        /// </summary>
        private void SpawnBiome10LavaPonds(Transform parent, Vector3 centroid, Vector3[] worldCorners, int orderIndex, Vector2Int coord, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome10VolcanicMaterials();
            int seed = (orderIndex + 29) * 83492791 ^ (coord.x + 17) * 73856093 ^ (coord.y + 43) * 19349663;
            var rng = new System.Random(seed);

            // Vary pond count (2 to 4 unique irregular lava pools per parcel) with strict non-overlap distance checks
            int targetPonds = 2 + (Mathf.Abs(seed) % 3);
            float surfaceY = centroid.y + TopHeight * 0.5f;
            var placedPonds = new List<(Vector3 pos, float outerR)>();

            for (int i = 0; i < targetPonds; i++)
            {
                float avgRadius = 1.15f + (float)rng.NextDouble() * 1.15f; // 1.15m..2.30m
                // True worst-case outer shoreline radius (including wobble + basalt rim collar)
                float outerR = avgRadius * 1.38f + 0.62f;

                Vector3 pondPos = Vector3.zero;
                bool found = false;
                for (int attempt = 0; attempt < 36; attempt++)
                {
                    if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.70f, outerR + 0.45f, outerR + 0.65f, rng, blockedSpots, surfaceY, out Vector3 candidate))
                        continue;

                    // Strict sum-of-radii separation from every previously placed lava pond (ZERO overlap!)
                    bool overlapsPond = false;
                    for (int p = 0; p < placedPonds.Count; p++)
                    {
                        Vector3 d = candidate - placedPonds[p].pos;
                        d.y = 0f;
                        if (d.magnitude < outerR + placedPonds[p].outerR + 0.85f)
                        {
                            overlapsPond = true;
                            break;
                        }
                    }
                    if (!overlapsPond)
                    {
                        pondPos = candidate;
                        found = true;
                        break;
                    }
                }
                if (!found) continue;

                var pondGo = new GameObject($"LavaPond_{orderIndex}_{i}");
                pondGo.transform.SetParent(parent, true);
                pondGo.transform.position = new Vector3(pondPos.x, surfaceY + 0.01f, pondPos.z);
                pondGo.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);

                pondGo.AddComponent<MeshFilter>().sharedMesh = Biome10VolcanicMeshFactory.BuildOrganicLavaPondMesh(seed + i * 997, avgRadius);
                var mr = pondGo.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { b10BasaltAshMat, b10LavaFlowMat };
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;

                placedPonds.Add((pondPos, outerR));
                blockedSpots.Add((pondPos, outerR + 0.55f));
            }
        }

        /// <summary>
        /// Biome 10: Continuous sculpted 3D mountain Volcano landmark on 2 parcels
        /// with real concave crater bowl, jagged rim peaks, gully lava rivers, summit light, and ash clouds.
        /// </summary>
        private void SpawnBiome10Volcano(Transform parent, Vector3 centroid, Vector3[] worldCorners, int parcelIndexInBiome, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome10VolcanicMaterials();
            var rng = new System.Random(9001 + parcelIndexInBiome * 131);
            float surfaceY = centroid.y + TopHeight * 0.5f;

            float clearanceRadius = 3.95f;
            if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.42f, 3.8f, clearanceRadius, rng, blockedSpots, surfaceY, out Vector3 volcPos))
            {
                volcPos = new Vector3(centroid.x, surfaceY, centroid.z);
            }

            var vRoot = new GameObject($"Biome10_Volcano_P{parcelIndexInBiome}").transform;
            vRoot.SetParent(parent, true);
            AssetScaleConfig.Register(vRoot, AssetScaleCategory.Volcano);
            vRoot.position = new Vector3(volcPos.x, surfaceY, volcPos.z);
            vRoot.rotation = Quaternion.Euler(0f, parcelIndexInBiome * 53f, 0f);

            var col = vRoot.gameObject.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 2.4f, 0f);
            col.radius = 2.95f;
            col.height = 5.6f;

            int variant = parcelIndexInBiome == 2 ? 0 : 1;
            var volcPrefab = UnityEngine.Resources.Load<GameObject>($"Biome10_Volcano_{variant}");
            if (volcPrefab != null)
            {
                var volcObj = Instantiate(volcPrefab, vRoot);
                volcObj.name = $"VolcanoMountain_FBX_{variant}";
                volcObj.transform.localPosition = Vector3.zero;
                volcObj.transform.localRotation = Quaternion.identity;
                volcObj.transform.localScale = Vector3.one;
                foreach (var c in volcObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in volcObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.sharedMaterials = mr.sharedMaterials.Length >= 2
                        ? new[] { b10VolcanoRockMat, b10LavaFlowMat }
                        : new[] { b10VolcanoRockMat };
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }
            else
            {
                var meshGo = new GameObject("VolcanoMountainMesh");
                meshGo.transform.SetParent(vRoot, false);
                meshGo.AddComponent<MeshFilter>().sharedMesh = Biome10VolcanicMeshFactory.GetOrCreateVolcanoMesh(variant);
                var mr = meshGo.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { b10VolcanoRockMat, b10LavaFlowMat };
                mr.shadowCastingMode = ShadowCastingMode.On;
                mr.receiveShadows = true;
            }

            // Live billowing volcanic smoke plume, glowing floating ember sparks, and flickering summit firelight!
            var vfx = vRoot.gameObject.AddComponent<VolcanoVfxController>();
            vfx.Initialize(new Vector3(0f, 5.15f, 0f));

            blockedSpots.Add((volcPos, clearanceRadius + 0.70f));
        }

        /// <summary>
        /// Biome 4: Blender-sculpted magical Purple Crystal Tree with dark silver-violet bark,
        /// glowing faceted amethyst branch clusters, shimmering crystal leaves & sparkle dust!
        /// </summary>
        private void BuildLowPolyPurpleSakuraTree(Transform visual, Vector3 worldPos)
        {
            EnsureBiome4SakuraMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 37f + worldPos.z * 71f));
            int variant = seed % 3;

            var cryTreePrefab = UnityEngine.Resources.Load<GameObject>($"Biome4_CrystalTree_{variant}");
            if (cryTreePrefab != null)
            {
                var treeObj = Instantiate(cryTreePrefab, visual);
                treeObj.name = $"AmethystCrystalTree_{variant}";
                treeObj.transform.localPosition = Vector3.zero;
                treeObj.transform.localRotation = Quaternion.identity;
                treeObj.transform.localScale = Vector3.one * 1.02f;
                foreach (var c in treeObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in treeObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.sharedMaterials.Length >= 3)
                        mr.sharedMaterials = new[] { b4SakuraBarkMat, b4AmethystCrystalMat, b4CrystalLeafMat };
                    else if (mr.sharedMaterials.Length == 2)
                        mr.sharedMaterials = new[] { b4SakuraBarkMat, b4AmethystCrystalMat };
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                CrystalObservatoryVfx.AttachTreeCrystalSparkles(visual);
                return;
            }

            CreatePart(PrimitiveType.Cylinder, "CrystalTrunk", visual, new Vector3(0f, 1.0f, 0f), new Vector3(0.36f, 1.0f, 0.36f), Vector3.zero, b4SakuraBarkMat);
            CreateFacetedPart("CrystalCrown", visual, new Vector3(0f, 2.8f, 0f), new Vector3(2.4f, 1.4f, 2.4f), Vector3.zero, b4AmethystCrystalMat);
        }

        private void EnsureBiome6SwampMaterials()
        {
            if (b6SwampBarkMat != null) return;
            b6SwampBarkMat       = MakeInstancedMat(barkTemplateMat,    new Color(0.21f, 0.15f, 0.11f), 0.10f);
            b6SwampFoliageMat    = MakeInstancedMat(foliageTemplateMat, new Color(0.15f, 0.50f, 0.29f), 0.22f);
            b6SwampMossDrapeMat  = MakeInstancedMat(foliageTemplateMat, new Color(0.24f, 0.66f, 0.38f), 0.24f);
            b6SwampStoneMat      = MakeInstancedMat(stoneTemplateMat,   new Color(0.24f, 0.31f, 0.27f), 0.16f);
            b6SwampHutWoodMat     = MakeInstancedMat(barkTemplateMat,    new Color(0.24f, 0.15f, 0.09f), 0.12f);
            b6SwampHutWoodWarmMat = MakeInstancedMat(barkTemplateMat,    new Color(0.44f, 0.28f, 0.15f), 0.16f);
            b6SwampHutRoofMat     = MakeInstancedMat(barkTemplateMat,    new Color(0.32f, 0.19f, 0.11f), 0.14f);
            b6SwampHutIronMat     = MakeInstancedMat(stoneTemplateMat,   new Color(0.15f, 0.17f, 0.20f), 0.48f);
            b6SwampHutGlowMat     = MakeInstancedMat(foliageTemplateMat, new Color(0.98f, 0.72f, 0.24f), 0.35f);
            if (b6SwampHutGlowMat.HasProperty("_EmissionColor"))
            {
                b6SwampHutGlowMat.EnableKeyword("_EMISSION");
                b6SwampHutGlowMat.SetColor("_EmissionColor", new Color(0.98f, 0.70f, 0.22f) * 2.1f);
            }

            b6SwampGlowShroomMat = MakeInstancedMat(foliageTemplateMat, new Color(0.20f, 0.96f, 0.68f), 0.38f);
            if (b6SwampGlowShroomMat.HasProperty("_EmissionColor"))
            {
                b6SwampGlowShroomMat.EnableKeyword("_EMISSION");
                b6SwampGlowShroomMat.SetColor("_EmissionColor", new Color(0.18f, 0.95f, 0.66f) * 1.65f);
            }

            b6SwampWaterMat = MakeInstancedMat(foliageTemplateMat, new Color(0.10f, 0.34f, 0.28f), 0.72f);
            if (b6SwampWaterMat.HasProperty("_EmissionColor"))
            {
                b6SwampWaterMat.EnableKeyword("_EMISSION");
                b6SwampWaterMat.SetColor("_EmissionColor", new Color(0.06f, 0.26f, 0.20f) * 0.45f);
            }
        }

        private void BuildBiome6SwampTree(Transform visual, Vector3 worldPos)
        {
            EnsureBiome6SwampMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 41f + worldPos.z * 67f));
            int variant = seed % 3;

            var treePrefab = UnityEngine.Resources.Load<GameObject>($"Biome6_SwampTree_{variant}");
            if (treePrefab != null)
            {
                var treeObj = Instantiate(treePrefab, visual);
                treeObj.name = $"SwampWeepingTree_{variant}";
                treeObj.transform.localPosition = Vector3.zero;
                treeObj.transform.localRotation = Quaternion.identity;
                treeObj.transform.localScale = Vector3.one * 1.05f;
                foreach (var c in treeObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in treeObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Trunk")) mr.sharedMaterial = b6SwampBarkMat;
                    else if (n.Contains("Canopy")) mr.sharedMaterial = b6SwampFoliageMat;
                    else if (n.Contains("Drape")) mr.sharedMaterial = b6SwampMossDrapeMat;
                    else if (n.Contains("Shroom")) mr.sharedMaterial = b6SwampGlowShroomMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            CreatePart(PrimitiveType.Cylinder, "SwampTrunk", visual, new Vector3(0f, 1.1f, 0f), new Vector3(0.42f, 1.1f, 0.42f), Vector3.zero, b6SwampBarkMat);
            CreateFacetedPart("SwampCrown", visual, new Vector3(0f, 2.7f, 0f), new Vector3(2.4f, 1.3f, 2.4f), Vector3.zero, b6SwampFoliageMat);
        }

        private void BuildBiome6SwampRock(Transform visual, Vector3 worldPos)
        {
            EnsureBiome6SwampMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 29f + worldPos.z * 53f));
            int variant = seed % 3;

            var rockPrefab = UnityEngine.Resources.Load<GameObject>($"Biome6_SwampRock_{variant}");
            if (rockPrefab != null)
            {
                var rockObj = Instantiate(rockPrefab, visual);
                rockObj.name = $"SwampMossRock_{variant}";
                rockObj.transform.localPosition = Vector3.zero;
                rockObj.transform.localRotation = Quaternion.identity;
                rockObj.transform.localScale = Vector3.one * 1.06f;
                foreach (var c in rockObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in rockObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Stone")) mr.sharedMaterial = b6SwampStoneMat;
                    else if (n.Contains("Moss")) mr.sharedMaterial = b6SwampFoliageMat;
                    else if (n.Contains("Shroom")) mr.sharedMaterial = b6SwampGlowShroomMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            CreateFacetedPart("SwampStoneFallback", visual, new Vector3(0f, 0.45f, 0f), new Vector3(1.5f, 0.9f, 1.4f), Vector3.zero, b6SwampStoneMat);
        }

        private void SpawnBiome6LilypadPonds(Transform parent, Vector3 centroid, Vector3[] worldCorners, int orderIndex, Vector2Int coord, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome6SwampMaterials();
            var rng = new System.Random(6200 + orderIndex * 97 + coord.x * 31 + coord.y * 53);
            int pondCount = 1 + (rng.Next(2));
            for (int i = 0; i < pondCount; i++)
            {
                float r = 1.6f + (float)rng.NextDouble() * 0.7f;
                if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.62f, r + 0.8f, r + 1.0f, rng, blockedSpots, centroid.y, out Vector3 pondPos))
                    continue;

                var pondRoot = new GameObject($"SwampPond_{i}").transform;
                pondRoot.SetParent(parent, false);
                pondRoot.position = new Vector3(pondPos.x, centroid.y + 0.025f, pondPos.z);

                var water = CreatePart(PrimitiveType.Cylinder, "SwampWaterSurface", pondRoot, Vector3.zero, new Vector3(r * 2f, 0.02f, r * 1.75f), new Vector3(0f, (float)rng.NextDouble() * 360f, 0f), b6SwampWaterMat);
                if (water.TryGetComponent<Collider>(out var wc)) Destroy(wc);

                // 3-4 floating lilypads & 1 glowing turquoise lotus bud
                int padCount = 3 + rng.Next(2);
                for (int p = 0; p < padCount; p++)
                {
                    float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
                    float dist = (float)rng.NextDouble() * (r * 0.62f);
                    float padS = 0.28f + (float)rng.NextDouble() * 0.20f;
                    var pad = CreatePart(PrimitiveType.Cylinder, $"Lilypad_{p}", pondRoot, new Vector3(Mathf.Cos(ang) * dist, 0.025f, Mathf.Sin(ang) * dist), new Vector3(padS, 0.015f, padS), Vector3.zero, b6SwampMossDrapeMat);
                    if (pad.TryGetComponent<Collider>(out var pc)) Destroy(pc);
                    if (p == 0)
                    {
                        var lotus = CreatePart(PrimitiveType.Sphere, "GlowLotus", pondRoot, new Vector3(Mathf.Cos(ang) * dist, 0.06f, Mathf.Sin(ang) * dist), new Vector3(0.14f, 0.10f, 0.14f), Vector3.zero, b6SwampGlowShroomMat);
                        if (lotus.TryGetComponent<Collider>(out var lc)) Destroy(lc);
                    }
                }

                blockedSpots.Add((pondPos, r + 0.5f));
            }
        }

        private void SpawnBiome6SwampHut(Transform parent, Vector3 centroid, Vector3[] worldCorners, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome6SwampMaterials();
            var rng = new System.Random(6801);
            if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.30f, 4.6f, 4.8f, rng, blockedSpots, centroid.y, out Vector3 hutPos))
                hutPos = centroid;

            var hRoot = new GameObject("Biome6_SwampHut").transform;
            hRoot.SetParent(parent, false);
            AssetScaleConfig.Register(hRoot, AssetScaleCategory.SwampHut);
            hRoot.position = hutPos;
            hRoot.rotation = Quaternion.Euler(0f, 145f, 0f); // Face toward isometric camera & parcel entrance

            // Shallow swamp water pool under the fisherman's pier & rowboat
            var hutPond = CreatePart(PrimitiveType.Cylinder, "SwampHutWaterPool", hRoot, new Vector3(-0.35f, 0.03f, 0.85f), new Vector3(7.6f, 0.02f, 7.2f), Vector3.zero, b6SwampWaterMat);
            if (hutPond.TryGetComponent<Collider>(out var hpc)) Destroy(hpc);

            var hutPrefab = UnityEngine.Resources.Load<GameObject>("Biome6_SwampHut");
            if (hutPrefab != null)
            {
                var hutObj = Instantiate(hutPrefab, hRoot);
                hutObj.name = "SwampHut_FBX";
                hutObj.transform.localPosition = Vector3.zero;
                hutObj.transform.localRotation = Quaternion.identity;
                hutObj.transform.localScale = Vector3.one * 1.24f;
                foreach (var c in hutObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in hutObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("WoodDark")) mr.sharedMaterial = b6SwampHutWoodMat;
                    else if (n.Contains("WoodWarm")) mr.sharedMaterial = b6SwampHutWoodWarmMat;
                    else if (n.Contains("Roof")) mr.sharedMaterial = b6SwampHutRoofMat;
                    else if (n.Contains("Glow")) mr.sharedMaterial = b6SwampHutGlowMat;
                    else if (n.Contains("Iron")) mr.sharedMaterial = b6SwampHutIronMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            var col = hRoot.gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 2.2f, 0f);
            col.size = new Vector3(5.2f, 4.4f, 5.2f);

            hRoot.gameObject.AddComponent<SwampHutVfx>();
            blockedSpots.Add((hutPos, 5.5f));
        }

        private void EnsureBiome11NordicMaterials()
        {
            if (b11AlpineGraniteMat != null) return;
            b11AlpineGraniteMat = MakeInstancedMat(stoneTemplateMat,   new Color(0.42f, 0.44f, 0.46f), 0.18f);
            b11AlpineMossMat    = MakeInstancedMat(foliageTemplateMat, new Color(0.16f, 0.48f, 0.22f), 0.16f);
            b11CabinLogMat      = MakeInstancedMat(barkTemplateMat,    new Color(0.40f, 0.24f, 0.12f), 0.14f);
            b11CabinRoofMat     = MakeInstancedMat(barkTemplateMat,    new Color(0.20f, 0.15f, 0.11f), 0.12f);
            b11CabinGlowMat     = MakeInstancedMat(foliageTemplateMat, new Color(1.00f, 0.68f, 0.22f), 0.35f);
            if (b11CabinGlowMat.HasProperty("_EmissionColor"))
            {
                b11CabinGlowMat.EnableKeyword("_EMISSION");
                b11CabinGlowMat.SetColor("_EmissionColor", new Color(1.00f, 0.62f, 0.16f) * 2.2f);
            }
        }

        private void BuildBiome11AlpineRock(Transform visual, Vector3 worldPos)
        {
            EnsureBiome11NordicMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 37f + worldPos.z * 59f));
            int variant = seed % 3;

            var rockPrefab = UnityEngine.Resources.Load<GameObject>($"Biome11_AlpineRock_{variant}");
            if (rockPrefab != null)
            {
                var rockObj = Instantiate(rockPrefab, visual);
                rockObj.name = $"AlpineGraniteRock_{variant}";
                rockObj.transform.localPosition = Vector3.zero;
                rockObj.transform.localRotation = Quaternion.identity;
                rockObj.transform.localScale = Vector3.one * 1.06f;
                foreach (var c in rockObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in rockObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Stone")) mr.sharedMaterial = b11AlpineGraniteMat;
                    else if (n.Contains("Moss")) mr.sharedMaterial = b11AlpineMossMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            CreateFacetedPart("AlpineRockFallback", visual, new Vector3(0f, 0.45f, 0f), new Vector3(1.5f, 0.9f, 1.4f), Vector3.zero, b11AlpineGraniteMat);
        }

        private void SpawnBiome11NordicCabin(Transform parent, Vector3 centroid, Vector3[] worldCorners, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome11NordicMaterials();
            var rng = new System.Random(11401);
            if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.30f, 4.4f, 4.6f, rng, blockedSpots, centroid.y, out Vector3 cabinPos))
                cabinPos = centroid;

            var cRoot = new GameObject("Biome11_NordicCabin").transform;
            cRoot.SetParent(parent, false);
            AssetScaleConfig.Register(cRoot, AssetScaleCategory.NordicCabin);
            cRoot.position = cabinPos;
            cRoot.rotation = Quaternion.Euler(0f, 145f, 0f); // Face toward isometric camera & parcel entrance

            var cabinPrefab = UnityEngine.Resources.Load<GameObject>("Biome11_NordicCabin");
            if (cabinPrefab != null)
            {
                var cabinObj = Instantiate(cabinPrefab, cRoot);
                cabinObj.name = "NordicCabin_FBX";
                cabinObj.transform.localPosition = Vector3.zero;
                cabinObj.transform.localRotation = Quaternion.identity;
                cabinObj.transform.localScale = Vector3.one * 1.18f;
                foreach (var c in cabinObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in cabinObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Logs")) mr.sharedMaterial = b11CabinLogMat;
                    else if (n.Contains("Roof")) mr.sharedMaterial = b11CabinRoofMat;
                    else if (n.Contains("Stone")) mr.sharedMaterial = b11AlpineGraniteMat;
                    else if (n.Contains("Glow")) mr.sharedMaterial = b11CabinGlowMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            var col = cRoot.gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 2.0f, 0f);
            col.size = new Vector3(4.6f, 4.0f, 4.2f);

            cRoot.gameObject.AddComponent<NordicCabinVfx>();
            blockedSpots.Add((cabinPos, 5.2f));
        }

        private void EnsureBiome12CoralMaterials()
        {
            if (b12ReefStoneMat != null) return;
            b12ReefStoneMat   = MakeInstancedMat(stoneTemplateMat,   new Color(0.78f, 0.74f, 0.64f), 0.16f);
            b12CoralPinkMat   = MakeInstancedMat(foliageTemplateMat, new Color(0.96f, 0.34f, 0.40f), 0.30f);
            b12CoralOrangeMat = MakeInstancedMat(foliageTemplateMat, new Color(1.00f, 0.56f, 0.18f), 0.30f);
            b12ShipHullMat    = MakeInstancedMat(barkTemplateMat,    new Color(0.30f, 0.20f, 0.13f), 0.14f);
            b12ShipDeckMat    = MakeInstancedMat(barkTemplateMat,    new Color(0.46f, 0.33f, 0.20f), 0.16f);
            b12ShipSailMat    = MakeInstancedMat(stoneTemplateMat,   new Color(0.90f, 0.86f, 0.76f), 0.14f);

            b12CoralGlowMat   = MakeInstancedMat(foliageTemplateMat, new Color(0.22f, 0.96f, 0.94f), 0.48f);
            if (b12CoralGlowMat.HasProperty("_EmissionColor"))
            {
                b12CoralGlowMat.EnableKeyword("_EMISSION");
                b12CoralGlowMat.SetColor("_EmissionColor", new Color(0.18f, 0.92f, 0.90f) * 1.65f);
            }

            b12LagoonWaterMat = MakeInstancedMat(foliageTemplateMat, new Color(0.14f, 0.80f, 0.84f), 0.82f);
            if (b12LagoonWaterMat.HasProperty("_EmissionColor"))
            {
                b12LagoonWaterMat.EnableKeyword("_EMISSION");
                b12LagoonWaterMat.SetColor("_EmissionColor", new Color(0.10f, 0.68f, 0.74f) * 0.55f);
            }

            b12ShipGoldMat = MakeInstancedMat(stoneTemplateMat, new Color(1.00f, 0.78f, 0.18f), 0.68f);
            if (b12ShipGoldMat.HasProperty("_EmissionColor"))
            {
                b12ShipGoldMat.EnableKeyword("_EMISSION");
                b12ShipGoldMat.SetColor("_EmissionColor", new Color(1.00f, 0.72f, 0.14f) * 1.85f);
            }
        }

        private void BuildBiome12CoralTree(Transform visual, Vector3 worldPos)
        {
            EnsureBiome12CoralMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 31f + worldPos.z * 73f));
            int variant = seed % 3;

            var coralPrefab = UnityEngine.Resources.Load<GameObject>($"Biome12_CoralTree_{variant}");
            if (coralPrefab != null)
            {
                var obj = Instantiate(coralPrefab, visual);
                obj.name = $"CoralTree_{variant}";
                obj.transform.localPosition = Vector3.zero;
                obj.transform.localRotation = Quaternion.identity;
                obj.transform.localScale = Vector3.one * 1.06f;
                foreach (var c in obj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in obj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Base")) mr.sharedMaterial = b12ReefStoneMat;
                    else if (n.Contains("Main")) mr.sharedMaterial = b12CoralPinkMat;
                    else if (n.Contains("Accent")) mr.sharedMaterial = b12CoralOrangeMat;
                    else if (n.Contains("Glow")) mr.sharedMaterial = b12CoralGlowMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            CreateFacetedPart("CoralFallback", visual, new Vector3(0f, 1.5f, 0f), new Vector3(1.8f, 2.4f, 1.8f), Vector3.zero, b12CoralPinkMat);
        }

        private void BuildBiome12ReefRock(Transform visual, Vector3 worldPos)
        {
            EnsureBiome12CoralMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 43f + worldPos.z * 61f));
            int variant = seed % 3;

            var rockPrefab = UnityEngine.Resources.Load<GameObject>($"Biome12_ReefRock_{variant}");
            if (rockPrefab != null)
            {
                var obj = Instantiate(rockPrefab, visual);
                obj.name = $"ReefRock_{variant}";
                obj.transform.localPosition = Vector3.zero;
                obj.transform.localRotation = Quaternion.identity;
                obj.transform.localScale = Vector3.one * 1.05f;
                foreach (var c in obj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in obj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Stone")) mr.sharedMaterial = b12ReefStoneMat;
                    else if (n.Contains("Coral")) mr.sharedMaterial = b12CoralPinkMat;
                    else if (n.Contains("Pearl")) mr.sharedMaterial = b12CoralGlowMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            CreateFacetedPart("ReefRockFallback", visual, new Vector3(0f, 0.45f, 0f), new Vector3(1.5f, 0.9f, 1.4f), Vector3.zero, b12ReefStoneMat);
        }

        private void SpawnBiome12LagoonPools(Transform parent, Vector3 centroid, Vector3[] worldCorners, int orderIndex, Vector2Int coord, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome12CoralMaterials();
            int seed = (orderIndex + 37) * 73856093 ^ (coord.x + 19) * 19349663 ^ (coord.y + 41) * 83492791;
            var rng = new System.Random(seed);
            int targetPools = 1 + (Mathf.Abs(seed) % 3);
            float surfaceY = centroid.y + TopHeight * 0.5f;
            var placed = new List<(Vector3 pos, float outerR)>();

            for (int i = 0; i < targetPools; i++)
            {
                float avgRadius = 1.25f + (float)rng.NextDouble() * 0.90f;
                float outerR = avgRadius * 1.35f + 0.50f;
                Vector3 poolPos = Vector3.zero;
                bool found = false;
                for (int attempt = 0; attempt < 30; attempt++)
                {
                    if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.72f, outerR + 0.4f, outerR + 0.6f, rng, blockedSpots, surfaceY, out Vector3 cand))
                        continue;
                    bool overlap = false;
                    for (int p = 0; p < placed.Count; p++)
                    {
                        Vector3 d = cand - placed[p].pos; d.y = 0f;
                        if (d.magnitude < outerR + placed[p].outerR + 0.8f) { overlap = true; break; }
                    }
                    if (!overlap) { poolPos = cand; found = true; break; }
                }
                if (!found) continue;

                var poolGo = new GameObject($"LagoonPool_{orderIndex}_{i}");
                poolGo.transform.SetParent(parent, true);
                poolGo.transform.position = new Vector3(poolPos.x, surfaceY + 0.01f, poolPos.z);
                poolGo.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                poolGo.AddComponent<MeshFilter>().sharedMesh = Biome10VolcanicMeshFactory.BuildOrganicLavaPondMesh(seed + i * 821, avgRadius);
                var mr = poolGo.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { b12ReefStoneMat, b12LagoonWaterMat };
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;

                placed.Add((poolPos, outerR));
                blockedSpots.Add((poolPos, outerR + 0.5f));
            }
        }

        private void SpawnBiome12SunkenShip(Transform parent, Vector3 centroid, Vector3[] worldCorners, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome12CoralMaterials();
            var rng = new System.Random(12801);
            if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.28f, 4.8f, 5.0f, rng, blockedSpots, centroid.y, out Vector3 shipPos))
                shipPos = centroid;

            var sRoot = new GameObject("Biome12_SunkenShip").transform;
            sRoot.SetParent(parent, false);
            AssetScaleConfig.Register(sRoot, AssetScaleCategory.SunkenShip);
            sRoot.position = shipPos;
            sRoot.rotation = Quaternion.Euler(0f, 125f, 0f);

            var shipPrefab = UnityEngine.Resources.Load<GameObject>("Biome12_SunkenShip");
            if (shipPrefab != null)
            {
                var shipObj = Instantiate(shipPrefab, sRoot);
                shipObj.name = "SunkenShip_FBX";
                shipObj.transform.localPosition = Vector3.zero;
                shipObj.transform.localRotation = Quaternion.identity;
                shipObj.transform.localScale = Vector3.one * 1.15f;
                foreach (var c in shipObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in shipObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Hull")) mr.sharedMaterial = b12ShipHullMat;
                    else if (n.Contains("Deck")) mr.sharedMaterial = b12ShipDeckMat;
                    else if (n.Contains("Sail")) mr.sharedMaterial = b12ShipSailMat;
                    else if (n.Contains("Coral")) mr.sharedMaterial = b12CoralPinkMat;
                    else if (n.Contains("Gold")) mr.sharedMaterial = b12ShipGoldMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            var col = sRoot.gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 1.8f, 0.3f);
            col.size = new Vector3(3.2f, 3.6f, 6.4f);

            sRoot.gameObject.AddComponent<SunkenShipVfx>();
            blockedSpots.Add((shipPos, 5.6f));
        }

        private void EnsureBiome13LavenderMaterials()
        {
            if (b13LimestoneMat != null) return;
            b13BarkMat       = MakeInstancedMat(barkTemplateMat,    new Color(0.36f, 0.24f, 0.15f), 0.14f);
            b13CypressFolMat = MakeInstancedMat(foliageTemplateMat, new Color(0.20f, 0.50f, 0.28f), 0.18f);
            b13LavenderMat   = MakeInstancedMat(foliageTemplateMat, new Color(0.58f, 0.30f, 0.88f), 0.24f);
            b13GoldFlowerMat = MakeInstancedMat(foliageTemplateMat, new Color(1.00f, 0.80f, 0.18f), 0.28f);
            b13LimestoneMat  = MakeInstancedMat(stoneTemplateMat,   new Color(0.86f, 0.80f, 0.68f), 0.14f);
            b13PlasterMat    = MakeInstancedMat(stoneTemplateMat,   new Color(0.95f, 0.90f, 0.80f), 0.16f);
            b13RoofMat       = MakeInstancedMat(barkTemplateMat,    new Color(0.66f, 0.29f, 0.16f), 0.20f);
            b13SailMat       = MakeInstancedMat(stoneTemplateMat,   new Color(0.97f, 0.94f, 0.85f), 0.16f);
            b13GlowMat       = MakeInstancedMat(foliageTemplateMat, new Color(1.00f, 0.76f, 0.26f), 0.35f);
            if (b13GlowMat.HasProperty("_EmissionColor"))
            {
                b13GlowMat.EnableKeyword("_EMISSION");
                b13GlowMat.SetColor("_EmissionColor", new Color(1.00f, 0.72f, 0.20f) * 2.1f);
            }
        }

        private void BuildBiome13CypressTree(Transform visual, Vector3 worldPos)
        {
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 37f + worldPos.z * 67f));
            int variant = seed % 3;

            var treePrefab = UnityEngine.Resources.Load<GameObject>($"Biome13_BambooTree_{variant}");
            if (treePrefab != null)
            {
                var obj = Instantiate(treePrefab, visual);
                obj.name = $"BambooTree_{variant}";
                obj.transform.localPosition = Vector3.zero;
                obj.transform.localRotation = Quaternion.identity;
                obj.transform.localScale = Vector3.one * 1.06f;
                foreach (var c in obj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in obj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            EnsureBiome13LavenderMaterials();
            CreatePart(PrimitiveType.Cylinder, "BambooFallback", visual, new Vector3(0f, 1.8f, 0f), new Vector3(0.42f, 1.8f, 0.42f), Vector3.zero, b13CypressFolMat);
        }

        private void BuildBiome13LimestoneRock(Transform visual, Vector3 worldPos)
        {
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 29f + worldPos.z * 53f));
            int variant = seed % 3;

            var rockPrefab = UnityEngine.Resources.Load<GameObject>($"Biome13_MountainRock_{variant}");
            if (rockPrefab != null)
            {
                var obj = Instantiate(rockPrefab, visual);
                obj.name = $"MountainRock_{variant}";
                obj.transform.localPosition = Vector3.zero;
                obj.transform.localRotation = Quaternion.identity;
                obj.transform.localScale = Vector3.one * 1.08f;
                foreach (var c in obj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in obj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            EnsureBiome13LavenderMaterials();
            CreateFacetedPart("MountainRockFallback", visual, new Vector3(0f, 0.45f, 0f), new Vector3(1.5f, 0.9f, 1.4f), Vector3.zero, b13LimestoneMat);
        }

        private Material b13JadeWaterMat;
        private Material b13RiverPebbleMat;
        private Material b13FireflyMat;
        private Material b13LeafParticleMat;

        private void SpawnBiome13LavenderBushes(Transform parent, Vector3 centroid, Vector3[] worldCorners, int orderIndex, Vector2Int coord, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            // Biome 13 (Zümrüt Bambu Vadisi): jade water ponds + pond fireflies + night-lit Zen stone lanterns + drifting bamboo leaves!
            var rng = new System.Random(13500 + orderIndex * 71 + coord.x * 29 + coord.y * 47);
            float surfaceY = centroid.y + TopHeight * 0.5f;

            if (b13JadeWaterMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                b13JadeWaterMat = new Material(sh);
                b13JadeWaterMat.SetColor("_BaseColor", new Color(0.14f, 0.72f, 0.58f, 0.88f));
                if (b13JadeWaterMat.HasProperty("_Smoothness")) b13JadeWaterMat.SetFloat("_Smoothness", 0.92f);
                if (b13JadeWaterMat.HasProperty("_EmissionColor"))
                {
                    b13JadeWaterMat.EnableKeyword("_EMISSION");
                    b13JadeWaterMat.SetColor("_EmissionColor", new Color(0.06f, 0.28f, 0.22f));
                }
            }
            if (b13RiverPebbleMat == null)
            {
                b13RiverPebbleMat = new Material(cliffMat != null ? cliffMat : stoneTemplateMat);
                if (b13RiverPebbleMat.HasProperty("_BaseColor")) b13RiverPebbleMat.SetColor("_BaseColor", new Color(0.42f, 0.46f, 0.48f));
            }
            if (b13FireflyMat == null)
            {
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
                b13FireflyMat = new Material(unlit);
                if (b13FireflyMat.HasProperty("_BaseColor")) b13FireflyMat.SetColor("_BaseColor", new Color(0.84f, 1.00f, 0.36f, 1f));
                if (b13FireflyMat.HasProperty("_Color")) b13FireflyMat.SetColor("_Color", new Color(0.84f, 1.00f, 0.36f, 1f));
            }
            if (b13LeafParticleMat == null)
            {
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
                b13LeafParticleMat = new Material(unlit);
                if (b13LeafParticleMat.HasProperty("_BaseColor")) b13LeafParticleMat.SetColor("_BaseColor", new Color(0.26f, 0.74f, 0.28f, 1f));
                if (b13LeafParticleMat.HasProperty("_Color")) b13LeafParticleMat.SetColor("_Color", new Color(0.26f, 0.74f, 0.28f, 1f));
            }

            // 1. Emerald Jade Water Pond + River Pebbles + Hovering Golden-Green Fireflies (on alternating parcels)
            if (orderIndex % 2 == 0 && TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.56f, 2.2f, 3.2f, rng, blockedSpots, surfaceY, out Vector3 pondPos))
            {
                blockedSpots.Add((pondPos, 3.1f));
                var pondRoot = new GameObject("BambooJadePond").transform;
                pondRoot.SetParent(parent, true);
                pondRoot.position = new Vector3(pondPos.x, surfaceY + 0.03f, pondPos.z);

                float rx = 2.4f + (float)rng.NextDouble() * 0.9f;
                float rz = 1.9f + (float)rng.NextDouble() * 0.8f;

                var water = CreatePart(PrimitiveType.Cylinder, "JadeWaterSurface", pondRoot, Vector3.zero, new Vector3(rx, 0.025f, rz), new Vector3(0f, (float)rng.NextDouble() * 360f, 0f), b13JadeWaterMat);
                if (water.TryGetComponent<Collider>(out var wc)) Destroy(wc);
                if (water.TryGetComponent<Renderer>(out var wr)) wr.shadowCastingMode = ShadowCastingMode.Off;

                int pebbleCount = 9;
                for (int p = 0; p < pebbleCount; p++)
                {
                    float ang = (p / (float)pebbleCount) * Mathf.PI * 2f + (float)rng.NextDouble() * 0.4f;
                    float distFactor = p < 6 ? (0.44f + (float)rng.NextDouble() * 0.12f) : (float)rng.NextDouble() * 0.28f;
                    float px = Mathf.Cos(ang) * rx * distFactor;
                    float pz = Mathf.Sin(ang) * rz * distFactor;
                    float ps = 0.28f + (float)rng.NextDouble() * 0.34f;
                    var peb = CreatePart(PrimitiveType.Sphere, $"RiverPebble_{p}", pondRoot, new Vector3(px, ps * 0.20f, pz), new Vector3(ps * 1.3f, ps * 0.52f, ps), new Vector3(0f, (float)rng.NextDouble() * 360f, 0f), b13RiverPebbleMat);
                    if (peb.TryGetComponent<Collider>(out var pc)) Destroy(pc);
                }

                // Glowing golden-green fireflies hovering lazily above the jade pond
                var ffGo = new GameObject("PondFireflies");
                ffGo.transform.SetParent(pondRoot, false);
                ffGo.transform.localPosition = new Vector3(0f, 0.55f, 0f);
                var ffPs = ffGo.AddComponent<ParticleSystem>();
                ffPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var ffMain = ffPs.main;
                ffMain.duration = 3.0f;
                ffMain.loop = true;
                ffMain.startLifetime = new ParticleSystem.MinMaxCurve(2.4f, 4.2f);
                ffMain.startSpeed = new ParticleSystem.MinMaxCurve(0.15f, 0.38f);
                ffMain.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.14f);
                ffMain.maxParticles = 14;
                var ffEmit = ffPs.emission;
                ffEmit.rateOverTime = 4f;
                var ffShape = ffPs.shape;
                ffShape.shapeType = ParticleSystemShapeType.Circle;
                ffShape.radius = rx * 0.55f;
                ffShape.rotation = new Vector3(-90f, 0f, 0f);
                var ffNoise = ffPs.noise;
                ffNoise.enabled = true;
                ffNoise.strength = 0.45f;
                ffNoise.frequency = 0.6f;
                var ffRend = ffGo.GetComponent<ParticleSystemRenderer>();
                if (ffRend != null)
                {
                    ffRend.sharedMaterial = b13FireflyMat;
                    ffRend.shadowCastingMode = ShadowCastingMode.Off;
                    ffRend.receiveShadows = false;
                }
                ffPs.Play();
            }

            // 2. Carved Mossy Zen Stone Lantern (Toro) — unlit during day, warm amber glow at night!
            var lanternPrefab = UnityEngine.Resources.Load<GameObject>("Biome13_ZenLantern");
            if (lanternPrefab != null && TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.64f, 1.8f, 2.0f, rng, blockedSpots, surfaceY, out Vector3 lPos))
            {
                blockedSpots.Add((lPos, 1.8f));
                var lObj = Instantiate(lanternPrefab, parent);
                lObj.name = "ZenStoneLantern";
                lObj.transform.position = new Vector3(lPos.x, surfaceY - 0.04f, lPos.z);
                lObj.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                lObj.transform.localScale = Vector3.one * 0.92f;
                foreach (var c in lObj.GetComponentsInChildren<Collider>(true)) Destroy(c);

                Material lMat = null;
                foreach (var mr in lObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var matsArr = mr.materials;
                    for (int m = 0; m < matsArr.Length; m++)
                    {
                        if (matsArr[m] != null && matsArr[m].name.Contains("Lantern_Glass"))
                        {
                            if (matsArr[m].HasProperty("_EmissionColor")) matsArr[m].EnableKeyword("_EMISSION");
                            lMat = matsArr[m];
                        }
                    }
                    mr.materials = matsArr;
                }

                var lLightGo = new GameObject("ZenLanternLight");
                lLightGo.transform.SetParent(lObj.transform, false);
                lLightGo.transform.localPosition = new Vector3(0f, 1.55f, 0f);
                var pt = lLightGo.AddComponent<Light>();
                pt.type = LightType.Point;
                pt.range = 9.5f;
                pt.shadows = LightShadows.None;

                var ctrl = lObj.AddComponent<BridgeNightLantern>();
                ctrl.Configure(lMat, pt, new Color(1.00f, 0.82f, 0.40f), maxIntensity: 2.6f);
            }

            // 3. Curved Mossy Zen Stepping-Stone Pathway winding naturally across the parcel
            var pathRoot = new GameObject("ZenSteppingPath").transform;
            pathRoot.SetParent(parent, true);
            float pathAngle = (float)rng.NextDouble() * Mathf.PI * 2f;
            Vector3 pDir = new Vector3(Mathf.Cos(pathAngle), 0f, Mathf.Sin(pathAngle));
            Vector3 pPerp = new Vector3(-pDir.z, 0f, pDir.x);
            int stoneCount = 8;
            for (int s = 0; s < stoneCount; s++)
            {
                float t = (s / (float)(stoneCount - 1)) * 2f - 1f; // -1..+1
                float curveOff = Mathf.Sin(t * Mathf.PI) * 1.35f;
                Vector3 sp = centroid + pDir * (t * (HexRadius * 0.56f)) + pPerp * curveOff;
                sp.y = surfaceY + 0.03f;
                if (ComputeMinEdgeDistance(sp, worldCorners) < 1.2f) continue;

                float sw = 0.85f + (float)rng.NextDouble() * 0.35f;
                float sl = 0.62f + (float)rng.NextDouble() * 0.26f;
                var stepGo = CreatePart(
                    PrimitiveType.Cylinder,
                    $"ZenStepStone_{s}",
                    pathRoot,
                    sp,
                    new Vector3(sw, 0.035f, sl),
                    new Vector3(0f, pathAngle * Mathf.Rad2Deg + (float)rng.NextDouble() * 34f - 17f, 0f),
                    b13RiverPebbleMat);
                if (stepGo.TryGetComponent<Collider>(out var sc)) Destroy(sc);
                if (stepGo.TryGetComponent<Renderer>(out var sr)) sr.shadowCastingMode = ShadowCastingMode.Off;
            }

            // 4. Gentle Drifting Bamboo Leaves in the Breeze
            var leafGo = new GameObject("DriftingBambooLeaves");
            leafGo.transform.SetParent(parent, true);
            leafGo.transform.position = new Vector3(centroid.x, surfaceY + 4.8f, centroid.z);
            var lPs = leafGo.AddComponent<ParticleSystem>();
            lPs.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var lMain = lPs.main;
            lMain.duration = 4.0f;
            lMain.loop = true;
            lMain.startLifetime = new ParticleSystem.MinMaxCurve(3.6f, 5.4f);
            lMain.startSpeed = new ParticleSystem.MinMaxCurve(0.25f, 0.55f);
            lMain.gravityModifier = 0.08f;
            lMain.startSize = new ParticleSystem.MinMaxCurve(0.11f, 0.19f);
            lMain.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            lMain.maxParticles = 14;
            var lEmit = lPs.emission;
            lEmit.rateOverTime = 3.2f;
            var lShape = lPs.shape;
            lShape.shapeType = ParticleSystemShapeType.Circle;
            lShape.radius = HexRadius * 0.65f;
            lShape.rotation = new Vector3(90f, 0f, 0f);
            var lNoise = lPs.noise;
            lNoise.enabled = true;
            lNoise.strength = 0.65f;
            lNoise.frequency = 0.35f;
            var lRend = leafGo.GetComponent<ParticleSystemRenderer>();
            if (lRend != null)
            {
                lRend.sharedMaterial = b13LeafParticleMat;
                lRend.shadowCastingMode = ShadowCastingMode.Off;
                lRend.receiveShadows = false;
            }
            lPs.Play();
        }

        private Material b14SteamMat;

        private void BuildBiome14GearTree(Transform visual, Vector3 worldPos)
        {
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 41f + worldPos.z * 73f));
            int variant = seed % 3;

            var treePrefab = UnityEngine.Resources.Load<GameObject>($"Biome14_GearTree_{variant}");
            if (treePrefab != null)
            {
                var obj = Instantiate(treePrefab, visual);
                obj.name = $"ClockworkGearTree_{variant}";
                obj.transform.localPosition = Vector3.zero;
                obj.transform.localRotation = Quaternion.identity;
                obj.transform.localScale = Vector3.one * 1.05f;
                foreach (var c in obj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in obj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }

                // Mount a real slowly-spinning golden brass cogwheel floating just above the crown!
                var cogPrefab = UnityEngine.Resources.Load<GameObject>("Biome14_Cogwheel");
                if (cogPrefab != null)
                {
                    var cog = Instantiate(cogPrefab, obj.transform);
                    cog.name = "SpinningCrownCog";
                    cog.transform.localPosition = new Vector3(0f, 3.85f + variant * 0.25f, 0f);
                    cog.transform.localRotation = Quaternion.Euler(14f, 0f, -10f);
                    cog.transform.localScale = Vector3.one * 0.92f;
                    foreach (var c in cog.GetComponentsInChildren<Collider>(true)) Destroy(c);
                    var spin = cog.AddComponent<ClockworkSpin>();
                    spin.Axis = Vector3.up;
                    spin.DegreesPerSecond = (variant % 2 == 0 ? 26f : -24f);
                }
                return;
            }

            CreatePart(PrimitiveType.Cylinder, "GearTreeFallback", visual, new Vector3(0f, 1.5f, 0f), new Vector3(0.35f, 1.5f, 0.35f), Vector3.zero, brassMat);
        }

        private void BuildBiome14CopperRock(Transform visual, Vector3 worldPos)
        {
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 31f + worldPos.z * 59f));
            int variant = seed % 3;

            var rockPrefab = UnityEngine.Resources.Load<GameObject>($"Biome14_CopperRock_{variant}");
            if (rockPrefab != null)
            {
                var obj = Instantiate(rockPrefab, visual);
                obj.name = $"CopperGearRock_{variant}";
                obj.transform.localPosition = Vector3.zero;
                obj.transform.localRotation = Quaternion.identity;
                obj.transform.localScale = Vector3.one * 1.06f;
                foreach (var c in obj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in obj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            CreateFacetedPart("CopperRockFallback", visual, new Vector3(0f, 0.45f, 0f), new Vector3(1.5f, 0.9f, 1.4f), Vector3.zero, brassMat);
        }

        private void SpawnBiome14SteamAndGears(Transform parent, Vector3 centroid, Vector3[] worldCorners, int orderIndex, Vector2Int coord, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            var rng = new System.Random(14500 + orderIndex * 67 + coord.x * 31 + coord.y * 53);
            float surfaceY = centroid.y + TopHeight * 0.5f;

            if (b14SteamMat == null)
            {
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
                b14SteamMat = new Material(unlit);
                if (b14SteamMat.HasProperty("_BaseColor")) b14SteamMat.SetColor("_BaseColor", new Color(0.92f, 0.94f, 0.96f, 0.55f));
                if (b14SteamMat.HasProperty("_Color")) b14SteamMat.SetColor("_Color", new Color(0.92f, 0.94f, 0.96f, 0.55f));
            }

            // 1. Giant slow-turning bronze cogwheels embedded flush in the parcel floor!
            var cogPrefab = UnityEngine.Resources.Load<GameObject>("Biome14_Cogwheel");
            if (cogPrefab != null && TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.55f, 2.0f, 2.6f, rng, blockedSpots, surfaceY, out Vector3 gPos))
            {
                var gObj = Instantiate(cogPrefab, parent);
                gObj.name = "GroundEmbeddedGear";
                gObj.transform.position = new Vector3(gPos.x, surfaceY + 0.04f, gPos.z);
                gObj.transform.rotation = Quaternion.identity;
                gObj.transform.localScale = new Vector3(2.2f, 0.45f, 2.2f);
                foreach (var c in gObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                var spin = gObj.AddComponent<ClockworkSpin>();
                spin.Axis = Vector3.up;
                spin.DegreesPerSecond = (orderIndex % 2 == 0 ? 14f : -14f);
            }

            // 2. Copper grate steam vent emitting gentle rising white steam puffs
            if (TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.62f, 1.8f, 1.8f, rng, blockedSpots, surfaceY, out Vector3 sPos))
            {
                var ventRoot = new GameObject("CopperSteamVent").transform;
                ventRoot.SetParent(parent, true);
                ventRoot.position = new Vector3(sPos.x, surfaceY + 0.05f, sPos.z);
                var ring = CreatePart(PrimitiveType.Cylinder, "VentGrate", ventRoot, Vector3.zero, new Vector3(1.05f, 0.06f, 1.05f), Vector3.zero, brassMat != null ? brassMat : cliffMat);
                if (ring.TryGetComponent<Collider>(out var rc)) Destroy(rc);

                var psGo = new GameObject("SteamPuffs");
                psGo.transform.SetParent(ventRoot, false);
                psGo.transform.localPosition = new Vector3(0f, 0.12f, 0f);
                var ps = psGo.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                var main = ps.main;
                main.duration = 2.5f;
                main.loop = true;
                main.startLifetime = new ParticleSystem.MinMaxCurve(1.4f, 2.4f);
                main.startSpeed = new ParticleSystem.MinMaxCurve(0.85f, 1.45f);
                main.startSize = new ParticleSystem.MinMaxCurve(0.24f, 0.48f);
                main.maxParticles = 14;
                var emit = ps.emission;
                emit.rateOverTime = 5f;
                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 14f;
                shape.radius = 0.25f;
                shape.rotation = new Vector3(-90f, 0f, 0f);
                var psRend = psGo.GetComponent<ParticleSystemRenderer>();
                if (psRend != null)
                {
                    psRend.sharedMaterial = b14SteamMat;
                    psRend.shadowCastingMode = ShadowCastingMode.Off;
                    psRend.receiveShadows = false;
                }
                ps.Play();
            }
        }

        private void SpawnBiomeParcelMechanic(
            Transform parent,
            Vector3 centroid,
            Vector3[] worldCorners,
            BiomeSpec biome,
            int parcelInBiome,
            List<(Vector3 pos, float clearance)> blockedSpots)
        {
            // Determine mechanic type for this biome
            BiomeMechanicType mType = (biome.Index % 14) switch
            {
                0 or 5 or 6 or 10 => BiomeMechanicType.BouncePad,
                1 or 2 or 4 or 12 or 13 => BiomeMechanicType.SpeedPad,
                3 or 11 => BiomeMechanicType.WarpCrystal,
                _ => BiomeMechanicType.Geyser // 7 (Desert), 8 (Acid), 9 (Lava)
            };

            // Place on curated non-entry parcels so every biome feels lively & interactive without clutter
            bool shouldSpawn = mType == BiomeMechanicType.WarpCrystal
                ? (parcelInBiome == 1 || parcelInBiome == 5)
                : (parcelInBiome == 1 || parcelInBiome == 4 || parcelInBiome == 6);
            if (!shouldSpawn) return;

            var rng = new System.Random(19000 + biome.Index * 97 + parcelInBiome * 31 + worldSeed);
            float surfaceY = centroid.y + TopHeight * 0.5f;
            if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.52f, 2.0f, 2.2f, rng, blockedSpots, surfaceY, out Vector3 mPos))
                return;

            blockedSpots.Add((mPos, 2.0f));
            var go = new GameObject($"BiomeMechanic_{mType}_B{biome.Index + 1}_P{parcelInBiome}");
            go.transform.SetParent(parent, true);
            go.transform.position = new Vector3(mPos.x, surfaceY, mPos.z);

            Color accentCol = mType switch
            {
                BiomeMechanicType.BouncePad => biome.Index == 5 ? new Color(0.36f, 0.96f, 0.62f) : new Color(0.96f, 0.28f, 0.36f),
                BiomeMechanicType.SpeedPad => biome.Index == 4 ? new Color(0.36f, 0.90f, 1.00f) : new Color(1.00f, 0.80f, 0.22f),
                BiomeMechanicType.WarpCrystal => biome.Index == 11 ? new Color(0.28f, 0.96f, 0.88f) : new Color(0.76f, 0.38f, 1.00f),
                _ => biome.Index == 8 ? new Color(0.52f, 1.00f, 0.16f) : new Color(1.00f, 0.42f, 0.08f)
            };

            Material glowMat = new Material(towerGlowMat != null ? towerGlowMat : stoneTemplateMat);
            if (glowMat.HasProperty("_BaseColor")) glowMat.SetColor("_BaseColor", accentCol);
            if (glowMat.HasProperty("_EmissionColor"))
            {
                glowMat.EnableKeyword("_EMISSION");
                glowMat.SetColor("_EmissionColor", accentCol * 1.45f);
            }

            Transform animPart = null;
            GameObject plumeObj = null;

            switch (mType)
            {
                case BiomeMechanicType.BouncePad: // Plump Springy Giant Mushroom
                {
                    var stalk = CreatePart(PrimitiveType.Cylinder, "MushroomStalk", go.transform, new Vector3(0f, 0.34f, 0f), new Vector3(0.52f, 0.34f, 0.52f), Vector3.zero, stoneTemplateMat);
                    if (stalk.TryGetComponent<Collider>(out var sc)) Destroy(sc);
                    var cap = CreatePart(PrimitiveType.Sphere, "BounceCap", go.transform, new Vector3(0f, 0.72f, 0f), new Vector3(1.85f, 0.62f, 1.85f), Vector3.zero, glowMat);
                    if (cap.TryGetComponent<Collider>(out var cc)) Destroy(cc);
                    animPart = cap.transform;
                    break;
                }
                case BiomeMechanicType.SpeedPad: // Glowing Turbo Pad (or Spinning Brass Gear in Biome 14!)
                {
                    var baseRing = CreatePart(PrimitiveType.Cylinder, "SpeedRing", go.transform, new Vector3(0f, 0.05f, 0f), new Vector3(2.2f, 0.04f, 2.2f), Vector3.zero, cliffMat);
                    if (baseRing.TryGetComponent<Collider>(out var bc)) Destroy(bc);
                    var padDisc = CreatePart(PrimitiveType.Cylinder, "SpeedCore", go.transform, new Vector3(0f, 0.09f, 0f), new Vector3(1.65f, 0.04f, 1.65f), Vector3.zero, glowMat);
                    if (padDisc.TryGetComponent<Collider>(out var pc)) Destroy(pc);
                    animPart = padDisc.transform;
                    break;
                }
                case BiomeMechanicType.WarpCrystal: // Floating Paired Warp Crystal Pedestal
                {
                    EnsureRunicAltarMeshes();
                    CreateCustomMeshPart("WarpPedestal", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.16f, 0f), new Vector3(1.25f, 0.32f, 1.25f), Vector3.zero, cliffMat);
                    var cry = CreateCustomMeshPart("WarpCrystal", go.transform, sharedAltarCrystalMesh, new Vector3(0f, 1.45f, 0f), new Vector3(0.95f, 1.15f, 0.95f), Vector3.zero, glowMat);
                    animPart = cry.transform;
                    break;
                }
                case BiomeMechanicType.Geyser: // Rhythmic Erupting Thermal / Acid / Lava Geyser
                {
                    var rim = CreatePart(PrimitiveType.Cylinder, "GeyserRim", go.transform, new Vector3(0f, 0.14f, 0f), new Vector3(1.75f, 0.14f, 1.75f), Vector3.zero, cliffMat);
                    if (rim.TryGetComponent<Collider>(out var rc)) Destroy(rc);
                    var pool = CreatePart(PrimitiveType.Cylinder, "GeyserCore", go.transform, new Vector3(0f, 0.22f, 0f), new Vector3(1.25f, 0.06f, 1.25f), Vector3.zero, glowMat);
                    if (pool.TryGetComponent<Collider>(out var pc)) Destroy(pc);
                    plumeObj = CreatePart(PrimitiveType.Cylinder, "GeyserPlume", go.transform, new Vector3(0f, 1.45f, 0f), new Vector3(1.1f, 2.4f, 1.1f), Vector3.zero, glowMat);
                    if (plumeObj.TryGetComponent<Collider>(out var plc)) Destroy(plc);
                    if (plumeObj.TryGetComponent<Renderer>(out var plr)) plr.shadowCastingMode = ShadowCastingMode.Off;
                    animPart = pool.transform;
                    break;
                }
            }

            var mech = go.AddComponent<BiomeInteractiveMechanic>();
            mech.Configure(mType, biome.Index, animPart, glowMat, accentCol, plumeObj);
        }

        private void SpawnBiome13Windmill(Transform parent, Vector3 centroid, Vector3[] worldCorners, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome13LavenderMaterials();
            var rng = new System.Random(13901);
            if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.28f, 4.2f, 4.4f, rng, blockedSpots, centroid.y, out Vector3 millPos))
                millPos = centroid;

            var mRoot = new GameObject("Biome13_Windmill").transform;
            mRoot.SetParent(parent, false);
            AssetScaleConfig.Register(mRoot, AssetScaleCategory.Windmill);
            mRoot.position = millPos;
            mRoot.rotation = Quaternion.Euler(0f, 145f, 0f);

            var millPrefab = UnityEngine.Resources.Load<GameObject>("Biome13_Windmill");
            if (millPrefab != null)
            {
                var millObj = Instantiate(millPrefab, mRoot);
                millObj.name = "Windmill_FBX";
                millObj.transform.localPosition = Vector3.zero;
                millObj.transform.localRotation = Quaternion.identity;
                millObj.transform.localScale = Vector3.one * 1.12f;
                foreach (var c in millObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in millObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Stone")) mr.sharedMaterial = b13LimestoneMat;
                    else if (n.Contains("Plaster")) mr.sharedMaterial = b13PlasterMat;
                    else if (n.Contains("Wood")) mr.sharedMaterial = b13BarkMat;
                    else if (n.Contains("Roof")) mr.sharedMaterial = b13RoofMat;
                    else if (n.Contains("Blades")) mr.sharedMaterial = b13SailMat;
                    else if (n.Contains("Glow")) mr.sharedMaterial = b13GlowMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            var col = mRoot.gameObject.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, 3.0f, 0f);
            col.size = new Vector3(4.2f, 6.0f, 4.2f);

            mRoot.gameObject.AddComponent<WindmillVfx>();
            blockedSpots.Add((millPos, 4.8f));
        }

        private void SpawnBiome1TownHall(Transform parent, Vector3 centroid, Vector3[] worldCorners, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            float surfaceY = centroid.y + TopHeight * 0.5f;
            var rng = new System.Random(10201);
            if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.22f, 4.8f, 5.0f, rng, blockedSpots, surfaceY, out Vector3 hallPos))
                hallPos = new Vector3(centroid.x, surfaceY, centroid.z);
            hallPos.y = surfaceY;

            var hRoot = new GameObject("Biome1_TownHall").transform;
            hRoot.SetParent(parent, false);
            AssetScaleConfig.Register(hRoot, AssetScaleCategory.TownHall);
            hRoot.position = hallPos;
            // FBX front is local -Z; rotY = 45 deg aligns local -Z to (-0.707, 0, -0.707) = directly facing the camera!
            hRoot.rotation = Quaternion.Euler(0f, 45f, 0f);

            Material stoneMat   = MakeInstancedMat(stoneTemplateMat,   new Color(0.58f, 0.56f, 0.52f), 0.14f);
            Material plasterMat = MakeInstancedMat(stoneTemplateMat,   new Color(0.95f, 0.90f, 0.80f), 0.16f);
            Material woodMat    = MakeInstancedMat(barkTemplateMat,    new Color(0.34f, 0.21f, 0.11f), 0.14f);
            Material roofMat    = MakeInstancedMat(barkTemplateMat,    new Color(0.68f, 0.24f, 0.15f), 0.18f);
            Material greenMat   = MakeInstancedMat(foliageTemplateMat, new Color(0.16f, 0.56f, 0.30f), 0.22f);
            Material goldMat    = MakeInstancedMat(foliageTemplateMat, new Color(1.00f, 0.80f, 0.24f), 0.45f);
            if (goldMat.HasProperty("_EmissionColor"))
            {
                goldMat.EnableKeyword("_EMISSION");
                goldMat.SetColor("_EmissionColor", new Color(1.00f, 0.74f, 0.18f) * 2.0f);
            }
            Material portalMat = MakeInstancedMat(foliageTemplateMat, new Color(0.24f, 0.98f, 0.76f), 0.50f);
            if (portalMat.HasProperty("_EmissionColor"))
            {
                portalMat.EnableKeyword("_EMISSION");
                portalMat.SetColor("_EmissionColor", new Color(0.22f, 0.96f, 0.74f) * 2.25f);
            }

            // 1. Exterior Classic European Town Hall (NO domes, facing camera!)
            var hallPrefab = UnityEngine.Resources.Load<GameObject>("Biome1_TownHall");
            if (hallPrefab != null)
            {
                var hallObj = Instantiate(hallPrefab, hRoot);
                hallObj.name = "TownHall_FBX";
                hallObj.transform.localPosition = Vector3.zero;
                hallObj.transform.localRotation = Quaternion.identity;
                hallObj.transform.localScale = Vector3.one * 1.08f;
                foreach (var c in hallObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in hallObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Stone")) mr.sharedMaterial = stoneMat;
                    else if (n.Contains("Plaster")) mr.sharedMaterial = plasterMat;
                    else if (n.Contains("Wood")) mr.sharedMaterial = woodMat;
                    else if (n.Contains("Roof")) mr.sharedMaterial = roofMat;
                    else if (n.Contains("Green")) mr.sharedMaterial = greenMat;
                    else if (n.Contains("Gold")) mr.sharedMaterial = goldMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            var bodyCol = hRoot.gameObject.AddComponent<BoxCollider>();
            bodyCol.center = new Vector3(0f, 2.4f, 0.1f);
            bodyCol.size = new Vector3(6.8f, 4.8f, 4.8f);

            var lightGo = new GameObject("TownHallPorchLight");
            lightGo.transform.SetParent(hRoot, false);
            lightGo.transform.localPosition = new Vector3(0f, 3.0f, -3.4f);
            var porchLight = lightGo.AddComponent<Light>();
            porchLight.type = LightType.Point;
            porchLight.color = new Color(1.00f, 0.80f, 0.30f);
            porchLight.range = 20f;
            porchLight.intensity = 16f;

            // 2. Hidden Separate Cozy Home Interior Realm (far off map at 12000, 50, 12000, facing camera!)
            Vector3 hiddenOrigin = new Vector3(12000f, 50f, 12000f);
            Vector3 exteriorReturnPos = hRoot.TransformPoint(new Vector3(0f, 0.25f, -5.85f));

            Vector3 interiorSpawnPos = SpawnHiddenTownHallInterior(
                hiddenOrigin, exteriorReturnPos, 225f,
                stoneMat, plasterMat, woodMat, greenMat, goldMat, portalMat);

            // 3. Exterior Glowing Entrance Portal Circle right in front of the stairs (local -Z = facing camera!)
            var enterGo = new GameObject("TownHallEntrancePortal");
            enterGo.transform.SetParent(hRoot, false);
            enterGo.transform.localPosition = new Vector3(0f, 0.04f, -4.15f);

            var enterRing = CreatePart(PrimitiveType.Cylinder, "TownHallPortalRing", enterGo.transform, Vector3.zero, new Vector3(2.90f, 0.03f, 2.90f), Vector3.zero, goldMat);
            if (enterRing.TryGetComponent<Collider>(out var erc)) Destroy(erc);
            if (enterRing.TryGetComponent<Renderer>(out var err)) err.shadowCastingMode = ShadowCastingMode.Off;

            var enterInner = CreatePart(PrimitiveType.Cylinder, "TownHallPortalInner", enterGo.transform, new Vector3(0f, 0.015f, 0f), new Vector3(2.44f, 0.032f, 2.44f), Vector3.zero, portalMat);
            if (enterInner.TryGetComponent<Collider>(out var eic)) Destroy(eic);
            if (enterInner.TryGetComponent<Renderer>(out var eir)) eir.shadowCastingMode = ShadowCastingMode.Off;

            var enterTrigger = enterGo.AddComponent<SphereCollider>();
            enterTrigger.isTrigger = true;
            enterTrigger.radius = 1.65f;

            var enterPortal = enterGo.AddComponent<TownHallPortalTrigger>();
            enterPortal.Configure(interiorSpawnPos, 45f, toInterior: true, "🏠  BELEDİYE BİNASI", enterRing.transform);

            blockedSpots.Add((hallPos, 6.0f));
            blockedSpots.Add((hRoot.TransformPoint(new Vector3(0f, 0f, -4.15f)), 2.8f));
        }

        private Vector3 SpawnHiddenTownHallInterior(
            Vector3 origin,
            Vector3 exteriorReturnPos,
            float exteriorReturnYaw,
            Material stoneMat,
            Material wallMat,
            Material woodMat,
            Material plantMat,
            Material goldMat,
            Material portalMat)
        {
            var intRoot = new GameObject("HiddenRealm_TownHallInterior").transform;
            intRoot.position = origin;
            AssetScaleConfig.Register(intRoot, AssetScaleCategory.TownHallInterior);
            // Match exterior camera-facing rotation (rotY = 45 deg): back wall + fireplace at +Z, open view at -Z!
            intRoot.rotation = Quaternion.Euler(0f, 45f, 0f);

            Material floorMat = MakeInstancedMat(barkTemplateMat,    new Color(0.46f, 0.30f, 0.16f), 0.18f);
            Material rugMat   = MakeInstancedMat(foliageTemplateMat, new Color(0.74f, 0.22f, 0.18f), 0.12f);

            var intPrefab = UnityEngine.Resources.Load<GameObject>("Biome1_TownHallInterior");
            if (intPrefab != null)
            {
                var intObj = Instantiate(intPrefab, intRoot);
                intObj.name = "TownHallInterior_FBX";
                intObj.transform.localPosition = Vector3.zero;
                intObj.transform.localRotation = Quaternion.identity;
                foreach (var c in intObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in intObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Floor")) mr.sharedMaterial = floorMat;
                    else if (n.Contains("Walls")) mr.sharedMaterial = wallMat;
                    else if (n.Contains("Wood")) mr.sharedMaterial = woodMat;
                    else if (n.Contains("Rug")) mr.sharedMaterial = rugMat;
                    else if (n.Contains("Stone")) mr.sharedMaterial = stoneMat;
                    else if (n.Contains("Plants")) mr.sharedMaterial = plantMat;
                    else if (n.Contains("Glow")) mr.sharedMaterial = goldMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
            }

            // Solid hardwood floor & invisible perimeter walls so the player stays inside the cozy room
            var floorCol = intRoot.gameObject.AddComponent<BoxCollider>();
            floorCol.center = new Vector3(0f, -0.22f, 0f);
            floorCol.size = new Vector3(14.4f, 0.44f, 14.4f);

            AddBoundaryWall(intRoot, "WallBack",  new Vector3(0f, 2.2f, 6.8f),  new Vector3(14.4f, 4.4f, 0.8f));
            AddBoundaryWall(intRoot, "WallFront", new Vector3(0f, 2.2f, -7.1f), new Vector3(14.4f, 4.4f, 0.8f));
            AddBoundaryWall(intRoot, "WallLeft",  new Vector3(-6.8f, 2.2f, 0f), new Vector3(0.8f, 4.4f, 14.4f));
            AddBoundaryWall(intRoot, "WallRight", new Vector3(6.8f, 2.2f, 0f),  new Vector3(0.8f, 4.4f, 14.4f));

            // Warm cozy interior hearth & room lights
            var roomLightGo = new GameObject("CozyRoomLight");
            roomLightGo.transform.SetParent(intRoot, false);
            roomLightGo.transform.localPosition = new Vector3(0f, 5.2f, 1.5f);
            var roomLight = roomLightGo.AddComponent<Light>();
            roomLight.type = LightType.Point;
            roomLight.color = new Color(1.00f, 0.86f, 0.62f);
            roomLight.range = 28f;
            roomLight.intensity = 38f;

            // Study Desk Stats Zone right in front of the wooden desk (Blender -Y=-2.6 -> Unity +Z=+2.6, stand at +Z=+1.1)
            var statsGo = new GameObject("TownHallStatsDeskZone");
            statsGo.transform.SetParent(intRoot, false);
            statsGo.transform.localPosition = new Vector3(0f, 0.06f, 0.95f);

            var statsRing = CreatePart(PrimitiveType.Cylinder, "StatsDeskRing", statsGo.transform, Vector3.zero, new Vector3(2.85f, 0.03f, 2.85f), Vector3.zero, goldMat);
            if (statsRing.TryGetComponent<Collider>(out var src)) Destroy(src);
            if (statsRing.TryGetComponent<Renderer>(out var srr)) srr.shadowCastingMode = ShadowCastingMode.Off;

            var statsTrigger = statsGo.AddComponent<SphereCollider>();
            statsTrigger.isTrigger = true;
            statsTrigger.radius = 2.0f;

            var statsStation = statsGo.AddComponent<TownHallStation>();
            statsStation.ConfigureVisuals(roomLight, statsRing.transform);

            // Exit Return Portal Mat at the open front doorway (Unity local -Z = -5.85) -> Returns to Biome 1!
            var exitGo = new GameObject("TownHallExitPortal");
            exitGo.transform.SetParent(intRoot, false);
            exitGo.transform.localPosition = new Vector3(0f, 0.04f, -5.85f);

            var exitRing = CreatePart(PrimitiveType.Cylinder, "ExitPortalRing", exitGo.transform, Vector3.zero, new Vector3(2.75f, 0.03f, 2.75f), Vector3.zero, goldMat);
            if (exitRing.TryGetComponent<Collider>(out var xrc)) Destroy(xrc);
            if (exitRing.TryGetComponent<Renderer>(out var xrr)) xrr.shadowCastingMode = ShadowCastingMode.Off;

            var exitInner = CreatePart(PrimitiveType.Cylinder, "ExitPortalInner", exitGo.transform, new Vector3(0f, 0.015f, 0f), new Vector3(2.30f, 0.032f, 2.30f), Vector3.zero, portalMat);
            if (exitInner.TryGetComponent<Collider>(out var xic)) Destroy(xic);
            if (exitInner.TryGetComponent<Renderer>(out var xir)) xir.shadowCastingMode = ShadowCastingMode.Off;

            var exitTrigger = exitGo.AddComponent<SphereCollider>();
            exitTrigger.isTrigger = true;
            exitTrigger.radius = 1.55f;

            var exitPortal = exitGo.AddComponent<TownHallPortalTrigger>();
            exitPortal.Configure(exteriorReturnPos, exteriorReturnYaw, toInterior: false, "🌿  YEŞİL ORMAN", exitRing.transform);

            return intRoot.TransformPoint(new Vector3(0f, 0.25f, -3.2f));
        }

        private static void AddBoundaryWall(Transform parent, string name, Vector3 localCenter, Vector3 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localCenter;
            var col = go.AddComponent<BoxCollider>();
            col.size = size;
        }

        /// <summary>
        /// Biome 4: Blender-sculpted Amethyst Crystal Geode Rock bursting with 8 sharp hexagonal purple crystal spires.
        /// </summary>
        private void BuildBiome4BluePurpleStone(Transform visual, Vector3 worldPos)
        {
            EnsureBiome4SakuraMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 53f + worldPos.z * 29f));
            int variant = seed % 3;

            var rockPrefab = UnityEngine.Resources.Load<GameObject>($"Biome4_CrystalRock_{variant}");
            if (rockPrefab != null)
            {
                var rockObj = Instantiate(rockPrefab, visual);
                rockObj.name = $"AmethystCrystalRock_{variant}";
                rockObj.transform.localPosition = Vector3.zero;
                rockObj.transform.localRotation = Quaternion.Euler(0f, (seed * 43) % 360, 0f);
                rockObj.transform.localScale = Vector3.one * 1.04f;
                foreach (var c in rockObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in rockObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (mr.sharedMaterials.Length >= 2)
                        mr.sharedMaterials = new[] { b4StoneDeepBlueMat, b4AmethystCrystalMat };
                    else
                        mr.sharedMaterial = b4AmethystCrystalMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            CreateFacetedPart("B4RockMain", visual, new Vector3(0f, 0.62f, 0f), new Vector3(1.65f, 1.28f, 1.50f), Vector3.zero, b4AmethystCrystalMat);
        }

        /// <summary>
        /// Biome 9 (Acid Valley): Completely rotted green & brown gnarled tree with hanging mossy vines.
        /// </summary>
        private void BuildRottedAcidTreeWithVines(Transform visual, Vector3 worldPos)
        {
            EnsureBiome9AcidMaterials();
            int seed = Mathf.Abs(Mathf.RoundToInt(worldPos.x * 43f + worldPos.z * 89f));
            int variant = seed % 3;

            var acidPrefab = UnityEngine.Resources.Load<GameObject>($"Biome9_AcidTree_{variant}");
            if (acidPrefab != null)
            {
                var treeObj = Instantiate(acidPrefab, visual);
                treeObj.name = $"AcidMushroomTree_{variant}";
                treeObj.transform.localPosition = Vector3.zero;
                treeObj.transform.localRotation = Quaternion.identity;
                treeObj.transform.localScale = Vector3.one * 1.06f;
                foreach (var c in treeObj.GetComponentsInChildren<Collider>(true)) Destroy(c);
                foreach (var mr in treeObj.GetComponentsInChildren<MeshRenderer>(true))
                {
                    string n = mr.gameObject.name;
                    if (n.Contains("Trunk")) mr.sharedMaterial = b9RottedBarkDarkMat;
                    else if (n.Contains("Cap")) mr.sharedMaterial = b9RottedFoliageGreenMat;
                    else if (n.Contains("Glow")) mr.sharedMaterial = b9AcidBubbleMat;
                    else if (n.Contains("Vine")) mr.sharedMaterial = b9HangingVineMat;
                    mr.shadowCastingMode = ShadowCastingMode.On;
                    mr.receiveShadows = true;
                }
                return;
            }

            var rng = new System.Random(seed);

            float crookX = (float)(rng.NextDouble() * 14.0 - 7.0);
            float crookZ = (float)(rng.NextDouble() * 14.0 - 7.0);

            // Decayed gnarled brown-olive trunk with mossy rot patches
            CreatePart(PrimitiveType.Cylinder, "RotRoot", visual, new Vector3(0f, 0.22f, 0f), new Vector3(0.66f, 0.28f, 0.66f), Vector3.zero, b9RottedBarkMossMat);
            CreatePart(PrimitiveType.Cylinder, "RotTrunkLower", visual, new Vector3(0f, 0.92f, 0f), new Vector3(0.42f, 0.92f, 0.42f), new Vector3(crookX, 0f, crookZ), b9RottedBarkDarkMat);
            CreatePart(PrimitiveType.Cylinder, "RotTrunkUpper", visual, new Vector3(crookZ * -0.02f, 1.98f, crookX * 0.02f), new Vector3(0.30f, 0.78f, 0.30f), new Vector3(-crookX * 0.8f, 18f, crookZ * 1.1f), b9RottedBarkMossMat);

            // 4 crooked dead/rotted branches spreading outward
            Vector3[] branchTips =
            {
                new Vector3( 1.08f, 2.38f,  0.42f),
                new Vector3(-1.05f, 2.52f,  0.34f),
                new Vector3( 0.24f, 2.44f, -1.02f),
                new Vector3(-0.35f, 2.68f,  0.96f)
            };

            for (int b = 0; b < branchTips.Length; b++)
            {
                Vector3 start = new Vector3(0f, 1.85f + (b % 2) * 0.22f, 0f);
                Vector3 mid = (start + branchTips[b]) * 0.5f;
                Vector3 dir = branchTips[b] - start;
                float len = dir.magnitude;

                var limb = CreatePart(PrimitiveType.Cylinder, $"RotBranch_{b}", visual, mid, new Vector3(0.16f, len * 0.52f, 0.16f), Vector3.zero, (b % 2 == 0) ? b9RottedBarkDarkMat : b9RottedBarkMossMat);
                limb.transform.localRotation = Quaternion.FromToRotation(Vector3.up, dir.normalized);

                // Sparse rotted brown & sickly green foliage clumps on each limb
                Material clumpMat = (b % 2 == 0) ? b9RottedFoliageBrownMat : b9RottedFoliageGreenMat;
                CreateFacetedPart($"RotFoliage_{b}", visual, branchTips[b] + new Vector3(0f, 0.18f, 0f), new Vector3(1.18f, 0.64f, 1.12f), new Vector3(12f * b, 40f * b, -10f), clumpMat);

                // 2 hanging vines dangling straight down from each rotted branch!
                for (int v = 0; v < 2; v++)
                {
                    float frac = v == 0 ? 0.68f : 0.96f;
                    Vector3 anchor = Vector3.Lerp(start, branchTips[b], frac);
                    float vineLen = 0.78f + (float)rng.NextDouble() * 0.95f;
                    float swayX = (float)(rng.NextDouble() * 8.0 - 4.0);
                    float swayZ = (float)(rng.NextDouble() * 8.0 - 4.0);
                    Material vMat = (v == 0) ? b9HangingVineMat : b9RottedFoliageBrownMat;
                    CreatePart(PrimitiveType.Cylinder, $"HangingVine_{b}_{v}", visual, anchor - new Vector3(0f, vineLen * 0.5f, 0f), new Vector3(0.065f, vineLen * 0.5f, 0.065f), new Vector3(swayX, 0f, swayZ), vMat);
                    CreateFacetedPart($"VineLeaf_{b}_{v}", visual, anchor - new Vector3(0f, vineLen * 0.92f, 0f), new Vector3(0.18f, 0.24f, 0.16f), new Vector3(15f, v * 65f, 0f), b9HangingVineMat);
                }
            }

            // Decayed mossy-brown top cap
            CreateFacetedPart("RotCrown", visual, new Vector3(0f, 3.05f, 0f), new Vector3(1.55f, 0.80f, 1.48f), new Vector3(8f, 33f, -12f), b9RottedFoliageGreenMat);
            CreateFacetedPart("RotCrownSpot", visual, new Vector3(0.32f, 3.25f, -0.20f), new Vector3(0.95f, 0.56f, 0.90f), new Vector3(-14f, 75f, 10f), b9RottedFoliageBrownMat);
        }

        /// <summary>
        /// Biome 9 (Acid Valley): Spawns scattered, uniquely arranged glowing acid lakes on each parcel
        /// (seeded per parcel coord & orderIndex so no two parcels look alike).
        /// </summary>
        private void SpawnBiomeAcidLakes(Transform parent, Vector3 centroid, Vector3[] worldCorners, int orderIndex, Vector2Int coord, List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureBiome9AcidMaterials();
            int seed = (orderIndex + 17) * 73856093 ^ (coord.x + 31) * 19349663 ^ (coord.y + 53) * 83492791;
            var rng = new System.Random(seed);

            // Vary lake count per parcel (2 to 5 scattered organic puddles/pools of widely varying size)
            int targetLakes = 2 + (Mathf.Abs(seed) % 4);
            float surfaceY = centroid.y + TopHeight * 0.5f;
            var placedLakes = new List<(Vector3 pos, float outerR)>();

            for (int i = 0; i < targetLakes; i++)
            {
                // Mix of small scattered seepage puddles (0.85m..1.35m) and larger irregular acid pools (1.45m..2.30m)
                float avgRadius = (i % 2 == 0)
                    ? 1.35f + (float)rng.NextDouble() * 0.95f
                    : 0.85f + (float)rng.NextDouble() * 0.55f;
                float outerR = avgRadius * 1.36f + 0.55f;

                Vector3 lakePos = Vector3.zero;
                bool found = false;
                for (int attempt = 0; attempt < 36; attempt++)
                {
                    if (!TryPickClusteredSpot(centroid, centroid, worldCorners, HexRadius * 0.78f, outerR + 0.35f, outerR + 0.55f, rng, blockedSpots, surfaceY, out Vector3 candidate))
                        continue;

                    bool overlaps = false;
                    for (int p = 0; p < placedLakes.Count; p++)
                    {
                        Vector3 d = candidate - placedLakes[p].pos;
                        d.y = 0f;
                        if (d.magnitude < outerR + placedLakes[p].outerR + 0.75f)
                        {
                            overlaps = true;
                            break;
                        }
                    }

                    if (!overlaps)
                    {
                        lakePos = candidate;
                        found = true;
                        break;
                    }
                }
                if (!found) continue;

                var lakeGo = new GameObject($"AcidLake_{orderIndex}_{i}");
                lakeGo.transform.SetParent(parent, true);
                lakeGo.transform.position = new Vector3(lakePos.x, surfaceY + 0.01f, lakePos.z);
                lakeGo.transform.rotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);

                // Continuous organic jagged shoreline mesh (zero circular cylinder / cucumber look!)
                lakeGo.AddComponent<MeshFilter>().sharedMesh = Biome10VolcanicMeshFactory.BuildOrganicLavaPondMesh(seed + i * 733, avgRadius);
                var mr = lakeGo.AddComponent<MeshRenderer>();
                mr.sharedMaterials = new[] { b9AcidRimMat, b9AcidLiquidMat };
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;

                placedLakes.Add((lakePos, outerR));
                blockedSpots.Add((lakePos, outerR + 0.55f));
            }
        }

        private static readonly string[] RockVariationResources = { "Rock_Var01", "Rock_Var02", "Rock_Var03" };

        private void SpawnStone(Transform parent, Vector3 pos, BiomeSpec biome, Material stoneMat, float scale, float yawDeg)
        {
            var root = new GameObject($"Stone_{biome.StoneName}");
            root.transform.SetParent(parent);
            root.transform.position = pos;
            root.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

            var col = root.AddComponent<SphereCollider>();
            col.center = new Vector3(0f, 0.78f, 0f);
            col.radius = 1.05f;

            var visual = new GameObject("Visual").transform;
            visual.SetParent(root.transform, false);
            visual.localScale = Vector3.one * Mathf.Clamp(scale, 0.85f, 1.02f);
            AssetScaleConfig.Register(root.transform, AssetScaleCategory.Rocks);

            if (biome.Index == 3)
            {
                // Biome 4: Faceted Low-Poly Blue & Purple Stones
                BuildBiome4BluePurpleStone(visual, pos);
                var b4Node = root.AddComponent<ResourceNode>();
                b4Node.ConfigureDynamic(biome.StoneId, biome.StoneName, HarvestToolType.Pickaxe, biome.StoneColor, biome.RequiredToolLevel, biome.NodeDurability, 1, 2, biome.StoneRespawnSeconds, visual);
                return;
            }
            if (biome.Index == 6)
            {
                // Biome 7 (Candy Land): Keep original LowPoly_Rock_Candy prefab with its intact red-white candy-cane stripe UVs!
                var candyPrefab = UnityEngine.Resources.Load<GameObject>("LowPoly_Rock_Candy");
                if (candyPrefab != null)
                {
                    var candyObj = Instantiate(candyPrefab, visual);
                    candyObj.name = "LowPoly_Rock_Candy";
                    candyObj.transform.localPosition = Vector3.zero;
                    candyObj.transform.localRotation = Quaternion.identity;
                    var colToRemove = candyObj.GetComponent<Collider>();
                    if (colToRemove != null) Destroy(colToRemove);
                    var b7Node = root.AddComponent<ResourceNode>();
                    b7Node.ConfigureDynamic(biome.StoneId, biome.StoneName, HarvestToolType.Pickaxe, biome.StoneColor, biome.RequiredToolLevel, biome.NodeDurability, 1, 2, biome.StoneRespawnSeconds, visual);
                    return;
                }
            }
            if (biome.Index == 7)
            {
                // Biome 8: Wind-Carved Layered Desert Canyon Sandstone Mesa Stones
                BuildBiome8DesertCanyonStone(visual, pos);
                var b8Node = root.AddComponent<ResourceNode>();
                b8Node.ConfigureDynamic(biome.StoneId, biome.StoneName, HarvestToolType.Pickaxe, biome.StoneColor, biome.RequiredToolLevel, biome.NodeDurability, 1, 2, biome.StoneRespawnSeconds, visual);
                return;
            }
            if (biome.Index == 5)
            {
                // Biome 6: Blender-sculpted Mossy Swamp Boulders with glowing emerald mushrooms
                BuildBiome6SwampRock(visual, pos);
                var b6Node = root.AddComponent<ResourceNode>();
                b6Node.ConfigureDynamic(biome.StoneId, biome.StoneName, HarvestToolType.Pickaxe, biome.StoneColor, biome.RequiredToolLevel, biome.NodeDurability, 1, 2, biome.StoneRespawnSeconds, visual);
                return;
            }
            if (biome.Index == 9)
            {
                // Biome 10: Unique Hollow Obsidian Basalt-Prism Cage with Suspended Magma Core
                BuildBiome10VolcanicPrismStone(visual, pos);
                var b10Node = root.AddComponent<ResourceNode>();
                b10Node.ConfigureDynamic(biome.StoneId, biome.StoneName, HarvestToolType.Pickaxe, biome.StoneColor, biome.RequiredToolLevel, biome.NodeDurability, 1, 2, biome.StoneRespawnSeconds, visual);
                return;
            }
            if (biome.Index == 10)
            {
                // Biome 11 (Ladin Ormanı): Blender-sculpted mossy Nordic granite boulders
                BuildBiome11AlpineRock(visual, pos);
                var b11Node = root.AddComponent<ResourceNode>();
                b11Node.ConfigureDynamic(biome.StoneId, biome.StoneName, HarvestToolType.Pickaxe, biome.StoneColor, biome.RequiredToolLevel, biome.NodeDurability, 1, 2, biome.StoneRespawnSeconds, visual);
                return;
            }
            if (biome.Index == 11)
            {
                // Biome 12 (Mercan Resifi): Blender-sculpted porous reef limestone rocks with clam shells & glowing pearls
                BuildBiome12ReefRock(visual, pos);
                var b12Node = root.AddComponent<ResourceNode>();
                b12Node.ConfigureDynamic(biome.StoneId, biome.StoneName, HarvestToolType.Pickaxe, biome.StoneColor, biome.RequiredToolLevel, biome.NodeDurability, 1, 2, biome.StoneRespawnSeconds, visual);
                return;
            }
            if (biome.Index == 12)
            {
                // Biome 13 (Zümrüt Bambu Vadisi): Blender-sculpted jagged gray mountain boulders
                BuildBiome13LimestoneRock(visual, pos);
                var b13Node = root.AddComponent<ResourceNode>();
                b13Node.ConfigureDynamic(biome.StoneId, biome.StoneName, HarvestToolType.Pickaxe, biome.StoneColor, biome.RequiredToolLevel, biome.NodeDurability, 1, 2, biome.StoneRespawnSeconds, visual);
                return;
            }
            if (biome.Index == 13)
            {
                // Biome 14 (Çark Vadisi): Blender-sculpted oxidized copper & embedded brass gear boulders
                BuildBiome14CopperRock(visual, pos);
                var b14Node = root.AddComponent<ResourceNode>();
                b14Node.ConfigureDynamic(biome.StoneId, biome.StoneName, HarvestToolType.Pickaxe, biome.StoneColor, biome.RequiredToolLevel, biome.NodeDurability, 1, 2, biome.StoneRespawnSeconds, visual);
                return;
            }

            // Pick one of the 3 new 4-stage sculpted rock variations deterministically by position
            int varIdx = Mathf.Abs(Mathf.RoundToInt(pos.x * 13f + pos.z * 29f + biome.Index * 7f)) % RockVariationResources.Length;
            GameObject varPrefab = UnityEngine.Resources.Load<GameObject>(RockVariationResources[varIdx]);

            Material biomeMat = stoneMat;
            string legacyResName = GetStoneResourceName(biome);
            if (!string.IsNullOrEmpty(legacyResName) && legacyResName != "LowPoly_Rock")
            {
                var legacyPrefab = UnityEngine.Resources.Load<GameObject>(legacyResName);
                if (legacyPrefab != null)
                {
                    var legacyMr = legacyPrefab.GetComponentInChildren<MeshRenderer>(true);
                    if (legacyMr != null && legacyMr.sharedMaterial != null)
                        biomeMat = legacyMr.sharedMaterial;
                }
            }

            if (varPrefab != null)
            {
                var rockObj = Instantiate(varPrefab, visual);
                rockObj.name = RockVariationResources[varIdx];
                rockObj.transform.localPosition = Vector3.zero;
                rockObj.transform.localRotation = Quaternion.identity;
                var colToRemove = rockObj.GetComponent<Collider>();
                if (colToRemove != null) Destroy(colToRemove);
                var mr = rockObj.GetComponentInChildren<MeshRenderer>();
                if (mr != null && biomeMat != null && biome.Index != 0)
                    mr.sharedMaterial = biomeMat;
            }
            else
            {
                var rockPrefab = UnityEngine.Resources.Load<GameObject>(legacyResName)
                                 ?? UnityEngine.Resources.Load<GameObject>("LowPoly_Rock");
                if (rockPrefab != null)
                {
                    var rockObj = Instantiate(rockPrefab, visual);
                    rockObj.name = "LowPoly_Rock";
                    rockObj.transform.localPosition = Vector3.zero;
                    rockObj.transform.localRotation = Quaternion.identity;
                    var colToRemove = rockObj.GetComponent<Collider>();
                    if (colToRemove != null) Destroy(colToRemove);
                    var mr = rockObj.GetComponentInChildren<MeshRenderer>();
                    if (mr != null && mr.sharedMaterial == null && stoneMat != null) mr.sharedMaterial = stoneMat;
                }
                else
                {
                    CreatePart(PrimitiveType.Sphere, "RockA", visual, new Vector3(0f, 0.52f, 0f), new Vector3(1.55f, 1.05f, 1.40f), new Vector3(8f, 25f, -6f), stoneMat);
                }
            }

            var node = root.AddComponent<ResourceNode>();
            float hits = Mathf.Max(4f, biome.NodeDurability);
            node.ConfigureDynamic(biome.StoneId, biome.StoneName, HarvestToolType.Pickaxe, biome.StoneColor, biome.RequiredToolLevel, hits, 1, 2, biome.StoneRespawnSeconds, visual);
        }

        private static string GetStoneResourceName(BiomeSpec biome)
        {
            if (biome.Index == 0) return "LowPoly_Rock";
            if (biome.Index == 2) return "LowPoly_Rock_Flowers";
            if (biome.Index == 3) return "LowPoly_Rock_Crystal";
            if (biome.Index == 4) return "LowPoly_Rock_Ice";
            if (biome.Index == 5) return "LowPoly_Rock_Swamp";
            if (biome.Index == 6) return "LowPoly_Rock_Candy";
            if (biome.Index == 7) return "LowPoly_Rock_Orange";
            if (biome.Index == 8) return "LowPoly_Rock_Coal";
            if (biome.Index == 9) return "LowPoly_Rock_Lava";
            if (biome.Index == 10) return "LowPoly_Rock_BrownBlack";

            string n = biome.BiomeName ?? string.Empty;
            if (n.Contains("Buz") || n.Contains("Tundra") || n.Contains("Donmuş") || n.Contains("Safir"))
                return "LowPoly_Rock_Ice";
            if (n.Contains("Kehribar") || n.Contains("Altın") || n.Contains("Çöl") || n.Contains("Bozkır") || n.Contains("Savan") || n.Contains("Sülfür") || n.Contains("Güneş"))
                return "LowPoly_Rock_Sandstone";
            if (n.Contains("Bazalt") || n.Contains("Obsidyen") || n.Contains("Lav") || n.Contains("Kül") || n.Contains("Karanlık") || n.Contains("Gölge") || n.Contains("Demir"))
                return "LowPoly_Rock_Basalt";
            if (n.Contains("Kristal") || n.Contains("Ametist") || n.Contains("Mistik") || n.Contains("Eter") || n.Contains("Nebula") ||
                n.Contains("Kuantum") || n.Contains("Zaman") || n.Contains("Hiper") || n.Contains("Hiçlik") || n.Contains("Kozmik") || n.Contains("Kuvars"))
                return "LowPoly_Rock_Crystal";

            return (biome.Index % 5) switch
            {
                1 => "LowPoly_Rock_Sandstone",
                2 => "LowPoly_Rock_Basalt",
                3 => "LowPoly_Rock_Crystal",
                4 => "LowPoly_Rock_Ice",
                _ => "LowPoly_Rock"
            };
        }

        private static Color GetBiomeSignatureLightColor(BiomeSpec biome)
        {
            Color baseCol = Color.Lerp(biome.FoliageColor, biome.GroundColor, 0.22f);
            Color.RGBToHSV(baseCol, out float h, out float s, out float v);
            // Keep each biome's unique hue while making it luminous and vibrant as a light source
            s = Mathf.Clamp(s * 1.18f, 0.45f, 0.92f);
            v = Mathf.Clamp(Mathf.Max(v, 0.88f), 0.88f, 1.00f);
            Color vivid = Color.HSVToRGB(h, s, v);
            return Color.Lerp(vivid, Color.white, 0.16f);
        }

        private static Transform CreateHollowRing(string name, Transform parent, Vector3 localPos, Vector3 localEuler, float radius, float thickness, int segments, Material mat)
        {
            var ringRoot = new GameObject(name).transform;
            ringRoot.SetParent(parent, false);
            ringRoot.localPosition = localPos;
            ringRoot.localRotation = Quaternion.Euler(localEuler);

            float segLen = (2f * Mathf.PI * radius / segments) * 1.12f;
            for (int i = 0; i < segments; i++)
            {
                float ang = (i / (float)segments) * Mathf.PI * 2f;
                Vector3 p = new Vector3(Mathf.Cos(ang) * radius, 0f, Mathf.Sin(ang) * radius);
                float yaw = -ang * Mathf.Rad2Deg;
                CreatePart(PrimitiveType.Cube, $"Seg_{i}", ringRoot, p, new Vector3(thickness, thickness, segLen), new Vector3(0f, yaw, 0f), mat);
            }
            return ringRoot;
        }

        private void SpawnLightTower(Transform parent, Vector3 pos, Vector3 parcelCenter, string id, BiomeSpec biome)
        {
            var go = new GameObject($"LightTower_{id}");
            go.transform.SetParent(parent);
            AssetScaleConfig.Register(go.transform, AssetScaleCategory.LightTower);
            go.transform.position = pos;

            GroundTextureStyle style = ProceduralGroundTextureFactory.GetStyleForBiome(biome);

            Material stoneMat = new Material(stoneTemplateMat != null ? stoneTemplateMat : cliffMat);
            Material bodyMat = new Material(barkTemplateMat != null ? barkTemplateMat : steelMat);
            Material trimMat = new Material(brassMat != null ? brassMat : steelMat);
            Material leafMat = new Material(foliageTemplateMat != null ? foliageTemplateMat : cliffMat);
            Material lanternMat = new Material(towerGlowMat != null ? towerGlowMat : foliageTemplateMat);

            // Soft additive glowing aura halo material
            Shader unlitSh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            var haloMat = new Material(unlitSh) { name = $"LanternHalo_{id}" };
            if (haloMat.HasProperty("_Surface")) haloMat.SetFloat("_Surface", 1f);
            if (haloMat.HasProperty("_Blend")) haloMat.SetFloat("_Blend", 0f);
            if (haloMat.HasProperty("_SrcBlend")) haloMat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            if (haloMat.HasProperty("_DstBlend")) haloMat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            if (haloMat.HasProperty("_ZWrite")) haloMat.SetFloat("_ZWrite", 0f);
            haloMat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            haloMat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;

            Color biomeLightCol = GetBiomeSignatureLightColor(biome);
            lanternMat.SetColor("_BaseColor", biomeLightCol);
            if (lanternMat.HasProperty("_EmissionColor"))
            {
                lanternMat.EnableKeyword("_EMISSION");
                lanternMat.SetColor("_EmissionColor", biomeLightCol * 1.4f);
            }
            Color lightCol = biomeLightCol;
            GameObject glowObj;
            Transform animatedCore = null;
            Transform[] rings = null;
            Vector3 lightLocalPos = new Vector3(0f, 3.7f, 0f);
            float haloScale = 1.18f;

            switch (style)
            {
                case GroundTextureStyle.SandStone:
                {
                    // Desert Sun-Temple Brazier Obelisk with 4 golden sun-horns & true hollow rotating solar ring
                    stoneMat.SetColor("_BaseColor", Color.Lerp(new Color(0.88f, 0.74f, 0.48f), biome.StoneColor, 0.40f));
                    trimMat.SetColor("_BaseColor", new Color(0.98f, 0.76f, 0.22f));
                    lightCol = Color.Lerp(new Color(1.00f, 0.78f, 0.24f), biome.FoliageColor, 0.20f);

                    CreatePart(PrimitiveType.Cube, "SandStepLow", go.transform, new Vector3(0f, 0.14f, 0f), new Vector3(1.80f, 0.28f, 1.80f), Vector3.zero, stoneMat);
                    CreatePart(PrimitiveType.Cube, "SandStepHigh", go.transform, new Vector3(0f, 0.38f, 0f), new Vector3(1.30f, 0.22f, 1.30f), Vector3.zero, trimMat);
                    CreatePart(PrimitiveType.Cube, "ObeliskLower", go.transform, new Vector3(0f, 1.32f, 0f), new Vector3(0.72f, 1.68f, 0.72f), Vector3.zero, stoneMat);
                    CreatePart(PrimitiveType.Cube, "ObeliskUpper", go.transform, new Vector3(0f, 2.48f, 0f), new Vector3(0.54f, 0.86f, 0.54f), Vector3.zero, stoneMat);
                    CreatePart(PrimitiveType.Cube, "GoldBandLow", go.transform, new Vector3(0f, 1.52f, 0f), new Vector3(0.84f, 0.12f, 0.84f), Vector3.zero, trimMat);
                    CreatePart(PrimitiveType.Cube, "GoldBandHigh", go.transform, new Vector3(0f, 2.86f, 0f), new Vector3(0.74f, 0.14f, 0.74f), Vector3.zero, trimMat);
                    CreatePart(PrimitiveType.Cylinder, "BrazierBowl", go.transform, new Vector3(0f, 3.08f, 0f), new Vector3(1.12f, 0.18f, 1.12f), Vector3.zero, trimMat);

                    // 4 upturned golden sun-horns cradling the solar flame cleanly outside the core
                    for (int h = 0; h < 4; h++)
                    {
                        float ang = h * 90f * Mathf.Deg2Rad;
                        Vector3 hp = new Vector3(Mathf.Cos(ang) * 0.62f, 3.56f, Mathf.Sin(ang) * 0.62f);
                        CreatePart(PrimitiveType.Cube, $"SunHorn_{h}", go.transform, hp, new Vector3(0.12f, 0.76f, 0.12f), new Vector3(Mathf.Sin(ang) * -18f, 0f, Mathf.Cos(ang) * 18f), trimMat);
                    }

                    Transform sunRing = CreateHollowRing("SolarRing", go.transform, new Vector3(0f, 3.82f, 0f), new Vector3(26f, 0f, 18f), 0.78f, 0.06f, 12, trimMat);
                    rings = new[] { sunRing };
                    glowObj = CreatePart(PrimitiveType.Sphere, "SolarFlame", go.transform, new Vector3(0f, 3.82f, 0f), new Vector3(0.54f, 0.66f, 0.54f), Vector3.zero, lanternMat);
                    animatedCore = glowObj.transform;
                    lightLocalPos = new Vector3(0f, 3.82f, 0f);
                    haloScale = 1.22f;
                    break;
                }

                case GroundTextureStyle.SnowFrost:
                {
                    // Aurora Glacier Crystal Beacon with 5 radial ice buttresses + true hollow aurora ring
                    stoneMat.SetColor("_BaseColor", new Color(0.86f, 0.94f, 1.00f));
                    bodyMat.SetColor("_BaseColor", Color.Lerp(new Color(0.36f, 0.80f, 0.98f), biome.StoneColor, 0.25f));
                    trimMat.SetColor("_BaseColor", new Color(0.72f, 0.96f, 1.00f));
                    lightCol = new Color(0.36f, 0.94f, 1.00f);

                    CreatePart(PrimitiveType.Sphere, "SnowDrift", go.transform, new Vector3(0f, 0.20f, 0f), new Vector3(1.82f, 0.44f, 1.82f), Vector3.zero, stoneMat);
                    CreatePart(PrimitiveType.Cube, "IceCoreShaft", go.transform, new Vector3(0f, 1.44f, 0f), new Vector3(0.52f, 2.20f, 0.52f), new Vector3(0f, 45f, 0f), bodyMat);
                    for (int s = 0; s < 5; s++)
                    {
                        float ang = s * 72f * Mathf.Deg2Rad;
                        Vector3 sp = new Vector3(Mathf.Cos(ang) * 0.58f, 0.90f, Mathf.Sin(ang) * 0.58f);
                        CreatePart(PrimitiveType.Cube, $"IceButtress_{s}", go.transform, sp, new Vector3(0.22f, 1.28f, 0.22f), new Vector3(Mathf.Sin(ang) * -20f, s * 72f, Mathf.Cos(ang) * 20f), bodyMat);
                    }
                    CreatePart(PrimitiveType.Cylinder, "FrostChalice", go.transform, new Vector3(0f, 2.66f, 0f), new Vector3(0.92f, 0.14f, 0.92f), Vector3.zero, stoneMat);
                    Transform frostRing = CreateHollowRing("AuroraRing", go.transform, new Vector3(0f, 3.68f, 0f), new Vector3(24f, 0f, -20f), 0.78f, 0.055f, 12, trimMat);
                    rings = new[] { frostRing };
                    glowObj = CreatePart(PrimitiveType.Cube, "AuroraDiamond", go.transform, new Vector3(0f, 3.68f, 0f), new Vector3(0.46f, 0.74f, 0.46f), new Vector3(35f, 45f, 35f), lanternMat);
                    animatedCore = glowObj.transform;
                    lightLocalPos = new Vector3(0f, 3.68f, 0f);
                    haloScale = 1.24f;
                    break;
                }

                case GroundTextureStyle.SwampMoss:
                {
                    // Enchanted Bioluminescent Giant Glow-Mushroom Trio
                    stoneMat.SetColor("_BaseColor", Color.Lerp(new Color(0.20f, 0.34f, 0.26f), biome.GroundColor, 0.30f));
                    bodyMat.SetColor("_BaseColor", new Color(0.80f, 0.76f, 0.60f));
                    leafMat.SetColor("_BaseColor", Color.Lerp(new Color(0.22f, 0.78f, 0.30f), biome.FoliageColor, 0.50f));
                    lightCol = Color.Lerp(new Color(0.26f, 1.00f, 0.56f), biome.FoliageColor, 0.30f);

                    CreatePart(PrimitiveType.Sphere, "MossyMound", go.transform, new Vector3(0f, 0.20f, 0f), new Vector3(1.72f, 0.44f, 1.72f), Vector3.zero, leafMat);
                    CreatePart(PrimitiveType.Cylinder, "HeroStem", go.transform, new Vector3(0f, 1.52f, 0f), new Vector3(0.40f, 1.38f, 0.40f), new Vector3(5f, 0f, 6f), bodyMat);
                    CreatePart(PrimitiveType.Sphere, "HeroCapTop", go.transform, new Vector3(0.10f, 3.16f, 0.08f), new Vector3(1.88f, 0.68f, 1.88f), Vector3.zero, stoneMat);
                    glowObj = CreatePart(PrimitiveType.Sphere, "HeroGlowGills", go.transform, new Vector3(0.10f, 2.84f, 0.08f), new Vector3(1.48f, 0.38f, 1.48f), Vector3.zero, lanternMat);

                    for (int sp = 0; sp < 5; sp++)
                    {
                        float ang = sp * 72f * Mathf.Deg2Rad;
                        CreatePart(PrimitiveType.Sphere, $"CapSpot_{sp}", go.transform, new Vector3(0.10f + Mathf.Cos(ang) * 0.60f, 3.34f, 0.08f + Mathf.Sin(ang) * 0.60f), new Vector3(0.22f, 0.12f, 0.22f), Vector3.zero, lanternMat);
                    }
                    CreatePart(PrimitiveType.Cylinder, "BabyStemL", go.transform, new Vector3(-0.66f, 0.68f, 0.36f), new Vector3(0.17f, 0.48f, 0.17f), new Vector3(0f, 0f, 14f), bodyMat);
                    CreatePart(PrimitiveType.Sphere, "BabyCapL", go.transform, new Vector3(-0.74f, 1.18f, 0.36f), new Vector3(0.72f, 0.30f, 0.72f), Vector3.zero, lanternMat);
                    CreatePart(PrimitiveType.Cylinder, "BabyStemR", go.transform, new Vector3(0.66f, 0.56f, -0.30f), new Vector3(0.14f, 0.38f, 0.14f), new Vector3(0f, 0f, -12f), bodyMat);
                    CreatePart(PrimitiveType.Sphere, "BabyCapR", go.transform, new Vector3(0.72f, 0.94f, -0.30f), new Vector3(0.56f, 0.24f, 0.56f), Vector3.zero, lanternMat);

                    lightLocalPos = new Vector3(0.10f, 2.95f, 0.08f);
                    haloScale = 1.45f;
                    break;
                }

                case GroundTextureStyle.LavaBasalt:
                {
                    // Volcanic Obsidian Claw-Brazier Spire with molten core
                    stoneMat.SetColor("_BaseColor", new Color(0.14f, 0.12f, 0.14f));
                    trimMat.SetColor("_BaseColor", new Color(0.95f, 0.34f, 0.08f));
                    lightCol = new Color(1.00f, 0.38f, 0.10f);

                    CreatePart(PrimitiveType.Cube, "BasaltStep", go.transform, new Vector3(0f, 0.24f, 0f), new Vector3(1.76f, 0.48f, 1.76f), new Vector3(0f, 45f, 0f), stoneMat);
                    CreatePart(PrimitiveType.Cube, "ObsidianShaft", go.transform, new Vector3(0f, 1.68f, 0f), new Vector3(0.64f, 2.40f, 0.64f), new Vector3(0f, 45f, 0f), stoneMat);
                    CreatePart(PrimitiveType.Cube, "MagmaVeinLow", go.transform, new Vector3(0f, 1.42f, 0f), new Vector3(0.74f, 0.12f, 0.74f), new Vector3(0f, 45f, 0f), trimMat);
                    CreatePart(PrimitiveType.Cube, "MagmaVeinHigh", go.transform, new Vector3(0f, 2.72f, 0f), new Vector3(0.98f, 0.20f, 0.98f), new Vector3(0f, 45f, 0f), trimMat);
                    for (int c = 0; c < 4; c++)
                    {
                        float ang = (c * 90f + 45f) * Mathf.Deg2Rad;
                        Vector3 cp = new Vector3(Mathf.Cos(ang) * 0.64f, 3.52f, Mathf.Sin(ang) * 0.64f);
                        CreatePart(PrimitiveType.Cube, $"ObsidianClaw_{c}", go.transform, cp, new Vector3(0.16f, 1.05f, 0.16f), new Vector3(Mathf.Sin(ang) * -22f, c * 90f, Mathf.Cos(ang) * 22f), stoneMat);
                    }
                    glowObj = CreatePart(PrimitiveType.Sphere, "MoltenCore", go.transform, new Vector3(0f, 3.62f, 0f), new Vector3(0.60f, 0.72f, 0.60f), Vector3.zero, lanternMat);
                    animatedCore = glowObj.transform;
                    lightLocalPos = new Vector3(0f, 3.62f, 0f);
                    haloScale = 1.32f;
                    break;
                }

                case GroundTextureStyle.CrystalCosmic:
                {
                    // Sculpted Celestial Orrery Spire with stepped stone plinth, 4 crystal fins & 2 TRUE HOLLOW orbiting rings (zero clipping!)
                    stoneMat.SetColor("_BaseColor", Color.Lerp(new Color(0.24f, 0.22f, 0.38f), biome.StoneColor, 0.45f));
                    bodyMat.SetColor("_BaseColor", Color.Lerp(biome.BarkColor, new Color(0.32f, 0.26f, 0.48f), 0.40f));
                    trimMat.SetColor("_BaseColor", Color.Lerp(new Color(0.96f, 0.80f, 0.36f), biome.FoliageColor, 0.35f));
                    lightCol = Color.Lerp(biome.FoliageColor, new Color(0.45f, 0.92f, 1.00f), 0.35f);

                    CreatePart(PrimitiveType.Cylinder, "AstralBaseLow", go.transform, new Vector3(0f, 0.16f, 0f), new Vector3(1.72f, 0.16f, 1.72f), Vector3.zero, stoneMat);
                    CreatePart(PrimitiveType.Cylinder, "AstralBaseMid", go.transform, new Vector3(0f, 0.36f, 0f), new Vector3(1.26f, 0.14f, 1.26f), Vector3.zero, trimMat);
                    CreatePart(PrimitiveType.Cube, "AstralShaft", go.transform, new Vector3(0f, 1.35f, 0f), new Vector3(0.50f, 1.80f, 0.50f), new Vector3(0f, 45f, 0f), stoneMat);
                    CreatePart(PrimitiveType.Cube, "AstralCap", go.transform, new Vector3(0f, 2.34f, 0f), new Vector3(0.84f, 0.18f, 0.84f), new Vector3(0f, 45f, 0f), trimMat);
                    for (int f = 0; f < 4; f++)
                    {
                        float ang = f * 90f * Mathf.Deg2Rad;
                        CreatePart(PrimitiveType.Cube, $"AstralFin_{f}", go.transform, new Vector3(Mathf.Cos(ang) * 0.42f, 1.15f, Mathf.Sin(ang) * 0.42f), new Vector3(0.14f, 1.25f, 0.14f), new Vector3(0f, f * 90f, 0f), bodyMat);
                    }

                    Vector3 corePos = new Vector3(0f, 3.55f, 0f);
                    Transform ringA = CreateHollowRing("OrreryRingA", go.transform, corePos, new Vector3(34f, 0f, 20f), 0.88f, 0.055f, 12, trimMat);
                    Transform ringB = CreateHollowRing("OrreryRingB", go.transform, corePos, new Vector3(-30f, 45f, -24f), 0.72f, 0.048f, 12, trimMat);
                    rings = new[] { ringA, ringB };

                    glowObj = CreatePart(PrimitiveType.Cube, "CosmicStarPrism", go.transform, corePos, new Vector3(0.42f, 0.64f, 0.42f), new Vector3(45f, 0f, 45f), lanternMat);
                    animatedCore = glowObj.transform;
                    lightLocalPos = corePos;
                    haloScale = 1.15f;
                    break;
                }

                default: // GrassEarth: Ghibli-Inspired Ancient Forest Shrine Lantern tinted to each biome's unique wood & foliage!
                {
                    stoneMat.SetColor("_BaseColor", Color.Lerp(new Color(0.50f, 0.54f, 0.52f), biome.StoneColor, 0.45f));
                    bodyMat.SetColor("_BaseColor", Color.Lerp(new Color(0.46f, 0.27f, 0.12f), biome.BarkColor, 0.55f));
                    trimMat.SetColor("_BaseColor", new Color(0.94f, 0.74f, 0.26f));
                    leafMat.SetColor("_BaseColor", Color.Lerp(biome.FoliageColor, new Color(0.28f, 0.84f, 0.28f), 0.35f));
                    lightCol = Color.Lerp(new Color(1.00f, 0.84f, 0.32f), biome.FoliageColor, 0.20f);

                    CreatePart(PrimitiveType.Cylinder, "MossyStoneBase", go.transform, new Vector3(0f, 0.22f, 0f), new Vector3(1.58f, 0.22f, 1.58f), Vector3.zero, stoneMat);
                    CreatePart(PrimitiveType.Sphere, "BaseRockL", go.transform, new Vector3(-0.62f, 0.24f, 0.26f), new Vector3(0.58f, 0.36f, 0.52f), Vector3.zero, stoneMat);
                    CreatePart(PrimitiveType.Sphere, "BaseBushR", go.transform, new Vector3( 0.56f, 0.32f, 0.30f), new Vector3(0.62f, 0.42f, 0.54f), Vector3.zero, leafMat);
                    CreatePart(PrimitiveType.Sphere, "BaseBushBack", go.transform, new Vector3(-0.20f, 0.28f, -0.56f), new Vector3(0.52f, 0.36f, 0.48f), Vector3.zero, leafMat);

                    CreatePart(PrimitiveType.Cylinder, "OakPost", go.transform, new Vector3(0f, 1.95f, 0f), new Vector3(0.36f, 1.72f, 0.36f), Vector3.zero, bodyMat);
                    CreatePart(PrimitiveType.Cylinder, "PostBrassLow", go.transform, new Vector3(0f, 1.15f, 0f), new Vector3(0.42f, 0.08f, 0.42f), Vector3.zero, trimMat);
                    CreatePart(PrimitiveType.Cylinder, "PostBrassHigh", go.transform, new Vector3(0f, 3.10f, 0f), new Vector3(0.42f, 0.08f, 0.42f), Vector3.zero, trimMat);
                    CreatePart(PrimitiveType.Cube, "PostTopCap", go.transform, new Vector3(0f, 3.74f, 0f), new Vector3(0.56f, 0.14f, 0.56f), Vector3.zero, bodyMat);
                    CreatePart(PrimitiveType.Cube, "LanternArm", go.transform, new Vector3(0.44f, 3.48f, 0f), new Vector3(1.24f, 0.16f, 0.18f), Vector3.zero, bodyMat);
                    CreatePart(PrimitiveType.Cube, "ArmBrace", go.transform, new Vector3(0.34f, 3.12f, 0f), new Vector3(0.14f, 0.78f, 0.14f), new Vector3(0f, 0f, -45f), bodyMat);

                    float lx = 0.84f;
                    CreatePart(PrimitiveType.Cylinder, "LanternChain", go.transform, new Vector3(lx, 3.32f, 0f), new Vector3(0.05f, 0.14f, 0.05f), Vector3.zero, trimMat);
                    CreatePart(PrimitiveType.Cube, "PagodaRoofTop", go.transform, new Vector3(lx, 3.22f, 0f), new Vector3(0.48f, 0.12f, 0.48f), Vector3.zero, trimMat);
                    CreatePart(PrimitiveType.Cube, "PagodaRoofMain", go.transform, new Vector3(lx, 3.10f, 0f), new Vector3(0.84f, 0.14f, 0.84f), Vector3.zero, bodyMat);
                    CreatePart(PrimitiveType.Cube, "PagodaBase", go.transform, new Vector3(lx, 2.38f, 0f), new Vector3(0.68f, 0.10f, 0.68f), Vector3.zero, bodyMat);
                    for (int cx = -1; cx <= 1; cx += 2)
                    {
                        for (int cz = -1; cz <= 1; cz += 2)
                        {
                            CreatePart(PrimitiveType.Cube, $"CageStrut_{cx}_{cz}", go.transform, new Vector3(lx + cx * 0.24f, 2.74f, cz * 0.24f), new Vector3(0.06f, 0.64f, 0.06f), Vector3.zero, trimMat);
                        }
                    }
                    glowObj = CreatePart(PrimitiveType.Sphere, "ForestFireflyCore", go.transform, new Vector3(lx, 2.74f, 0f), new Vector3(0.38f, 0.48f, 0.38f), Vector3.zero, lanternMat);
                    lightLocalPos = new Vector3(lx, 2.74f, 0f);
                    haloScale = 1.10f;
                    break;
                }
            }

            // Soft additive glowing aura halo around the lantern core
            var haloObj = CreatePart(PrimitiveType.Sphere, "LanternAuraHalo", go.transform, lightLocalPos, Vector3.one * haloScale, Vector3.zero, haloMat);
            if (haloObj.TryGetComponent<Renderer>(out var haloRend))
            {
                haloRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                haloRend.receiveShadows = false;
            }

            // 4 orbiting biome fireflies / frost motes / volcanic embers / astral stars
            var motes = new Transform[4];
            for (int m = 0; m < motes.Length; m++)
            {
                var moteGo = CreatePart(PrimitiveType.Sphere, $"OrbitMote_{m}", go.transform, lightLocalPos, Vector3.one * 0.09f, Vector3.zero, lanternMat);
                if (moteGo.TryGetComponent<Renderer>(out var mr))
                {
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
                motes[m] = moteGo.transform;
            }

            lightCol = Color.Lerp(biomeLightCol, lightCol, 0.25f);

            var lightGo = new GameObject("BeaconLight");
            lightGo.transform.SetParent(go.transform, false);
            lightGo.transform.localPosition = lightLocalPos;
            var ptLight = lightGo.AddComponent<Light>();
            ptLight.type = LightType.Point;
            ptLight.color = lightCol;
            ptLight.range = 28f;
            ptLight.intensity = 0f;

            // Real URP SpotLight aimed directly onto the parcel surface so the lamp truly illuminates the parcel
            var spotGo = new GameObject("ParcelWashLight");
            spotGo.transform.SetParent(go.transform, false);
            spotGo.transform.localPosition = lightLocalPos;
            Vector3 spotWorldPos = pos + lightLocalPos;
            Vector3 aimTarget = Vector3.Lerp(pos, parcelCenter, 0.58f);
            Vector3 aimDir = aimTarget - spotWorldPos;
            if (aimDir.sqrMagnitude > 0.001f)
            {
                spotGo.transform.rotation = Quaternion.LookRotation(aimDir.normalized, Vector3.up);
            }
            var spotLight = spotGo.AddComponent<Light>();
            spotLight.type = LightType.Spot;
            spotLight.color = lightCol;
            spotLight.spotAngle = 122f;
            spotLight.innerSpotAngle = 60f;
            spotLight.range = 28f;
            spotLight.intensity = 0f;

            // High-altitude night canopy light that illuminates all 5 surrounding biome parcels evenly at night
            var nightFillGo = new GameObject("BiomeNightFillLight");
            nightFillGo.transform.SetParent(go.transform, false);
            Vector3 fillLocalOffset = parcelCenter - pos;
            fillLocalOffset.y = 14f;
            nightFillGo.transform.localPosition = fillLocalOffset;
            var nightFillLight = nightFillGo.AddComponent<Light>();
            nightFillLight.type = LightType.Point;
            nightFillLight.color = lightCol;
            nightFillLight.range = 68f;
            nightFillLight.intensity = 0f;
            nightFillLight.enabled = false;

            var tower = go.AddComponent<LightTower>();
            tower.ConfigureVisuals(ptLight, glowObj.GetComponent<Renderer>(), lightCol, 14.5f, animatedCore, haloRend, motes, lightLocalPos, rings, spotLight, nightFillLight);
            tower.Configure(id, 14f, true);
        }

        private void EnsureShopMaterials()
        {
            if (shopWoodMat != null) return;

            shopWoodMat = new Material(barkTemplateMat);
            shopWoodMat.SetColor("_BaseColor", new Color(0.52f, 0.34f, 0.19f));

            shopCanopyMat = new Material(foliageTemplateMat);
            shopCanopyMat.SetColor("_BaseColor", new Color(0.76f, 0.24f, 0.16f));

            npcTunicMat = new Material(groundTemplateMat);
            npcTunicMat.SetColor("_BaseColor", new Color(0.24f, 0.34f, 0.52f));

            npcSkinMat = new Material(stoneTemplateMat);
            npcSkinMat.SetColor("_BaseColor", new Color(0.92f, 0.74f, 0.58f));
        }

        private void SpawnToolShop(Transform parent, Vector3 pos, Vector3 faceTarget, string id, BiomeSpec biome)
        {
            EnsureShopMaterials();

            var go = new GameObject($"ToolShop_{id}");
            go.transform.SetParent(parent);
            AssetScaleConfig.Register(go.transform, AssetScaleCategory.ToolShop);
            go.transform.position = pos;

            Vector3 forward = faceTarget - pos;
            forward.y = 0f;
            go.transform.rotation = forward.sqrMagnitude > 0.01f
                ? Quaternion.LookRotation(forward.normalized, Vector3.up)
                : Quaternion.identity;

            // Interaction trigger zone right in front of the stall counter
            var triggerCol = go.AddComponent<BoxCollider>();
            triggerCol.isTrigger = true;
            triggerCol.center = new Vector3(0f, 1.3f, 2.05f);
            triggerCol.size = new Vector3(3.8f, 2.6f, 2.9f);

            // Solid blocker for the stall body so player walks up to the counter cleanly
            var stallBody = new GameObject("StallCollider");
            stallBody.transform.SetParent(go.transform, false);
            var solidBox = stallBody.AddComponent<BoxCollider>();
            solidBox.center = new Vector3(0f, 1.2f, -0.15f);
            solidBox.size = new Vector3(3.1f, 2.4f, 2.1f);

            GroundTextureStyle style = ProceduralGroundTextureFactory.GetStyleForBiome(biome);

            // Build bespoke per-biome materials for the Market / Blacksmith stall
            Material floorMat = new Material(stoneTemplateMat != null ? stoneTemplateMat : cliffMat);
            Material woodMat = new Material(barkTemplateMat != null ? barkTemplateMat : shopWoodMat);
            Material roofMat = new Material(foliageTemplateMat != null ? foliageTemplateMat : shopCanopyMat);
            Material trimMat = new Material(brassMat != null ? brassMat : steelMat);
            Material metalMat = new Material(steelMat != null ? steelMat : cliffMat);
            Material glowMat = new Material(padFillMat != null ? padFillMat : towerGlowMat);
            Material leafAccentMat = new Material(foliageTemplateMat != null ? foliageTemplateMat : shopCanopyMat);
            Material tunicMat = new Material(npcTunicMat != null ? npcTunicMat : groundTemplateMat);

            Color lightCol;
            Color glowCol;
            string shopHeader;

            switch (style)
            {
                case GroundTextureStyle.SandStone:
                    floorMat.SetColor("_BaseColor", Color.Lerp(new Color(0.86f, 0.72f, 0.46f), biome.StoneColor, 0.35f));
                    woodMat.SetColor("_BaseColor", new Color(0.62f, 0.40f, 0.18f));
                    roofMat.SetColor("_BaseColor", new Color(0.88f, 0.36f, 0.18f)); // Desert terracotta awning
                    trimMat.SetColor("_BaseColor", new Color(0.98f, 0.78f, 0.24f)); // Sunlit gold
                    metalMat.SetColor("_BaseColor", new Color(0.76f, 0.62f, 0.42f));
                    glowCol = new Color(1.00f, 0.80f, 0.24f);
                    lightCol = glowCol;
                    leafAccentMat.SetColor("_BaseColor", new Color(0.98f, 0.84f, 0.38f));
                    tunicMat.SetColor("_BaseColor", new Color(0.84f, 0.44f, 0.18f));
                    shopHeader = "ÇÖL DEMİRCİSİ\n(Balta & Kazma)";
                    break;

                case GroundTextureStyle.SnowFrost:
                    floorMat.SetColor("_BaseColor", new Color(0.76f, 0.88f, 0.96f));
                    woodMat.SetColor("_BaseColor", new Color(0.36f, 0.46f, 0.56f)); // Frosted pine
                    roofMat.SetColor("_BaseColor", new Color(0.90f, 0.96f, 1.00f)); // Snow-covered roof
                    trimMat.SetColor("_BaseColor", new Color(0.42f, 0.86f, 1.00f)); // Ice crystal trim
                    metalMat.SetColor("_BaseColor", new Color(0.56f, 0.70f, 0.82f));
                    glowCol = new Color(0.38f, 0.92f, 1.00f);
                    lightCol = glowCol;
                    leafAccentMat.SetColor("_BaseColor", new Color(0.68f, 0.94f, 1.00f));
                    tunicMat.SetColor("_BaseColor", new Color(0.20f, 0.52f, 0.78f));
                    shopHeader = "BUZUL DEMİRCİSİ\n(Balta & Kazma)";
                    break;

                case GroundTextureStyle.SwampMoss:
                    floorMat.SetColor("_BaseColor", new Color(0.24f, 0.32f, 0.26f));
                    woodMat.SetColor("_BaseColor", Color.Lerp(new Color(0.30f, 0.24f, 0.16f), biome.BarkColor, 0.45f));
                    roofMat.SetColor("_BaseColor", Color.Lerp(new Color(0.18f, 0.48f, 0.26f), biome.FoliageColor, 0.45f));
                    trimMat.SetColor("_BaseColor", new Color(0.42f, 0.88f, 0.42f));
                    metalMat.SetColor("_BaseColor", new Color(0.28f, 0.36f, 0.32f));
                    glowCol = new Color(0.30f, 1.00f, 0.56f);
                    lightCol = glowCol;
                    leafAccentMat.SetColor("_BaseColor", new Color(0.34f, 0.92f, 0.44f));
                    tunicMat.SetColor("_BaseColor", new Color(0.18f, 0.48f, 0.34f));
                    shopHeader = "BATAKLIK DEMİRCİSİ\n(Balta & Kazma)";
                    break;

                case GroundTextureStyle.LavaBasalt:
                    floorMat.SetColor("_BaseColor", new Color(0.16f, 0.14f, 0.16f));
                    woodMat.SetColor("_BaseColor", new Color(0.22f, 0.18f, 0.20f)); // Charred basalt pillars
                    roofMat.SetColor("_BaseColor", new Color(0.18f, 0.12f, 0.14f)); // Obsidian forge roof
                    trimMat.SetColor("_BaseColor", new Color(0.96f, 0.36f, 0.10f)); // Molten magma trim
                    metalMat.SetColor("_BaseColor", new Color(0.26f, 0.22f, 0.24f));
                    glowCol = new Color(1.00f, 0.38f, 0.08f);
                    lightCol = glowCol;
                    leafAccentMat.SetColor("_BaseColor", new Color(1.00f, 0.52f, 0.14f));
                    tunicMat.SetColor("_BaseColor", new Color(0.68f, 0.18f, 0.12f));
                    shopHeader = "VOLKAN OCAĞI\n(Balta & Kazma)";
                    break;

                case GroundTextureStyle.CrystalCosmic:
                    floorMat.SetColor("_BaseColor", Color.Lerp(new Color(0.22f, 0.20f, 0.36f), biome.StoneColor, 0.40f));
                    woodMat.SetColor("_BaseColor", Color.Lerp(new Color(0.30f, 0.24f, 0.46f), biome.BarkColor, 0.40f));
                    roofMat.SetColor("_BaseColor", Color.Lerp(biome.FoliageColor, new Color(0.42f, 0.24f, 0.68f), 0.45f));
                    trimMat.SetColor("_BaseColor", Color.Lerp(new Color(0.94f, 0.80f, 0.40f), biome.FoliageColor, 0.30f));
                    metalMat.SetColor("_BaseColor", new Color(0.34f, 0.32f, 0.52f));
                    glowCol = Color.Lerp(biome.FoliageColor, new Color(0.45f, 0.92f, 1.00f), 0.35f);
                    lightCol = glowCol;
                    leafAccentMat.SetColor("_BaseColor", Color.Lerp(biome.FoliageColor, Color.white, 0.25f));
                    tunicMat.SetColor("_BaseColor", Color.Lerp(biome.FoliageColor, new Color(0.24f, 0.18f, 0.48f), 0.55f));
                    shopHeader = "KRİSTAL ATÖLYESİ\n(Balta & Kazma)";
                    break;

                default: // GrassEarth: Warm Forest Oak & Mossy Timber Blacksmith
                    floorMat.SetColor("_BaseColor", Color.Lerp(new Color(0.48f, 0.52f, 0.50f), biome.StoneColor, 0.40f));
                    woodMat.SetColor("_BaseColor", Color.Lerp(new Color(0.50f, 0.30f, 0.14f), biome.BarkColor, 0.50f));
                    roofMat.SetColor("_BaseColor", Color.Lerp(new Color(0.20f, 0.58f, 0.24f), biome.FoliageColor, 0.55f));
                    trimMat.SetColor("_BaseColor", new Color(0.94f, 0.74f, 0.26f));
                    metalMat.SetColor("_BaseColor", new Color(0.36f, 0.39f, 0.42f));
                    glowCol = new Color(1.00f, 0.84f, 0.32f);
                    lightCol = glowCol;
                    leafAccentMat.SetColor("_BaseColor", Color.Lerp(new Color(0.28f, 0.82f, 0.28f), biome.FoliageColor, 0.50f));
                    tunicMat.SetColor("_BaseColor", new Color(0.22f, 0.44f, 0.26f));
                    shopHeader = "ORMAN DEMİRCİSİ\n(Balta & Kazma)";
                    break;
            }

            Color biomeShopLight = GetBiomeSignatureLightColor(biome);
            glowCol = Color.Lerp(biomeShopLight, glowCol, 0.25f);
            lightCol = glowCol;

            glowMat.SetColor("_BaseColor", glowCol);
            if (glowMat.HasProperty("_EmissionColor"))
            {
                glowMat.EnableKeyword("_EMISSION");
                glowMat.SetColor("_EmissionColor", glowCol * 1.35f);
            }

            // 1. Two-tier stepped biome foundation deck
            CreatePart(PrimitiveType.Cube, "FloorTier1", go.transform, new Vector3(0f, 0.08f, -0.05f), new Vector3(3.85f, 0.16f, 2.75f), Vector3.zero, floorMat);
            CreatePart(PrimitiveType.Cube, "FloorTier2", go.transform, new Vector3(0f, 0.22f, -0.10f), new Vector3(3.45f, 0.14f, 2.35f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Cube, "FrontStep", go.transform, new Vector3(0f, 0.09f, 1.38f), new Vector3(2.20f, 0.14f, 0.42f), Vector3.zero, trimMat);

            // 2. Biome-themed columns + footings + capitals + front knee braces
            Vector3[] postPositions =
            {
                new Vector3(-1.52f, 1.50f,  0.88f),
                new Vector3( 1.52f, 1.50f,  0.88f),
                new Vector3(-1.52f, 1.42f, -1.08f),
                new Vector3( 1.52f, 1.42f, -1.08f)
            };
            PrimitiveType postShape = (style == GroundTextureStyle.GrassEarth || style == GroundTextureStyle.SwampMoss)
                ? PrimitiveType.Cylinder
                : PrimitiveType.Cube;
            Vector3 postScale = postShape == PrimitiveType.Cylinder
                ? new Vector3(0.22f, 1.15f, 0.22f)
                : new Vector3(0.20f, 2.30f, 0.20f);

            for (int i = 0; i < postPositions.Length; i++)
            {
                Vector3 p = postPositions[i];
                CreatePart(PrimitiveType.Cube, $"PostShoe_{i}", go.transform, new Vector3(p.x, 0.40f, p.z), new Vector3(0.30f, 0.26f, 0.30f), Vector3.zero, floorMat);
                CreatePart(postShape, $"PostShaft_{i}", go.transform, p, postScale, Vector3.zero, woodMat);
                CreatePart(PrimitiveType.Cube, $"PostCap_{i}", go.transform, new Vector3(p.x, p.y + 1.12f, p.z), new Vector3(0.28f, 0.14f, 0.28f), Vector3.zero, trimMat);
            }
            CreatePart(PrimitiveType.Cube, "BraceL", go.transform, new Vector3(-1.26f, 2.48f, 0.88f), new Vector3(0.58f, 0.10f, 0.10f), new Vector3(0f, 0f, 38f), trimMat);
            CreatePart(PrimitiveType.Cube, "BraceR", go.transform, new Vector3( 1.26f, 2.48f, 0.88f), new Vector3(0.58f, 0.10f, 0.10f), new Vector3(0f, 0f, -38f), trimMat);

            // 3. Biome-specific Roof & Architectural Crown
            CreatePart(PrimitiveType.Cube, "RoofFrameBase", go.transform, new Vector3(0f, 2.74f, -0.10f), new Vector3(3.65f, 0.14f, 2.55f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Cube, "RoofSlopeFront", go.transform, new Vector3(0f, 3.04f,  0.54f), new Vector3(3.92f, 0.16f, 1.62f), new Vector3(18f, 0f, 0f), roofMat);
            CreatePart(PrimitiveType.Cube, "RoofSlopeBack", go.transform, new Vector3(0f, 3.04f, -0.74f), new Vector3(3.92f, 0.16f, 1.62f), new Vector3(-18f, 0f, 0f), roofMat);
            CreatePart(PrimitiveType.Cube, "RoofRidgeBeam", go.transform, new Vector3(0f, 3.30f, -0.10f), new Vector3(4.06f, 0.20f, 0.28f), Vector3.zero, trimMat);

            for (int r = -2; r <= 2; r++)
            {
                CreatePart(PrimitiveType.Cube, $"RoofRib_{r}", go.transform, new Vector3(r * 0.72f, 3.10f, 0.56f), new Vector3(0.10f, 0.18f, 1.64f), new Vector3(18f, 0f, 0f), trimMat);
            }
            CreatePart(PrimitiveType.Cube, "FrontFascia", go.transform, new Vector3(0f, 2.76f, 1.26f), new Vector3(3.85f, 0.26f, 0.14f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Cube, "FrontGlowStrip", go.transform, new Vector3(0f, 2.62f, 1.32f), new Vector3(3.55f, 0.06f, 0.06f), Vector3.zero, glowMat);

            // Unique Biome-Specific Shop Props & Roof Decorations
            switch (style)
            {
                case GroundTextureStyle.SandStone:
                    // Golden Solar Crest above roof + desert terracotta jars beside stall
                    CreatePart(PrimitiveType.Cylinder, "DesertSunCrest", go.transform, new Vector3(0f, 3.64f, 0.65f), new Vector3(0.76f, 0.10f, 0.76f), new Vector3(90f, 0f, 0f), trimMat);
                    CreatePart(PrimitiveType.Sphere, "DesertJarL", go.transform, new Vector3(-2.15f, 0.36f, 0.62f), new Vector3(0.46f, 0.62f, 0.46f), Vector3.zero, roofMat);
                    CreatePart(PrimitiveType.Sphere, "DesertJarR", go.transform, new Vector3( 2.15f, 0.30f, 0.68f), new Vector3(0.38f, 0.52f, 0.38f), Vector3.zero, trimMat);
                    break;

                case GroundTextureStyle.SnowFrost:
                    // Sparkling icicles hanging from the front eaves + snow mound accents
                    for (int ic = -3; ic <= 3; ic++)
                    {
                        float h = (Mathf.Abs(ic) % 2 == 0) ? 0.34f : 0.22f;
                        CreatePart(PrimitiveType.Cube, $"Icicle_{ic}", go.transform, new Vector3(ic * 0.52f, 2.52f - h * 0.45f, 1.28f), new Vector3(0.08f, h, 0.08f), new Vector3(0f, 45f, 0f), leafAccentMat);
                    }
                    CreatePart(PrimitiveType.Sphere, "SnowCornerL", go.transform, new Vector3(-1.85f, 0.22f, 1.05f), new Vector3(0.85f, 0.38f, 0.75f), Vector3.zero, roofMat);
                    CreatePart(PrimitiveType.Sphere, "SnowCornerR", go.transform, new Vector3( 1.85f, 0.22f, 1.05f), new Vector3(0.85f, 0.38f, 0.75f), Vector3.zero, roofMat);
                    break;

                case GroundTextureStyle.SwampMoss:
                    // Glowing mushrooms & lush moss tufts on the roof ridge & corners
                    CreatePart(PrimitiveType.Sphere, "RoofShroomM", go.transform, new Vector3(0f, 3.50f, -0.10f), new Vector3(0.95f, 0.38f, 0.85f), Vector3.zero, glowMat);
                    CreatePart(PrimitiveType.Sphere, "CornerShroomL", go.transform, new Vector3(-1.95f, 0.34f, 0.90f), new Vector3(0.62f, 0.30f, 0.62f), Vector3.zero, glowMat);
                    CreatePart(PrimitiveType.Sphere, "CornerShroomR", go.transform, new Vector3( 1.95f, 0.28f, 0.88f), new Vector3(0.52f, 0.26f, 0.52f), Vector3.zero, leafAccentMat);
                    break;

                case GroundTextureStyle.LavaBasalt:
                    // Jagged obsidian horns on the roof corners & glowing magma crest
                    for (int side = -1; side <= 1; side += 2)
                    {
                        CreatePart(PrimitiveType.Cube, $"ForgeHorn_{side}", go.transform, new Vector3(side * 1.72f, 3.46f, 0.95f), new Vector3(0.22f, 0.85f, 0.22f), new Vector3(14f, 45f, -side * 22f), floorMat);
                    }
                    CreatePart(PrimitiveType.Sphere, "LavaRoofCore", go.transform, new Vector3(0f, 3.55f, 0.25f), new Vector3(0.46f, 0.46f, 0.46f), Vector3.zero, glowMat);
                    break;

                case GroundTextureStyle.CrystalCosmic:
                    // Floating prismatic crystals hovering above front corners & center ridge
                    CreatePart(PrimitiveType.Cube, "CosmicCrestL", go.transform, new Vector3(-1.62f, 3.60f, 0.92f), new Vector3(0.26f, 0.52f, 0.26f), new Vector3(25f, 45f, 20f), glowMat);
                    CreatePart(PrimitiveType.Cube, "CosmicCrestR", go.transform, new Vector3( 1.62f, 3.60f, 0.92f), new Vector3(0.26f, 0.52f, 0.26f), new Vector3(25f, 45f, -20f), glowMat);
                    CreatePart(PrimitiveType.Cube, "CosmicCrestTop", go.transform, new Vector3(0f, 3.68f, -0.10f), new Vector3(0.42f, 0.58f, 0.42f), new Vector3(45f, 45f, 0f), glowMat);
                    break;

                default: // GrassEarth: Stacked firewood pile & mossy leaf tufts draping the roof
                    CreatePart(PrimitiveType.Sphere, "RoofMossL", go.transform, new Vector3(-1.35f, 3.36f, 0.15f), new Vector3(0.85f, 0.34f, 0.72f), Vector3.zero, leafAccentMat);
                    CreatePart(PrimitiveType.Sphere, "RoofMossR", go.transform, new Vector3( 1.25f, 3.34f, 0.22f), new Vector3(0.76f, 0.30f, 0.64f), Vector3.zero, leafAccentMat);
                    for (int lg = 0; lg < 3; lg++)
                    {
                        CreatePart(PrimitiveType.Cylinder, $"ShopLog_{lg}", go.transform, new Vector3(2.15f, 0.14f + (lg == 2 ? 0.16f : 0f), 0.35f + (lg == 0 ? -0.14f : (lg == 1 ? 0.14f : 0f))), new Vector3(0.18f, 0.42f, 0.18f), new Vector3(0f, 0f, 90f), woodMat);
                    }
                    break;
            }

            // 4. Back-left forge furnace + chimney stack
            CreatePart(PrimitiveType.Cube, "ForgeHearthBase", go.transform, new Vector3(-1.05f, 0.78f, -0.68f), new Vector3(0.95f, 1.05f, 0.85f), Vector3.zero, floorMat);
            CreatePart(PrimitiveType.Cube, "ForgeEmberCore", go.transform, new Vector3(-1.05f, 0.86f, -0.24f), new Vector3(0.56f, 0.44f, 0.12f), Vector3.zero, glowMat);
            CreatePart(PrimitiveType.Cube, "ForgeHood", go.transform, new Vector3(-1.05f, 1.65f, -0.68f), new Vector3(0.76f, 0.72f, 0.72f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Cylinder, "ForgeChimney", go.transform, new Vector3(-1.05f, 2.95f, -0.72f), new Vector3(0.34f, 1.25f, 0.34f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Cylinder, "ForgeChimneyCap", go.transform, new Vector3(-1.05f, 4.22f, -0.72f), new Vector3(0.50f, 0.08f, 0.50f), Vector3.zero, trimMat);

            // 5. Biome-themed wrap-around counter + sculpted anvil + glowing display orb
            CreatePart(PrimitiveType.Cube, "CounterBody", go.transform, new Vector3(0f, 0.70f, 0.74f), new Vector3(2.85f, 0.84f, 0.62f), Vector3.zero, woodMat);
            CreatePart(PrimitiveType.Cube, "CounterTop", go.transform, new Vector3(0f, 1.16f, 0.76f), new Vector3(3.08f, 0.12f, 0.84f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Cube, "CounterTrimBar", go.transform, new Vector3(0f, 1.16f, 1.18f), new Vector3(3.08f, 0.08f, 0.06f), Vector3.zero, trimMat);
            for (int s = -2; s <= 2; s++)
            {
                CreatePart(PrimitiveType.Cube, $"CounterSlat_{s}", go.transform, new Vector3(s * 0.56f, 0.70f, 1.06f), new Vector3(0.08f, 0.78f, 0.05f), Vector3.zero, trimMat);
            }

            CreatePart(PrimitiveType.Cube, "AnvilFoot", go.transform, new Vector3(1.02f, 1.28f, 0.74f), new Vector3(0.46f, 0.14f, 0.32f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Cube, "AnvilWaist", go.transform, new Vector3(1.02f, 1.40f, 0.74f), new Vector3(0.28f, 0.14f, 0.22f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Cube, "AnvilFace", go.transform, new Vector3(1.02f, 1.52f, 0.74f), new Vector3(0.64f, 0.12f, 0.30f), Vector3.zero, trimMat);
            CreatePart(PrimitiveType.Cube, "AnvilHorn", go.transform, new Vector3(1.42f, 1.52f, 0.74f), new Vector3(0.24f, 0.08f, 0.14f), new Vector3(0f, 0f, -12f), trimMat);

            CreatePart(PrimitiveType.Cube, "DisplayPedestal", go.transform, new Vector3(-1.02f, 1.28f, 0.74f), new Vector3(0.38f, 0.12f, 0.38f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Sphere, "ForgeCrystalOrb", go.transform, new Vector3(-1.02f, 1.48f, 0.74f), new Vector3(0.28f, 0.34f, 0.28f), new Vector3(0f, 45f, 0f), glowMat);

            // 6. Twin hanging lanterns on front posts
            CreatePart(PrimitiveType.Cube, "LanternArmL", go.transform, new Vector3(-1.52f, 2.38f, 1.10f), new Vector3(0.08f, 0.08f, 0.36f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Sphere, "LanternGlowL", go.transform, new Vector3(-1.52f, 2.22f, 1.24f), new Vector3(0.24f, 0.28f, 0.24f), Vector3.zero, glowMat);
            CreatePart(PrimitiveType.Cube, "LanternArmR", go.transform, new Vector3( 1.52f, 2.38f, 1.10f), new Vector3(0.08f, 0.08f, 0.36f), Vector3.zero, metalMat);
            CreatePart(PrimitiveType.Sphere, "LanternGlowR", go.transform, new Vector3( 1.52f, 2.22f, 1.24f), new Vector3(0.24f, 0.28f, 0.24f), Vector3.zero, glowMat);

            // Biome-colored forge lantern light
            var lightGo = new GameObject("ShopWarmLight");
            lightGo.transform.SetParent(go.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 2.45f, 1.05f);
            var ptLight = lightGo.AddComponent<Light>();
            ptLight.type = LightType.Point;
            ptLight.color = lightCol;
            ptLight.range = 11.5f;
            ptLight.intensity = 3.8f;

            // Ground interaction pad in front of counter
            CreatePart(PrimitiveType.Cylinder, "ShopStandPad", go.transform, new Vector3(0f, 0.04f, 2.15f), new Vector3(2.45f, 0.06f, 2.45f), Vector3.zero, floorMat);
            var ring = CreatePart(PrimitiveType.Cylinder, "ShopStandGlow", go.transform, new Vector3(0f, 0.08f, 2.15f), new Vector3(1.90f, 0.04f, 1.90f), Vector3.zero, glowMat);

            // Blacksmith NPC standing behind the counter inside the stall (dressed in biome colors!)
            var npcRoot = new GameObject("BlacksmithNPC").transform;
            npcRoot.SetParent(go.transform, false);
            npcRoot.localPosition = new Vector3(0f, 0.24f, -0.20f);

            var npcVisual = new GameObject("Visual").transform;
            npcVisual.SetParent(npcRoot, false);

            CreatePart(PrimitiveType.Capsule, "LegL", npcVisual, new Vector3(-0.16f, 0.38f, 0f), new Vector3(0.18f, 0.38f, 0.18f), Vector3.zero, floorMat);
            CreatePart(PrimitiveType.Capsule, "LegR", npcVisual, new Vector3(0.16f, 0.38f, 0f), new Vector3(0.18f, 0.38f, 0.18f), Vector3.zero, floorMat);
            CreatePart(PrimitiveType.Capsule, "Torso", npcVisual, new Vector3(0f, 1.05f, 0f), new Vector3(0.62f, 0.48f, 0.46f), Vector3.zero, tunicMat);
            CreatePart(PrimitiveType.Cube, "Apron", npcVisual, new Vector3(0f, 0.92f, 0.22f), new Vector3(0.46f, 0.62f, 0.08f), Vector3.zero, woodMat);
            CreatePart(PrimitiveType.Sphere, "Head", npcVisual, new Vector3(0f, 1.66f, 0f), new Vector3(0.44f, 0.44f, 0.44f), Vector3.zero, npcSkinMat);
            CreatePart(PrimitiveType.Cylinder, "SmithHat", npcVisual, new Vector3(0f, 1.88f, -0.02f), new Vector3(0.56f, 0.10f, 0.56f), new Vector3(-8f, 0f, 0f), trimMat);
            CreatePart(PrimitiveType.Cube, "Goggles", npcVisual, new Vector3(0f, 1.72f, 0.19f), new Vector3(0.32f, 0.11f, 0.10f), Vector3.zero, glowMat);
            CreatePart(PrimitiveType.Sphere, "ShoulderL", npcVisual, new Vector3(-0.38f, 1.26f, 0f), new Vector3(0.24f, 0.24f, 0.24f), Vector3.zero, trimMat);
            CreatePart(PrimitiveType.Sphere, "ShoulderR", npcVisual, new Vector3(0.38f, 1.26f, 0f), new Vector3(0.24f, 0.24f, 0.24f), Vector3.zero, trimMat);

            // Right arm holding a blacksmith hammer
            var rightArmPivot = new GameObject("RightArmPivot").transform;
            rightArmPivot.SetParent(npcVisual, false);
            rightArmPivot.localPosition = new Vector3(0.40f, 1.22f, 0.08f);
            CreatePart(PrimitiveType.Capsule, "ArmR", rightArmPivot, new Vector3(0f, -0.22f, 0.14f), new Vector3(0.15f, 0.24f, 0.15f), new Vector3(55f, 0f, 0f), tunicMat);
            CreatePart(PrimitiveType.Cylinder, "HammerHandle", rightArmPivot, new Vector3(0f, -0.18f, 0.36f), new Vector3(0.06f, 0.28f, 0.06f), new Vector3(15f, 0f, 0f), woodMat);
            CreatePart(PrimitiveType.Cube, "HammerHead", rightArmPivot, new Vector3(0f, 0.08f, 0.42f), new Vector3(0.18f, 0.16f, 0.32f), new Vector3(15f, 0f, 0f), metalMat);

            // Floating sign above the canopy
            var signGo = new GameObject("ShopSign");
            signGo.transform.SetParent(go.transform, false);
            signGo.transform.localPosition = new Vector3(0f, 3.95f, 0.35f);
            var textMesh = signGo.AddComponent<TextMesh>();
            textMesh.text = shopHeader;
            textMesh.alignment = TextAlignment.Center;
            textMesh.anchor = TextAnchor.MiddleCenter;
            textMesh.fontSize = 36;
            textMesh.characterSize = 0.11f;
            textMesh.color = new Color(1f, 0.90f, 0.48f);

            var shop = go.AddComponent<ToolShopStation>();
            shop.Configure(npcRoot, npcVisual, rightArmPivot, textMesh, ring.GetComponent<Renderer>());
        }

        private Vector3 CreateUnlockPad(Transform parent, Vector3[] hostWorldCorners, int edgeIndex, string zoneId,
            BiomeSpec targetBiome,
            string woodId, string woodName, int woodAmt,
            string stoneId, string stoneName, int stoneAmt,
            System.Action onUnlocked)
        {
            Vector3 a = hostWorldCorners[edgeIndex];
            Vector3 b = hostWorldCorners[(edgeIndex + 1) % 6];
            Vector3 edgeVec = b - a;
            edgeVec.y = 0f;
            Vector3 edgeDir = edgeVec.normalized;
            Vector3 outwardNormal = new Vector3(-edgeDir.z, 0f, edgeDir.x);
            Vector3 edgeMid = (a + b) * 0.5f;
            Vector3 padPos = edgeMid - outwardNormal * 1.75f + new Vector3(0f, TopHeight * 0.5f + 0.05f, 0f);

            var go = new GameObject($"Unlock_{zoneId}");
            activeUnlockPadGo = go;
            go.transform.SetParent(parent);
            go.transform.position = padPos;
            go.transform.rotation = Quaternion.LookRotation(outwardNormal, Vector3.up);

            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 1.0f, 0f);
            col.size = new Vector3(3.1f, 2.4f, 3.1f);

            GroundTextureStyle style = ProceduralGroundTextureFactory.GetStyleForBiome(targetBiome);

            // Dynamic biome-tinted base materials
            Material baseStoneMat = new Material(stoneTemplateMat != null ? stoneTemplateMat : cliffMat);
            Material trimMat = new Material(barkTemplateMat != null ? barkTemplateMat : cliffMat);
            Material innerBedMat = new Material(padFrameMat != null ? padFrameMat : cliffMat);
            Material accentMat = new Material(foliageTemplateMat != null ? foliageTemplateMat : cliffMat);
            Material fillMat = new Material(padFillMat != null ? padFillMat : towerGlowMat);
            Material beaconMat = new Material(padFillMat != null ? padFillMat : towerGlowMat);

            Color lightColor;
            Color labelColor;
            Color fillCol;
            Color beaconCol;

            switch (style)
            {
                case GroundTextureStyle.SandStone:
                    baseStoneMat.SetColor("_BaseColor", Color.Lerp(new Color(0.86f, 0.72f, 0.46f), targetBiome.StoneColor, 0.35f));
                    trimMat.SetColor("_BaseColor", new Color(0.96f, 0.72f, 0.22f));
                    innerBedMat.SetColor("_BaseColor", new Color(0.42f, 0.28f, 0.14f));
                    accentMat.SetColor("_BaseColor", Color.Lerp(new Color(0.98f, 0.80f, 0.28f), targetBiome.FoliageColor, 0.30f));
                    fillCol = new Color(1.00f, 0.74f, 0.18f);
                    beaconCol = new Color(1.00f, 0.88f, 0.34f);
                    lightColor = new Color(1.00f, 0.82f, 0.36f);
                    labelColor = new Color(1.00f, 0.94f, 0.72f);
                    break;

                case GroundTextureStyle.SnowFrost:
                    baseStoneMat.SetColor("_BaseColor", Color.Lerp(new Color(0.76f, 0.88f, 0.96f), targetBiome.StoneColor, 0.30f));
                    trimMat.SetColor("_BaseColor", new Color(0.40f, 0.82f, 0.98f));
                    innerBedMat.SetColor("_BaseColor", new Color(0.14f, 0.28f, 0.42f));
                    accentMat.SetColor("_BaseColor", new Color(0.90f, 0.97f, 1.00f));
                    fillCol = new Color(0.32f, 0.92f, 1.00f);
                    beaconCol = new Color(0.62f, 0.96f, 1.00f);
                    lightColor = new Color(0.50f, 0.92f, 1.00f);
                    labelColor = new Color(0.86f, 0.98f, 1.00f);
                    break;

                case GroundTextureStyle.SwampMoss:
                    baseStoneMat.SetColor("_BaseColor", Color.Lerp(new Color(0.28f, 0.34f, 0.30f), targetBiome.StoneColor, 0.35f));
                    trimMat.SetColor("_BaseColor", Color.Lerp(new Color(0.26f, 0.40f, 0.22f), targetBiome.BarkColor, 0.45f));
                    innerBedMat.SetColor("_BaseColor", new Color(0.11f, 0.18f, 0.14f));
                    accentMat.SetColor("_BaseColor", Color.Lerp(new Color(0.34f, 0.92f, 0.38f), targetBiome.FoliageColor, 0.40f));
                    fillCol = new Color(0.24f, 0.96f, 0.48f);
                    beaconCol = new Color(0.56f, 1.00f, 0.36f);
                    lightColor = new Color(0.36f, 1.00f, 0.52f);
                    labelColor = new Color(0.84f, 1.00f, 0.84f);
                    break;

                case GroundTextureStyle.LavaBasalt:
                    baseStoneMat.SetColor("_BaseColor", Color.Lerp(new Color(0.18f, 0.15f, 0.16f), targetBiome.StoneColor, 0.30f));
                    trimMat.SetColor("_BaseColor", new Color(0.88f, 0.28f, 0.08f));
                    innerBedMat.SetColor("_BaseColor", new Color(0.16f, 0.07f, 0.06f));
                    accentMat.SetColor("_BaseColor", new Color(1.00f, 0.42f, 0.10f));
                    fillCol = new Color(1.00f, 0.36f, 0.08f);
                    beaconCol = new Color(1.00f, 0.62f, 0.14f);
                    lightColor = new Color(1.00f, 0.44f, 0.12f);
                    labelColor = new Color(1.00f, 0.86f, 0.66f);
                    break;

                case GroundTextureStyle.CrystalCosmic:
                    baseStoneMat.SetColor("_BaseColor", Color.Lerp(new Color(0.20f, 0.18f, 0.34f), targetBiome.StoneColor, 0.35f));
                    trimMat.SetColor("_BaseColor", Color.Lerp(targetBiome.FoliageColor, new Color(0.72f, 0.46f, 1.00f), 0.45f));
                    innerBedMat.SetColor("_BaseColor", new Color(0.09f, 0.08f, 0.20f));
                    accentMat.SetColor("_BaseColor", Color.Lerp(targetBiome.FoliageColor, Color.white, 0.30f));
                    fillCol = Color.Lerp(targetBiome.FoliageColor, new Color(0.42f, 0.88f, 1.00f), 0.35f);
                    beaconCol = Color.Lerp(targetBiome.FoliageColor, Color.white, 0.42f);
                    lightColor = fillCol;
                    labelColor = Color.Lerp(fillCol, Color.white, 0.65f);
                    break;

                default: // GrassEarth: Carved Oak Wood, Mossy Stone & Lush Leaves
                    baseStoneMat.SetColor("_BaseColor", Color.Lerp(new Color(0.46f, 0.50f, 0.48f), targetBiome.StoneColor, 0.35f));
                    trimMat.SetColor("_BaseColor", Color.Lerp(new Color(0.48f, 0.28f, 0.12f), targetBiome.BarkColor, 0.45f));
                    innerBedMat.SetColor("_BaseColor", new Color(0.24f, 0.17f, 0.11f));
                    accentMat.SetColor("_BaseColor", Color.Lerp(new Color(0.26f, 0.82f, 0.28f), targetBiome.FoliageColor, 0.50f));
                    fillCol = Color.Lerp(new Color(0.34f, 0.90f, 0.28f), targetBiome.FoliageColor, 0.35f);
                    beaconCol = new Color(0.98f, 0.86f, 0.30f);
                    lightColor = new Color(0.82f, 1.00f, 0.52f);
                    labelColor = new Color(1.00f, 0.96f, 0.76f);
                    break;
            }

            Color biomeGateLight = GetBiomeSignatureLightColor(targetBiome);
            fillCol = Color.Lerp(biomeGateLight, fillCol, 0.25f);
            beaconCol = Color.Lerp(biomeGateLight, Color.white, 0.28f);
            lightColor = biomeGateLight;

            fillMat.SetColor("_BaseColor", fillCol);
            if (fillMat.HasProperty("_EmissionColor")) fillMat.SetColor("_EmissionColor", fillCol * 0.85f);
            beaconMat.SetColor("_BaseColor", beaconCol);
            if (beaconMat.HasProperty("_EmissionColor")) beaconMat.SetColor("_EmissionColor", beaconCol * 1.15f);

            // Shared stepped circular ground base + blooming radial progress disc
            CreatePart(PrimitiveType.Cylinder, "OuterBase", go.transform, Vector3.zero, new Vector3(3.05f, 0.08f, 3.05f), Vector3.zero, baseStoneMat);
            CreatePart(PrimitiveType.Cylinder, "TrimRing", go.transform, new Vector3(0f, 0.05f, 0f), new Vector3(2.68f, 0.07f, 2.68f), Vector3.zero, trimMat);
            CreatePart(PrimitiveType.Cylinder, "InnerBed", go.transform, new Vector3(0f, 0.09f, 0f), new Vector3(2.34f, 0.06f, 2.34f), Vector3.zero, innerBedMat);
            var fill = CreatePart(PrimitiveType.Cylinder, "ProgressFill", go.transform, new Vector3(0f, 0.13f, 0f), new Vector3(0.32f, 0.05f, 0.32f), Vector3.zero, fillMat);

            // Build bespoke biome-specific archway, perimeter props, and floating beacon!
            GameObject beacon = BuildBiomeSpecificUnlockGate(go.transform, style, baseStoneMat, trimMat, accentMat, fillMat, beaconMat);

            // Soft biome-colored beacon light
            var lightGo = new GameObject("PadGlowLight");
            lightGo.transform.SetParent(go.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 1.50f, 0.15f);
            var ptLight = lightGo.AddComponent<Light>();
            ptLight.type = LightType.Point;
            ptLight.color = lightColor;
            ptLight.range = 8.0f;
            ptLight.intensity = 2.3f;

            var labelGo = new GameObject("CostLabel");
            labelGo.transform.SetParent(go.transform, false);
            labelGo.transform.localPosition = new Vector3(0f, 2.75f, 0.15f);
            var textMesh = labelGo.AddComponent<TextMesh>();
            textMesh.alignment = TextAlignment.Center;
            textMesh.anchor = TextAnchor.MiddleCenter;
            textMesh.fontSize = 36;
            textMesh.characterSize = 0.11f;
            textMesh.color = labelColor;

            var zone = go.AddComponent<BuildUnlockZone>();
            zone.ConfigureDynamic(zoneId, new[]
            {
                new DynamicResourceCost { resourceId = woodId, displayName = woodName, amount = woodAmt },
                new DynamicResourceCost { resourceId = stoneId, displayName = stoneName, amount = stoneAmt }
            }, onUnlocked, fill.transform, textMesh, beacon.transform);

            return padPos;
        }

        private GameObject BuildBiomeSpecificUnlockGate(
            Transform root,
            GroundTextureStyle style,
            Material baseStoneMat,
            Material trimMat,
            Material accentMat,
            Material fillMat,
            Material beaconMat)
        {
            switch (style)
            {
                case GroundTextureStyle.SandStone:
                {
                    // Desert Sun-Temple Obelisk Gate: carved sandstone blocks + twin obelisks + golden sun disc arch
                    for (int r = 0; r < 4; r++)
                    {
                        float ang = (r * 90f + 45f) * Mathf.Deg2Rad;
                        Vector3 rp = new Vector3(Mathf.Cos(ang) * 1.36f, 0.14f, Mathf.Sin(ang) * 1.36f);
                        CreatePart(PrimitiveType.Cube, $"SandBlock_{r}", root, rp, new Vector3(0.32f, 0.24f, 0.32f), new Vector3(0f, 45f, 0f), baseStoneMat);
                        CreatePart(PrimitiveType.Cube, $"SandCap_{r}", root, rp + Vector3.up * 0.15f, new Vector3(0.20f, 0.08f, 0.20f), new Vector3(0f, 45f, 0f), trimMat);
                    }
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float sx = side * 1.32f;
                        CreatePart(PrimitiveType.Cube, $"ObeliskBase_{side}", root, new Vector3(sx, 0.24f, 0.62f), new Vector3(0.64f, 0.36f, 0.64f), Vector3.zero, baseStoneMat);
                        CreatePart(PrimitiveType.Cube, $"ObeliskShaft_{side}", root, new Vector3(sx, 1.12f, 0.62f), new Vector3(0.42f, 1.50f, 0.42f), Vector3.zero, baseStoneMat);
                        CreatePart(PrimitiveType.Cube, $"ObeliskGoldBand_{side}", root, new Vector3(sx, 1.32f, 0.62f), new Vector3(0.48f, 0.14f, 0.48f), Vector3.zero, trimMat);
                        CreatePart(PrimitiveType.Cube, $"ObeliskTip_{side}", root, new Vector3(sx, 2.02f, 0.62f), new Vector3(0.30f, 0.30f, 0.30f), new Vector3(45f, 45f, 0f), trimMat);
                    }
                    CreatePart(PrimitiveType.Cube, "DesertLintel", root, new Vector3(0f, 1.84f, 0.62f), new Vector3(2.45f, 0.24f, 0.38f), Vector3.zero, baseStoneMat);
                    CreatePart(PrimitiveType.Cylinder, "SunDisc", root, new Vector3(0f, 2.08f, 0.62f), new Vector3(0.68f, 0.10f, 0.68f), new Vector3(90f, 0f, 0f), beaconMat);
                    return CreatePart(PrimitiveType.Cube, "FloatingBeacon", root, new Vector3(0f, 1.24f, 0.08f), new Vector3(0.42f, 0.42f, 0.42f), new Vector3(45f, 0f, 45f), beaconMat);
                }

                case GroundTextureStyle.SnowFrost:
                {
                    // Frost Glacier Crystal Gate: jagged ice shards + twin tilted crystal spires + snow-topped arch
                    for (int r = 0; r < 6; r++)
                    {
                        float ang = (r * 60f + 30f) * Mathf.Deg2Rad;
                        Vector3 rp = new Vector3(Mathf.Cos(ang) * 1.38f, 0.16f, Mathf.Sin(ang) * 1.38f);
                        CreatePart(PrimitiveType.Cube, $"IceShard_{r}", root, rp, new Vector3(0.18f, 0.34f, 0.18f), new Vector3(14f, r * 60f, 10f), trimMat);
                    }
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float sx = side * 1.32f;
                        CreatePart(PrimitiveType.Sphere, $"SnowMound_{side}", root, new Vector3(sx, 0.18f, 0.62f), new Vector3(0.72f, 0.34f, 0.64f), Vector3.zero, accentMat);
                        CreatePart(PrimitiveType.Cube, $"IceSpire_{side}", root, new Vector3(sx, 1.08f, 0.62f), new Vector3(0.32f, 1.66f, 0.32f), new Vector3(0f, 45f, -side * 7f), trimMat);
                        CreatePart(PrimitiveType.Cube, $"IceSubSpire_{side}", root, new Vector3(sx + side * 0.24f, 0.66f, 0.56f), new Vector3(0.20f, 0.90f, 0.20f), new Vector3(0f, 20f, -side * 18f), beaconMat);
                    }
                    CreatePart(PrimitiveType.Cube, "FrostArch", root, new Vector3(0f, 1.88f, 0.62f), new Vector3(2.40f, 0.20f, 0.32f), Vector3.zero, baseStoneMat);
                    CreatePart(PrimitiveType.Sphere, "FrostSnowCap", root, new Vector3(0f, 2.02f, 0.62f), new Vector3(2.10f, 0.20f, 0.42f), Vector3.zero, accentMat);
                    return CreatePart(PrimitiveType.Cube, "FloatingBeacon", root, new Vector3(0f, 1.24f, 0.08f), new Vector3(0.36f, 0.56f, 0.36f), new Vector3(35f, 45f, 35f), beaconMat);
                }

                case GroundTextureStyle.SwampMoss:
                {
                    // Enchanted Swamp Mushroom & Ancient Mossy Monolith Gate
                    for (int r = 0; r < 6; r++)
                    {
                        float ang = (r * 60f + 30f) * Mathf.Deg2Rad;
                        Vector3 rp = new Vector3(Mathf.Cos(ang) * 1.36f, 0.14f, Mathf.Sin(ang) * 1.36f);
                        CreatePart(PrimitiveType.Cylinder, $"ShroomStem_{r}", root, rp, new Vector3(0.11f, 0.14f, 0.11f), Vector3.zero, baseStoneMat);
                        CreatePart(PrimitiveType.Sphere, $"ShroomCap_{r}", root, rp + Vector3.up * 0.14f, new Vector3(0.30f, 0.16f, 0.30f), Vector3.zero, r % 2 == 0 ? fillMat : accentMat);
                    }
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float sx = side * 1.32f;
                        CreatePart(PrimitiveType.Cube, $"Monolith_{side}", root, new Vector3(sx, 0.98f, 0.62f), new Vector3(0.44f, 1.72f, 0.40f), new Vector3(0f, 0f, side * 5f), baseStoneMat);
                        CreatePart(PrimitiveType.Sphere, $"MossDrape_{side}", root, new Vector3(sx - side * 0.12f, 1.72f, 0.56f), new Vector3(0.56f, 0.34f, 0.50f), Vector3.zero, accentMat);
                        CreatePart(PrimitiveType.Sphere, $"SwampOrb_{side}", root, new Vector3(sx - side * 0.32f, 1.46f, 0.62f), new Vector3(0.22f, 0.22f, 0.22f), Vector3.zero, beaconMat);
                    }
                    CreatePart(PrimitiveType.Cylinder, "SwampVineArch", root, new Vector3(0f, 1.84f, 0.62f), new Vector3(0.24f, 1.56f, 0.24f), new Vector3(0f, 0f, 90f), trimMat);
                    CreatePart(PrimitiveType.Sphere, "SwampCenterShroom", root, new Vector3(0f, 2.02f, 0.62f), new Vector3(0.68f, 0.28f, 0.54f), Vector3.zero, accentMat);
                    return CreatePart(PrimitiveType.Sphere, "FloatingBeacon", root, new Vector3(0f, 1.22f, 0.08f), new Vector3(0.42f, 0.42f, 0.42f), Vector3.zero, beaconMat);
                }

                case GroundTextureStyle.LavaBasalt:
                {
                    // Volcanic Basalt Horn & Molten Ember Gate
                    for (int r = 0; r < 6; r++)
                    {
                        float ang = (r * 60f + 30f) * Mathf.Deg2Rad;
                        Vector3 rp = new Vector3(Mathf.Cos(ang) * 1.38f, 0.18f, Mathf.Sin(ang) * 1.38f);
                        CreatePart(PrimitiveType.Cube, $"BasaltSpike_{r}", root, rp, new Vector3(0.22f, 0.38f, 0.22f), new Vector3(12f, r * 60f, 8f), baseStoneMat);
                    }
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float sx = side * 1.34f;
                        CreatePart(PrimitiveType.Cube, $"VolcanicPillar_{side}", root, new Vector3(sx, 1.00f, 0.62f), new Vector3(0.46f, 1.76f, 0.46f), new Vector3(0f, 45f, side * 8f), baseStoneMat);
                        CreatePart(PrimitiveType.Cube, $"EmberBand_{side}", root, new Vector3(sx, 1.10f, 0.62f), new Vector3(0.52f, 0.14f, 0.52f), new Vector3(0f, 45f, side * 8f), trimMat);
                        CreatePart(PrimitiveType.Cube, $"VolcanicHorn_{side}", root, new Vector3(sx - side * 0.16f, 1.96f, 0.62f), new Vector3(0.22f, 0.54f, 0.22f), new Vector3(0f, 45f, -side * 24f), baseStoneMat);
                    }
                    CreatePart(PrimitiveType.Cube, "ObsidianLintel", root, new Vector3(0f, 1.82f, 0.62f), new Vector3(2.38f, 0.26f, 0.38f), Vector3.zero, baseStoneMat);
                    CreatePart(PrimitiveType.Sphere, "MagmaKeystone", root, new Vector3(0f, 1.88f, 0.42f), new Vector3(0.36f, 0.36f, 0.22f), Vector3.zero, beaconMat);
                    return CreatePart(PrimitiveType.Cube, "FloatingBeacon", root, new Vector3(0f, 1.24f, 0.08f), new Vector3(0.44f, 0.44f, 0.44f), new Vector3(45f, 45f, 0f), beaconMat);
                }

                case GroundTextureStyle.CrystalCosmic:
                {
                    // Astral Levitating Crystal Obelisk Gate
                    for (int r = 0; r < 6; r++)
                    {
                        float ang = (r * 60f) * Mathf.Deg2Rad;
                        Vector3 rp = new Vector3(Mathf.Cos(ang) * 1.38f, 0.34f + (r % 2) * 0.14f, Mathf.Sin(ang) * 1.38f);
                        CreatePart(PrimitiveType.Cube, $"OrbitCrystal_{r}", root, rp, new Vector3(0.14f, 0.28f, 0.14f), new Vector3(20f, r * 60f, 20f), fillMat);
                    }
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float sx = side * 1.34f;
                        CreatePart(PrimitiveType.Cylinder, $"CosmicPedestal_{side}", root, new Vector3(sx, 0.18f, 0.62f), new Vector3(0.56f, 0.24f, 0.56f), Vector3.zero, baseStoneMat);
                        // Levitating crystal segments
                        CreatePart(PrimitiveType.Cube, $"CrystalLower_{side}", root, new Vector3(sx, 0.88f, 0.62f), new Vector3(0.30f, 0.78f, 0.30f), new Vector3(0f, 45f, 0f), trimMat);
                        CreatePart(PrimitiveType.Cube, $"CrystalUpper_{side}", root, new Vector3(sx, 1.62f, 0.62f), new Vector3(0.24f, 0.52f, 0.24f), new Vector3(0f, 45f, 0f), accentMat);
                    }
                    CreatePart(PrimitiveType.Cube, "CosmicHaloBar", root, new Vector3(0f, 2.02f, 0.62f), new Vector3(1.85f, 0.12f, 0.18f), Vector3.zero, fillMat);
                    CreatePart(PrimitiveType.Cube, "CosmicCrown", root, new Vector3(0f, 2.12f, 0.62f), new Vector3(0.34f, 0.34f, 0.34f), new Vector3(45f, 45f, 45f), beaconMat);
                    return CreatePart(PrimitiveType.Cube, "FloatingBeacon", root, new Vector3(0f, 1.28f, 0.08f), new Vector3(0.42f, 0.54f, 0.42f), new Vector3(45f, 0f, 45f), beaconMat);
                }

                default: // GrassEarth: Rustic Forest Oak Log Archway + Mossy Stones + Lush Leaf Canopy
                {
                    for (int r = 0; r < 6; r++)
                    {
                        float ang = (r * 60f + 30f) * Mathf.Deg2Rad;
                        Vector3 rp = new Vector3(Mathf.Cos(ang) * 1.38f, 0.12f, Mathf.Sin(ang) * 1.38f);
                        CreatePart(PrimitiveType.Sphere, $"BorderStone_{r}", root, rp, new Vector3(0.34f, 0.20f, 0.30f), new Vector3(0f, r * 35f, 0f), baseStoneMat);
                        if (r % 2 == 0)
                        {
                            CreatePart(PrimitiveType.Sphere, $"BorderFern_{r}", root, rp + Vector3.up * 0.14f, new Vector3(0.28f, 0.18f, 0.28f), Vector3.zero, accentMat);
                        }
                    }
                    for (int side = -1; side <= 1; side += 2)
                    {
                        float sx = side * 1.32f;
                        CreatePart(PrimitiveType.Sphere, $"PostRockA_{side}", root, new Vector3(sx, 0.18f, 0.62f), new Vector3(0.62f, 0.34f, 0.56f), Vector3.zero, baseStoneMat);
                        CreatePart(PrimitiveType.Sphere, $"PostBush_{side}", root, new Vector3(sx - side * 0.24f, 0.32f, 0.42f), new Vector3(0.46f, 0.34f, 0.44f), Vector3.zero, accentMat);
                        CreatePart(PrimitiveType.Cylinder, $"TimberPost_{side}", root, new Vector3(sx, 1.02f, 0.62f), new Vector3(0.30f, 0.88f, 0.30f), Vector3.zero, trimMat);
                        CreatePart(PrimitiveType.Cube, $"TimberBrace_{side}", root, new Vector3(sx - side * 0.26f, 1.56f, 0.62f), new Vector3(0.14f, 0.58f, 0.14f), new Vector3(0f, 0f, side * 42f), trimMat);
                        CreatePart(PrimitiveType.Sphere, $"PostLantern_{side}", root, new Vector3(sx - side * 0.36f, 1.50f, 0.62f), new Vector3(0.22f, 0.26f, 0.22f), Vector3.zero, beaconMat);
                    }
                    CreatePart(PrimitiveType.Cylinder, "TrailArchLog", root, new Vector3(0f, 1.88f, 0.62f), new Vector3(0.28f, 1.62f, 0.28f), new Vector3(0f, 0f, 90f), trimMat);
                    CreatePart(PrimitiveType.Sphere, "ArchCanopyL", root, new Vector3(-0.78f, 2.02f, 0.62f), new Vector3(0.66f, 0.36f, 0.52f), Vector3.zero, accentMat);
                    CreatePart(PrimitiveType.Sphere, "ArchCanopyM", root, new Vector3(0f, 2.08f, 0.62f), new Vector3(0.84f, 0.42f, 0.58f), Vector3.zero, fillMat);
                    CreatePart(PrimitiveType.Sphere, "ArchCanopyR", root, new Vector3(0.78f, 2.02f, 0.62f), new Vector3(0.66f, 0.36f, 0.52f), Vector3.zero, accentMat);
                    return CreatePart(PrimitiveType.Sphere, "FloatingBeacon", root, new Vector3(0f, 1.18f, 0.08f), new Vector3(0.42f, 0.52f, 0.42f), Vector3.zero, beaconMat);
                }
            }
        }

        private (Material ground, Material bark, Material foliage, Material stone) GetOrCreateBiomeMaterials(BiomeSpec biome)
        {
            if (biomeMaterials.TryGetValue(biome.Index, out var cached)) return cached;

            Material MakeTinted(Material template, Color tint)
            {
                var mat = new Material(template);
                mat.SetColor("_BaseColor", tint);
                mat.enableInstancing = true;
                return mat;
            }

            GroundTextureStyle style = ProceduralGroundTextureFactory.GetStyleForBiome(biome);
            var (procAlbedo, procNormal) = ProceduralGroundTextureFactory.GetOrCreateTextures(biome);

            Shader vtxGroundShader = Shader.Find("LittleStorm/URP_GroundVertexTint");
            Material groundMat = vtxGroundShader != null
                ? new Material(vtxGroundShader) { name = $"Mat_Ground_Biome_{biome.Index}" }
                : new Material(groundTemplateMat) { name = $"Mat_Ground_Biome_{biome.Index}" };

            if (groundMat.HasProperty("_BaseColor")) groundMat.SetColor("_BaseColor", Color.white);
            if (groundMat.HasProperty("_BaseMap"))
            {
                groundMat.SetTexture("_BaseMap", procAlbedo);
                groundMat.SetTextureScale("_BaseMap", new Vector2(1.15f, 1.15f));
            }
            if (groundMat.HasProperty("_BumpMap"))
            {
                groundMat.SetTexture("_BumpMap", procNormal);
                groundMat.SetTextureScale("_BumpMap", new Vector2(1.15f, 1.15f));
                groundMat.EnableKeyword("_NORMALMAP");
            }

            float bumpScale = style switch
            {
                GroundTextureStyle.LavaBasalt => 1.05f,
                GroundTextureStyle.CrystalCosmic => 0.95f,
                GroundTextureStyle.SandStone => 0.85f,
                _ => 0.80f
            };
            float smoothness = style switch
            {
                GroundTextureStyle.SnowFrost => 0.42f,
                GroundTextureStyle.CrystalCosmic => 0.48f,
                GroundTextureStyle.SwampMoss => 0.34f,
                GroundTextureStyle.LavaBasalt => 0.28f,
                _ => 0.18f
            };
            if (groundMat.HasProperty("_BumpScale")) groundMat.SetFloat("_BumpScale", bumpScale);
            if (groundMat.HasProperty("_Smoothness")) groundMat.SetFloat("_Smoothness", smoothness);
            if (groundMat.HasProperty("_MicroDetailStrength")) groundMat.SetFloat("_MicroDetailStrength", 0.14f);
            if (groundMat.HasProperty("_MicroNormalStrength")) groundMat.SetFloat("_MicroNormalStrength", 0.32f);
            groundMat.enableInstancing = true;

            var created = (
                groundMat,
                MakeTinted(barkTemplateMat, biome.BarkColor * 1.18f),
                MakeTinted(foliageTemplateMat, biome.FoliageColor * 1.18f),
                MakeTinted(stoneTemplateMat, biome.StoneColor * 1.12f)
            );
            biomeMaterials[biome.Index] = created;
            return created;
        }

        public void UnlockNextParcelDev()
        {
            int nextIdx = highestSpawnedOrderIndex + 1;
            if (nextIdx >= parcelPlan.Count) return;

            if (activeUnlockPadGo != null)
            {
                Destroy(activeUnlockPadGo);
                activeUnlockPadGo = null;
            }

            int prevBiome = HighestSpawnedBiomeIndex;
            SpawnParcel(nextIdx);
            int newBiome = HighestSpawnedBiomeIndex;
            if (newBiome > prevBiome)
            {
                var spec = BiomeCatalog.GetBiome(newBiome);
                GameplayHUD.ShowNotice($"BİYOM {newBiome + 1}: {spec.BiomeName} AÇILDI!", 2.8f);
            }
        }

        public void UnlockUpToBiomeDev(int targetBiomeIndex, bool teleportPlayer = true)
        {
            int clampedBiome = Mathf.Clamp(targetBiomeIndex, 0, BiomeCatalog.TotalBiomes - 1);
            int targetEntryOrder = clampedBiome * ParcelsPerBiome;
            if (targetEntryOrder >= parcelPlan.Count) targetEntryOrder = parcelPlan.Count - 1;

            while (highestSpawnedOrderIndex < targetEntryOrder)
            {
                if (activeUnlockPadGo != null)
                {
                    Destroy(activeUnlockPadGo);
                    activeUnlockPadGo = null;
                }
                SpawnParcel(highestSpawnedOrderIndex + 1);
            }

            var spec = BiomeCatalog.GetBiome(clampedBiome);
            GameplayHUD.ShowNotice($"BİYOM {clampedBiome + 1}: {spec.BiomeName} AÇILDI!", 2.8f);

            if (teleportPlayer && targetEntryOrder < parcelPlan.Count && parcelPlan[targetEntryOrder].SpawnedRoot != null)
            {
                var pc = FindAnyObjectByType<LittleStorm.Player.PlayerController>();
                if (pc != null)
                {
                    Vector3 dest = parcelPlan[targetEntryOrder].SpawnedRoot.position + Vector3.up * (TopHeight * 0.5f + 0.15f);
                    pc.TeleportTo(dest);
                }
            }
        }

        public void UnlockNextBiomeDev(bool teleportPlayer = true)
        {
            int nextBiome = Mathf.Clamp(HighestSpawnedBiomeIndex + 1, 0, BiomeCatalog.TotalBiomes - 1);
            UnlockUpToBiomeDev(nextBiome, teleportPlayer);
        }

        public void CaptureState(GameSaveData data)
        {
            data.highestSpawnedOrderIndex = highestSpawnedOrderIndex;
            data.highestUnlockedBiomeIndex = Mathf.Max(data.highestUnlockedBiomeIndex, HighestSpawnedBiomeIndex);
        }

        private HashSet<int> runicAltarBiomes;

        private bool ShouldBiomeHaveRunicAltar(int biomeIndex, out int parcelIdx)
        {
            if (runicAltarBiomes == null)
            {
                RunicAltarManager.EnsureInstance();
                runicAltarBiomes = new HashSet<int>();
                var rng = new System.Random(worldSeed ^ 0x51A7B3);
                // First altar arrives early (Biome 1 or 2), then non-sequential 2..4 biome progression steps
                int cursor = rng.Next(0, 2);
                while (cursor < BiomeCatalog.TotalBiomes)
                {
                    runicAltarBiomes.Add(cursor);
                    cursor += rng.Next(2, 5);
                }
            }

            if (!runicAltarBiomes.Contains(biomeIndex))
            {
                parcelIdx = -1;
                return false;
            }

            // Place on a scenic mid-parcel (parcel 2 or 3, deterministic per biome)
            parcelIdx = ((biomeIndex * 7 + worldSeed) & 1) == 0 ? 2 : 3;
            return true;
        }

        private static Mesh sharedAltarOctaDaisMesh;
        private static Mesh sharedAltarObeliskMesh;
        private static Mesh sharedAltarCrystalMesh;
        private static Mesh sharedAltarHaloRingMesh;
        private static Mesh sharedAltarGroundRingMesh;

        private static GameObject CreateCustomMeshPart(
            string name,
            Transform parent,
            Mesh mesh,
            Vector3 localPos,
            Vector3 localScale,
            Vector3 localEuler,
            Material mat,
            bool addBoxCollider = false)
        {
            var obj = new GameObject(name);
            obj.transform.SetParent(parent, false);
            obj.transform.localPosition = localPos;
            obj.transform.localRotation = Quaternion.Euler(localEuler);
            obj.transform.localScale = localScale;
            obj.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = obj.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            if (addBoxCollider)
            {
                obj.AddComponent<BoxCollider>();
            }
            return obj;
        }

        private static void EnsureRunicAltarMeshes()
        {
            if (sharedAltarOctaDaisMesh == null)
                sharedAltarOctaDaisMesh = BuildBeveledPrismMesh(8, 1.0f, 0.88f, 1.0f);
            if (sharedAltarObeliskMesh == null)
                sharedAltarObeliskMesh = BuildTaperedObeliskMesh();
            if (sharedAltarCrystalMesh == null)
                sharedAltarCrystalMesh = BuildFacetedCrystalMesh();
            if (sharedAltarHaloRingMesh == null)
                sharedAltarHaloRingMesh = BuildTorusRingMesh(24, 6, 0.85f, 0.045f);
            if (sharedAltarGroundRingMesh == null)
                sharedAltarGroundRingMesh = BuildTorusRingMesh(32, 6, 2.85f, 0.07f);
        }

        private static Mesh BuildBeveledPrismMesh(int sides, float bottomR, float topR, float height)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            float halfH = height * 0.5f;

            // Side quads (flat-shaded crisp low-poly facets)
            for (int i = 0; i < sides; i++)
            {
                float a0 = (i / (float)sides) * Mathf.PI * 2f + Mathf.PI / sides;
                float a1 = ((i + 1) / (float)sides) * Mathf.PI * 2f + Mathf.PI / sides;
                Vector3 b0 = new Vector3(Mathf.Cos(a0) * bottomR, -halfH, Mathf.Sin(a0) * bottomR);
                Vector3 b1 = new Vector3(Mathf.Cos(a1) * bottomR, -halfH, Mathf.Sin(a1) * bottomR);
                Vector3 t0 = new Vector3(Mathf.Cos(a0) * topR, halfH, Mathf.Sin(a0) * topR);
                Vector3 t1 = new Vector3(Mathf.Cos(a1) * topR, halfH, Mathf.Sin(a1) * topR);

                int idx = verts.Count;
                verts.Add(b0); verts.Add(t0); verts.Add(t1); verts.Add(b1);
                tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
                tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);
            }

            // Top cap
            int centerIdx = verts.Count;
            verts.Add(new Vector3(0f, halfH, 0f));
            for (int i = 0; i < sides; i++)
            {
                float a0 = (i / (float)sides) * Mathf.PI * 2f + Mathf.PI / sides;
                float a1 = ((i + 1) / (float)sides) * Mathf.PI * 2f + Mathf.PI / sides;
                int idx = verts.Count;
                verts.Add(new Vector3(Mathf.Cos(a0) * topR, halfH, Mathf.Sin(a0) * topR));
                verts.Add(new Vector3(Mathf.Cos(a1) * topR, halfH, Mathf.Sin(a1) * topR));
                tris.Add(centerIdx); tris.Add(idx + 1); tris.Add(idx);
            }

            var mesh = new Mesh { name = "RunicAltar_BeveledPrism" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildTaperedObeliskMesh()
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            int sides = 4;
            float baseR = 0.62f;
            float neckR = 0.36f;
            float shaftH = 2.45f;
            float apexH = 3.05f;

            Vector3 apex = new Vector3(0f, apexH, 0f);
            for (int i = 0; i < sides; i++)
            {
                float a0 = (i / (float)sides) * Mathf.PI * 2f + Mathf.PI * 0.25f;
                float a1 = ((i + 1) / (float)sides) * Mathf.PI * 2f + Mathf.PI * 0.25f;
                Vector3 b0 = new Vector3(Mathf.Cos(a0) * baseR, 0f, Mathf.Sin(a0) * baseR);
                Vector3 b1 = new Vector3(Mathf.Cos(a1) * baseR, 0f, Mathf.Sin(a1) * baseR);
                Vector3 t0 = new Vector3(Mathf.Cos(a0) * neckR, shaftH, Mathf.Sin(a0) * neckR);
                Vector3 t1 = new Vector3(Mathf.Cos(a1) * neckR, shaftH, Mathf.Sin(a1) * neckR);

                // Tapered shaft face
                int idx = verts.Count;
                verts.Add(b0); verts.Add(t0); verts.Add(t1); verts.Add(b1);
                tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);
                tris.Add(idx); tris.Add(idx + 2); tris.Add(idx + 3);

                // Sharp pyramid capstone face
                int pIdx = verts.Count;
                verts.Add(t0); verts.Add(apex); verts.Add(t1);
                tris.Add(pIdx); tris.Add(pIdx + 1); tris.Add(pIdx + 2);
            }

            var mesh = new Mesh { name = "RunicAltar_Obelisk" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildFacetedCrystalMesh()
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            int sides = 6;
            float midR = 0.34f;
            float topY = 0.62f;
            float botY = -0.52f;
            Vector3 top = new Vector3(0f, topY, 0f);
            Vector3 bot = new Vector3(0f, botY, 0f);

            for (int i = 0; i < sides; i++)
            {
                float a0 = (i / (float)sides) * Mathf.PI * 2f;
                float a1 = ((i + 1) / (float)sides) * Mathf.PI * 2f;
                Vector3 m0 = new Vector3(Mathf.Cos(a0) * midR, 0.05f, Mathf.Sin(a0) * midR);
                Vector3 m1 = new Vector3(Mathf.Cos(a1) * midR, 0.05f, Mathf.Sin(a1) * midR);

                int idx = verts.Count;
                verts.Add(m0); verts.Add(top); verts.Add(m1);
                tris.Add(idx); tris.Add(idx + 1); tris.Add(idx + 2);

                int bIdx = verts.Count;
                verts.Add(m1); verts.Add(bot); verts.Add(m0);
                tris.Add(bIdx); tris.Add(bIdx + 1); tris.Add(bIdx + 2);
            }

            var mesh = new Mesh { name = "RunicAltar_Crystal" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildTorusRingMesh(int mainSegs, int tubeSegs, float majorR, float minorR)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int i = 0; i < mainSegs; i++)
            {
                float u = (i / (float)mainSegs) * Mathf.PI * 2f;
                Vector3 center = new Vector3(Mathf.Cos(u) * majorR, 0f, Mathf.Sin(u) * majorR);
                Vector3 radDir = new Vector3(Mathf.Cos(u), 0f, Mathf.Sin(u));
                for (int j = 0; j < tubeSegs; j++)
                {
                    float v = (j / (float)tubeSegs) * Mathf.PI * 2f;
                    verts.Add(center + radDir * (Mathf.Cos(v) * minorR) + Vector3.up * (Mathf.Sin(v) * minorR));
                }
            }
            for (int i = 0; i < mainSegs; i++)
            {
                int nextI = (i + 1) % mainSegs;
                for (int j = 0; j < tubeSegs; j++)
                {
                    int nextJ = (j + 1) % tubeSegs;
                    int a = i * tubeSegs + j;
                    int b = nextI * tubeSegs + j;
                    int c = nextI * tubeSegs + nextJ;
                    int d = i * tubeSegs + nextJ;
                    tris.Add(a); tris.Add(c); tris.Add(b);
                    tris.Add(a); tris.Add(d); tris.Add(c);
                }
            }
            var mesh = new Mesh { name = "RunicAltar_TorusRing" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private void SpawnRunicAltar(
            Transform parent,
            Vector3 worldCentroid,
            Vector3[] worldCorners,
            BiomeSpec biome,
            List<(Vector3 pos, float clearance)> blockedSpots)
        {
            EnsureRunicAltarMeshes();

            float surfaceY = worldCentroid.y + TopHeight * 0.5f;
            Vector3 pos = new Vector3(worldCentroid.x, surfaceY, worldCentroid.z);
            blockedSpots.Add((pos, 3.9f));

            var go = new GameObject($"RunicAltar_B{biome.Index + 1}");
            go.transform.SetParent(parent, true);
            go.transform.position = pos;

            // Unique vibrant rune energy color & biome-tinted carved stone per biome
            float hue = Mathf.Repeat(biome.Index * 0.173f + 0.52f, 1.0f);
            Color runeColor = Color.Lerp(Color.HSVToRGB(hue, 0.78f, 1.0f), biome.FoliageColor, 0.25f);
            Material runeGlowMat = new Material(towerGlowMat != null ? towerGlowMat : brassMat);
            if (runeGlowMat.HasProperty("_BaseColor")) runeGlowMat.SetColor("_BaseColor", runeColor);
            if (runeGlowMat.HasProperty("_EmissionColor"))
            {
                runeGlowMat.EnableKeyword("_EMISSION");
                runeGlowMat.SetColor("_EmissionColor", runeColor * 1.65f);
            }

            Material ringMat = new Material(padFillMat != null ? padFillMat : runeGlowMat);
            if (ringMat.HasProperty("_BaseColor")) ringMat.SetColor("_BaseColor", new Color(runeColor.r, runeColor.g, runeColor.b, 0.78f));

            Material darkStoneMat = new Material(cliffMat != null ? cliffMat : stoneTemplateMat);
            if (darkStoneMat.HasProperty("_BaseColor")) darkStoneMat.SetColor("_BaseColor", Color.Lerp(Color.white, biome.StoneColor, 0.48f));
            Material carvedStoneMat = new Material(stoneTemplateMat != null ? stoneTemplateMat : cliffMat);
            if (carvedStoneMat.HasProperty("_BaseColor")) carvedStoneMat.SetColor("_BaseColor", Color.Lerp(Color.white, biome.StoneColor * 1.15f, 0.52f));
            Material goldTrimMat = (biome.Index % 2 == 0 && brassMat != null) ? brassMat : (steelMat != null ? steelMat : runeGlowMat);

            // Ground activation torus ring (shared across all archetypes so player always recognizes the interactive sanctuary)
            CreateCustomMeshPart("GroundRuneRing", go.transform, sharedAltarGroundRingMesh, new Vector3(0f, 0.08f, 0f), Vector3.one, Vector3.zero, ringMat);

            // Pick a distinct architectural archetype for each altar occurrence so consecutive altars NEVER repeat!
            int altarOrdinal = 0;
            if (runicAltarBiomes != null)
            {
                foreach (int b in runicAltarBiomes)
                {
                    if (b < biome.Index) altarOrdinal++;
                }
            }
            int archetype = altarOrdinal % 8;

            Transform crystalTr;
            Transform outerHaloTr;
            Transform innerHaloTr;

            switch (archetype)
            {
                case 0: // 1. Kadim Dikilitaş (Tapered Obelisk + 4 Inward Guardian Pillars)
                {
                    CreateCustomMeshPart("DaisBase", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.14f, 0f), new Vector3(2.15f, 0.28f, 2.15f), Vector3.zero, darkStoneMat);
                    CreateCustomMeshPart("DaisMid", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.36f, 0f), new Vector3(1.52f, 0.22f, 1.52f), new Vector3(0f, 22.5f, 0f), carvedStoneMat);
                    CreateCustomMeshPart("ObeliskMonolith", go.transform, sharedAltarObeliskMesh, new Vector3(0f, 0.48f, 0f), Vector3.one, Vector3.zero, darkStoneMat, addBoxCollider: true);
                    for (int s = 0; s < 4; s++)
                    {
                        float rad = s * 90f * Mathf.Deg2Rad;
                        var strip = CreatePart(PrimitiveType.Cube, $"RuneGlyph_{s}", go.transform, new Vector3(Mathf.Cos(rad) * 0.36f, 1.68f, Mathf.Sin(rad) * 0.36f), new Vector3(0.06f, 1.48f, 0.14f), new Vector3(0f, -s * 90f, 0f), runeGlowMat);
                        if (strip.TryGetComponent<Collider>(out var c)) Destroy(c);
                    }
                    for (int p = 0; p < 4; p++)
                    {
                        float rad = (p * 90f + 45f) * Mathf.Deg2Rad;
                        Vector3 pPos = new Vector3(Mathf.Cos(rad) * 1.62f, 0.22f, Mathf.Sin(rad) * 1.62f);
                        var pv = new GameObject($"GuardianPillar_{p}");
                        pv.transform.SetParent(go.transform, false);
                        pv.transform.localPosition = pPos;
                        pv.transform.localRotation = Quaternion.LookRotation(-new Vector3(pPos.x, 0f, pPos.z).normalized, Vector3.up) * Quaternion.Euler(11f, 0f, 0f);
                        CreateCustomMeshPart("Shaft", pv.transform, sharedAltarObeliskMesh, Vector3.zero, new Vector3(0.38f, 0.52f, 0.38f), Vector3.zero, carvedStoneMat);
                        CreateCustomMeshPart("Tip", pv.transform, sharedAltarCrystalMesh, new Vector3(0f, 1.78f, 0f), new Vector3(0.42f, 0.42f, 0.42f), Vector3.zero, runeGlowMat);
                    }
                    Vector3 cPos = new Vector3(0f, 4.25f, 0f);
                    crystalTr = CreateCustomMeshPart("FloatingRuneCrystal", go.transform, sharedAltarCrystalMesh, cPos, Vector3.one, Vector3.zero, runeGlowMat).transform;
                    outerHaloTr = CreateCustomMeshPart("OuterHalo", go.transform, sharedAltarHaloRingMesh, cPos, Vector3.one, new Vector3(26f, 0f, 18f), goldTrimMat).transform;
                    innerHaloTr = CreateCustomMeshPart("InnerHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(0.72f, 0.72f, 0.72f), new Vector3(-32f, 45f, -20f), runeGlowMat).transform;
                    break;
                }

                case 1: // 2. İkiz Rün Kemeri (Twin Towering Portal Archway + Suspended Center Crystal)
                {
                    CreateCustomMeshPart("ArchPlinth", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.16f, 0f), new Vector3(2.35f, 0.32f, 1.55f), Vector3.zero, darkStoneMat);
                    CreateCustomMeshPart("LeftArchPillar", go.transform, sharedAltarObeliskMesh, new Vector3(-1.35f, 0.30f, 0f), new Vector3(0.78f, 1.18f, 0.78f), new Vector3(0f, 0f, -9f), carvedStoneMat, addBoxCollider: true);
                    CreateCustomMeshPart("RightArchPillar", go.transform, sharedAltarObeliskMesh, new Vector3(1.35f, 0.30f, 0f), new Vector3(0.78f, 1.18f, 0.78f), new Vector3(0f, 0f, 9f), carvedStoneMat, addBoxCollider: true);
                    // Overhead carved stone & gold bridge lintel
                    var lintel = CreatePart(PrimitiveType.Cube, "ArchLintel", go.transform, new Vector3(0f, 3.65f, 0f), new Vector3(2.85f, 0.42f, 0.72f), Vector3.zero, darkStoneMat);
                    if (lintel.TryGetComponent<Collider>(out var lc)) Destroy(lc);
                    var crown = CreatePart(PrimitiveType.Cube, "ArchGoldCrown", go.transform, new Vector3(0f, 3.94f, 0f), new Vector3(2.10f, 0.16f, 0.80f), Vector3.zero, goldTrimMat);
                    if (crown.TryGetComponent<Collider>(out var cc)) Destroy(cc);
                    CreateCustomMeshPart("ArchKeystone", go.transform, sharedAltarCrystalMesh, new Vector3(0f, 4.35f, 0f), new Vector3(0.75f, 0.65f, 0.75f), Vector3.zero, runeGlowMat);

                    Vector3 cPos = new Vector3(0f, 2.15f, 0f);
                    crystalTr = CreateCustomMeshPart("FloatingRuneCrystal", go.transform, sharedAltarCrystalMesh, cPos, new Vector3(1.25f, 1.35f, 1.25f), Vector3.zero, runeGlowMat).transform;
                    outerHaloTr = CreateCustomMeshPart("OuterHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(1.35f, 1.35f, 1.35f), new Vector3(90f, 0f, 0f), goldTrimMat).transform;
                    innerHaloTr = CreateCustomMeshPart("InnerHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(0.95f, 0.95f, 0.95f), new Vector3(45f, 45f, 0f), runeGlowMat).transform;
                    break;
                }

                case 2: // 3. Gök Küresi / Astrolabium (Giant 3-Ring Gyroscopic Armillary Sphere)
                {
                    CreateCustomMeshPart("OrreryBase", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.18f, 0f), new Vector3(2.10f, 0.36f, 2.10f), Vector3.zero, darkStoneMat);
                    CreateCustomMeshPart("OrreryPedestal", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.72f, 0f), new Vector3(0.95f, 0.85f, 0.95f), Vector3.zero, carvedStoneMat, addBoxCollider: true);
                    for (int f = 0; f < 3; f++)
                    {
                        float ang = f * 120f;
                        float rad = ang * Mathf.Deg2Rad;
                        var fin = CreatePart(PrimitiveType.Cube, $"OrreryFin_{f}", go.transform, new Vector3(Mathf.Cos(rad) * 1.12f, 0.68f, Mathf.Sin(rad) * 1.12f), new Vector3(0.24f, 1.15f, 0.55f), new Vector3(0f, -ang, 22f), goldTrimMat);
                        if (fin.TryGetComponent<Collider>(out var fc)) Destroy(fc);
                    }
                    Vector3 cPos = new Vector3(0f, 2.75f, 0f);
                    // Static giant meridian ring + 2 counter-spinning gyroscopic armillary rings
                    CreateCustomMeshPart("MeridianRing", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(1.95f, 1.95f, 1.95f), new Vector3(90f, 0f, 0f), carvedStoneMat);
                    crystalTr = CreateCustomMeshPart("FloatingRuneCrystal", go.transform, sharedAltarCrystalMesh, cPos, new Vector3(1.18f, 1.18f, 1.18f), Vector3.zero, runeGlowMat).transform;
                    outerHaloTr = CreateCustomMeshPart("OuterHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(1.62f, 1.62f, 1.62f), new Vector3(38f, 15f, 25f), goldTrimMat).transform;
                    innerHaloTr = CreateCustomMeshPart("InnerHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(1.22f, 1.22f, 1.22f), new Vector3(-52f, 60f, -18f), runeGlowMat).transform;
                    break;
                }

                case 3: // 4. Üçlü Kristal Kümelenmesi (Tri-Spire Jagged Crystal Sanctuary)
                {
                    CreateCustomMeshPart("ClusterBase", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.16f, 0f), new Vector3(2.25f, 0.32f, 2.25f), Vector3.zero, darkStoneMat);
                    float[] spireScales = { 1.15f, 0.92f, 0.80f };
                    for (int s = 0; s < 3; s++)
                    {
                        float ang = s * 120f + 20f;
                        float rad = ang * Mathf.Deg2Rad;
                        var sp = new GameObject($"CrystalSpire_{s}");
                        sp.transform.SetParent(go.transform, false);
                        sp.transform.localPosition = new Vector3(Mathf.Cos(rad) * 1.05f, 0.28f, Mathf.Sin(rad) * 1.05f);
                        sp.transform.localRotation = Quaternion.Euler(Mathf.Sin(rad) * 16f, ang, -Mathf.Cos(rad) * 16f);
                        CreateCustomMeshPart("SpireStone", sp.transform, sharedAltarObeliskMesh, Vector3.zero, new Vector3(0.68f, spireScales[s], 0.68f), Vector3.zero, carvedStoneMat, addBoxCollider: s == 0);
                        CreateCustomMeshPart("SpireCrystal", sp.transform, sharedAltarCrystalMesh, new Vector3(0f, 3.0f * spireScales[s], 0f), new Vector3(0.75f, 1.1f, 0.75f), Vector3.zero, runeGlowMat);
                    }
                    Vector3 cPos = new Vector3(0f, 2.45f, 0f);
                    crystalTr = CreateCustomMeshPart("FloatingRuneCrystal", go.transform, sharedAltarCrystalMesh, cPos, new Vector3(1.15f, 1.35f, 1.15f), Vector3.zero, runeGlowMat).transform;
                    outerHaloTr = CreateCustomMeshPart("OuterHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(1.15f, 1.15f, 1.15f), new Vector3(18f, 0f, 12f), goldTrimMat).transform;
                    innerHaloTr = CreateCustomMeshPart("InnerHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(0.78f, 0.78f, 0.78f), new Vector3(-25f, 45f, 15f), runeGlowMat).transform;
                    break;
                }

                case 4: // 5. Ters Yüzen Piramit Ziggurat (Stepped Ziggurat + Giant Inverted Levitating Pyramid)
                {
                    CreateCustomMeshPart("ZigTier1", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.16f, 0f), new Vector3(2.35f, 0.32f, 2.35f), new Vector3(0f, 22.5f, 0f), darkStoneMat);
                    CreateCustomMeshPart("ZigTier2", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.44f, 0f), new Vector3(1.75f, 0.28f, 1.75f), new Vector3(0f, 22.5f, 0f), carvedStoneMat, addBoxCollider: true);
                    CreateCustomMeshPart("ZigTier3", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.70f, 0f), new Vector3(1.15f, 0.24f, 1.15f), new Vector3(0f, 22.5f, 0f), goldTrimMat);
                    // 4 corner flame braziers
                    for (int b = 0; b < 4; b++)
                    {
                        float rad = (b * 90f + 45f) * Mathf.Deg2Rad;
                        Vector3 bPos = new Vector3(Mathf.Cos(rad) * 1.65f, 0.50f, Mathf.Sin(rad) * 1.65f);
                        CreateCustomMeshPart($"Brazier_{b}", go.transform, sharedAltarOctaDaisMesh, bPos, new Vector3(0.32f, 0.55f, 0.32f), Vector3.zero, darkStoneMat);
                        CreateCustomMeshPart($"BrazierFlame_{b}", go.transform, sharedAltarCrystalMesh, bPos + Vector3.up * 0.48f, new Vector3(0.38f, 0.45f, 0.38f), Vector3.zero, runeGlowMat);
                    }
                    // Giant inverted hovering obelisk-pyramid!
                    Vector3 cPos = new Vector3(0f, 3.65f, 0f);
                    var invPyr = CreateCustomMeshPart("FloatingInvertedPyramid", go.transform, sharedAltarObeliskMesh, cPos, new Vector3(1.35f, 0.78f, 1.35f), new Vector3(180f, 45f, 0f), runeGlowMat);
                    crystalTr = invPyr.transform;
                    outerHaloTr = CreateCustomMeshPart("OuterHalo", go.transform, sharedAltarHaloRingMesh, new Vector3(0f, 2.55f, 0f), new Vector3(1.35f, 1.35f, 1.35f), new Vector3(12f, 0f, 0f), goldTrimMat).transform;
                    innerHaloTr = CreateCustomMeshPart("InnerHalo", go.transform, sharedAltarHaloRingMesh, new Vector3(0f, 2.55f, 0f), new Vector3(0.95f, 0.95f, 0.95f), new Vector3(-14f, 60f, 0f), runeGlowMat).transform;
                    break;
                }

                case 5: // 6. Beşli Dolmen Taş Çemberi (Ancient Stonehenge Pentagon Ring)
                {
                    CreateCustomMeshPart("DolmenFloor", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.12f, 0f), new Vector3(2.45f, 0.24f, 2.45f), Vector3.zero, darkStoneMat);
                    for (int s = 0; s < 5; s++)
                    {
                        float a0 = s * 72f * Mathf.Deg2Rad;
                        float a1 = (s + 1) * 72f * Mathf.Deg2Rad;
                        Vector3 p0 = new Vector3(Mathf.Cos(a0) * 1.85f, 0.20f, Mathf.Sin(a0) * 1.85f);
                        Vector3 p1 = new Vector3(Mathf.Cos(a1) * 1.85f, 0.20f, Mathf.Sin(a1) * 1.85f);
                        CreateCustomMeshPart($"DolmenPillar_{s}", go.transform, sharedAltarObeliskMesh, p0, new Vector3(0.55f, 0.82f, 0.55f), new Vector3(0f, -s * 72f, 0f), carvedStoneMat, addBoxCollider: s == 0);
                        if (s % 2 == 0)
                        {
                            Vector3 mid = (p0 + p1) * 0.5f + Vector3.up * 2.22f;
                            var arch = CreatePart(PrimitiveType.Cube, $"DolmenLintel_{s}", go.transform, mid, new Vector3(2.15f, 0.34f, 0.52f), new Vector3(0f, -(s * 72f + 36f) + 90f, 0f), darkStoneMat);
                            if (arch.TryGetComponent<Collider>(out var ac)) Destroy(ac);
                        }
                    }
                    CreateCustomMeshPart("CenterAltarStone", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.45f, 0f), new Vector3(0.88f, 0.48f, 0.88f), Vector3.zero, goldTrimMat);
                    Vector3 cPos = new Vector3(0f, 2.35f, 0f);
                    crystalTr = CreateCustomMeshPart("FloatingRuneCrystal", go.transform, sharedAltarCrystalMesh, cPos, new Vector3(1.22f, 1.45f, 1.22f), Vector3.zero, runeGlowMat).transform;
                    outerHaloTr = CreateCustomMeshPart("OuterHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(1.18f, 1.18f, 1.18f), new Vector3(22f, 0f, 14f), goldTrimMat).transform;
                    innerHaloTr = CreateCustomMeshPart("InnerHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(0.82f, 0.82f, 0.82f), new Vector3(-28f, 45f, -12f), runeGlowMat).transform;
                    break;
                }

                case 6: // 7. Sarmal Yüzen Taş Totemi (Levitating Twisted Spiral Stone Slabs)
                {
                    CreateCustomMeshPart("SpiralBase", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.16f, 0f), new Vector3(2.05f, 0.32f, 2.05f), Vector3.zero, darkStoneMat, addBoxCollider: true);
                    for (int tierIdx = 0; tierIdx < 6; tierIdx++)
                    {
                        float y = 0.55f + tierIdx * 0.48f;
                        float sScale = Mathf.Lerp(1.25f, 0.52f, tierIdx / 5f);
                        float rotY = tierIdx * 24f;
                        CreateCustomMeshPart($"SpiralSlab_{tierIdx}", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, y, 0f), new Vector3(sScale, 0.24f, sScale), new Vector3(0f, rotY, 0f), tierIdx % 2 == 0 ? carvedStoneMat : darkStoneMat);
                        CreateCustomMeshPart($"SpiralSeam_{tierIdx}", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, y + 0.16f, 0f), new Vector3(sScale * 0.72f, 0.08f, sScale * 0.72f), new Vector3(0f, rotY + 12f, 0f), runeGlowMat);
                    }
                    Vector3 cPos = new Vector3(0f, 4.10f, 0f);
                    crystalTr = CreateCustomMeshPart("FloatingRuneCrystal", go.transform, sharedAltarCrystalMesh, cPos, new Vector3(1.05f, 1.25f, 1.05f), Vector3.zero, runeGlowMat).transform;
                    outerHaloTr = CreateCustomMeshPart("OuterHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(1.25f, 1.25f, 1.25f), new Vector3(32f, 0f, 22f), goldTrimMat).transform;
                    innerHaloTr = CreateCustomMeshPart("InnerHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(0.84f, 0.84f, 0.84f), new Vector3(-36f, 40f, -18f), runeGlowMat).transform;
                    break;
                }

                default: // 8. Açılan Rün Lotusu (Blooming 6-Petal Sculpted Stone Lotus Shrine)
                {
                    CreateCustomMeshPart("LotusPondBase", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.15f, 0f), new Vector3(2.30f, 0.30f, 2.30f), Vector3.zero, darkStoneMat);
                    CreateCustomMeshPart("LotusCorePedestal", go.transform, sharedAltarOctaDaisMesh, new Vector3(0f, 0.55f, 0f), new Vector3(0.95f, 0.55f, 0.95f), Vector3.zero, goldTrimMat, addBoxCollider: true);
                    for (int p = 0; p < 6; p++)
                    {
                        float ang = p * 60f;
                        float rad = ang * Mathf.Deg2Rad;
                        var petalPivot = new GameObject($"LotusPetal_{p}");
                        petalPivot.transform.SetParent(go.transform, false);
                        petalPivot.transform.localPosition = new Vector3(Mathf.Cos(rad) * 1.18f, 0.28f, Mathf.Sin(rad) * 1.18f);
                        petalPivot.transform.localRotation = Quaternion.LookRotation(new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad)), Vector3.up) * Quaternion.Euler(26f, 0f, 0f);
                        CreateCustomMeshPart("PetalBlade", petalPivot.transform, sharedAltarObeliskMesh, Vector3.zero, new Vector3(0.62f, 0.72f, 0.28f), Vector3.zero, carvedStoneMat);
                        CreateCustomMeshPart("PetalTipGlow", petalPivot.transform, sharedAltarCrystalMesh, new Vector3(0f, 2.18f, 0f), new Vector3(0.32f, 0.42f, 0.32f), Vector3.zero, runeGlowMat);
                    }
                    Vector3 cPos = new Vector3(0f, 2.55f, 0f);
                    crystalTr = CreateCustomMeshPart("FloatingRuneCrystal", go.transform, sharedAltarCrystalMesh, cPos, new Vector3(1.28f, 1.38f, 1.28f), Vector3.zero, runeGlowMat).transform;
                    outerHaloTr = CreateCustomMeshPart("OuterHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(1.38f, 1.38f, 1.38f), new Vector3(24f, 0f, 16f), goldTrimMat).transform;
                    innerHaloTr = CreateCustomMeshPart("InnerHalo", go.transform, sharedAltarHaloRingMesh, cPos, new Vector3(0.92f, 0.92f, 0.92f), new Vector3(-28f, 50f, -15f), runeGlowMat).transform;
                    break;
                }
            }

            // Gentle Rising Mystic Rune Motes
            var psGo = new GameObject("RuneMotes");
            psGo.transform.SetParent(go.transform, false);
            psGo.transform.localPosition = new Vector3(0f, 0.45f, 0f);
            var ps = psGo.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = 2.0f;
            main.loop = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.45f, 0.95f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.16f);
            main.startColor = new Color(runeColor.r, runeColor.g, runeColor.b, 0.85f);
            main.maxParticles = 24;
            var emission = ps.emission;
            emission.rateOverTime = 8f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 2.1f;
            shape.rotation = new Vector3(-90f, 0f, 0f);
            var psRend = psGo.GetComponent<ParticleSystemRenderer>();
            if (psRend != null)
            {
                psRend.sharedMaterial = runeGlowMat;
                psRend.shadowCastingMode = ShadowCastingMode.Off;
                psRend.receiveShadows = false;
            }
            ps.Play();

            // Deterministic biome-scaled trial quest (Kill Enemies / Gather Resources / Unlock Parcels)
            var qRng = new System.Random((biome.Index + 1) * 733 + worldSeed);
            int tier = biome.Index / 3;
            RunicQuestType qType = (RunicQuestType)(1 + qRng.Next(0, 3));
            int qTarget = qType switch
            {
                RunicQuestType.KillEnemies => 3 + tier * 2,
                RunicQuestType.GatherResources => 20 + tier * 12,
                RunicQuestType.UnlockParcels => Mathf.Clamp(2 + tier / 2, 2, 5),
                _ => 4
            };

            var station = go.AddComponent<RunicAltarStation>();
            station.Configure($"runic_altar_b{biome.Index + 1}", biome.Index, qType, qTarget, crystalTr, runeGlowMat, ringMat, runeColor, outerHaloTr, innerHaloTr, ps);
        }

        private bool isRestoringSave;

        public void RestoreState(GameSaveData data)
        {
            if (data == null || parcelPlan == null || parcelPlan.Count == 0) return;

            if (data.highestSpawnedOrderIndex > highestSpawnedOrderIndex)
            {
                int targetOrder = Mathf.Min(data.highestSpawnedOrderIndex, parcelPlan.Count - 1);
                isRestoringSave = true;
                try
                {
                    while (highestSpawnedOrderIndex < targetOrder)
                    {
                        if (activeUnlockPadGo != null)
                        {
                            Destroy(activeUnlockPadGo);
                            activeUnlockPadGo = null;
                        }
                        SpawnParcel(highestSpawnedOrderIndex + 1);
                    }
                }
                finally
                {
                    isRestoringSave = false;
                }

                if (fogOfWar != null)
                {
                    RefreshFrontierFogOfWar(highestSpawnedOrderIndex);
                }
            }

            // Spawn player in the center of the highest unlocked biome's main (lamp) parcel
            int mainParcelOrder = HighestSpawnedBiomeIndex * ParcelsPerBiome;
            if (mainParcelOrder >= 0 && mainParcelOrder < parcelPlan.Count && parcelPlan[mainParcelOrder].SpawnedRoot != null)
            {
                var pc = FindAnyObjectByType<LittleStorm.Player.PlayerController>();
                if (pc != null)
                {
                    Vector3 dest = parcelPlan[mainParcelOrder].SpawnedRoot.position + Vector3.up * (TopHeight * 0.5f + 0.15f);
                    pc.TeleportTo(dest);
                }
            }
        }

        private Material GetDangerMaterial()
        {
            if (dangerMat == null)
            {
                dangerMat = new Material(padFillMat != null ? padFillMat : towerGlowMat);
                dangerMat.SetColor("_BaseColor", new Color(0.96f, 0.20f, 0.24f, 0.85f));
            }
            return dangerMat;
        }

        private void SpawnBiomeCore(
            Transform parent,
            Vector3 centerPos,
            BiomeSpec biome,
            (Material ground, Material bark, Material foliage, Material stone) mats,
            List<(Vector3 pos, float clearance)> blockedSpots)
        {
            BiomeDifficultySpec diff = BiomeStoryData.GetDifficulty(biome.Index);

            var go = new GameObject($"BiomeCore_B{biome.Index + 1}");
            go.transform.SetParent(parent, true);
            go.transform.position = centerPos;
            blockedSpots.Add((centerPos, 3.8f));

            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 1.2f, 0f);
            col.size = new Vector3(4.2f, 2.6f, 4.2f);

            // Layered stone/brass altar base
            CreatePart(PrimitiveType.Cylinder, "CoreBaseOuter", go.transform, new Vector3(0f, 0.14f, 0f), new Vector3(3.4f, 0.14f, 3.4f), Vector3.zero, cliffMat);
            CreatePart(PrimitiveType.Cylinder, "CoreBaseBrass", go.transform, new Vector3(0f, 0.30f, 0f), new Vector3(2.4f, 0.12f, 2.4f), Vector3.zero, brassMat);
            CreatePart(PrimitiveType.Cylinder, "CorePedestal", go.transform, new Vector3(0f, 0.72f, 0f), new Vector3(1.1f, 0.42f, 1.1f), Vector3.zero, steelMat);

            // Floating rotating core crystal
            var crystalMat = new Material(towerGlowMat != null ? towerGlowMat : mats.foliage);
            crystalMat.SetColor("_BaseColor", new Color(0.95f, 0.22f, 0.34f));
            var crystal = CreatePart(PrimitiveType.Cube, "CoreCrystal", go.transform, new Vector3(0f, 1.85f, 0f), new Vector3(0.88f, 0.88f, 0.88f), new Vector3(45f, 0f, 45f), crystalMat);

            var lightGo = new GameObject("CoreLight");
            lightGo.transform.SetParent(go.transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 2.1f, 0f);
            var ptLight = lightGo.AddComponent<Light>();
            ptLight.type = LightType.Point;
            ptLight.range = 16f;
            ptLight.intensity = 3.2f;

            var tower = go.AddComponent<LightTower>();
            tower.Configure($"core_tower_b{biome.Index}", 14f, false);

            var labelGo = new GameObject("CoreStatusLabel");
            labelGo.transform.SetParent(go.transform, false);
            labelGo.transform.localPosition = new Vector3(0f, 3.35f, 0f);
            var textMesh = labelGo.AddComponent<TextMesh>();
            textMesh.alignment = TextAlignment.Center;
            textMesh.anchor = TextAnchor.MiddleCenter;
            textMesh.fontSize = 36;
            textMesh.characterSize = 0.11f;

            // Optional trapped Master NPC crystal cage on every 5th biome (Biomes 5, 10, ..., 50)
            GameObject masterCage = null;
            if (BiomeStoryData.TryGetMasterForBiome(biome.Index, out MasterNpcSpec master))
            {
                Vector3 cagePos = centerPos + new Vector3(2.8f, 0f, 1.6f);
                blockedSpots.Add((cagePos, 2.2f));

                masterCage = new GameObject($"TrappedMaster_{master.Name}");
                masterCage.transform.SetParent(parent, true);
                masterCage.transform.position = cagePos;

                var robeMat = new Material(groundTemplateMat);
                robeMat.SetColor("_BaseColor", master.RobeColor);
                EnsureShopMaterials();

                CreatePart(PrimitiveType.Capsule, "MasterBody", masterCage.transform, new Vector3(0f, 0.95f, 0f), new Vector3(0.55f, 0.55f, 0.45f), Vector3.zero, robeMat);
                CreatePart(PrimitiveType.Sphere, "MasterHead", masterCage.transform, new Vector3(0f, 1.65f, 0f), new Vector3(0.42f, 0.42f, 0.42f), Vector3.zero, npcSkinMat);

                var cageMat = new Material(towerGlowMat != null ? towerGlowMat : padFillMat);
                cageMat.SetColor("_BaseColor", new Color(0.85f, 0.32f, 0.95f, 0.65f));
                CreatePart(PrimitiveType.Cylinder, "PrisonCrystal", masterCage.transform, new Vector3(0f, 1.25f, 0f), new Vector3(1.35f, 1.35f, 1.35f), Vector3.zero, cageMat);

                var mLabelGo = new GameObject("MasterCageLabel");
                mLabelGo.transform.SetParent(masterCage.transform, false);
                mLabelGo.transform.localPosition = new Vector3(0f, 2.85f, 0f);
                var mText = mLabelGo.AddComponent<TextMesh>();
                mText.text = $"HAPİS USTA: {master.Name}\n({master.Title})";
                mText.alignment = TextAlignment.Center;
                mText.anchor = TextAnchor.MiddleCenter;
                mText.fontSize = 32;
                mText.characterSize = 0.095f;
                mText.color = new Color(1f, 0.78f, 0.96f);
            }

            // Spawn Guardian mini-boss protecting the Core on Biome >= 1
            EnemyAI guardian = null;
            bool alreadyRepaired = BiomeStoryManager.Instance != null && BiomeStoryManager.Instance.IsBiomeRepaired(biome.Index);
            if (biome.Index >= 1 && !alreadyRepaired)
            {
                Vector3 guardPos = centerPos + new Vector3(-2.6f, 0f, -1.8f);
                blockedSpots.Add((guardPos, 2.2f));
                guardian = SpawnBiomeEnemy(parent, guardPos, biome, isGuardian: true);
            }

            var anchor = go.AddComponent<BiomeCoreAnchor>();
            anchor.Configure(
                biome.Index,
                biome.WoodId,
                biome.WoodName,
                diff.CoreWoodCost,
                biome.StoneId,
                biome.StoneName,
                diff.CoreStoneCost,
                guardian,
                crystal.transform,
                ptLight,
                tower,
                textMesh,
                masterCage);
        }

        private void SpawnBiomeRoamers(
            Transform parent,
            Vector3 worldCentroid,
            Vector3[] worldCorners,
            BiomeSpec biome,
            int parcelIdx,
            List<(Vector3 pos, float clearance)> blockedSpots)
        {
            BiomeDifficultySpec diff = BiomeStoryData.GetDifficulty(biome.Index);
            int count = diff.EnemyCountPerOuterParcel;
            if (count <= 0) return;

            var rng = new System.Random((biome.Index + 1) * 419 + parcelIdx * 97 + worldSeed);
            float surfaceY = worldCentroid.y + TopHeight * 0.5f;

            for (int i = 0; i < count; i++)
            {
                float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                float radius = 2.0f + (float)rng.NextDouble() * 3.8f;
                Vector3 candidate = new Vector3(
                    worldCentroid.x + Mathf.Cos(angle) * radius,
                    surfaceY,
                    worldCentroid.z + Mathf.Sin(angle) * radius);

                if (ComputeMinEdgeDistance(candidate, worldCorners) < 1.8f)
                {
                    candidate = new Vector3(worldCentroid.x, surfaceY, worldCentroid.z);
                }

                bool isRanged = biome.Index >= 2 && (i % 2 == 1);
                SpawnBiomeEnemy(parent, candidate, biome, isGuardian: false, isRanged: isRanged);
            }
        }

        private readonly Dictionary<int, Material> enemyBodyMatCache = new();

        private static GameObject CreateEnemyPart(
            PrimitiveType type,
            string name,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Vector3 localEuler,
            Material mat)
        {
            var p = CreatePart(type, name, parent, localPos, localScale, localEuler, mat);
            if (p.TryGetComponent<Collider>(out var c)) Destroy(c);
            return p;
        }

        private static int GetEnemyTribeForBiome(int biomeIndex)
        {
            return biomeIndex switch
            {
                0 or 10 => 0,       // Forest / Pine: Horned Nature Stalker
                1 or 2 => 1,        // Autumn / Sakura: Samurai / Oni Warrior
                3 => 2,             // Purple Crystal: Amethyst Crystal Entity
                4 => 3,             // Frozen Tundra: Hulking Frost Giant
                5 or 8 => 4,        // Swamp / Acid Valley: Toxic Mushroom Stalker
                7 => 5,             // Desert: Jackal / Anubis Guardian
                9 => 6,             // Lava / Ash: Obsidian Fire Demon
                6 or 11 => 7,       // Candy / Coral Reef: Abyssal Coral Trident Warrior
                12 => 8,            // Biome 13 (Emerald Bamboo Valley): Warrior Panda / Bamboo Monk!
                13 => 9,            // Biome 14 (Clockwork Brass Valley): Steampunk Wind-Up Automaton!
                _ => (biomeIndex * 3 + 1) % 8
            };
        }

        private EnemyAI BuildClockworkOwlEnemy(GameObject go, Transform visual, BiomeSpec biome, bool isGuardian)
        {
            Material brassBody = new Material(brassMat != null ? brassMat : stoneTemplateMat);
            if (brassBody.HasProperty("_BaseColor")) brassBody.SetColor("_BaseColor", new Color(0.88f, 0.66f, 0.22f));
            Material copperDark = new Material(steelMat != null ? steelMat : cliffMat);
            if (copperDark.HasProperty("_BaseColor")) copperDark.SetColor("_BaseColor", new Color(0.46f, 0.24f, 0.14f));
            Material patinaWing = new Material(stoneTemplateMat);
            if (patinaWing.HasProperty("_BaseColor")) patinaWing.SetColor("_BaseColor", new Color(0.22f, 0.68f, 0.60f));

            Material amberGlow = new Material(GetDangerMaterial());
            Color eyeCol = isGuardian ? new Color(1.00f, 0.42f, 0.08f) : new Color(1.00f, 0.80f, 0.18f);
            if (amberGlow.HasProperty("_BaseColor")) amberGlow.SetColor("_BaseColor", eyeCol);
            if (amberGlow.HasProperty("_EmissionColor"))
            {
                amberGlow.EnableKeyword("_EMISSION");
                amberGlow.SetColor("_EmissionColor", eyeCol * 1.85f);
            }

            // Hovering Owl Body Pivot (~1.75m off the ground!)
            var bodyPivot = new GameObject("OwlBodyPivot").transform;
            bodyPivot.SetParent(visual, false);
            bodyPivot.localPosition = new Vector3(0f, 1.72f, 0f);

            // Sculpted Brass & Copper Ovoid Owl Torso + Layered Chest Feathers + Furnace Core
            CreateEnemyPart(PrimitiveType.Sphere, "OwlTorso", bodyPivot, Vector3.zero, new Vector3(0.68f, 0.88f, 0.62f), new Vector3(16f, 0f, 0f), brassBody);
            CreateEnemyPart(PrimitiveType.Sphere, "OwlBellyPlate", bodyPivot, new Vector3(0f, -0.06f, 0.18f), new Vector3(0.50f, 0.62f, 0.34f), new Vector3(16f, 0f, 0f), copperDark);
            CreateEnemyPart(PrimitiveType.Sphere, "OwlFurnaceCore", bodyPivot, new Vector3(0f, 0.08f, 0.34f), new Vector3(0.24f, 0.24f, 0.12f), Vector3.zero, amberGlow);

            // Curved Tucked Owl Talons underneath body
            for (int side = -1; side <= 1; side += 2)
            {
                CreateEnemyPart(PrimitiveType.Cylinder, $"TalonLeg_{side}", bodyPivot, new Vector3(side * 0.16f, -0.44f, 0.06f), new Vector3(0.07f, 0.16f, 0.07f), new Vector3(22f, 0f, 0f), copperDark);
                CreateEnemyPart(PrimitiveType.Cube, $"TalonClaw_{side}", bodyPivot, new Vector3(side * 0.16f, -0.56f, 0.14f), new Vector3(0.14f, 0.07f, 0.22f), new Vector3(14f, 0f, 0f), brassBody);
            }

            // Owl Head + Tufted Brass Ear-Feathers + Sharp Curved Beak + Giant Glowing Lens Eyes
            var head = new GameObject("OwlHead").transform;
            head.SetParent(bodyPivot, false);
            head.localPosition = new Vector3(0f, 0.48f, 0.12f);
            CreateEnemyPart(PrimitiveType.Sphere, "OwlCranium", head, Vector3.zero, new Vector3(0.56f, 0.48f, 0.50f), Vector3.zero, brassBody);
            CreateEnemyPart(PrimitiveType.Cube, "OwlBeak", head, new Vector3(0f, -0.04f, 0.28f), new Vector3(0.12f, 0.14f, 0.20f), new Vector3(32f, 0f, 0f), copperDark);
            for (int side = -1; side <= 1; side += 2)
            {
                // Oversized glowing clockwork lens eyes + dark rim
                CreateEnemyPart(PrimitiveType.Cylinder, $"EyeRim_{side}", head, new Vector3(side * 0.15f, 0.04f, 0.22f), new Vector3(0.20f, 0.04f, 0.20f), new Vector3(90f, 0f, 0f), copperDark);
                CreateEnemyPart(PrimitiveType.Sphere, $"OwlEye_{side}", head, new Vector3(side * 0.15f, 0.04f, 0.25f), new Vector3(0.14f, 0.14f, 0.08f), Vector3.zero, amberGlow);
                // Pointed tufted bronze ear-feathers
                CreateEnemyPart(PrimitiveType.Cube, $"EarTuft_{side}", head, new Vector3(side * 0.24f, 0.26f, 0.02f), new Vector3(0.10f, 0.28f, 0.12f), new Vector3(-12f, 0f, side * -34f), copperDark);
            }

            var cogPrefab = UnityEngine.Resources.Load<GameObject>("Biome14_Cogwheel");
            if (isGuardian && cogPrefab != null)
            {
                var crownCog = Instantiate(cogPrefab, head);
                crownCog.name = "BossOwlCrownCog";
                crownCog.transform.localPosition = new Vector3(0f, 0.42f, 0f);
                crownCog.transform.localScale = Vector3.one * 0.44f;
                foreach (var c in crownCog.GetComponentsInChildren<Collider>(true)) Destroy(c);
                var sp = crownCog.AddComponent<ClockworkSpin>();
                sp.Axis = Vector3.up;
                sp.DegreesPerSecond = 65f;
            }

            // Articulated Mechanical Wings (Spinning Cogwheel Shoulder Joint + 4 Fanned Brass/Patina Feather Blades!)
            Transform BuildOwlWing(string sideName, int sideSign)
            {
                var wing = new GameObject($"OwlWing{sideName}").transform;
                wing.SetParent(bodyPivot, false);
                wing.localPosition = new Vector3(sideSign * 0.34f, 0.18f, -0.02f);

                if (cogPrefab != null)
                {
                    var shCog = Instantiate(cogPrefab, wing);
                    shCog.name = $"WingJointCog_{sideName}";
                    shCog.transform.localPosition = Vector3.zero;
                    shCog.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    shCog.transform.localScale = Vector3.one * 0.34f;
                    foreach (var c in shCog.GetComponentsInChildren<Collider>(true)) Destroy(c);
                    var sp = shCog.AddComponent<ClockworkSpin>();
                    sp.Axis = Vector3.up;
                    sp.DegreesPerSecond = sideSign * 90f;
                }

                // Main copper wing spar + 4 fanned metallic feather blades
                CreateEnemyPart(PrimitiveType.Cube, "WingSpar", wing, new Vector3(sideSign * 0.62f, 0.04f, 0f), new Vector3(1.24f, 0.08f, 0.16f), Vector3.zero, copperDark);
                for (int f = 0; f < 4; f++)
                {
                    float fx = sideSign * (0.34f + f * 0.28f);
                    float flen = 0.68f - f * 0.08f;
                    CreateEnemyPart(PrimitiveType.Cube, $"Feather_{f}", wing,
                        new Vector3(fx, 0f, -flen * 0.42f),
                        new Vector3(0.24f, 0.045f, flen),
                        new Vector3(0f, sideSign * (12f - f * 6f), 0f),
                        f % 2 == 0 ? brassBody : patinaWing);
                }
                return wing;
            }

            Transform wingL = BuildOwlWing("L", -1);
            Transform wingR = BuildOwlWing("R", 1);

            // Fanned Mechanical Tail
            var tail = new GameObject("OwlTail").transform;
            tail.SetParent(bodyPivot, false);
            tail.localPosition = new Vector3(0f, -0.26f, -0.26f);
            CreateEnemyPart(PrimitiveType.Cube, "TailFeatherC", tail, new Vector3(0f, 0f, -0.26f), new Vector3(0.22f, 0.05f, 0.52f), Vector3.zero, brassBody);
            CreateEnemyPart(PrimitiveType.Cube, "TailFeatherL", tail, new Vector3(-0.16f, 0f, -0.22f), new Vector3(0.18f, 0.05f, 0.44f), new Vector3(0f, 18f, 0f), patinaWing);
            CreateEnemyPart(PrimitiveType.Cube, "TailFeatherR", tail, new Vector3(0.16f, 0f, -0.22f), new Vector3(0.18f, 0.05f, 0.44f), new Vector3(0f, -18f, 0f), patinaWing);

            var owlAnim = visual.gameObject.AddComponent<ClockworkOwlAnimator>();
            owlAnim.BodyPivot = bodyPivot;
            owlAnim.Head = head;
            owlAnim.WingL = wingL;
            owlAnim.WingR = wingR;
            owlAnim.Tail = tail;
            owlAnim.Configure();

            // Ground telegraph ring shown where the glowing cogwheel will strike
            var telegraph = CreatePart(PrimitiveType.Cylinder, "TelegraphRing", go.transform, new Vector3(0f, 0.06f, 0f), new Vector3(1f, 0.05f, 1f), Vector3.zero, amberGlow);
            telegraph.SetActive(false);

            var enemy = go.AddComponent<EnemyAI>();
            int dropAmt = isGuardian ? (6 + biome.Index) : (2 + biome.Index / 4);
            enemy.ConfigureForBiome(biome.Index, isGuardian, visual, telegraph.transform, biome.StoneId, biome.StoneColor, dropAmt, isRanged: true);
            return enemy;
        }

        private EnemyAI SpawnBiomeEnemy(Transform parent, Vector3 pos, BiomeSpec biome, bool isGuardian, bool isRanged = false)
        {
            EnsureRunicAltarMeshes();

            int tribe = GetEnemyTribeForBiome(biome.Index);
            string prefix = isGuardian ? "Guardian" : (isRanged ? "Caster" : "Roamer");
            var go = new GameObject($"{prefix}_B{biome.Index + 1}");
            go.transform.SetParent(parent, true);
            go.transform.position = pos;

            // Tribe-distinct body proportions (bulky frost/lava, slender crystal/desert, hunched swamp)
            float tribeScale = tribe switch
            {
                3 or 6 => 1.12f, // Frost Giant / Fire Demon
                8 => 1.14f,      // Bulky Warrior Panda Monk
                2 or 5 => 1.04f, // Tall Crystal / Anubis
                4 => 0.96f,      // Compact Swamp Stalker
                _ => 1.0f
            };
            float scale = (isGuardian ? 1.46f : (isRanged ? 1.00f : 1.04f)) * tribeScale;

            var col = go.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 1.05f * scale, 0f);
            col.radius = 0.62f * scale;
            col.height = 2.1f * scale;

            var visual = new GameObject("Visual").transform;
            visual.SetParent(go.transform, false);
            visual.localScale = Vector3.one * scale;

            // Dedicated Flying Clockwork Brass Owl for Biome 14 (Çark Vadisi)!
            if (biome.Index == 13)
            {
                return BuildClockworkOwlEnemy(go, visual, biome, isGuardian);
            }

            int matKey = biome.Index * 12 + (isGuardian ? 6 : (isRanged ? 3 : 0));
            if (!enemyBodyMatCache.TryGetValue(matKey, out Material skinMat) || skinMat == null)
            {
                skinMat = new Material(stoneTemplateMat);
                Color tribeTint = tribe switch
                {
                    0 => new Color(0.24f, 0.34f, 0.18f), // Mossy Forest Bark
                    1 => new Color(0.42f, 0.16f, 0.18f), // Crimson/Sakura Oni
                    2 => new Color(0.32f, 0.18f, 0.56f), // Amethyst Crystal
                    3 => new Color(0.46f, 0.68f, 0.86f), // Frost Ice
                    4 => new Color(0.22f, 0.38f, 0.16f), // Toxic Swamp
                    5 => new Color(0.72f, 0.56f, 0.32f), // Desert Sandstone
                    6 => new Color(0.14f, 0.10f, 0.12f), // Charred Obsidian
                    8 => new Color(0.95f, 0.94f, 0.90f), // Panda White Fur
                    9 => new Color(0.84f, 0.64f, 0.22f), // Burnished Automaton Brass
                    _ => new Color(0.16f, 0.48f, 0.56f), // Abyssal Coral
                };
                Color skinCol = (tribe == 8 || tribe == 9) ? tribeTint : Color.Lerp(tribeTint, isGuardian ? biome.StoneColor * 0.72f : biome.GroundColor, 0.32f);
                skinMat.SetColor("_BaseColor", skinCol);
                skinMat.enableInstancing = true;
                enemyBodyMatCache[matKey] = skinMat;
            }

            if (!enemyBodyMatCache.TryGetValue(matKey + 1, out Material armorMat) || armorMat == null)
            {
                armorMat = new Material(steelMat != null ? steelMat : cliffMat);
                Color armorTint = tribe switch
                {
                    0 => new Color(0.34f, 0.24f, 0.14f), // Hardwood Armor
                    1 => new Color(0.18f, 0.12f, 0.18f), // Lacquered Samurai Plate
                    2 => new Color(0.56f, 0.34f, 0.88f), // Crystalline Plate
                    3 => new Color(0.76f, 0.88f, 0.98f), // Glacier Armor
                    4 => new Color(0.28f, 0.22f, 0.14f), // Bog Hide
                    5 => new Color(0.88f, 0.68f, 0.22f), // Burnished Pharaoh Gold
                    6 => new Color(0.24f, 0.12f, 0.10f), // Volcanic Iron
                    8 => new Color(0.10f, 0.10f, 0.12f), // Panda Black Fur / Monk Trim
                    9 => new Color(0.28f, 0.22f, 0.20f), // Riveted Steampunk Iron
                    _ => new Color(0.88f, 0.38f, 0.44f), // Coral Shell Armor
                };
                Color armorCol = (tribe == 8 || tribe == 9) ? armorTint : Color.Lerp(armorTint, biome.StoneColor, 0.22f);
                if (armorMat.HasProperty("_BaseColor")) armorMat.SetColor("_BaseColor", armorCol);
                armorMat.enableInstancing = true;
                enemyBodyMatCache[matKey + 1] = armorMat;
            }

            if (!enemyBodyMatCache.TryGetValue(matKey + 2, out Material glowMat) || glowMat == null)
            {
                glowMat = new Material(GetDangerMaterial());
                Color eyeCol = tribe switch
                {
                    0 => new Color(0.36f, 1.00f, 0.44f), // Emerald Nature Glow
                    1 => new Color(1.00f, 0.62f, 0.82f), // Sakura/Amber Glow
                    2 => new Color(0.78f, 0.40f, 1.00f), // Amethyst Glow
                    3 => new Color(0.32f, 0.92f, 1.00f), // Ice Cyan Glow
                    4 => new Color(0.58f, 1.00f, 0.18f), // Toxic Acid Lime
                    5 => new Color(0.18f, 0.94f, 0.84f), // Desert Turquoise
                    6 => new Color(1.00f, 0.36f, 0.08f), // Molten Magma Orange
                    8 => new Color(0.32f, 1.00f, 0.48f), // Jade Monk Chi Glow
                    9 => new Color(1.00f, 0.72f, 0.14f), // Automaton Amber Furnace Glow
                    _ => new Color(1.00f, 0.46f, 0.68f), // Coral Bioluminescence
                };
                if (isGuardian) eyeCol = Color.Lerp(eyeCol, new Color(1.00f, 0.26f, 0.14f), 0.35f);
                if (glowMat.HasProperty("_BaseColor")) glowMat.SetColor("_BaseColor", eyeCol);
                if (glowMat.HasProperty("_EmissionColor"))
                {
                    glowMat.EnableKeyword("_EMISSION");
                    glowMat.SetColor("_EmissionColor", eyeCol * 1.6f);
                }
                enemyBodyMatCache[matKey + 2] = glowMat;
            }

            var accentTrim = brassMat != null ? brassMat : armorMat;

            // ── Full Articulated Skeletal Rig ──
            var hips = new GameObject("Hips").transform;
            hips.SetParent(visual, false);
            hips.localPosition = new Vector3(0f, 0.92f, 0f);
            CreateEnemyPart(PrimitiveType.Cube, "PelvisArmor", hips, Vector3.zero, new Vector3(0.46f, 0.22f, 0.32f), Vector3.zero, armorMat);
            CreateEnemyPart(PrimitiveType.Cube, "BeltBuckle", hips, new Vector3(0f, 0.02f, 0.16f), new Vector3(0.14f, 0.12f, 0.06f), Vector3.zero, accentTrim);

            float legThick = (tribe == 3 || tribe == 6 || tribe == 8) ? 1.20f : (tribe == 2 ? 0.86f : 1.0f);
            Transform BuildLeg(string side, float xOff)
            {
                var thigh = new GameObject($"Leg{side}").transform;
                thigh.SetParent(hips, false);
                thigh.localPosition = new Vector3(xOff, -0.06f, 0f);
                CreateEnemyPart(PrimitiveType.Capsule, "ThighMesh", thigh, new Vector3(0f, -0.22f, 0f), new Vector3(0.21f * legThick, 0.24f, 0.22f * legThick), Vector3.zero, skinMat);
                CreateEnemyPart(PrimitiveType.Cube, "KneeGuard", thigh, new Vector3(0f, -0.42f, 0.08f), new Vector3(0.18f * legThick, 0.14f, 0.12f), Vector3.zero, armorMat);

                var shin = new GameObject($"Shin{side}").transform;
                shin.SetParent(thigh, false);
                shin.localPosition = new Vector3(0f, -0.44f, 0f);
                CreateEnemyPart(PrimitiveType.Capsule, "ShinMesh", shin, new Vector3(0f, -0.21f, 0f), new Vector3(0.17f * legThick, 0.23f, 0.18f * legThick), Vector3.zero, armorMat);
                CreateEnemyPart(PrimitiveType.Cube, "Boot", shin, new Vector3(0f, -0.42f, 0.08f), new Vector3(0.20f * legThick, 0.12f, 0.32f), Vector3.zero, armorMat);
                return thigh;
            }

            Transform legL = BuildLeg("L", -0.17f);
            Transform legR = BuildLeg("R", 0.17f);
            Transform shinL = legL.Find("ShinL");
            Transform shinR = legR.Find("ShinR");

            // Torso (Shape varies by tribe: wide Frost/Lava, sleek Crystal/Desert, hunched Swamp)
            var torso = new GameObject("Torso").transform;
            torso.SetParent(hips, false);
            torso.localPosition = new Vector3(0f, 0.10f, 0f);

            float widthMult = (tribe == 3 || tribe == 6 || tribe == 8) ? 1.24f : (tribe == 2 || tribe == 5 ? 0.88f : 1.0f);
            float chestW = (isGuardian ? 0.68f : (isRanged ? 0.46f : 0.56f)) * widthMult;
            float chestH = isGuardian ? 0.66f : 0.56f;
            if (tribe == 8)
            {
                // Round chunky white panda belly + black upper chest band + golden monk sash!
                CreateEnemyPart(PrimitiveType.Sphere, "PandaBelly", torso, new Vector3(0f, 0.26f, 0.05f), new Vector3(chestW * 0.96f, 0.62f, 0.56f), Vector3.zero, skinMat);
                CreateEnemyPart(PrimitiveType.Cube, "PandaShoulderBand", torso, new Vector3(0f, 0.50f, 0f), new Vector3(chestW * 1.02f, 0.24f, 0.44f), Vector3.zero, armorMat);
                CreateEnemyPart(PrimitiveType.Cube, "MonkGoldSash", torso, new Vector3(0f, 0.08f, 0.04f), new Vector3(chestW * 0.94f, 0.14f, 0.54f), Vector3.zero, accentTrim);
                CreateEnemyPart(PrimitiveType.Sphere, "ChiEmblem", torso, new Vector3(0f, 0.08f, 0.30f), new Vector3(0.14f, 0.14f, 0.08f), Vector3.zero, glowMat);
            }
            else
            {
                CreateEnemyPart(PrimitiveType.Cube, "Abdomen", torso, new Vector3(0f, 0.16f, 0f), new Vector3(chestW * 0.76f, 0.26f, 0.30f), Vector3.zero, skinMat);
                CreateEnemyPart(PrimitiveType.Cube, "ChestPlate", torso, new Vector3(0f, 0.42f, 0.02f), new Vector3(chestW, chestH * 0.66f, 0.38f), new Vector3(6f, 0f, 0f), armorMat);
                CreateEnemyPart(PrimitiveType.Sphere, "ChestCore", torso, new Vector3(0f, 0.44f, 0.21f), isGuardian ? new Vector3(0.22f, 0.22f, 0.12f) : new Vector3(0.14f, 0.14f, 0.08f), Vector3.zero, glowMat);
            }

            if (isRanged)
            {
                CreateEnemyPart(PrimitiveType.Cylinder, "RobeMantle", hips, new Vector3(0f, -0.26f, 0f), new Vector3(0.56f, 0.34f, 0.52f), Vector3.zero, armorMat);
            }

            // Biome-unique Back Features (crystals, ice spikes, lava spines, coral dorsal fin, toxic sacs)
            switch (tribe)
            {
                case 2: // Amethyst Crystal Shards bursting from back
                    CreateCustomMeshPart("BackCrystalL", torso, sharedAltarCrystalMesh, new Vector3(-0.22f, 0.58f, -0.22f), new Vector3(0.42f, 0.55f, 0.42f), new Vector3(-32f, 0f, 24f), glowMat);
                    CreateCustomMeshPart("BackCrystalR", torso, sharedAltarCrystalMesh, new Vector3(0.22f, 0.58f, -0.22f), new Vector3(0.42f, 0.55f, 0.42f), new Vector3(-32f, 0f, -24f), glowMat);
                    break;
                case 3: // Frost Giant Ice Spikes
                    CreateCustomMeshPart("IceSpikeC", torso, sharedAltarCrystalMesh, new Vector3(0f, 0.64f, -0.24f), new Vector3(0.48f, 0.72f, 0.48f), new Vector3(-28f, 0f, 0f), armorMat);
                    break;
                case 4: // Toxic Swamp glowing acid sacs on back
                    CreateEnemyPart(PrimitiveType.Sphere, "AcidSacL", torso, new Vector3(-0.18f, 0.52f, -0.22f), new Vector3(0.24f, 0.22f, 0.22f), Vector3.zero, glowMat);
                    CreateEnemyPart(PrimitiveType.Sphere, "AcidSacR", torso, new Vector3(0.16f, 0.42f, -0.22f), new Vector3(0.18f, 0.18f, 0.18f), Vector3.zero, glowMat);
                    break;
                case 6: // Volcanic Demon Molten Back Spines
                    CreateCustomMeshPart("LavaSpine1", torso, sharedAltarCrystalMesh, new Vector3(0f, 0.58f, -0.22f), new Vector3(0.30f, 0.52f, 0.30f), new Vector3(-42f, 0f, 0f), glowMat);
                    CreateCustomMeshPart("LavaSpine2", torso, sharedAltarCrystalMesh, new Vector3(0f, 0.34f, -0.20f), new Vector3(0.24f, 0.42f, 0.24f), new Vector3(-50f, 0f, 0f), glowMat);
                    break;
                case 7: // Coral Abyssal Dorsal Fin
                    CreateEnemyPart(PrimitiveType.Cube, "CoralFin", torso, new Vector3(0f, 0.50f, -0.25f), new Vector3(0.08f, 0.54f, 0.32f), new Vector3(-18f, 0f, 0f), glowMat);
                    break;
                case 9: // Steampunk Automaton: Spinning Golden Wind-Up Key on Back!
                {
                    var keyPivot = new GameObject("WindUpKeyPivot").transform;
                    keyPivot.SetParent(torso, false);
                    keyPivot.localPosition = new Vector3(0f, 0.44f, -0.24f);
                    CreateEnemyPart(PrimitiveType.Cylinder, "KeyShaft", keyPivot, new Vector3(0f, 0f, -0.14f), new Vector3(0.06f, 0.16f, 0.06f), new Vector3(90f, 0f, 0f), accentTrim);
                    CreateEnemyPart(PrimitiveType.Cylinder, "KeyBowL", keyPivot, new Vector3(-0.14f, 0f, -0.32f), new Vector3(0.22f, 0.04f, 0.22f), new Vector3(90f, 0f, 0f), accentTrim);
                    CreateEnemyPart(PrimitiveType.Cylinder, "KeyBowR", keyPivot, new Vector3(0.14f, 0f, -0.32f), new Vector3(0.22f, 0.04f, 0.22f), new Vector3(90f, 0f, 0f), accentTrim);
                    var spin = keyPivot.gameObject.AddComponent<ClockworkSpin>();
                    spin.Axis = Vector3.forward;
                    spin.DegreesPerSecond = 85f;
                    break;
                }
            }

            // Head (Sculpted helm/jaw + biome-unique headgear!)
            var head = new GameObject("Head").transform;
            head.SetParent(torso, false);
            head.localPosition = new Vector3(0f, 0.68f, 0.04f);
            CreateEnemyPart(PrimitiveType.Sphere, "Cranium", head, new Vector3(0f, 0.18f, 0f), new Vector3(0.38f, 0.38f, 0.40f), Vector3.zero, skinMat);
            CreateEnemyPart(PrimitiveType.Cube, "Jaw", head, new Vector3(0f, 0.05f, 0.09f), new Vector3(0.26f, 0.14f, 0.26f), Vector3.zero, skinMat);
            CreateEnemyPart(PrimitiveType.Sphere, "EyeL", head, new Vector3(-0.10f, 0.19f, 0.19f), new Vector3(0.085f, 0.055f, 0.06f), new Vector3(0f, 0f, -12f), glowMat);
            CreateEnemyPart(PrimitiveType.Sphere, "EyeR", head, new Vector3(0.10f, 0.19f, 0.19f), new Vector3(0.085f, 0.055f, 0.06f), new Vector3(0f, 0f, 12f), glowMat);

            // Biome-unique Headgear / Horns / Hats!
            switch (tribe)
            {
                case 0: // Forest Stag Antlers
                    CreateEnemyPart(PrimitiveType.Cube, "AntlerL1", head, new Vector3(-0.20f, 0.42f, 0f), new Vector3(0.07f, 0.34f, 0.07f), new Vector3(-10f, 0f, 34f), accentTrim);
                    CreateEnemyPart(PrimitiveType.Cube, "AntlerL2", head, new Vector3(-0.34f, 0.54f, 0.04f), new Vector3(0.05f, 0.22f, 0.05f), new Vector3(12f, 0f, -14f), accentTrim);
                    CreateEnemyPart(PrimitiveType.Cube, "AntlerR1", head, new Vector3(0.20f, 0.42f, 0f), new Vector3(0.07f, 0.34f, 0.07f), new Vector3(-10f, 0f, -34f), accentTrim);
                    CreateEnemyPart(PrimitiveType.Cube, "AntlerR2", head, new Vector3(0.34f, 0.54f, 0.04f), new Vector3(0.05f, 0.22f, 0.05f), new Vector3(12f, 0f, 14f), accentTrim);
                    break;
                case 1: // Samurai / Sakura Wide Kasa Conical Hat + Gold Crescent
                    CreateCustomMeshPart("SamuraiHat", head, sharedAltarOctaDaisMesh, new Vector3(0f, 0.38f, 0f), new Vector3(0.54f, 0.16f, 0.54f), Vector3.zero, armorMat);
                    CreateEnemyPart(PrimitiveType.Cube, "SamuraiCrest", head, new Vector3(0f, 0.48f, 0.18f), new Vector3(0.34f, 0.10f, 0.05f), new Vector3(0f, 0f, 12f), accentTrim);
                    break;
                case 2: // Floating Crystal Crown
                    CreateCustomMeshPart("CrystalCrownC", head, sharedAltarCrystalMesh, new Vector3(0f, 0.50f, 0f), new Vector3(0.32f, 0.48f, 0.32f), Vector3.zero, glowMat);
                    CreateCustomMeshPart("CrystalCrownL", head, sharedAltarCrystalMesh, new Vector3(-0.18f, 0.42f, 0f), new Vector3(0.22f, 0.34f, 0.22f), new Vector3(0f, 0f, 26f), glowMat);
                    CreateCustomMeshPart("CrystalCrownR", head, sharedAltarCrystalMesh, new Vector3(0.18f, 0.42f, 0f), new Vector3(0.22f, 0.34f, 0.22f), new Vector3(0f, 0f, -26f), glowMat);
                    break;
                case 3: // Frost Giant Jagged Ice Crown
                    CreateEnemyPart(PrimitiveType.Cube, "FrostBrow", head, new Vector3(0f, 0.28f, 0.06f), new Vector3(0.44f, 0.14f, 0.40f), Vector3.zero, armorMat);
                    CreateCustomMeshPart("IceHornL", head, sharedAltarCrystalMesh, new Vector3(-0.20f, 0.46f, 0f), new Vector3(0.26f, 0.44f, 0.26f), new Vector3(0f, 0f, 24f), glowMat);
                    CreateCustomMeshPart("IceHornR", head, sharedAltarCrystalMesh, new Vector3(0.20f, 0.46f, 0f), new Vector3(0.26f, 0.44f, 0.26f), new Vector3(0f, 0f, -24f), glowMat);
                    break;
                case 4: // Swamp / Acid Giant Glowing Mushroom Cap
                    CreateEnemyPart(PrimitiveType.Sphere, "MushroomCap", head, new Vector3(0f, 0.38f, 0f), new Vector3(0.76f, 0.32f, 0.76f), Vector3.zero, armorMat);
                    CreateEnemyPart(PrimitiveType.Sphere, "CapSpot1", head, new Vector3(-0.18f, 0.48f, 0.14f), new Vector3(0.14f, 0.08f, 0.14f), Vector3.zero, glowMat);
                    CreateEnemyPart(PrimitiveType.Sphere, "CapSpot2", head, new Vector3(0.20f, 0.46f, -0.10f), new Vector3(0.16f, 0.08f, 0.16f), Vector3.zero, glowMat);
                    break;
                case 5: // Desert Anubis Tall Jackal Ears + Gold Nemes
                    CreateEnemyPart(PrimitiveType.Cube, "JackalEarL", head, new Vector3(-0.14f, 0.48f, -0.02f), new Vector3(0.10f, 0.36f, 0.12f), new Vector3(8f, 0f, 12f), armorMat);
                    CreateEnemyPart(PrimitiveType.Cube, "JackalEarR", head, new Vector3(0.14f, 0.48f, -0.02f), new Vector3(0.10f, 0.36f, 0.12f), new Vector3(8f, 0f, -12f), armorMat);
                    CreateEnemyPart(PrimitiveType.Cube, "NemesHood", head, new Vector3(0f, 0.18f, -0.10f), new Vector3(0.56f, 0.34f, 0.22f), Vector3.zero, accentTrim);
                    break;
                case 6: // Volcanic Demon Swept Curved Fiery Horns
                    CreateEnemyPart(PrimitiveType.Cube, "DemonHornL1", head, new Vector3(-0.22f, 0.36f, 0f), new Vector3(0.11f, 0.28f, 0.11f), new Vector3(-24f, 0f, 42f), armorMat);
                    CreateEnemyPart(PrimitiveType.Cube, "DemonHornL2", head, new Vector3(-0.34f, 0.56f, -0.08f), new Vector3(0.08f, 0.32f, 0.08f), new Vector3(16f, 0f, 14f), glowMat);
                    CreateEnemyPart(PrimitiveType.Cube, "DemonHornR1", head, new Vector3(0.22f, 0.36f, 0f), new Vector3(0.11f, 0.28f, 0.11f), new Vector3(-24f, 0f, -42f), armorMat);
                    CreateEnemyPart(PrimitiveType.Cube, "DemonHornR2", head, new Vector3(0.34f, 0.56f, -0.08f), new Vector3(0.08f, 0.32f, 0.08f), new Vector3(16f, 0f, -14f), glowMat);
                    break;
                case 8: // Warrior Panda Monk: round black ears, eye patches, snout + woven bamboo hat on Boss/Caster!
                    CreateEnemyPart(PrimitiveType.Sphere, "PandaEarL", head, new Vector3(-0.18f, 0.36f, -0.02f), new Vector3(0.15f, 0.15f, 0.10f), Vector3.zero, armorMat);
                    CreateEnemyPart(PrimitiveType.Sphere, "PandaEarR", head, new Vector3(0.18f, 0.36f, -0.02f), new Vector3(0.15f, 0.15f, 0.10f), Vector3.zero, armorMat);
                    CreateEnemyPart(PrimitiveType.Sphere, "EyePatchL", head, new Vector3(-0.10f, 0.19f, 0.16f), new Vector3(0.14f, 0.11f, 0.06f), new Vector3(0f, 0f, -16f), armorMat);
                    CreateEnemyPart(PrimitiveType.Sphere, "EyePatchR", head, new Vector3(0.10f, 0.19f, 0.16f), new Vector3(0.14f, 0.11f, 0.06f), new Vector3(0f, 0f, 16f), armorMat);
                    CreateEnemyPart(PrimitiveType.Sphere, "PandaNose", head, new Vector3(0f, 0.11f, 0.23f), new Vector3(0.09f, 0.065f, 0.065f), Vector3.zero, armorMat);
                    if (isGuardian || isRanged)
                    {
                        CreateCustomMeshPart("BambooMonkHat", head, sharedAltarOctaDaisMesh, new Vector3(0f, 0.42f, 0f), new Vector3(0.56f, 0.16f, 0.56f), Vector3.zero, accentTrim);
                    }
                    break;
                case 9: // Steampunk Automaton: Riveted Brass Boiler Helm + Steam Smokestack + Glowing Visor!
                    CreateEnemyPart(PrimitiveType.Cylinder, "BoilerHelm", head, new Vector3(0f, 0.26f, 0f), new Vector3(0.42f, 0.22f, 0.42f), Vector3.zero, armorMat);
                    CreateEnemyPart(PrimitiveType.Cylinder, "SteamStack", head, new Vector3(0.14f, 0.50f, -0.06f), new Vector3(0.09f, 0.18f, 0.09f), Vector3.zero, accentTrim);
                    CreateEnemyPart(PrimitiveType.Cube, "BrassVisor", head, new Vector3(0f, 0.19f, 0.20f), new Vector3(0.32f, 0.09f, 0.08f), Vector3.zero, glowMat);
                    break;
                default: // Coral Abyssal Fin Crest
                    CreateEnemyPart(PrimitiveType.Cube, "CoralCrestC", head, new Vector3(0f, 0.42f, -0.02f), new Vector3(0.08f, 0.28f, 0.42f), Vector3.zero, glowMat);
                    CreateEnemyPart(PrimitiveType.Cube, "CoralFinL", head, new Vector3(-0.24f, 0.24f, -0.02f), new Vector3(0.18f, 0.22f, 0.06f), new Vector3(0f, 25f, 18f), armorMat);
                    CreateEnemyPart(PrimitiveType.Cube, "CoralFinR", head, new Vector3(0.24f, 0.24f, -0.02f), new Vector3(0.18f, 0.22f, 0.06f), new Vector3(0f, -25f, -18f), armorMat);
                    break;
            }

            if (isGuardian)
            {
                // Extra Boss Crown Halo above headgear so Guardians always stand out
                CreateCustomMeshPart("BossCrownRing", head, sharedAltarHaloRingMesh, new Vector3(0f, 0.62f, 0f), new Vector3(0.38f, 0.38f, 0.38f), Vector3.zero, glowMat);
            }

            // Arms (Shoulder Pauldron -> UpperArm -> Forearm -> Hand/Weapon)
            float shX = chestW * 0.5f + 0.11f;
            Transform BuildArm(string side, float xOff)
            {
                var arm = new GameObject($"Arm{side}").transform;
                arm.SetParent(torso, false);
                arm.localPosition = new Vector3(xOff, 0.56f, 0f);
                CreateEnemyPart(PrimitiveType.Sphere, "Pauldron", arm, Vector3.zero, isGuardian ? new Vector3(0.34f, 0.30f, 0.34f) : new Vector3(0.24f * widthMult, 0.22f, 0.24f), Vector3.zero, armorMat);
                CreateEnemyPart(PrimitiveType.Capsule, "UpperArm", arm, new Vector3(0f, -0.19f, 0f), new Vector3(0.16f * legThick, 0.19f, 0.16f * legThick), Vector3.zero, skinMat);

                var forearm = new GameObject($"Forearm{side}").transform;
                forearm.SetParent(arm, false);
                forearm.localPosition = new Vector3(0f, -0.36f, 0f);
                CreateEnemyPart(PrimitiveType.Capsule, "ForearmMesh", forearm, new Vector3(0f, -0.17f, 0f), new Vector3(0.14f * legThick, 0.18f, 0.14f * legThick), Vector3.zero, armorMat);
                CreateEnemyPart(PrimitiveType.Sphere, "Gauntlet", forearm, new Vector3(0f, -0.35f, 0f), new Vector3(0.16f, 0.16f, 0.16f), Vector3.zero, armorMat);
                return arm;
            }

            Transform armL = BuildArm("L", -shX);
            Transform armR = BuildArm("R", shX);
            Transform forearmL = armL.Find("ForearmL");
            Transform forearmR = armR.Find("ForearmR");

            // Biome-unique Weapons & Accents!
            Transform floatingAccent = null;
            if (isRanged)
            {
                CreateEnemyPart(PrimitiveType.Cylinder, "StaffShaft", forearmR, new Vector3(0f, -0.32f, 0.42f), new Vector3(0.06f, 0.78f, 0.06f), new Vector3(72f, 0f, 0f), accentTrim);
                var orb = CreateCustomMeshPart("StaffOrb", forearmR, sharedAltarCrystalMesh, new Vector3(0f, -0.05f, 1.18f), new Vector3(0.36f, 0.36f, 0.36f), Vector3.zero, glowMat);
                floatingAccent = orb.transform;
            }
            else
            {
                float wScale = isGuardian ? 1.28f : 1.0f;
                switch (tribe)
                {
                    case 0: // Heavy Forest War-Club
                        CreateEnemyPart(PrimitiveType.Cylinder, "ClubHandle", forearmR, new Vector3(0f, -0.32f, 0.42f * wScale), new Vector3(0.07f, 0.56f * wScale, 0.07f), new Vector3(85f, 0f, 0f), armorMat);
                        CreateEnemyPart(PrimitiveType.Sphere, "ClubHead", forearmR, new Vector3(0f, -0.30f, 0.88f * wScale), new Vector3(0.28f * wScale, 0.28f * wScale, 0.34f * wScale), Vector3.zero, skinMat);
                        break;
                    case 1: // Curved Katana Blade
                        CreateEnemyPart(PrimitiveType.Cylinder, "KatanaHilt", forearmR, new Vector3(0f, -0.34f, 0.14f), new Vector3(0.05f, 0.22f, 0.05f), new Vector3(85f, 0f, 0f), accentTrim);
                        CreateEnemyPart(PrimitiveType.Cube, "KatanaBlade", forearmR, new Vector3(0f, -0.32f, 0.68f * wScale), new Vector3(0.04f, 0.10f, 0.92f * wScale), Vector3.zero, glowMat);
                        break;
                    case 2: // Faceted Crystal Spear
                        CreateEnemyPart(PrimitiveType.Cylinder, "SpearShaft", forearmR, new Vector3(0f, -0.32f, 0.48f * wScale), new Vector3(0.05f, 0.74f * wScale, 0.05f), new Vector3(85f, 0f, 0f), armorMat);
                        CreateCustomMeshPart("SpearTip", forearmR, sharedAltarCrystalMesh, new Vector3(0f, -0.28f, 1.18f * wScale), new Vector3(0.30f * wScale, 0.52f * wScale, 0.30f * wScale), new Vector3(85f, 0f, 0f), glowMat);
                        break;
                    case 3: // Giant Frost War-Hammer
                        CreateEnemyPart(PrimitiveType.Cylinder, "HammerHaft", forearmR, new Vector3(0f, -0.32f, 0.46f * wScale), new Vector3(0.07f, 0.62f * wScale, 0.07f), new Vector3(85f, 0f, 0f), accentTrim);
                        CreateEnemyPart(PrimitiveType.Cube, "HammerHead", forearmR, new Vector3(0f, -0.28f, 0.98f * wScale), new Vector3(0.46f * wScale, 0.32f * wScale, 0.32f * wScale), Vector3.zero, armorMat);
                        break;
                    case 4: // Barbed Bone Scythe
                        CreateEnemyPart(PrimitiveType.Cylinder, "ScytheHaft", forearmR, new Vector3(0f, -0.32f, 0.50f * wScale), new Vector3(0.055f, 0.72f * wScale, 0.055f), new Vector3(85f, 0f, 0f), armorMat);
                        CreateEnemyPart(PrimitiveType.Cube, "ScytheBlade", forearmR, new Vector3(-0.26f * wScale, -0.26f, 1.06f * wScale), new Vector3(0.54f * wScale, 0.08f, 0.16f), new Vector3(0f, 22f, 0f), glowMat);
                        break;
                    case 5: // Golden Khopesh Sickle-Sword
                        CreateEnemyPart(PrimitiveType.Cylinder, "KhopeshHilt", forearmR, new Vector3(0f, -0.34f, 0.14f), new Vector3(0.055f, 0.22f, 0.055f), new Vector3(85f, 0f, 0f), accentTrim);
                        CreateEnemyPart(PrimitiveType.Cube, "KhopeshBase", forearmR, new Vector3(0f, -0.32f, 0.48f * wScale), new Vector3(0.05f, 0.14f, 0.46f * wScale), Vector3.zero, accentTrim);
                        CreateEnemyPart(PrimitiveType.Cube, "KhopeshHook", forearmR, new Vector3(0f, -0.24f, 0.80f * wScale), new Vector3(0.05f, 0.16f, 0.38f * wScale), new Vector3(-28f, 0f, 0f), glowMat);
                        break;
                    case 6: // Flaming Obsidian Greatsword
                        CreateEnemyPart(PrimitiveType.Cylinder, "FireHilt", forearmR, new Vector3(0f, -0.34f, 0.16f), new Vector3(0.06f, 0.26f, 0.06f), new Vector3(85f, 0f, 0f), armorMat);
                        CreateEnemyPart(PrimitiveType.Cube, "FireGuard", forearmR, new Vector3(0f, -0.34f, 0.30f), new Vector3(0.36f, 0.08f, 0.08f), Vector3.zero, accentTrim);
                        CreateEnemyPart(PrimitiveType.Cube, "FireBlade", forearmR, new Vector3(0f, -0.32f, 0.78f * wScale), new Vector3(0.06f, 0.20f, 0.94f * wScale), Vector3.zero, glowMat);
                        break;
                    case 8: // Thick Segmented Emerald Bamboo Bo Staff with Golden End-Caps!
                        CreateEnemyPart(PrimitiveType.Cylinder, "BambooBoStaff", forearmR, new Vector3(0f, -0.32f, 0.32f * wScale), new Vector3(0.085f, 0.96f * wScale, 0.085f), new Vector3(85f, 0f, 0f), glowMat);
                        CreateEnemyPart(PrimitiveType.Cylinder, "StaffCapFront", forearmR, new Vector3(0f, -0.26f, 1.26f * wScale), new Vector3(0.105f, 0.08f, 0.105f), new Vector3(85f, 0f, 0f), accentTrim);
                        CreateEnemyPart(PrimitiveType.Cylinder, "StaffCapBack", forearmR, new Vector3(0f, -0.38f, -0.62f * wScale), new Vector3(0.105f, 0.08f, 0.105f), new Vector3(85f, 0f, 0f), accentTrim);
                        break;
                    case 9: // Steampunk Brass Cog-Wrench Hammer!
                        CreateEnemyPart(PrimitiveType.Cylinder, "WrenchShaft", forearmR, new Vector3(0f, -0.32f, 0.48f * wScale), new Vector3(0.07f, 0.66f * wScale, 0.07f), new Vector3(85f, 0f, 0f), armorMat);
                        CreateEnemyPart(PrimitiveType.Cylinder, "CogMaceHead", forearmR, new Vector3(0f, -0.28f, 1.05f * wScale), new Vector3(0.42f * wScale, 0.12f, 0.42f * wScale), new Vector3(0f, 0f, 90f), accentTrim);
                        CreateEnemyPart(PrimitiveType.Sphere, "MaceCoreGlow", forearmR, new Vector3(0f, -0.28f, 1.05f * wScale), new Vector3(0.22f * wScale, 0.22f * wScale, 0.22f * wScale), Vector3.zero, glowMat);
                        break;
                    default: // Three-Pronged Abyssal Trident
                        CreateEnemyPart(PrimitiveType.Cylinder, "TridentShaft", forearmR, new Vector3(0f, -0.32f, 0.50f * wScale), new Vector3(0.05f, 0.76f * wScale, 0.05f), new Vector3(85f, 0f, 0f), accentTrim);
                        CreateEnemyPart(PrimitiveType.Cube, "TridentBar", forearmR, new Vector3(0f, -0.28f, 1.05f * wScale), new Vector3(0.38f * wScale, 0.07f, 0.07f), Vector3.zero, glowMat);
                        CreateEnemyPart(PrimitiveType.Cube, "ProngC", forearmR, new Vector3(0f, -0.28f, 1.24f * wScale), new Vector3(0.06f, 0.06f, 0.38f * wScale), Vector3.zero, glowMat);
                        CreateEnemyPart(PrimitiveType.Cube, "ProngL", forearmR, new Vector3(-0.16f * wScale, -0.28f, 1.20f * wScale), new Vector3(0.05f, 0.05f, 0.28f * wScale), Vector3.zero, glowMat);
                        CreateEnemyPart(PrimitiveType.Cube, "ProngR", forearmR, new Vector3(0.16f * wScale, -0.28f, 1.20f * wScale), new Vector3(0.05f, 0.05f, 0.28f * wScale), Vector3.zero, glowMat);
                        break;
                }

                if (isGuardian)
                {
                    CreateEnemyPart(PrimitiveType.Cylinder, "BossShield", forearmL, new Vector3(-0.10f, -0.26f, 0.08f), new Vector3(0.50f, 0.06f, 0.50f), new Vector3(0f, 0f, 90f), armorMat);
                }
            }

            // Attach procedural skeletal animator
            var anim = visual.gameObject.AddComponent<EnemyProceduralAnimator>();
            anim.Hips = hips;
            anim.Torso = torso;
            anim.Head = head;
            anim.ArmL = armL;
            anim.ForearmL = forearmL;
            anim.ArmR = armR;
            anim.ForearmR = forearmR;
            anim.LegL = legL;
            anim.ShinL = shinL;
            anim.LegR = legR;
            anim.ShinR = shinR;
            anim.FloatingAccent = floatingAccent;
            anim.Configure(caster: isRanged, guardian: isGuardian);

            // Ground telegraph ring shown before strike
            var telegraph = CreatePart(PrimitiveType.Cylinder, "TelegraphRing", go.transform, new Vector3(0f, 0.06f, 0f), new Vector3(1f, 0.05f, 1f), Vector3.zero, GetDangerMaterial());
            telegraph.SetActive(false);

            var enemy = go.AddComponent<EnemyAI>();
            int dropAmt = isGuardian ? (6 + biome.Index) : (2 + biome.Index / 4);
            enemy.ConfigureForBiome(biome.Index, isGuardian, visual, telegraph.transform, biome.StoneId, biome.StoneColor, dropAmt, isRanged: isRanged);
            return enemy;
        }

        private void SpawnHubMasterNpc(MasterNpcSpec master)
        {
            if (hubParcelRoot == null || !spawnedHubMasterIndices.Add(master.MasterIndex)) return;
            EnsureShopMaterials();

            // Place rescued Masters in a tidy northern semicircle on Biome 0, Parcel 0
            float angleDeg = Mathf.Lerp(-68f, 68f, master.MasterIndex / (float)Mathf.Max(1, BiomeStoryData.TotalMasters - 1));
            float rad = angleDeg * Mathf.Deg2Rad;
            float ringRadius = 6.2f;
            float surfaceY = TopHeight * 0.5f;
            Vector3 localPos = new Vector3(Mathf.Sin(rad) * ringRadius, surfaceY, Mathf.Cos(rad) * ringRadius);

            var go = new GameObject($"HubMaster_{master.Name}");
            go.transform.SetParent(hubParcelRoot, false);
            go.transform.localPosition = localPos;

            var col = go.AddComponent<SphereCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 1.0f, 0f);
            col.radius = 2.3f;

            var visual = new GameObject("Visual").transform;
            visual.SetParent(go.transform, false);

            var robeMat = new Material(groundTemplateMat);
            robeMat.SetColor("_BaseColor", master.RobeColor);

            CreatePart(PrimitiveType.Cylinder, "Pedestal", go.transform, new Vector3(0f, 0.06f, 0f), new Vector3(1.4f, 0.06f, 1.4f), Vector3.zero, brassMat);
            CreatePart(PrimitiveType.Capsule, "Body", visual, new Vector3(0f, 0.85f, 0f), new Vector3(0.56f, 0.56f, 0.44f), Vector3.zero, robeMat);
            CreatePart(PrimitiveType.Sphere, "Head", visual, new Vector3(0f, 1.58f, 0f), new Vector3(0.42f, 0.42f, 0.42f), Vector3.zero, npcSkinMat);
            CreatePart(PrimitiveType.Cylinder, "Hat", visual, new Vector3(0f, 1.84f, 0f), new Vector3(0.52f, 0.12f, 0.52f), Vector3.zero, brassMat);

            var labelGo = new GameObject("MasterLabel");
            labelGo.transform.SetParent(go.transform, false);
            labelGo.transform.localPosition = new Vector3(0f, 2.55f, 0f);
            var textMesh = labelGo.AddComponent<TextMesh>();
            textMesh.text = $"{master.Name}\n[{master.BuffLabel}]";
            textMesh.alignment = TextAlignment.Center;
            textMesh.anchor = TextAnchor.MiddleCenter;
            textMesh.fontSize = 32;
            textMesh.characterSize = 0.09f;
            textMesh.color = new Color(0.75f, 0.96f, 1f);

            var npc = go.AddComponent<RescuedMasterNPC>();
            npc.Configure(master, visual, textMesh);
        }

        private void RefreshFrontierFogOfWar(int unlockedOrderIndex)
        {
            if (fogOfWar == null || unlockedOrderIndex < 0 || unlockedOrderIndex >= parcelPlan.Count) return;

            int currentUnlockedBiome = parcelPlan[unlockedOrderIndex].BiomeIndex;
            if (toolUpgrades != null)
            {
                currentUnlockedBiome = Mathf.Max(currentUnlockedBiome, toolUpgrades.HighestUnlockedBiomeIndex);
            }

            const int frontierLookahead = 16;
            int maxIdx = Mathf.Min(parcelPlan.Count - 1, unlockedOrderIndex + frontierLookahead);

            for (int i = unlockedOrderIndex + 1; i <= maxIdx; i++)
            {
                PlannedParcel p = parcelPlan[i];
                // Never show locked parcels (even as transparent ghosts/fog) for biomes that are not unlocked yet
                if (p.BiomeIndex > currentUnlockedBiome) continue;
                if (spawnedByCoord.ContainsKey(p.Coord)) continue;

                Vector3 wPos = AxialToWorld(p.Coord);
                wPos.y = GetParcelElevation(p.BiomeIndex, p.ParcelInBiome) + TopHeight * 0.5f;
                BiomeSpec spec = BiomeCatalog.GetBiome(p.BiomeIndex);
                Vector3[] worldCorners = GetParcelWorldCorners(p.Coord);
                fogOfWar.EnsureFogOnLockedParcel(p.Coord, wPos, spec.GroundColor, worldCorners);
            }
        }

        private Material GetOrCreateBiomeFlowerMaterial(BiomeSpec biome, GroundTextureStyle style)
        {
            if (biomeFlowerMaterials.TryGetValue(biome.Index, out Material existing)) return existing;

            Color accent = style switch
            {
                GroundTextureStyle.GrassEarth => (biome.Index % 3) switch
                {
                    0 => new Color(1.00f, 0.82f, 0.18f), // bright marigold/buttercup
                    1 => new Color(0.98f, 0.36f, 0.58f), // vivid wild rose
                    _ => new Color(0.40f, 0.84f, 1.00f)  // azure blossom
                },
                GroundTextureStyle.SnowFrost => new Color(0.54f, 0.90f, 1.00f),
                GroundTextureStyle.SwampMoss => new Color(0.56f, 1.00f, 0.24f),
                GroundTextureStyle.LavaBasalt => new Color(1.00f, 0.36f, 0.06f),
                GroundTextureStyle.CrystalCosmic => Color.Lerp(biome.FoliageColor, Color.white, 0.30f),
                _ => new Color(0.96f, 0.56f, 0.14f)
            };

            var mat = new Material(foliageTemplateMat);
            mat.SetColor("_BaseColor", accent);
            biomeFlowerMaterials[biome.Index] = mat;
            return mat;
        }

        private void PopulateParcelGroundDetails(
            Transform parent,
            Vector3 worldCentroid,
            Vector3[] worldCorners,
            BiomeSpec biome,
            int parcelIdx,
            (Material ground, Material bark, Material foliage, Material stone) mats,
            List<(Vector3 pos, float clearance)> blockedSpots)
        {
            GroundTextureStyle style = ProceduralGroundTextureFactory.GetStyleForBiome(biome);
            Material accentMat = GetOrCreateBiomeFlowerMaterial(biome, style);

            var detailsRoot = new GameObject("GroundDetails").transform;
            detailsRoot.SetParent(parent, true);
            detailsRoot.position = worldCentroid;

            int seed = (biome.Index + 1) * 911 + parcelIdx * 131 + worldSeed;
            var rng = new System.Random(seed);
            float surfaceY = worldCentroid.y + TopHeight * 0.5f;
            bool isHub = (biome.Index == 0 && parcelIdx == 0);

            // 1. Spawn custom Blender low-poly biome props (7 decor + 3 breakable bonus props per parcel)
            SpawnBiomeBlenderProps(detailsRoot, worldCentroid, worldCorners, biome, surfaceY, isHub, rng, blockedSpots);

            // 2. Lightweight ground grass/pebble accents for cohesive ground coverage
            const int detailCount = 14;
            for (int i = 0; i < detailCount; i++)
            {
                Vector3 candidate = Vector3.zero;
                bool placed = false;
                for (int attempt = 0; attempt < 10; attempt++)
                {
                    float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                    float radius = Mathf.Sqrt((float)rng.NextDouble()) * (HexRadius * 0.78f);
                    float cx = worldCentroid.x + Mathf.Cos(angle) * radius;
                    float cz = worldCentroid.z + Mathf.Sin(angle) * radius;
                    candidate = new Vector3(
                        cx,
                        surfaceY + SampleTerrainReliefOffset(cx, cz, worldCorners, worldCentroid, isHub) - 0.03f,
                        cz);

                    if (ComputeMinEdgeDistance(candidate, worldCorners) < 1.15f) continue;

                    bool overlapsStructure = false;
                    for (int b = 0; b < blockedSpots.Count; b++)
                    {
                        Vector3 d = candidate - blockedSpots[b].pos;
                        d.y = 0f;
                        if (d.magnitude < Mathf.Min(1.35f, blockedSpots[b].clearance * 0.65f))
                        {
                            overlapsStructure = true;
                            break;
                        }
                    }
                    if (!overlapsStructure)
                    {
                        placed = true;
                        break;
                    }
                }
                if (!placed) continue;

                float yaw = (float)rng.NextDouble() * 360f;
                int kind = rng.Next(0, 10);

                var prop = new GameObject($"Detail_{i}").transform;
                prop.SetParent(detailsRoot, true);
                prop.position = candidate;
                prop.rotation = Quaternion.Euler(0f, yaw, 0f);

                if (kind <= 3)
                {
                    // Multi-blade grass/scrub tuft (or frost/crystal shard in icy/cosmic biomes)
                    float s = 0.75f + (float)rng.NextDouble() * 0.55f;
                    Material tuftMat = (style == GroundTextureStyle.CrystalCosmic || style == GroundTextureStyle.SnowFrost)
                        ? accentMat
                        : mats.foliage;
                    for (int b = 0; b < 3; b++)
                    {
                        float bYaw = b * 115f + (float)rng.NextDouble() * 25f;
                        float tilt = 16f + (float)rng.NextDouble() * 14f;
                        CreatePart(
                            PrimitiveType.Cube,
                            $"Blade_{b}",
                            prop,
                            new Vector3(Mathf.Cos(bYaw * Mathf.Deg2Rad) * 0.08f, 0.16f * s, Mathf.Sin(bYaw * Mathf.Deg2Rad) * 0.08f),
                            new Vector3(0.08f * s, 0.34f * s, 0.05f * s),
                            new Vector3(tilt, bYaw, 0f),
                            tuftMat);
                    }
                }
                else if (kind <= 5)
                {
                    // Small pebble cluster (flat natural stepping stones / rocks)
                    float s = 0.65f + (float)rng.NextDouble() * 0.65f;
                    CreatePart(PrimitiveType.Sphere, "PebbleA", prop, new Vector3(0f, 0.06f * s, 0f), new Vector3(0.38f * s, 0.16f * s, 0.30f * s), new Vector3(4f, 15f, -5f), mats.stone);
                    CreatePart(PrimitiveType.Sphere, "PebbleB", prop, new Vector3(0.22f * s, 0.045f * s, 0.14f * s), new Vector3(0.22f * s, 0.12f * s, 0.20f * s), new Vector3(-6f, 65f, 8f), mats.stone);
                }
                else if (kind <= 7)
                {
                    // Wildflowers / mini-mushrooms / glowing embers depending on biome
                    float s = 0.75f + (float)rng.NextDouble() * 0.45f;
                    if (style == GroundTextureStyle.SwampMoss)
                    {
                        CreatePart(PrimitiveType.Cylinder, "Stem", prop, new Vector3(0f, 0.11f * s, 0f), new Vector3(0.08f * s, 0.11f * s, 0.08f * s), Vector3.zero, mats.stone);
                        CreatePart(PrimitiveType.Sphere, "Cap", prop, new Vector3(0f, 0.22f * s, 0f), new Vector3(0.26f * s, 0.12f * s, 0.26f * s), Vector3.zero, accentMat);
                    }
                    else if (style == GroundTextureStyle.LavaBasalt)
                    {
                        CreatePart(PrimitiveType.Sphere, "EmberRock", prop, new Vector3(0f, 0.08f * s, 0f), new Vector3(0.32f * s, 0.18f * s, 0.28f * s), Vector3.zero, accentMat);
                    }
                    else
                    {
                        CreatePart(PrimitiveType.Sphere, "BushBase", prop, new Vector3(0f, 0.10f * s, 0f), new Vector3(0.36f * s, 0.20f * s, 0.34f * s), Vector3.zero, mats.foliage);
                        CreatePart(PrimitiveType.Sphere, "BloomA", prop, new Vector3(0.08f * s, 0.20f * s, 0.06f * s), new Vector3(0.11f * s, 0.09f * s, 0.11f * s), Vector3.zero, accentMat);
                        CreatePart(PrimitiveType.Sphere, "BloomB", prop, new Vector3(-0.09f * s, 0.18f * s, -0.05f * s), new Vector3(0.10f * s, 0.08f * s, 0.10f * s), Vector3.zero, accentMat);
                    }
                }
                else
                {
                    // Biome-themed signature ground objects (stumps, crystals, cacti, mushrooms, obsidian spires, ice clusters)
                    float s = 0.80f + (float)rng.NextDouble() * 0.50f;
                    if (style == GroundTextureStyle.CrystalCosmic)
                    {
                        // Angled sapphire/crystal spire cluster matching Biome 4 & crystal biomes
                        CreatePart(PrimitiveType.Cube, "CrystalMain", prop, new Vector3(0f, 0.28f * s, 0f), new Vector3(0.16f * s, 0.56f * s, 0.16f * s), new Vector3(12f, 20f, -8f), accentMat);
                        CreatePart(PrimitiveType.Cube, "CrystalSideA", prop, new Vector3(0.14f * s, 0.18f * s, 0.08f * s), new Vector3(0.11f * s, 0.36f * s, 0.11f * s), new Vector3(24f, 65f, 18f), mats.stone);
                        CreatePart(PrimitiveType.Cube, "CrystalSideB", prop, new Vector3(-0.12f * s, 0.15f * s, -0.07f * s), new Vector3(0.10f * s, 0.30f * s, 0.10f * s), new Vector3(-18f, 110f, -22f), accentMat);
                    }
                    else if (style == GroundTextureStyle.SnowFrost)
                    {
                        // Frosted ice spike & snow mound
                        CreatePart(PrimitiveType.Sphere, "SnowMound", prop, new Vector3(0f, 0.09f * s, 0f), new Vector3(0.55f * s, 0.20f * s, 0.48f * s), Vector3.zero, mats.ground);
                        CreatePart(PrimitiveType.Cube, "IceSpike", prop, new Vector3(0.06f * s, 0.24f * s, 0f), new Vector3(0.14f * s, 0.44f * s, 0.14f * s), new Vector3(14f, 35f, -10f), accentMat);
                    }
                    else if (style == GroundTextureStyle.SwampMoss)
                    {
                        // Triple glowing swamp mushroom cluster
                        CreatePart(PrimitiveType.Cylinder, "MushStemA", prop, new Vector3(0f, 0.15f * s, 0f), new Vector3(0.08f * s, 0.15f * s, 0.08f * s), Vector3.zero, mats.stone);
                        CreatePart(PrimitiveType.Sphere, "MushCapA", prop, new Vector3(0f, 0.30f * s, 0f), new Vector3(0.32f * s, 0.14f * s, 0.32f * s), Vector3.zero, accentMat);
                        CreatePart(PrimitiveType.Cylinder, "MushStemB", prop, new Vector3(0.18f * s, 0.09f * s, 0.10f * s), new Vector3(0.05f * s, 0.09f * s, 0.05f * s), Vector3.zero, mats.stone);
                        CreatePart(PrimitiveType.Sphere, "MushCapB", prop, new Vector3(0.18f * s, 0.19f * s, 0.10f * s), new Vector3(0.20f * s, 0.09f * s, 0.20f * s), Vector3.zero, mats.foliage);
                    }
                    else if (style == GroundTextureStyle.LavaBasalt)
                    {
                        // Jagged obsidian shard + molten glow vent
                        CreatePart(PrimitiveType.Cube, "ObsidianSpire", prop, new Vector3(0f, 0.26f * s, 0f), new Vector3(0.22f * s, 0.52f * s, 0.18f * s), new Vector3(16f, 25f, -12f), cliffMat);
                        CreatePart(PrimitiveType.Sphere, "LavaVent", prop, new Vector3(0.14f * s, 0.06f * s, 0.10f * s), new Vector3(0.26f * s, 0.12f * s, 0.26f * s), Vector3.zero, accentMat);
                    }
                    else if (style == GroundTextureStyle.SandStone)
                    {
                        // Stylized desert cactus / dry mesa shrub + flat stone
                        CreatePart(PrimitiveType.Capsule, "CactusMain", prop, new Vector3(0f, 0.28f * s, 0f), new Vector3(0.14f * s, 0.28f * s, 0.14f * s), Vector3.zero, mats.foliage);
                        CreatePart(PrimitiveType.Capsule, "CactusArm", prop, new Vector3(0.12f * s, 0.32f * s, 0f), new Vector3(0.09f * s, 0.14f * s, 0.09f * s), new Vector3(0f, 0f, -45f), mats.foliage);
                        CreatePart(PrimitiveType.Sphere, "DesertStone", prop, new Vector3(-0.18f * s, 0.07f * s, 0.10f * s), new Vector3(0.28f * s, 0.14f * s, 0.24f * s), Vector3.zero, mats.stone);
                    }
                    else
                    {
                        // GrassEarth: Mossy tree stump + fallen log
                        CreatePart(PrimitiveType.Cylinder, "TreeStump", prop, new Vector3(0f, 0.14f * s, 0f), new Vector3(0.32f * s, 0.14f * s, 0.32f * s), Vector3.zero, mats.bark);
                        CreatePart(PrimitiveType.Sphere, "StumpMoss", prop, new Vector3(0.10f * s, 0.24f * s, 0.06f * s), new Vector3(0.18f * s, 0.08f * s, 0.16f * s), Vector3.zero, mats.foliage);
                        CreatePart(PrimitiveType.Cylinder, "TwigMain", prop, new Vector3(-0.24f * s, 0.04f, 0.14f * s), new Vector3(0.06f * s, 0.28f * s, 0.06f * s), new Vector3(90f, 22f, 0f), mats.bark);
                    }
                }
            }
        }

        private GameObject LoadBiomePropPrefab(string propName)
        {
            if (biomePropPrefabCache.TryGetValue(propName, out GameObject cached)) return cached;
            GameObject loaded = UnityEngine.Resources.Load<GameObject>($"BiomeProps/{propName}");
            biomePropPrefabCache[propName] = loaded;
            return loaded;
        }

        private Material GetBiomePropsAtlasMaterial()
        {
            if (biomePropsAtlasMat != null) return biomePropsAtlasMat;
            biomePropsAtlasMat = UnityEngine.Resources.Load<Material>("BiomeProps/Mat_BiomeProps_Atlas");
            if (biomePropsAtlasMat != null)
            {
                biomePropsAtlasMat.enableInstancing = true;
            }
            return biomePropsAtlasMat;
        }

        private static (string[] decor, string breakable, Color accent, bool bobBreakable) GetBiomePropSet(int biomeIndex)
        {
            int theme = Mathf.Abs(biomeIndex) % 10;
            return theme switch
            {
                0 => (new[] { "Prop_Meadow_Stump", "Prop_Meadow_Fence", "Prop_Meadow_Flowers" }, "Break_Meadow_GoldMushroom", new Color(1.00f, 0.82f, 0.16f), false),
                1 => (new[] { "Prop_Autumn_LeafPile", "Prop_Autumn_Lantern" }, "Break_Autumn_Pumpkin", new Color(0.96f, 0.56f, 0.12f), false),
                2 => (new[] { "Prop_Blossom_Bush", "Prop_Blossom_Pagoda" }, "Break_Blossom_Bud", new Color(0.98f, 0.44f, 0.68f), false),
                3 => (new[] { "Prop_Crystal_Cluster", "Prop_Crystal_Runestone" }, "Break_Crystal_Shard", new Color(0.28f, 0.82f, 1.00f), true),
                4 => (new[] { "Prop_Frost_IceSpikes", "Prop_Frost_SnowLantern" }, "Break_Frost_IceCrystal", new Color(0.68f, 0.94f, 1.00f), true),
                5 => (new[] { "Prop_Swamp_GiantMushroom", "Prop_Swamp_DeadLog" }, "Break_Swamp_GlowShroom", new Color(0.54f, 1.00f, 0.24f), true),
                6 => (new[] { "Prop_Candy_Cane", "Prop_Candy_Lollipop" }, "Break_Candy_Macaron", new Color(1.00f, 0.34f, 0.66f), false),
                7 => (new[] { "Prop_Desert_Cactus", "Prop_Desert_RockArch" }, "Break_Desert_Pot", new Color(0.92f, 0.68f, 0.34f), false),
                8 => (new[] { "Prop_Acid_Spike", "Prop_Acid_Pool" }, "Break_Acid_Crystal", new Color(0.48f, 1.00f, 0.20f), true),
                _ => (new[] { "Prop_Lava_Pillar", "Prop_Lava_Vent" }, "Break_Lava_Ember", new Color(1.00f, 0.40f, 0.08f), true)
            };
        }

        private void SpawnBiomeBlenderProps(
            Transform parent,
            Vector3 worldCentroid,
            Vector3[] worldCorners,
            BiomeSpec biome,
            float surfaceY,
            bool isHub,
            System.Random rng,
            List<(Vector3 pos, float clearance)> blockedSpots)
        {
            var (decorNames, breakableName, accentColor, bobBreakable) = GetBiomePropSet(biome.Index);
            Material atlasMat = GetBiomePropsAtlasMaterial();

            bool TryPickPropSpot(float minClearance, out Vector3 pos)
            {
                pos = Vector3.zero;
                for (int attempt = 0; attempt < 14; attempt++)
                {
                    float angle = (float)rng.NextDouble() * Mathf.PI * 2f;
                    float radius = Mathf.Sqrt((float)rng.NextDouble()) * (HexRadius * 0.76f);
                    float cx = worldCentroid.x + Mathf.Cos(angle) * radius;
                    float cz = worldCentroid.z + Mathf.Sin(angle) * radius;
                    Vector3 cand = new Vector3(cx, surfaceY, cz);

                    if (ComputeMinEdgeDistance(cand, worldCorners) < 1.35f) continue;

                    bool blocked = false;
                    for (int b = 0; b < blockedSpots.Count; b++)
                    {
                        Vector3 d = cand - blockedSpots[b].pos;
                        d.y = 0f;
                        if (d.magnitude < Mathf.Max(minClearance, blockedSpots[b].clearance * 0.75f))
                        {
                            blocked = true;
                            break;
                        }
                    }
                    if (!blocked)
                    {
                        cand.y = surfaceY + SampleTerrainReliefOffset(cx, cz, worldCorners, worldCentroid, isHub) - 0.04f;
                        pos = cand;
                        return true;
                    }
                }
                return false;
            }

            // 7 non-blocking biome-specific decorative props per parcel
            const int decorCount = 7;
            for (int i = 0; i < decorCount; i++)
            {
                string propName = decorNames[i % decorNames.Length];
                GameObject prefab = LoadBiomePropPrefab(propName);
                if (prefab == null) continue;
                if (!TryPickPropSpot(1.35f, out Vector3 pos)) continue;

                blockedSpots.Add((pos, 1.15f));
                GameObject inst = Instantiate(prefab, pos, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), parent);
                inst.name = $"{propName}_{i}";
                float s = 0.95f + (float)rng.NextDouble() * 0.40f;
                inst.transform.localScale = Vector3.one * s;

                foreach (var col in inst.GetComponentsInChildren<Collider>(true)) Destroy(col);
                if (atlasMat != null)
                {
                    foreach (var mr in inst.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        mr.sharedMaterial = atlasMat;
                    }
                }
            }

            // 3 single-hit breakable bonus props per parcel
            GameObject breakPrefab = LoadBiomePropPrefab(breakableName);
            if (breakPrefab != null)
            {
                const int breakCount = 3;
                for (int i = 0; i < breakCount; i++)
                {
                    if (!TryPickPropSpot(1.45f, out Vector3 pos)) continue;
                    blockedSpots.Add((pos, 1.25f));

                    var rootGo = new GameObject($"{breakableName}_{i}");
                    rootGo.transform.SetParent(parent, true);
                    rootGo.transform.position = pos;

                    GameObject visual = Instantiate(breakPrefab, rootGo.transform);
                    visual.name = "Visual";
                    visual.transform.localPosition = Vector3.zero;
                    visual.transform.localRotation = Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                    float s = 1.05f + (float)rng.NextDouble() * 0.25f;
                    visual.transform.localScale = Vector3.one * s;

                    foreach (var col in visual.GetComponentsInChildren<Collider>(true)) Destroy(col);
                    if (atlasMat != null)
                    {
                        foreach (var mr in visual.GetComponentsInChildren<MeshRenderer>(true))
                        {
                            mr.sharedMaterial = atlasMat;
                        }
                    }

                    var breakable = rootGo.AddComponent<BreakableBiomeProp>();
                    breakable.Configure(visual.transform, biome, accentColor, bobBreakable, 50f);
                }
            }
        }

        private static string GetBridgePrefabNameForBiome(int biomeIndex, out Color glowCol, out Color biomeTint)
        {
            biomeTint = Color.white;
            switch (biomeIndex)
            {
                case 0:  // Biome 1: Forest Vine & Wildflower Log Bridge
                case 10: // Biome 11: Nordic Pine Forest
                case 12: // Biome 13: Lavender Meadow
                    glowCol = new Color(1.00f, 0.84f, 0.42f);
                    return "Bridge_01_ForestVine";
                case 1:  // Biome 2: Autumn Maple
                case 2:  // Biome 3: Sakura Blossom Japanese Taiko-bashi
                    glowCol = new Color(1.00f, 0.84f, 0.50f);
                    return "Bridge_02_SakuraJapanese";
                case 3:  // Biome 4: Floating Amethyst Crystal Cluster Bridge
                    glowCol = new Color(0.82f, 0.50f, 1.00f);
                    return "Bridge_03_CrystalFloat";
                case 4:  // Biome 5: Frozen Glacier Icicle Bridge
                    glowCol = new Color(0.38f, 0.92f, 1.00f);
                    return "Bridge_04_FrozenIce";
                case 5:  // Biome 6: Misty Mossy Swamp Mushroom Bridge
                    glowCol = new Color(0.76f, 1.00f, 0.34f);
                    return "Bridge_05_SwampMushroom";
                case 6:  // Biome 7: Candy Wafer & Lollipop Bridge
                    glowCol = new Color(1.00f, 0.86f, 0.38f);
                    return "Bridge_06_CandyWafer";
                case 7:  // Biome 8: Desert Pharaoh Torch & Gold Bridge
                    glowCol = new Color(1.00f, 0.62f, 0.14f);
                    return "Bridge_07_DesertPharaoh";
                case 8:  // Biome 9: Acid Valley Ribcage Bone Bridge
                    glowCol = new Color(0.54f, 1.00f, 0.16f);
                    return "Bridge_08_AcidBone";
                case 9:  // Biome 10: Lava Obsidian & Forged Iron Chain Bridge
                    glowCol = new Color(1.00f, 0.42f, 0.08f);
                    return "Bridge_09_LavaObsidian";
                case 11: // Biome 12: Coral Reef & Sea-Pearl Bridge
                    glowCol = new Color(0.36f, 0.98f, 0.90f);
                    return "Bridge_10_CoralReef";
                default:
                    glowCol = Color.HSVToRGB(Mathf.Repeat(biomeIndex * 0.17f, 1f), 0.78f, 1f);
                    return (biomeIndex % 10) switch
                    {
                        0 => "Bridge_01_ForestVine",
                        1 => "Bridge_02_SakuraJapanese",
                        2 => "Bridge_03_CrystalFloat",
                        3 => "Bridge_04_FrozenIce",
                        4 => "Bridge_05_SwampMushroom",
                        5 => "Bridge_06_CandyWafer",
                        6 => "Bridge_07_DesertPharaoh",
                        7 => "Bridge_08_AcidBone",
                        8 => "Bridge_09_LavaObsidian",
                        _ => "Bridge_10_CoralReef"
                    };
            }
        }

        private void SpawnBiomeArchBridge(
            Transform parent,
            Vector3 startEdgeMid,
            Vector3 endEdgeMid,
            Vector3 startEdgeA,
            Vector3 startEdgeB,
            Vector3 endEdgeA,
            Vector3 endEdgeB,
            BiomeSpec targetBiome,
            (Material ground, Material bark, Material foliage, Material stone) mats)
        {
            Vector3 delta = endEdgeMid - startEdgeMid;
            Vector3 horiz = new Vector3(delta.x, 0f, delta.z);
            float horizLen = Mathf.Max(2f, horiz.magnitude);
            float deltaY = delta.y;
            Vector3 forward = horiz / horizLen;
            Vector3 midPos = (startEdgeMid + endEdgeMid) * 0.5f;

            var bridgeRoot = new GameObject($"BiomeArchBridge_B{targetBiome.Index + 1}");
            bridgeRoot.transform.SetParent(parent, true);
            bridgeRoot.transform.position = midPos;
            bridgeRoot.transform.rotation = Quaternion.LookRotation(forward, Vector3.up);

            float bridgeWidth = 5.0f;
            float overlap = 0.65f;
            float totalSpan = horizLen + overlap * 2f;
            float slopeLen = Mathf.Sqrt(totalSpan * totalSpan + deltaY * deltaY);
            float pitchDeg = -Mathf.Atan2(deltaY, totalSpan) * Mathf.Rad2Deg;

            const float deckTopY = 0.055f;
            var deckPivot = new GameObject("BridgeDeckPivot").transform;
            deckPivot.SetParent(bridgeRoot.transform, false);
            deckPivot.localRotation = Quaternion.Euler(pitchDeg, 0f, 0f);

            // 1. Smooth Invisible Walkable Deck Collider + Side Safety Barriers (zero snagging!)
            var colGo = new GameObject("BridgeWalkCollider");
            colGo.transform.SetParent(deckPivot, false);
            colGo.transform.localPosition = new Vector3(0f, deckTopY - 0.12f, 0f);
            var walkCol = colGo.AddComponent<BoxCollider>();
            walkCol.size = new Vector3(bridgeWidth, 0.34f, slopeLen + 0.9f);

            float railX = bridgeWidth * 0.5f + 0.08f;
            for (int side = -1; side <= 1; side += 2)
            {
                var guardGo = new GameObject($"BridgeSafetyBarrier_{side}");
                guardGo.transform.SetParent(deckPivot, false);
                guardGo.transform.localPosition = new Vector3(side * railX, 1.8f, 0f);
                var guardCol = guardGo.AddComponent<BoxCollider>();
                guardCol.size = new Vector3(0.36f, 4.5f, slopeLen + 0.5f);
            }

            // 2. Load Sculpted Blender FBX Bridge Model (canonical 5m wide x 10m long along local Z)
            string prefabName = GetBridgePrefabNameForBiome(targetBiome.Index, out Color glowCol, out Color biomeTint);
            var bridgePrefab = UnityEngine.Resources.Load<GameObject>(prefabName);
            Material lanternMat = null;

            if (bridgePrefab != null)
            {
                var inst = Instantiate(bridgePrefab, deckPivot);
                inst.name = prefabName;
                inst.transform.localPosition = new Vector3(0f, deckTopY, 0f);
                inst.transform.localRotation = Quaternion.identity;
                inst.transform.localScale = new Vector3(bridgeWidth / 5.0f, 1.0f, slopeLen / 10.0f);

                // Remove any auto-generated mesh colliders (we use our smooth BoxCollider) and wire night lantern material
                foreach (var c in inst.GetComponentsInChildren<Collider>(true))
                    Destroy(c);

                foreach (var mr in inst.GetComponentsInChildren<MeshRenderer>(true))
                {
                    var matsArr = mr.materials; // creates clean per-bridge instances so night lantern & biome tint don't collide
                    for (int i = 0; i < matsArr.Length; i++)
                    {
                        var m = matsArr[i];
                        if (m == null) continue;
                        if (m.name.Contains("Lantern_Glass"))
                        {
                            if (m.HasProperty("_EmissionColor")) m.EnableKeyword("_EMISSION");
                            lanternMat = m;
                        }
                        else if (biomeTint != Color.white && m.HasProperty("_BaseColor"))
                        {
                            m.SetColor("_BaseColor", m.GetColor("_BaseColor") * biomeTint);
                        }
                    }
                    mr.materials = matsArr;
                }
            }

            // 3. Warm bridge point light managed by BridgeNightLantern (OFF during day, softly lit at night!)
            var bridgeLightGo = new GameObject("BridgeWarmLight");
            bridgeLightGo.transform.SetParent(bridgeRoot.transform, false);
            bridgeLightGo.transform.localPosition = new Vector3(0f, 2.2f, 0f);
            var bridgeLight = bridgeLightGo.AddComponent<Light>();
            bridgeLight.type = LightType.Point;
            bridgeLight.range = Mathf.Max(14f, horizLen + 5f);
            bridgeLight.shadows = LightShadows.None;

            var nightCtrl = bridgeRoot.AddComponent<BridgeNightLantern>();
            nightCtrl.Configure(lanternMat, bridgeLight, glowCol, maxIntensity: 3.4f);

            // Exact hex-edge side barriers sealing [cornerA .. bridgeEdge] and [bridgeEdge .. cornerB] on BOTH parcels!
            SpawnHexEdgeGapBarriers(bridgeRoot.transform, startEdgeA, startEdgeB, startEdgeMid.y, bridgeWidth * 0.5f, "Start");
            SpawnHexEdgeGapBarriers(bridgeRoot.transform, endEdgeA, endEdgeB, endEdgeMid.y, bridgeWidth * 0.5f, "End");
        }

        private static void SpawnHexEdgeGapBarriers(Transform parent, Vector3 cornerA, Vector3 cornerB, float baseY, float halfOpeningWidth, string label)
        {
            Vector3 a = new Vector3(cornerA.x, baseY, cornerA.z);
            Vector3 b = new Vector3(cornerB.x, baseY, cornerB.z);
            Vector3 edgeVec = b - a;
            float edgeLen = edgeVec.magnitude;
            if (edgeLen <= halfOpeningWidth * 2f + 0.05f) return;

            Vector3 dir = edgeVec / edgeLen;
            float segLen = (edgeLen * 0.5f) - halfOpeningWidth + 0.35f; // tiny 0.35m overlap into pillar/corner so zero seam
            if (segLen <= 0.1f) return;

            Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);

            // Segment 1: cornerA -> bridge left edge
            Vector3 center1 = a + dir * (segLen * 0.5f - 0.15f);
            var bar1 = new GameObject($"BridgeEdgeSeal_{label}_A");
            bar1.transform.SetParent(parent, true);
            bar1.transform.position = center1 + Vector3.up * 1.8f;
            bar1.transform.rotation = rot;
            var col1 = bar1.AddComponent<BoxCollider>();
            col1.size = new Vector3(0.42f, 4.5f, segLen + 0.30f);

            // Segment 2: bridge right edge -> cornerB
            Vector3 center2 = b - dir * (segLen * 0.5f - 0.15f);
            var bar2 = new GameObject($"BridgeEdgeSeal_{label}_B");
            bar2.transform.SetParent(parent, true);
            bar2.transform.position = center2 + Vector3.up * 1.8f;
            bar2.transform.rotation = rot;
            var col2 = bar2.AddComponent<BoxCollider>();
            col2.size = new Vector3(0.42f, 4.5f, segLen + 0.30f);
        }

        private static GameObject CreatePart(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 localScale, Vector3 localEuler, Material mat)
        {
            var part = GameObject.CreatePrimitive(type);
            part.name = name;
            Destroy(part.GetComponent<Collider>());
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localScale = localScale;
            part.transform.localEulerAngles = localEuler;
            part.GetComponent<Renderer>().sharedMaterial = mat;
            return part;
        }
    }
}
