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
        private EnemyProceduralAnimator proceduralAnimator;
        private ClockworkOwlAnimator owlAnimator;
        private float hitFlashTimer;
        private bool movedThisFrame;
        private bool usesKungFuDashStrike;
        private bool usesClockworkProjectile;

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
            proceduralAnimator = visualRoot.GetComponent<EnemyProceduralAnimator>() ?? GetComponentInChildren<EnemyProceduralAnimator>();
            owlAnimator = visualRoot.GetComponent<ClockworkOwlAnimator>() ?? GetComponentInChildren<ClockworkOwlAnimator>();
            telegraphIndicator = telegraph;
            if (telegraphIndicator != null) telegraphIndicator.gameObject.SetActive(false);

            dynamicDropId = dropId;
            dynamicDropColor = dropCol;
            dropAmount = Mathf.Max(1, amount);
            spawnPosition = transform.position;
            usesKungFuDashStrike = (biomeIndex == 12 && !isRanged);
            usesClockworkProjectile = (biomeIndex == 13);
            if (usesKungFuDashStrike)
            {
                attackRange = isGuardian ? 4.4f : 3.8f;
                telegraphDuration = 0.52f;
            }
            else if (usesClockworkProjectile)
            {
                archetype = isGuardian ? EnemyArchetype.Guardian : EnemyArchetype.RangedArea;
                attackRange = isGuardian ? 7.2f : 6.5f;
                detectRange = 11.0f;
                telegraphDuration = 0.68f;
            }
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
            if (isTelegraphing)
            {
                if (proceduralAnimator != null) proceduralAnimator.SetMoveSpeed(0f);
                if (owlAnimator != null) owlAnimator.SetMoveSpeed(0f);
                return;
            }

            movedThisFrame = false;

            bool stormBoost = StormController.Instance != null &&
                              StormController.Instance.CurrentPhase == StormPhase.ActiveStorm;
            float effectiveDetect = detectRange * (stormBoost ? stormAggroMultiplier : 1f);
            float effectiveSpeed = moveSpeed * (stormBoost ? stormAggroMultiplier : 1f);

            Vector3 toPlayer = playerTarget.position - transform.position;
            toPlayer.y = 0f;
            float sqrDist = toPlayer.sqrMagnitude;

            // Performance sleep: distant enemies in other biomes skip full AI updates
            if (sqrDist > 40f * 40f)
            {
                if (proceduralAnimator != null) proceduralAnimator.SetMoveSpeed(0f);
                if (owlAnimator != null) owlAnimator.SetMoveSpeed(0f);
                return;
            }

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

            if (proceduralAnimator != null)
            {
                proceduralAnimator.SetMoveSpeed(movedThisFrame ? 1f : 0f);
            }
            if (owlAnimator != null)
            {
                owlAnimator.SetMoveSpeed(movedThisFrame ? 1f : 0f);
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
            movedThisFrame = true;
        }

        private IEnumerator TelegraphAndStrikeRoutine(Vector3 lockedTargetPos)
        {
            isTelegraphing = true;

            if (telegraphIndicator != null)
            {
                telegraphIndicator.gameObject.SetActive(true);
                if (archetype == EnemyArchetype.RangedArea || usesClockworkProjectile)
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
                float norm = Mathf.Clamp01(elapsed / telegraphDuration);
                if (proceduralAnimator != null)
                {
                    proceduralAnimator.SetTelegraphWindup(true, norm);
                }
                if (owlAnimator != null)
                {
                    owlAnimator.SetTelegraphWindup(true, norm);
                }
                if (telegraphIndicator != null)
                {
                    float targetScale = usesClockworkProjectile ? 3.2f : attackRange * 1.4f;
                    float s = Mathf.Lerp(0.35f, targetScale, norm);
                    telegraphIndicator.localScale = new Vector3(s, 0.05f, s);
                }
                yield return null;
            }

            if (telegraphIndicator != null) telegraphIndicator.gameObject.SetActive(false);
            if (proceduralAnimator != null) proceduralAnimator.TriggerStrike();
            if (owlAnimator != null) owlAnimator.TriggerStrike();

            // Clockwork Owl Attack: launch visible spinning glowing golden cogwheel projectile!
            if (usesClockworkProjectile)
            {
                Vector3 launchOrigin = transform.position + Vector3.up * 1.95f;
                Vector3 impactPos = new Vector3(lockedTargetPos.x, transform.position.y + 0.12f, lockedTargetPos.z);
                yield return StartCoroutine(LaunchClockworkCogProjectile(launchOrigin, impactPos));
            }

            // Kung-Fu Dash Strike (Biome 13 Panda Monks): rapid forward lunge + Bo-staff impact + player knockback!
            if (usesKungFuDashStrike)
            {
                Vector3 lungeDir = lockedTargetPos - transform.position;
                lungeDir.y = 0f;
                float distToLock = lungeDir.magnitude;
                if (distToLock > 0.1f)
                {
                    lungeDir /= distToLock;
                    transform.rotation = Quaternion.LookRotation(lungeDir, Vector3.up);
                    float dashDist = Mathf.Min(distToLock + 0.55f, 3.6f);
                    float dashTime = 0.16f;
                    float tDash = 0f;
                    Vector3 startPos = transform.position;
                    Vector3 endPos = startPos + lungeDir * dashDist;
                    while (tDash < dashTime)
                    {
                        if (!IsAlive) yield break;
                        tDash += Time.deltaTime;
                        float u = Mathf.Clamp01(tDash / dashTime);
                        float easeOut = 1f - (1f - u) * (1f - u);
                        transform.position = Vector3.Lerp(startPos, endPos, easeOut);
                        yield return null;
                    }
                }
                SpawnDashImpactRing(transform.position + transform.forward * 0.85f);
            }

            // Resolve strike with clear dodge window (dash grants i-frames)
            if (playerHealth == null) ResolvePlayerReferences();
            if (playerTarget != null && playerHealth != null)
            {
                Vector3 strikeOrigin = (archetype == EnemyArchetype.RangedArea || usesClockworkProjectile) ? lockedTargetPos : transform.position;
                float hitRadius = (archetype == EnemyArchetype.RangedArea || usesClockworkProjectile) ? 2.45f : (usesKungFuDashStrike ? 2.45f : attackRange + 0.65f);

                Vector3 delta = playerTarget.position - strikeOrigin;
                delta.y = 0f;
                if (delta.magnitude <= hitRadius)
                {
                    playerHealth.TakeDamage(ComputeBalancedDamageToPlayer());
                    if (usesKungFuDashStrike && playerTarget.TryGetComponent<CharacterController>(out var pcc) && pcc.enabled)
                    {
                        Vector3 pushDir = delta.sqrMagnitude > 0.01f ? delta.normalized : transform.forward;
                        pcc.Move(pushDir * 1.45f);
                    }
                }
            }

            cooldownTimer = attackCooldown;
            isTelegraphing = false;
        }

        private IEnumerator LaunchClockworkCogProjectile(Vector3 fromPos, Vector3 toPos)
        {
            GameObject proj;
            var cogPrefab = UnityEngine.Resources.Load<GameObject>("Biome14_Cogwheel");
            if (cogPrefab != null)
            {
                proj = Instantiate(cogPrefab, fromPos, Quaternion.identity);
                proj.transform.localScale = Vector3.one * 0.52f;
                foreach (var c in proj.GetComponentsInChildren<Collider>(true)) Destroy(c);
            }
            else
            {
                proj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                if (proj.TryGetComponent<Collider>(out var c)) Destroy(c);
                proj.transform.position = fromPos;
                proj.transform.localScale = new Vector3(0.55f, 0.10f, 0.55f);
            }

            float elapsed = 0f;
            const float flightDur = 0.24f;
            while (elapsed < flightDur && proj != null)
            {
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / flightDur);
                Vector3 p = Vector3.Lerp(fromPos, toPos, u);
                p.y += Mathf.Sin(u * Mathf.PI) * 0.65f;
                proj.transform.position = p;
                proj.transform.Rotate(Vector3.up, 780f * Time.deltaTime, Space.Self);
                yield return null;
            }
            if (proj != null) Destroy(proj);
            SpawnDashImpactRing(toPos, new Color(1.00f, 0.78f, 0.18f, 0.90f));
        }

        private void SpawnDashImpactRing(Vector3 worldPos, Color? overrideColor = null)
        {
            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "KungFuImpactRing";
            if (ring.TryGetComponent<Collider>(out var c)) Destroy(c);
            ring.transform.position = new Vector3(worldPos.x, worldPos.y + 0.08f, worldPos.z);
            ring.transform.localScale = new Vector3(0.4f, 0.03f, 0.4f);
            if (ring.TryGetComponent<Renderer>(out var r))
            {
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
                var m = new Material(unlit);
                Color col = overrideColor ?? new Color(0.28f, 0.96f, 0.56f, 0.85f);
                if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, col);
                if (m.HasProperty(ColorId)) m.SetColor(ColorId, col);
                r.sharedMaterial = m;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            StartCoroutine(AnimateImpactRing(ring));
        }

        private static IEnumerator AnimateImpactRing(GameObject ring)
        {
            float elapsed = 0f;
            const float dur = 0.28f;
            while (elapsed < dur && ring != null)
            {
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / dur);
                float s = Mathf.Lerp(0.4f, 3.2f, 1f - (1f - u) * (1f - u));
                ring.transform.localScale = new Vector3(s, Mathf.Lerp(0.04f, 0.004f, u), s);
                yield return null;
            }
            if (ring != null) Destroy(ring);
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
            if (proceduralAnimator != null) proceduralAnimator.TriggerHitRecoil();
            if (owlAnimator != null) owlAnimator.TriggerHitRecoil();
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
            if (hpBarRoot != null) hpBarRoot.gameObject.SetActive(false);
            if (TryGetComponent<Collider>(out var mainCol)) mainCol.enabled = false;
            if (proceduralAnimator != null || owlAnimator != null)
            {
                if (proceduralAnimator != null) proceduralAnimator.TriggerDeath();
                if (owlAnimator != null) owlAnimator.TriggerDeath();
                StartCoroutine(DisableAfterDeathAnim());
            }
            else
            {
                gameObject.SetActive(false);
            }
        }

        private IEnumerator DisableAfterDeathAnim()
        {
            yield return new WaitForSeconds(0.45f);
            gameObject.SetActive(false);
        }
    }
}
