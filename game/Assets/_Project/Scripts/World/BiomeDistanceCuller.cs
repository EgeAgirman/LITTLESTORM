using System.Collections.Generic;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Disables distant biome prop/resource roots (>70m from player) on a low-frequency timer
    /// to cut draw calls and per-frame component overhead on mobile.
    /// </summary>
    public class BiomeDistanceCuller : MonoBehaviour
    {
        private readonly List<(Transform root, Vector3 center)> entries = new();
        private Transform playerTransform;
        private float cullDistanceSqr = 70f * 70f;
        private float checkTimer;
        private const float CheckInterval = 0.4f;

        public void Configure(Transform player, float cullDistance = 70f)
        {
            playerTransform = player;
            float effectiveDist = Application.isMobilePlatform ? Mathf.Min(cullDistance, 48f) : cullDistance;
            cullDistanceSqr = effectiveDist * effectiveDist;
        }

        public void RegisterParcel(Transform parcelRoot, Vector3 worldCenter)
        {
            if (parcelRoot != null)
                entries.Add((parcelRoot, worldCenter));
        }

        private void Update()
        {
            checkTimer -= Time.deltaTime;
            if (checkTimer > 0f) return;
            checkTimer = CheckInterval;

            if (playerTransform == null)
            {
                var p = GameObject.Find("Player");
                if (p != null) playerTransform = p.transform;
                else return;
            }

            Vector3 pPos = playerTransform.position;
            for (int i = 0; i < entries.Count; i++)
            {
                var (root, center) = entries[i];
                if (root == null) continue;
                float dx = center.x - pPos.x;
                float dz = center.z - pPos.z;
                bool visible = (dx * dx + dz * dz) <= cullDistanceSqr;
                if (root.gameObject.activeSelf != visible)
                    root.gameObject.SetActive(visible);
            }
        }
    }
}
