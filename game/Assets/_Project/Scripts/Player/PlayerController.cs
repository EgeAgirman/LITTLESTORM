using System;
using LittleStorm.Core;
using UnityEngine;

namespace LittleStorm.Player
{
    [RequireComponent(typeof(CharacterController))]
    public class PlayerController : MonoBehaviour, ISaveable
    {
        [Header("References")]
        [SerializeField] private PlayerStats stats;
        [SerializeField] private Transform cameraBasis;

        [Header("Movement & Dash")]
        [SerializeField] private float rotationSpeed = 14f;
        [SerializeField] private float dashSpeed = 16f;
        [SerializeField] private float dashDuration = 0.2f;
        [SerializeField] private float gravity = -24f;

        private CharacterController controller;
        private IPlayerInputSource inputSource;
        private Animator animator;
        private static readonly int SpeedHash = Animator.StringToHash("Speed");
        private static readonly int IsWalkingHash = Animator.StringToHash("IsWalking");
        private static readonly int IsDashingHash = Animator.StringToHash("IsDashing");

        private float verticalVelocity;
        private float dashTimer;
        private float dashCooldownTimer;
        private Vector3 dashDirection;
        private float externalSpeedMultiplier = 1f;
        private float devSpeedMultiplier = 1f;

        public bool IsDashing => dashTimer > 0f;
        public float DevSpeedMultiplier => devSpeedMultiplier;
        public float DashCooldownNormalized => stats != null && stats.DashCooldown > 0f
            ? Mathf.Clamp01(dashCooldownTimer / stats.DashCooldown)
            : 0f;

        public event Action OnDashStarted;

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            if (controller != null)
            {
                controller.slopeLimit = Mathf.Max(controller.slopeLimit, 52f);
                controller.stepOffset = Mathf.Max(controller.stepOffset, 0.45f);
            }
            if (stats == null) TryGetComponent(out stats);
            inputSource = GetComponent<IPlayerInputSource>();
            EnsureCharacterVisual();
            animator = GetComponentInChildren<Animator>();

            if (GetComponent<PlayerUnlockPointerArrow>() == null)
            {
                gameObject.AddComponent<PlayerUnlockPointerArrow>();
            }
            if (GetComponent<PlayerHealth>() == null)
            {
                gameObject.AddComponent<PlayerHealth>();
            }
        }

        private void EnsureCharacterVisual()
        {
            var existing = transform.Find("CharacterVisual");
            if (existing != null)
            {
                if (existing.GetComponent<ToolAnimationEventRelay>() == null)
                    existing.gameObject.AddComponent<ToolAnimationEventRelay>();
                AttachToolPivotToRightHand(existing.gameObject);
                return;
            }

            var charPrefab = UnityEngine.Resources.Load<GameObject>("Player_Character");
            if (charPrefab == null) return;

            foreach (Transform child in transform)
            {
                if (child.name == "ToolPivot" || child.name == "CarryStackAnchor" || child.name.Contains("Tool") || child.name.Contains("Camera"))
                    continue;
                child.gameObject.SetActive(false);
            }

            var inst = Instantiate(charPrefab, transform);
            inst.name = "CharacterVisual";
            inst.transform.localPosition = Vector3.zero;
            inst.transform.localRotation = Quaternion.identity;
            // Native 1.90m Lumberjack V2 rig (scale 1.0, exact match to CharacterController height 1.90m!)
            inst.transform.localScale = Vector3.one;
            if (inst.GetComponent<ToolAnimationEventRelay>() == null)
                inst.AddComponent<ToolAnimationEventRelay>();

            AttachToolPivotToRightHand(inst);
        }

        private void AttachToolPivotToRightHand(GameObject charVisual)
        {
            Transform toolPivot = transform.Find("Visual/ToolPivot") ?? transform.Find("ToolPivot");
            if (toolPivot == null) return;

            Transform socket = null;
            bool isDedicatedSocket = false;

            // 1. Dedicated WeaponSocket_R bone dead-center inside the sculpted gripping fist of Hand.R
            foreach (Transform t in charVisual.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "WeaponSocket_R")
                {
                    socket = t;
                    isDedicatedSocket = true;
                    break;
                }
            }

            if (socket == null)
            {
                foreach (Transform t in charVisual.GetComponentsInChildren<Transform>(true))
                {
                    string n = t.name.ToLowerInvariant();
                    if (n.Contains("righthand") || n.Contains("hand_r") || n.Contains("hand.r") || n == "r_hand")
                    {
                        socket = t;
                        break;
                    }
                }
            }

