using System;
using System.Collections;
using LittleStorm.Core;
using LittleStorm.Data;
using LittleStorm.Player;
using LittleStorm.Resources;
using LittleStorm.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace LittleStorm.Combat
{
    public class EnemyAI : MonoBehaviour
    {
        [Header("Archetype & Stats")]
        [SerializeField] private EnemyArchetype archetype = EnemyArchetype.Melee;
        [SerializeField] private float maxHealth = 45f;
        [SerializeField] private float moveSpeed = 3.8f;
        [SerializeField] private float detectRange = 8.5f;
        [SerializeField] private float attackRange = 2.2f;
        [SerializeField] private float attackDamage = 18f;
        [SerializeField] private float telegraphDuration = 0.65f;
        [SerializeField] private float attackCooldown = 1.4f;
        [SerializeField] private float stormAggroMultiplier = 1.25f;

        [Header("Reward")]
        [SerializeField] private ResourceType dropResource = ResourceType.EnergyShard;
        [SerializeField] private int dropAmount = 2;

        [Header("Telegraph Visual")]
        [SerializeField] private Transform telegraphIndicator;
        [SerializeField] private Transform visualRoot;

        private string dynamicDropId;
        private Color dynamicDropColor = Color.white;
        private float currentHealth;
        private float maxHealthRuntime;
        private float cooldownTimer;
        private bool isTelegraphing;
        private Vector3 spawnPosition;
        private Transform playerTarget;
        private PlayerHealth playerHealth;
        private CarryInventory playerInventory;

        private Transform hpBarRoot;
        private Transform hpBarFill;
        private float hpBarWidth = 1.08f;
        private Camera cachedCam;
        private Renderer[] cachedVisualRenderers;
        private float hitFlashTimer;

        private static MaterialPropertyBlock sharedFlashMpb;
        private static Material sharedHpTrackMat;
        private static Material sharedHpBorderMat;
        private static Material sharedBossBorderMat;
        private static Material sharedHpFillMat;
        private static Material sharedBossFillMat;
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int ColorId = Shader.PropertyToID("_Color");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetEnemyStatics()
        {
            sharedFlashMpb = null;
            sharedHpTrackMat = null;
            sharedHpBorderMat = null;
            sharedBossBorderMat = null;
            sharedHpFillMat = null;
            sharedBossFillMat = null;
        }

        public bool IsAlive => currentHealth > 0f;
        public float CurrentHealth => currentHealth;
        public float MaxHealth => maxHealthRuntime > 0f ? maxHealthRuntime : maxHealth;
        public EnemyArchetype Archetype => archetype;

        public event Action<EnemyAI> OnDefeated;

        private void Awake()
        {
            spawnPosition = transform.position;
            maxHealthRuntime = maxHealth;
            currentHealth = maxHealthRuntime;
            if (visualRoot == null) visualRoot = transform;
            if (telegraphIndicator != null) telegraphIndicator.gameObject.SetActive(false);
        }

        public void ConfigureForBiome(
            int biomeIndex,
            bool isGuardian,
            Transform visual,
            Transform telegraph,
            string dropId,
            Color dropCol,
            int amount,
            bool isRanged = false)
        {
            BiomeDifficultySpec diff = BiomeStoryData.GetDifficulty(biomeIndex);
            archetype = isGuardian ? EnemyArchetype.Guardian : (isRanged ? EnemyArchetype.RangedArea : EnemyArchetype.Melee);
            maxHealth = isGuardian ? diff.GuardianHealth : (isRanged ? diff.EnemyHealth * 0.82f : diff.EnemyHealth);
            maxHealthRuntime = maxHealth;
            currentHealth = maxHealthRuntime;
            attackDamage = isGuardian ? diff.GuardianDamage : (isRanged ? diff.EnemyDamage * 0.92f : diff.EnemyDamage);
            moveSpeed = isGuardian ? diff.EnemySpeed * 0.92f : (isRanged ? diff.EnemySpeed * 0.85f : diff.EnemySpeed);
            detectRange = isGuardian ? 9.5f : (isRanged ? 10.5f : 7.5f);
            attackRange = isGuardian ? 2.8f : (isRanged ? 6.4f : 2.1f);
            telegraphDuration = isRanged ? Mathf.Max(0.62f, 0.88f - biomeIndex * 0.004f) : Mathf.Max(0.42f, 0.72f - biomeIndex * 0.005f);
            attackCooldown = isRanged ? Mathf.Max(1.35f, 2.0f - biomeIndex * 0.01f) : Mathf.Max(0.9f, 1.5f - biomeIndex * 0.01f);

            visualRoot = visual != null ? visual : transform;
            cachedVisualRenderers = visualRoot.GetComponentsInChildren<Renderer>(true);
            telegraphIndicator = telegraph;
            if (telegraphIndicator != null) telegraphIndicator.gameObject.SetActive(false);

            dynamicDropId = dropId;
            dynamicDropColor = dropCol;
            dropAmount = Mathf.Max(1, amount);
            spawnPosition = transform.position;
            EnsureWorldHealthBar();
        }

        private static void EnsureSharedHpMaterials()
        {
            if (sharedHpTrackMat != null) return;
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
            sharedHpTrackMat = MakeSharedUnlitMat(unlit, new Color(0.12f, 0.10f, 0.10f, 1f));
            sharedHpBorderMat = MakeSharedUnlitMat(unlit, new Color(0.22f, 0.16f, 0.14f, 1f));
            sharedBossBorderMat = MakeSharedUnlitMat(unlit, new Color(0.95f, 0.72f, 0.18f, 1f));
            sharedHpFillMat = MakeSharedUnlitMat(unlit, new Color(0.96f, 0.22f, 0.24f, 1f));
            sharedBossFillMat = MakeSharedUnlitMat(unlit, new Color(1.00f, 0.42f, 0.14f, 1f));
        }

        private static Material MakeSharedUnlitMat(Shader shader, Color col)
        {
            var mat = new Material(shader);
            if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, col);
            if (mat.HasProperty(ColorId)) mat.SetColor(ColorId, col);
            return mat;
        }

        private void EnsureWorldHealthBar()
        {
            if (hpBarRoot != null) return;
            EnsureSharedHpMaterials();
            bool isBoss = archetype == EnemyArchetype.Guardian;
            hpBarWidth = isBoss ? 1.48f : 1.02f;
            float barH = isBoss ? 0.12f : 0.09f;
            float yOffset = isBoss ? 2.85f : 2.15f;

            var rootGo = new GameObject("EnemyWorldHealthBar");
            rootGo.transform.SetParent(transform, false);
            rootGo.transform.localPosition = new Vector3(0f, yOffset, 0f);
            hpBarRoot = rootGo.transform;

            CreateHpQuad("Border", hpBarRoot, new Vector3(0f, 0f, 0.01f), new Vector3(hpBarWidth + 0.10f, barH + 0.06f, 1f), isBoss ? sharedBossBorderMat : sharedHpBorderMat);
            CreateHpQuad("Track",  hpBarRoot, new Vector3(0f, 0f, 0.00f), new Vector3(hpBarWidth + 0.04f, barH + 0.02f, 1f), sharedHpTrackMat);
            var fillGo = CreateHpQuad("Fill", hpBarRoot, new Vector3(0f, 0f, -0.01f), new Vector3(hpBarWidth, barH, 1f), isBoss ? sharedBossFillMat : sharedHpFillMat);
            hpBarFill = fillGo.transform;

            hpBarRoot.gameObject.SetActive(isBoss);
        }

        private static GameObject CreateHpQuad(string name, Transform parent, Vector3 localPos, Vector3 localScale, Material sharedMat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            if (go.TryGetComponent<Collider>(out var colComp)) Destroy(colComp);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;
            if (go.TryGetComponent<Renderer>(out var rend))
            {
                rend.sharedMaterial = sharedMat;
                rend.shadowCastingMode = ShadowCastingMode.Off;
                rend.receiveShadows = false;
            }
            return go;
        }

        private void LateUpdate()
        {
            if (!IsAlive) return;

            if (hitFlashTimer > 0f)
            {
                hitFlashTimer -= Time.deltaTime;
                if (hitFlashTimer <= 0f) SetHitFlash(false);
            }

            if (hpBarRoot == null || hpBarFill == null) return;

            bool shouldShow = archetype == EnemyArchetype.Guardian || currentHealth < MaxHealth - 0.01f;
            if (hpBarRoot.gameObject.activeSelf != shouldShow)
                hpBarRoot.gameObject.SetActive(shouldShow);
            if (!shouldShow) return;

            if (cachedCam == null) cachedCam = Camera.main;
            if (cachedCam != null)
                hpBarRoot.rotation = cachedCam.transform.rotation;

            float norm = MaxHealth > 0f ? Mathf.Clamp01(currentHealth / MaxHealth) : 0f;
            float w = hpBarWidth * norm;
            Vector3 s = hpBarFill.localScale;
            hpBarFill.localScale = new Vector3(Mathf.Max(0.001f, w), s.y, 1f);
            hpBarFill.localPosition = new Vector3(-(hpBarWidth - w) * 0.5f, 0f, -0.01f);
        }

        private void SetHitFlash(bool active)
        {
            if (cachedVisualRenderers == null || cachedVisualRenderers.Length == 0) return;
            if (sharedFlashMpb == null) sharedFlashMpb = new MaterialPropertyBlock();

            for (int i = 0; i < cachedVisualRenderers.Length; i++)
            {
                var r = cachedVisualRenderers[i];
                if (r == null) continue;
                if (active)
                {
                    r.GetPropertyBlock(sharedFlashMpb);
                    sharedFlashMpb.SetColor(BaseColorId, new Color(1f, 0.96f, 0.90f, 1f));
                    sharedFlashMpb.SetColor(ColorId, new Color(1f, 0.96f, 0.90f, 1f));
                    r.SetPropertyBlock(sharedFlashMpb);
                }
                else
                {
                    r.SetPropertyBlock(null);
                }
            }
        }

        private void Start()
        {
            ResolvePlayerReferences();
        }

        private void ResolvePlayerReferences()
        {
            if (playerTarget == null)
            {
                var player = FindAnyObjectByType<PlayerController>();
                if (player != null)
                {
                    playerTarget = player.transform;
                    playerHealth = player.GetComponent<PlayerHealth>() ?? FindAnyObjectByType<PlayerHealth>();
                    playerInventory = player.GetComponent<CarryInventory>() ?? FindAnyObjectByType<CarryInventory>();

                    // Prevent enemy solid collider from physically shoving/pushing the player's CharacterController
                    var myCols = GetComponentsInChildren<Collider>(true);
                    var playerCols = player.GetComponentsInChildren<Collider>(true);
                    for (int i = 0; i < myCols.Length; i++)
                    {
                        if (myCols[i] == null) continue;
                        for (int j = 0; j < playerCols.Length; j++)
                        {
                            if (playerCols[j] == null) continue;
                            Physics.IgnoreCollision(myCols[i], playerCols[j], true);
                        }
                    }
                }
            }

            if (playerHealth == null) playerHealth = FindAnyObjectByType<PlayerHealth>();
            if (playerInventory == null) playerInventory = FindAnyObjectByType<CarryInventory>();
        }

        private void Update()
        {
            if (!IsAlive) return;
            if (playerTarget == null || playerHealth == null) ResolvePlayerReferences();
            if (playerTarget == null) return;

            if (cooldownTimer > 0f) cooldownTimer -= Time.deltaTime;
            if (isTelegraphing) return;

            bool stormBoost = StormController.Instance != null &&
                              StormController.Instance.CurrentPhase == StormPhase.ActiveStorm;
            float effectiveDetect = detectRange * (stormBoost ? stormAggroMultiplier : 1f);
            float effectiveSpeed = moveSpeed * (stormBoost ? stormAggroMultiplier : 1f);

            Vector3 toPlayer = playerTarget.position - transform.position;
            toPlayer.y = 0f;
            float sqrDist = toPlayer.sqrMagnitude;

            // Performance sleep: distant enemies in other biomes skip full AI updates
            if (sqrDist > 40f * 40f) return;

            float dist = Mathf.Sqrt(sqrDist);
            float stopDist = Mathf.Max(1.45f, attackRange * 0.72f);

            if (dist <= attackRange && cooldownTimer <= 0f)
            {
                StartCoroutine(TelegraphAndStrikeRoutine(playerTarget.position));
            }
            else if (dist <= stopDist)
            {
                // Stay at melee range facing the player without walking into/pushing them
                if (toPlayer.sqrMagnitude > 0.001f)
                {
                    transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(toPlayer.normalized), 12f * Time.deltaTime);
                }
            }
            else if (dist <= effectiveDetect)
            {
                // Guardians stay closer to their leash point
                float leashDist = Vector3.Distance(transform.position, spawnPosition);
                if (archetype == EnemyArchetype.Guardian && leashDist > 7f)
                {
                    MoveToward(spawnPosition, effectiveSpeed * 0.8f);
                }
                else
                {
                    MoveToward(playerTarget.position, effectiveSpeed);
                }
            }
            else if (Vector3.Distance(transform.position, spawnPosition) > 0.5f)
            {
                MoveToward(spawnPosition, moveSpeed * 0.7f);
            }
        }

        private void MoveToward(Vector3 targetPos, float speed)
        {
            Vector3 dir = targetPos - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.001f) return;

            dir.Normalize();
            transform.position += dir * (speed * Time.deltaTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir), 10f * Time.deltaTime);
        }

        private IEnumerator TelegraphAndStrikeRoutine(Vector3 lockedTargetPos)
        {
            isTelegraphing = true;

            if (telegraphIndicator != null)
            {
                telegraphIndicator.gameObject.SetActive(true);
                if (archetype == EnemyArchetype.RangedArea)
                {
                    telegraphIndicator.position = new Vector3(lockedTargetPos.x, transform.position.y + 0.05f, lockedTargetPos.z);
                }
                else
                {
                    telegraphIndicator.localPosition = new Vector3(0f, 0.05f, 0f);
                }
            }

            float elapsed = 0f;
            while (elapsed < telegraphDuration)
            {
                if (!IsAlive) yield break;
                elapsed += Time.deltaTime;
                if (telegraphIndicator != null)
                {
                    float s = Mathf.Lerp(0.3f, attackRange * 1.4f, elapsed / telegraphDuration);
                    telegraphIndicator.localScale = new Vector3(s, 0.05f, s);
                }
                yield return null;
            }

            if (telegraphIndicator != null) telegraphIndicator.gameObject.SetActive(false);

            // Resolve strike with clear dodge window (dash grants i-frames)
            if (playerHealth == null) ResolvePlayerReferences();
            if (playerTarget != null && playerHealth != null)
            {
                Vector3 strikeOrigin = archetype == EnemyArchetype.RangedArea ? lockedTargetPos : transform.position;
                float hitRadius = archetype == EnemyArchetype.RangedArea ? 2.35f : attackRange + 0.65f;

                Vector3 delta = playerTarget.position - strikeOrigin;
                delta.y = 0f;
                if (delta.magnitude <= hitRadius)
                {
                    playerHealth.TakeDamage(ComputeBalancedDamageToPlayer());
                }
            }

            cooldownTimer = attackCooldown;
            isTelegraphing = false;
        }

        private float ComputeBalancedDamageToPlayer()
        {
            // Keep enemy hits proportional to player max HP regardless of upgrades:
            // Normal enemy 6-13 hits to defeat player, Guardian 4-8 hits.
            float playerMax = playerHealth != null ? playerHealth.MaxHealth : 100f;
            bool boss = archetype == EnemyArchetype.Guardian;
            float minHit = playerMax * (boss ? 0.12f : 0.075f);
            float maxHit = playerMax * (boss ? 0.24f : 0.16f);
            return Mathf.Clamp(attackDamage, minHit, maxHit) * UnityEngine.Random.Range(0.92f, 1.08f);
        }

        public void TakeDamage(float amount, Vector3 hitSourcePosition)
        {
            if (!IsAlive) return;

            // Balance floor/ceiling vs. enemy max HP so fights never become endless (under-geared)
            // or trivial one-shots (over-geared): Normal 3-8 hits, Guardian 6-14 hits.
            bool boss = archetype == EnemyArchetype.Guardian;
            float minHit = MaxHealth * (boss ? 0.07f : 0.125f);
            float maxHit = MaxHealth * (boss ? 0.17f : 0.34f);
            amount = Mathf.Clamp(amount, minHit, maxHit) * UnityEngine.Random.Range(0.92f, 1.08f);

            currentHealth -= amount;
            hitFlashTimer = 0.11f;
            SetHitFlash(true);
            CombatFeedbackManager.ShowDamageNumber(transform.position, amount, isPlayerHit: false, isCritical: amount >= maxHit * 0.95f);
            GameAudioManager.PlayCombatHit();

            Vector3 knockDir = transform.position - hitSourcePosition;
            knockDir.y = 0f;
            if (knockDir.sqrMagnitude > 0.001f)
            {
                transform.position += knockDir.normalized * 0.35f;
            }

            if (currentHealth <= 0f)
            {
                Die();
            }
        }

        private void Die()
        {
            GameAudioManager.PlayEnemyDefeat();
            if (telegraphIndicator != null) telegraphIndicator.gameObject.SetActive(false);
            if (playerInventory != null && dropAmount > 0)
            {
                if (!string.IsNullOrEmpty(dynamicDropId))
                {
                    playerInventory.TryAddById(dynamicDropId, dropAmount, dynamicDropColor);
                }
                else
                {
                    playerInventory.TryAdd(dropResource, dropAmount);
                }
            }

            OnDefeated?.Invoke(this);
            LittleStorm.Progression.RunicAltarManager.NotifyEnemyDefeated();
            gameObject.SetActive(false);
        }
    }
}
