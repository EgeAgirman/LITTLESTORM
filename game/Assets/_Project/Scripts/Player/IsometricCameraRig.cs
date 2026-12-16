using UnityEngine;

namespace LittleStorm.Player
{
    public class IsometricCameraRig : MonoBehaviour
    {
        [Header("Target & Framing")]
        [SerializeField] private Transform target;
        [SerializeField] private Vector3 offset = new Vector3(-9f, 13f, -9f);
        [SerializeField] private Vector3 lookOffset = new Vector3(0f, 0.8f, 0f);
        [SerializeField] private float followSmoothTime = 0.12f;

        [Header("Micro Shake (Anti-Dizziness)")]
        [SerializeField] private float shakeDecay = 8f;
        [SerializeField] private float maxShakeAmplitude = 0.07f;

        private Vector3 followVelocity;
        private float shakeIntensity;
        private Quaternion fixedRotation;

        private void Awake()
        {
            UpdateFixedRotation();
            var occ = GetComponent<CameraOcclusionFadeController>() ?? gameObject.AddComponent<CameraOcclusionFadeController>();
            if (target != null) occ.SetTarget(target);
        }

        private void OnValidate()
        {
            UpdateFixedRotation();
        }

        private void UpdateFixedRotation()
        {
            Vector3 viewDir = lookOffset - offset;
            if (viewDir.sqrMagnitude > 0.001f)
            {
                fixedRotation = Quaternion.LookRotation(viewDir.normalized, Vector3.up);
            }
        }

        public void SetTarget(Transform newTarget)
        {
            target = newTarget;
            if (TryGetComponent<CameraOcclusionFadeController>(out var occ))
            {
                occ.SetTarget(newTarget);
            }
        }

        public void AddShake(float amount)
        {
            shakeIntensity = Mathf.Clamp01(shakeIntensity + amount * 0.35f);
        }

        public void SnapToTarget()
        {
            if (target == null) return;
            followVelocity = Vector3.zero;
            transform.position = target.position + offset;
            transform.rotation = fixedRotation;
        }

        private void LateUpdate()
        {
            if (target == null) return;

            Vector3 desiredPosition = target.position + offset;
            Vector3 smoothedPosition = Vector3.SmoothDamp(transform.position, desiredPosition, ref followVelocity, followSmoothTime);

            if (shakeIntensity > 0.001f)
            {
                // Subtle horizontal-only micro nudge (no vertical/rotational tilt)
                Vector2 rand = Random.insideUnitCircle * (shakeIntensity * maxShakeAmplitude);
                smoothedPosition += new Vector3(rand.x, 0f, rand.y);
                shakeIntensity = Mathf.MoveTowards(shakeIntensity, 0f, shakeDecay * Time.deltaTime);
            }

            transform.position = smoothedPosition;
            transform.rotation = fixedRotation;
        }
    }
}