            if (socket != null)
            {
                toolPivot.SetParent(socket, false);

                // Lumberjack V2 WeaponSocket_R axes:
                //   socket +Y = forward-up along handle shaft (aligns tool +Z shaft)
                //   socket +Z = forward-down strike edge (aligns tool +Y blade)
                //   origin (0,0,0) = exact center of curled fingers & opposable thumb!
                if (isDedicatedSocket)
                {
                    toolPivot.localRotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
                    toolPivot.localPosition = Vector3.zero;
                }
                else
                {
                    toolPivot.localRotation = Quaternion.LookRotation(Vector3.right, Vector3.up);
                    toolPivot.localPosition = new Vector3(0f, 0.08f, 0f);
                }

                const float targetWorldScale = 1.25f;
                Vector3 handLossy = socket.lossyScale;
                float sx = Mathf.Max(0.0001f, Mathf.Abs(handLossy.x));
                float sy = Mathf.Max(0.0001f, Mathf.Abs(handLossy.y));
                float sz = Mathf.Max(0.0001f, Mathf.Abs(handLossy.z));
                toolPivot.localScale = new Vector3(targetWorldScale / sx, targetWorldScale / sy, targetWorldScale / sz);
            }
        }

        private void Update()
        {
            if (!GameplayHUD.IsGameStarted || controller == null || !controller.enabled)
            {
                if (animator != null)
                {
                    animator.SetFloat(SpeedHash, 0f);
                    animator.SetBool(IsWalkingHash, false);
                    animator.SetBool(IsDashingHash, false);
                }
                return;
            }

            if (dashCooldownTimer > 0f)
            {
                dashCooldownTimer -= Time.deltaTime;
            }

            Vector2 rawInput = inputSource != null ? inputSource.MoveAxis : Vector2.zero;
            Vector3 moveDir = GetCameraRelativeDirection(rawInput);

            if (inputSource != null && inputSource.ConsumeDashPressed() && dashCooldownTimer <= 0f && !IsDashing)
            {
                StartDash(moveDir.sqrMagnitude > 0.01f ? moveDir : transform.forward);
            }

            Vector3 horizontalVelocity;
            if (IsDashing)
            {
                dashTimer -= Time.deltaTime;
                horizontalVelocity = dashDirection * dashSpeed;
            }
            else
            {
                float moveSpeed = (stats != null ? stats.MoveSpeed : 6.5f) * externalSpeedMultiplier * devSpeedMultiplier;
                horizontalVelocity = moveDir * moveSpeed;

                if (moveDir.sqrMagnitude > 0.01f)
                {
                    Quaternion targetRot = Quaternion.LookRotation(moveDir, Vector3.up);
                    transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, rotationSpeed * Time.deltaTime);
                }
            }

            if (controller.isGrounded && verticalVelocity < 0f)
            {
                verticalVelocity = -2f;
            }
            else
            {
                verticalVelocity += gravity * Time.deltaTime;
            }

            Vector3 velocity = horizontalVelocity + Vector3.up * verticalVelocity;
            controller.Move(velocity * Time.deltaTime);

            if (animator != null)
            {
                float spd = horizontalVelocity.magnitude;
                animator.SetFloat(SpeedHash, spd);
                animator.SetBool(IsWalkingHash, !IsDashing && spd > 0.15f);
                animator.SetBool(IsDashingHash, IsDashing);
            }
        }

        private void StartDash(Vector3 direction)
        {
            dashDirection = direction.normalized;
            dashTimer = dashDuration;
            dashCooldownTimer = stats != null ? stats.DashCooldown : 1.5f;
            transform.rotation = Quaternion.LookRotation(dashDirection, Vector3.up);
            OnDashStarted?.Invoke();
        }

        private Vector3 GetCameraRelativeDirection(Vector2 input)
        {
            if (input.sqrMagnitude < 0.0001f) return Vector3.zero;

            Transform basis = cameraBasis != null ? cameraBasis : (Camera.main != null ? Camera.main.transform : null);
            if (basis == null)
            {
                return new Vector3(input.x, 0f, input.y).normalized;
            }

            Vector3 forward = basis.forward;
            forward.y = 0f;
            forward.Normalize();

            Vector3 right = basis.right;
            right.y = 0f;
            right.Normalize();

            return (forward * input.y + right * input.x).normalized;
        }

        public void SetExternalSpeedMultiplier(float multiplier)
        {
            externalSpeedMultiplier = Mathf.Clamp(multiplier, 0.35f, 1.5f);
        }

        public void SetDevSpeedMultiplier(float multiplier)
        {
            devSpeedMultiplier = Mathf.Clamp(multiplier, 0.5f, 10f);
        }

        public void TeleportTo(Vector3 position)
        {
            if (controller != null) controller.enabled = false;
            transform.position = position;
            if (controller != null) controller.enabled = true;
            verticalVelocity = 0f;
            dashTimer = 0f;

            var camRig = FindAnyObjectByType<IsometricCameraRig>();
            if (camRig != null) camRig.SnapToTarget();
        }

        public void CaptureState(GameSaveData data)
        {
            if (LittleStorm.World.TownHallPortalTrigger.IsPlayerInsideTownHall) return;

            data.hasPlayerPosition = true;
            data.playerPosition = transform.position;
            data.playerYaw = transform.eulerAngles.y;
        }

        public void RestoreState(GameSaveData data)
        {
            // Spawn position on load is handled by ArchipelagoWorldGenerator (center of highest unlocked biome's lamp parcel)
        }
    }
}
