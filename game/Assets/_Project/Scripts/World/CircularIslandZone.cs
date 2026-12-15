using System.Collections.Generic;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Attached to each circular island landmass. Maintains invisible ocean barrier colliders
    /// around the island's rim and automatically disables any barrier segment that overlaps
    /// another active neighboring island so merged islands are 100% seamless and walkable.
    /// </summary>
    public class CircularIslandZone : MonoBehaviour
    {
        public static readonly List<CircularIslandZone> ActiveIslands = new();

        [SerializeField] private Vector3 centerOffset;
        [SerializeField, Min(2f)] private float walkRadius = 9.1f;
        [SerializeField] private GameObject[] barrierSegments;

        public Vector3 WorldCenter => transform.position + centerOffset;
        public float WalkRadius => walkRadius;

        public void Configure(Vector3 offset, float radius, GameObject[] segments)
        {
            centerOffset = offset;
            walkRadius = radius;
            barrierSegments = segments;
        }

        private void OnEnable()
        {
            if (!ActiveIslands.Contains(this)) ActiveIslands.Add(this);
            RefreshAllActiveIslands();
        }

        private void OnDisable()
        {
            ActiveIslands.Remove(this);
            RefreshAllActiveIslands();
        }

        public static void RefreshAllActiveIslands()
        {
            for (int i = 0; i < ActiveIslands.Count; i++)
            {
                if (ActiveIslands[i] != null)
                {
                    ActiveIslands[i].RefreshBarriers();
                }
            }
        }

        public void RefreshBarriers()
        {
            if (barrierSegments == null) return;

            for (int i = 0; i < barrierSegments.Length; i++)
            {
                GameObject seg = barrierSegments[i];
                if (seg == null) continue;

                Vector3 segPos = seg.transform.position;
                bool overlapsOtherIsland = false;

                for (int j = 0; j < ActiveIslands.Count; j++)
                {
                    CircularIslandZone other = ActiveIslands[j];
                    if (other == null || other == this) continue;

                    Vector3 delta = segPos - other.WorldCenter;
                    delta.y = 0f;
                    // If this rim barrier lies inside another unlocked island's walkable disc, open the passage!
                    if (delta.magnitude < other.WalkRadius - 0.15f)
                    {
                        overlapsOtherIsland = true;
                        break;
                    }
                }

                seg.SetActive(!overlapsOtherIsland);
            }
        }
    }
}
