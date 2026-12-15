using System;
using LittleStorm.Combat;
using LittleStorm.Core;
using LittleStorm.Data;
using LittleStorm.Progression;
using LittleStorm.Resources;
using LittleStorm.World;
using UnityEngine;

namespace LittleStorm.Player
{
    public class PlayerHarvester : MonoBehaviour
    {
        private enum PendingActionKind { None, Enemy, ResourceNode, BreakableProp }

        [Header("References")]
        [SerializeField] private PlayerStats stats;
        [SerializeField] private CarryInventory inventory;
        [SerializeField] private PlayerController controller;
        [SerializeField] private ToolUpgradeSystem toolUpgrades;
        [SerializeField] private IsometricCameraRig cameraRig;
        [SerializeField] private Transform toolPivot;
        [SerializeField] private GameObject axeVisual;
        [SerializeField] private GameObject pickaxeVisual;

        [Header("Action Range & Cadence")]
        [SerializeField] private float actionRadius = 1.75f;
        [SerializeField] private float swingCooldown = 0.44f;
        [SerializeField] private LayerMask targetMask = ~0;

        private readonly Collider[] overlapBuffer = new Collider[32];
        private float swingTimer;
        private float probeTimer;
        private HarvestToolType currentSwingTool = HarvestToolType.Axe;
        private Quaternion toolRestRotation;
        private bool hasRestRotation;

        private Transform characterVisual;
        private Animator characterAnimator;

        // Pending impact synchronized cleanly with the actual strike frame of each animation!
        private PendingActionKind pendingKind;
        private EnemyAI pendingEnemy;
        private ResourceNode pendingNode;
        private BreakableBiomeProp pendingBreakable;
        private HarvestToolType pendingTool;
        private float pendingImpactTimer;
        private float pendingShake;

        private static readonly int TriggerAxeHash = Animator.StringToHash("TriggerAxe");
        private static readonly int TriggerPickaxeHash = Animator.StringToHash("TriggerPickaxe");
        private static readonly int TriggerCombatHash = Animator.StringToHash("TriggerCombat");
        private static readonly int TriggerBreakHash = Animator.StringToHash("TriggerBreak");

        public event Action<Vector3> OnActionSwing;

        private void Awake()
        {
            if (stats == null) TryGetComponent(out stats);
            if (inventory == null) TryGetComponent(out inventory);
            if (controller == null) TryGetComponent(out controller);
            if (toolUpgrades == null) TryGetComponent(out toolUpgrades);
            ShowTool(HarvestToolType.Axe);
        }

        private void Start()
        {
            CacheCharacterVisual();
            if (toolPivot != null)
            {
                toolRestRotation = toolPivot.localRotation;
                hasRestRotation = true;
            }
        }

        private void CacheCharacterVisual()
        {
            if (characterVisual != null) return;
            characterVisual = transform.Find("CharacterVisual");
            if (characterVisual != null)
            {
                characterAnimator = characterVisual.GetComponentInChildren<Animator>();
            }
        }

        // Invoked by OnToolHit Animation Events on every strike animation at the exact contact frame!
        public void OnToolHit()
        {
            if (pendingKind != PendingActionKind.None)
            {
                ExecutePendingImpact();
            }
            else if (cameraRig != null)
            {
                cameraRig.AddShake(0.06f);
            }
        }

        private void Update()
        {
            // Keep tool locked cleanly at its palm rest rotation (never propeller-spin inside the hand!)
            if (toolPivot != null && hasRestRotation)
            {
                toolPivot.localRotation = toolRestRotation;
            }

            // Fallback timer ensures pending impact always fires right on time even if an animation event is skipped
            if (pendingKind != PendingActionKind.None)
            {
                pendingImpactTimer -= Time.deltaTime;
                if (pendingImpactTimer <= 0f)
                {
                    ExecutePendingImpact();
                }
            }

            if (swingTimer > 0f)
            {
                swingTimer -= Time.deltaTime;
                return;
            }

            if (controller != null && controller.IsDashing) return;

            probeTimer -= Time.deltaTime;
            if (probeTimer > 0f) return;
            probeTimer = 0.08f;

            Vector3 probeCenter = transform.position + Vector3.up * 0.9f;
            int hits = Physics.OverlapSphereNonAlloc(probeCenter, actionRadius, overlapBuffer, targetMask, QueryTriggerInteraction.Collide);
            if (hits <= 0)
            {
                ShowTool(HarvestToolType.Axe);
                return;
            }

            EnemyAI closestEnemy = null;
            float bestEnemyDist = float.MaxValue;

            ResourceNode closestNode = null;
            float bestNodeDist = float.MaxValue;

            BreakableBiomeProp closestBreakable = null;
            float bestBreakableDist = float.MaxValue;

            for (int i = 0; i < hits; i++)
            {
                Collider col = overlapBuffer[i];
                if (col == null) continue;

                float sqrDist = (col.transform.position - transform.position).sqrMagnitude;

                var enemy = col.GetComponentInParent<EnemyAI>();
                if (enemy != null && enemy.IsAlive)
                {
                    if (sqrDist < bestEnemyDist)
                    {
                        bestEnemyDist = sqrDist;
                        closestEnemy = enemy;
                    }
                    continue;
                }

                var node = col.GetComponentInParent<ResourceNode>();
                if (node != null && node.IsAvailable)
                {
                    if (sqrDist < bestNodeDist)
                    {
                        bestNodeDist = sqrDist;
                        closestNode = node;
                    }
                    continue;
                }

                var breakable = col.GetComponentInParent<BreakableBiomeProp>();
                if (breakable != null && breakable.IsAvailable)
                {
                    if (sqrDist < bestBreakableDist)
                    {
                        bestBreakableDist = sqrDist;
                        closestBreakable = breakable;
                    }
                }
            }

            if (closestEnemy != null)
            {
                ShowTool(HarvestToolType.Axe);
                QueueSwingAction(PendingActionKind.Enemy, closestEnemy.transform.position, TriggerCombatHash, HarvestToolType.Axe, 0.16f, 0.16f, enemy: closestEnemy);
                swingTimer = swingCooldown * 0.92f;
                return;
            }

            if (closestNode != null)
            {
                HarvestToolType neededTool = closestNode.RequiredTool;
                ShowTool(neededTool);
                int trigHash = neededTool == HarvestToolType.Pickaxe ? TriggerPickaxeHash : TriggerAxeHash;
                float impactDelay = neededTool == HarvestToolType.Pickaxe ? 0.22f : 0.19f;
                QueueSwingAction(PendingActionKind.ResourceNode, closestNode.transform.position, trigHash, neededTool, impactDelay, 0.10f, node: closestNode);
                swingTimer = neededTool == HarvestToolType.Pickaxe ? swingCooldown * 1.08f : swingCooldown;
                return;
            }

            if (closestBreakable != null)
            {
                QueueSwingAction(PendingActionKind.BreakableProp, closestBreakable.transform.position, TriggerBreakHash, currentSwingTool, 0.14f, 0.08f, breakable: closestBreakable);
                swingTimer = swingCooldown * 0.85f;
                return;
            }

            ShowTool(HarvestToolType.Axe);
        }

