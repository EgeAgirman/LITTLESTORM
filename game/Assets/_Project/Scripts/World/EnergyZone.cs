using LittleStorm.Core;
using LittleStorm.Player;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Marks a dark/energy-pressured zone that gently slows movement outside LightTower protection
    /// (health/damage removed as requested).
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class EnergyZone : MonoBehaviour
    {
        [Header("Hazard Effects")]
        [SerializeField, Range(0.55f, 1f)] private float unprotectedSpeedMultiplier = 0.76f;

        private PlayerController playerController;
        private PlayerStats playerStats;

        private void Awake()
        {
            if (TryGetComponent<Collider>(out var col)) col.isTrigger = true;
        }

        private void Update()
        {
            if (playerController == null) return;

            bool isProtected = LightTower.IsPositionProtected(playerController.transform.position);
            if (isProtected)
            {
                playerController.SetExternalSpeedMultiplier(1f);
                return;
            }

            float resistance = playerStats != null ? playerStats.StormResistance : 0f;
            float effectiveSlow = Mathf.Lerp(unprotectedSpeedMultiplier, 1f, resistance);
            playerController.SetExternalSpeedMultiplier(effectiveSlow);
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other.TryGetComponent<PlayerController>(out var controller))
            {
                playerController = controller;
                other.TryGetComponent(out playerStats);
            }
        }

        private void OnTriggerExit(Collider other)
        {
            if (playerController != null && other.gameObject == playerController.gameObject)
            {
                playerController.SetExternalSpeedMultiplier(1f);
                playerController = null;
                playerStats = null;
            }
        }
    }
}
