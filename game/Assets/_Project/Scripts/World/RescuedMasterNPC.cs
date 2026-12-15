using LittleStorm.Player;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// A rescued Master NPC stationed on the Central Hub (Biome 0).
    /// Displays their name, passive buff, and story dialogue when the player approaches.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class RescuedMasterNPC : MonoBehaviour
    {
        public static RescuedMasterNPC ActiveNearbyMaster { get; private set; }

        private MasterNpcSpec spec;
        private Transform visualRoot;
        private TextMesh nameLabel;
        private Vector3 baseLocalPos;
        private Transform playerTransform;

        public MasterNpcSpec Spec => spec;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ActiveNearbyMaster = null;
        }

        public void Configure(MasterNpcSpec masterSpec, Transform visual, TextMesh label)
        {
            spec = masterSpec;
            visualRoot = visual;
            nameLabel = label;
            if (visualRoot != null) baseLocalPos = visualRoot.localPosition;
            if (TryGetComponent<Collider>(out var col)) col.isTrigger = true;
        }

        private void Update()
        {
            if (visualRoot != null)
            {
                Vector3 pos = baseLocalPos;
                pos.y += Mathf.Sin(Time.time * 2.4f + spec.MasterIndex) * 0.05f;
                visualRoot.localPosition = pos;

                if (playerTransform != null)
                {
                    Vector3 look = playerTransform.position - transform.position;
                    look.y = 0f;
                    if (look.sqrMagnitude > 0.01f)
                    {
                        visualRoot.rotation = Quaternion.Slerp(
                            visualRoot.rotation,
                            Quaternion.LookRotation(look.normalized, Vector3.up),
                            Time.deltaTime * 6f);
                    }
                }
            }

            if (nameLabel != null && Camera.main != null)
            {
                nameLabel.transform.rotation = Quaternion.LookRotation(
                    nameLabel.transform.position - Camera.main.transform.position);
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (other.TryGetComponent<PlayerController>(out var pc))
            {
                playerTransform = pc.transform;
                ActiveNearbyMaster = this;
            }
        }

        private void OnTriggerExit(Collider other)
        {
            if (playerTransform != null && other.gameObject == playerTransform.gameObject)
            {
                playerTransform = null;
                if (ActiveNearbyMaster == this) ActiveNearbyMaster = null;
            }
        }

        private void OnDestroy()
        {
            if (ActiveNearbyMaster == this) ActiveNearbyMaster = null;
        }
    }
}
