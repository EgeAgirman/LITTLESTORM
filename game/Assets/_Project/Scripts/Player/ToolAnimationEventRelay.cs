using UnityEngine;

namespace LittleStorm.Player
{
    /// <summary>
    /// Relays Animation Events (such as OnToolHit) from CharacterVisual's Animator up to PlayerHarvester.
    /// </summary>
    public class ToolAnimationEventRelay : MonoBehaviour
    {
        private PlayerHarvester harvester;

        public void OnToolHit()
        {
            if (harvester == null) harvester = GetComponentInParent<PlayerHarvester>();
            if (harvester != null) harvester.OnToolHit();
        }
    }
}
