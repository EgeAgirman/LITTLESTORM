using System.Collections.Generic;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Attached to each tessellated island parcel on the axial hex grid.
    /// Maintains 6 exact invisible edge barrier colliders and automatically disables
    /// any shared edge pair between two unlocked adjacent parcels using exact grid topology.
    /// </summary>
    public class PentagonParcelZone : MonoBehaviour
    {
        public static readonly Vector2Int[] HexDirs =
        {
            new Vector2Int( 0,  1), // Edge 0: NE (30 deg)
            new Vector2Int( 1,  0), // Edge 1: E  (90 deg)
            new Vector2Int( 1, -1), // Edge 2: SE (150 deg)
            new Vector2Int( 0, -1), // Edge 3: SW (210 deg)
            new Vector2Int(-1,  0), // Edge 4: W  (270 deg)
            new Vector2Int(-1,  1), // Edge 5: NW (330 deg)
        };

        public static readonly List<PentagonParcelZone> ActiveParcels = new();
        private static readonly Dictionary<Vector2Int, PentagonParcelZone> ActiveByCoord = new();

        [SerializeField] private Vector2Int gridCoord;
        [SerializeField] private GameObject[] edgeBarriers;
        private readonly HashSet<int> openBridgeEdges = new();

        public Vector2Int GridCoord => gridCoord;

        public void OpenBridgeEdge(int edgeIndex)
        {
            if (edgeIndex < 0 || edgeIndex >= HexDirs.Length) return;
            openBridgeEdges.Add(edgeIndex);
            RefreshEdgeBarriers();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ActiveParcels.Clear();
            ActiveByCoord.Clear();
        }

        public void Configure(Vector2Int coord, GameObject[] barriers)
        {
            if (ActiveByCoord.TryGetValue(gridCoord, out var existing) && existing == this)
            {
                ActiveByCoord.Remove(gridCoord);
            }

            gridCoord = coord;
            edgeBarriers = barriers;

            if (isActiveAndEnabled)
            {
                if (!ActiveParcels.Contains(this)) ActiveParcels.Add(this);
                ActiveByCoord[gridCoord] = this;
                RefreshAllActiveParcels();
            }
        }

        private void OnEnable()
        {
            if (!ActiveParcels.Contains(this)) ActiveParcels.Add(this);
            if (edgeBarriers != null && edgeBarriers.Length > 0)
            {
                ActiveByCoord[gridCoord] = this;
                RefreshAllActiveParcels();
            }
        }

        private void OnDisable()
        {
            ActiveParcels.Remove(this);
            if (ActiveByCoord.TryGetValue(gridCoord, out var existing) && existing == this)
            {
                ActiveByCoord.Remove(gridCoord);
            }
            RefreshAllActiveParcels();
        }

        public static void RefreshAllActiveParcels()
        {
            for (int i = 0; i < ActiveParcels.Count; i++)
            {
                if (ActiveParcels[i] != null)
                {
                    ActiveParcels[i].RefreshEdgeBarriers();
                }
            }
        }

        public void RefreshEdgeBarriers()
        {
            if (edgeBarriers == null) return;

            int count = Mathf.Min(edgeBarriers.Length, HexDirs.Length);
            for (int i = 0; i < count; i++)
            {
                GameObject myBarrier = edgeBarriers[i];
                if (myBarrier == null) continue;

                Vector2Int neighborCoord = gridCoord + HexDirs[i];
                bool hasUnlockedNeighbor = ActiveByCoord.TryGetValue(neighborCoord, out var neighbor) && neighbor != null && neighbor != this;
                bool isOpenBridge = openBridgeEdges.Contains(i);
                myBarrier.SetActive(!hasUnlockedNeighbor && !isOpenBridge);
            }
        }
    }
}