        private void QueueSwingAction(
            PendingActionKind kind,
            Vector3 targetPos,
            int animTriggerHash,
            HarvestToolType tool,
            float fallbackImpactDelay,
            float shake,
            EnemyAI enemy = null,
            ResourceNode node = null,
            BreakableBiomeProp breakable = null)
        {
            Vector3 lookDir = targetPos - transform.position;
            lookDir.y = 0f;
            if (lookDir.sqrMagnitude > 0.01f)
            {
                transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
            }

            currentSwingTool = tool;
            pendingKind = kind;
            pendingEnemy = enemy;
            pendingNode = node;
            pendingBreakable = breakable;
            pendingTool = tool;
            pendingImpactTimer = fallbackImpactDelay;
            pendingShake = shake;

            if (characterAnimator == null) CacheCharacterVisual();
            if (characterAnimator != null)
            {
                characterAnimator.ResetTrigger(TriggerAxeHash);
                characterAnimator.ResetTrigger(TriggerPickaxeHash);
                characterAnimator.ResetTrigger(TriggerCombatHash);
                characterAnimator.ResetTrigger(TriggerBreakHash);
                characterAnimator.SetTrigger(animTriggerHash);
            }

            OnActionSwing?.Invoke(targetPos);
        }

        private void ExecutePendingImpact()
        {
            PendingActionKind kind = pendingKind;
            EnemyAI enemy = pendingEnemy;
            ResourceNode node = pendingNode;
            BreakableBiomeProp breakable = pendingBreakable;
            HarvestToolType tool = pendingTool;
            float shake = pendingShake;

            pendingKind = PendingActionKind.None;
            pendingEnemy = null;
            pendingNode = null;
            pendingBreakable = null;

            switch (kind)
            {
                case PendingActionKind.Enemy:
                    if (enemy != null && enemy.IsAlive)
                    {
                        float dmg = (stats != null ? stats.CombatDamage : 18f) + (toolUpgrades != null ? (toolUpgrades.AxeLevel - 1) * 9f : 0f);
                        enemy.TakeDamage(dmg, transform.position);
                        if (TryGetComponent<PlayerHealth>(out var ph)) ph.NotifyCombatActivity();
                        if (cameraRig != null) cameraRig.AddShake(shake);
                    }
                    break;

                case PendingActionKind.ResourceNode:
                    if (node != null && node.IsAvailable)
                    {
                        int toolLevel = toolUpgrades != null ? toolUpgrades.GetToolLevel(tool) : 1;
                        float toolPower = toolUpgrades != null
                            ? toolUpgrades.GetPowerForTool(tool)
                            : (stats != null ? stats.HarvestDamage : 1f);
                        if (stats != null) toolPower *= stats.HarvestPowerMultiplier;

                        if (node.TryHarvest(toolPower, toolLevel, inventory, out int missingLevel))
                        {
                            if (tool == HarvestToolType.Pickaxe) GameAudioManager.PlayStoneMine();
                            else GameAudioManager.PlayWoodChop();
                            if (cameraRig != null) cameraRig.AddShake(shake);
                        }
                        else if (missingLevel > 0)
                        {
                            string toolName = tool == HarvestToolType.Pickaxe ? "Kazma" : "Balta";
                            GameplayHUD.ShowNotice($"{toolName} Sv.{missingLevel} Gerekli!");
                            if (cameraRig != null) cameraRig.AddShake(0.04f);
                        }
                    }
                    break;

                case PendingActionKind.BreakableProp:
                    if (breakable != null && breakable.IsAvailable)
                    {
                        if (breakable.TryBreak(inventory, transform) && cameraRig != null)
                        {
                            cameraRig.AddShake(shake);
                        }
                    }
                    break;
            }
        }

        private void ShowTool(HarvestToolType tool)
        {
            if (axeVisual != null) axeVisual.SetActive(tool == HarvestToolType.Axe);
            if (pickaxeVisual != null) pickaxeVisual.SetActive(tool == HarvestToolType.Pickaxe);
        }
    }
}
