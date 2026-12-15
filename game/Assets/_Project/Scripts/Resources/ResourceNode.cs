using System;
using System.Collections;
using System.Collections.Generic;
using LittleStorm.Data;
using UnityEngine;

namespace LittleStorm.Resources
{
    public class ResourceNode : MonoBehaviour
    {
        private struct ActiveChip
        {
            public Transform Transform;
            public Vector3 Velocity;
            public Vector3 Spin;
            public float LifeRemaining;
        }

        private static readonly Stack<Transform> ChipPool = new();
        private static readonly List<ActiveChip> ActiveChips = new();
        private static Material sharedChipMat;
        private static MaterialPropertyBlock chipPropBlock;
        private static int lastChipUpdateFrame = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticPools()
        {
            ChipPool.Clear();
            ActiveChips.Clear();
            sharedChipMat = null;
            chipPropBlock = null;
            lastChipUpdateFrame = -1;
        }
        [Header("Resource Config")]
        [SerializeField] private ResourceDefinition resource;
        [SerializeField] private string dynamicResourceId;
        [SerializeField] private string dynamicDisplayName;
        [SerializeField] private HarvestToolType requiredTool = HarvestToolType.Axe;
        [SerializeField] private Color chipColor = Color.white;
        [SerializeField, Min(1)] private int requiredToolLevel = 1;
        [SerializeField, Min(1f)] private float maxHits = 3.5f;
        [SerializeField, Min(1)] private int yieldPerHit = 1;
        [SerializeField, Min(1)] private int bonusYieldOnBreak = 2;
        [SerializeField, Min(1f)] private float respawnDuration = 9f;

        [Header("Feedback (Juice)")]
        [SerializeField] private Transform visualRoot;
        [SerializeField] private float punchScale = 1.20f;
        [SerializeField] private float punchDuration = 0.14f;

        private float currentHits;
        private bool isDepleted;
        private Vector3 initialScale;
        private Vector3 initialLocalPos;
        private Quaternion initialLocalRot;
        private Coroutine punchCoroutine;
        private Collider nodeCollider;
        private TextMesh respawnTimerLabel;
        private Renderer[] cachedRenderers;
        private GameObject stumpVisual;
        private RockDestructionStages rockStages;

        private static MaterialPropertyBlock sharedFlashBlock;
        private static readonly int BaseColorPropId = Shader.PropertyToID("_BaseColor");
        private static readonly int MainColorPropId = Shader.PropertyToID("_Color");

        private struct FlyingLoot
        {
            public Transform Transform;
            public Vector3 StartPos;
            public Transform Target;
            public float Elapsed;
            public float Duration;
            public float ArcHeight;
        }
        private static readonly Stack<Transform> LootPool = new();
        private static readonly List<FlyingLoot> ActiveLoot = new();
        private static int lastLootUpdateFrame = -1;

        public bool IsAvailable => !isDepleted;
        public ResourceDefinition Resource => resource;
        public HarvestToolType RequiredTool => resource != null ? resource.requiredTool : requiredTool;
        public int RequiredToolLevel => requiredToolLevel;
        public string ResourceId => !string.IsNullOrEmpty(dynamicResourceId) ? dynamicResourceId : (resource != null ? resource.type.ToString() : "");

        public event Action<ResourceNode> OnNodeDepleted;

        private void Awake()
        {
            if (visualRoot == null) visualRoot = transform;
            CacheInitialTransform();
            currentHits = maxHits;
            TryGetComponent(out nodeCollider);
        }

        private void CacheInitialTransform()
        {
            initialScale = visualRoot.localScale;
            initialLocalPos = visualRoot.localPosition;
            initialLocalRot = visualRoot.localRotation;
            rockStages = visualRoot != null
                ? visualRoot.GetComponentInChildren<RockDestructionStages>(true)
                : GetComponentInChildren<RockDestructionStages>(true);
        }

        public void Configure(ResourceDefinition def, int minToolLevel, float hits, int perHit, int breakBonus, float respawnTime)
        {
            resource = def;
            dynamicResourceId = def != null ? def.type.ToString() : "";
            dynamicDisplayName = def != null ? def.displayName : "";
            requiredTool = def != null ? def.requiredTool : HarvestToolType.Axe;
            chipColor = def != null ? def.accentColor : Color.white;
            requiredToolLevel = Mathf.Max(1, minToolLevel);
            maxHits = Mathf.Max(1f, hits);
            yieldPerHit = Mathf.Max(1, perHit);
            bonusYieldOnBreak = Mathf.Max(0, breakBonus);
            respawnDuration = Mathf.Max(2f, respawnTime);
            currentHits = maxHits;
        }

        public void ConfigureDynamic(string resId, string displayName, HarvestToolType tool, Color color, int minToolLevel, float hits, int perHit, int breakBonus, float respawnTime, Transform visual)
        {
            resource = null;
            dynamicResourceId = resId;
            dynamicDisplayName = displayName;
            requiredTool = tool;
            chipColor = color;
            requiredToolLevel = Mathf.Max(1, minToolLevel);
            maxHits = Mathf.Max(1f, hits);
            yieldPerHit = Mathf.Max(1, perHit);
            bonusYieldOnBreak = Mathf.Max(0, breakBonus);
            respawnDuration = Mathf.Max(2f, respawnTime);
            visualRoot = visual != null ? visual : transform;
            CacheInitialTransform();
            currentHits = maxHits;
            TryGetComponent(out nodeCollider);
        }

        public bool TryHarvest(float harvestDamage, int toolLevel, CarryInventory inventory, out int missingToolLevel)
        {
            missingToolLevel = 0;
            if (isDepleted || string.IsNullOrEmpty(ResourceId)) return false;

            if (toolLevel < requiredToolLevel)
            {
                missingToolLevel = requiredToolLevel;
                if (punchCoroutine != null) StopCoroutine(punchCoroutine);
                punchCoroutine = StartCoroutine(ScalePunchRoutine(1.05f));
                return false;
            }

            currentHits -= Mathf.Max(0.5f, harvestDamage);
            int gained = yieldPerHit;

            PlayHitFeedback();
            StartCoroutine(HitFlashRoutine());

            bool broke = currentHits <= 0f;
            if (RequiredTool == HarvestToolType.Axe)
            {
                HarvestParticlePool.PlayTreeHit(transform.position, chipColor, isBreak: broke);
                if (broke) SpawnChipBurst(count: 6, speedScale: 1.35f, scaleMult: 1.55f);
            }
            else
            {
                HarvestParticlePool.PlayStoneHit(transform.position, chipColor, isBreak: broke);
                if (broke)
                {
                    HarvestParticlePool.PlayStoneStageBreak(transform.position, chipColor, 4);
                    SpawnChipBurst(count: 8, speedScale: 1.55f, scaleMult: 2.35f);
                }
                else
                {
                    if (rockStages == null)
                    {
                        rockStages = visualRoot != null
                            ? visualRoot.GetComponentInChildren<RockDestructionStages>(true)
                            : GetComponentInChildren<RockDestructionStages>(true);
                    }
                    if (rockStages != null)
                    {
                        float hpRatio = Mathf.Clamp01(currentHits / Mathf.Max(0.01f, maxHits));
                        rockStages.UpdateStageByHealthRatio(hpRatio, transform.position, chipColor);
                    }
                }
            }

            if (inventory != null)
            {
                SpawnFlyingLootArc(inventory.transform, broke ? 3 : 1);
            }

            if (broke)
            {
                gained += bonusYieldOnBreak;
                DepleteNode();
            }

            if (inventory != null)
            {
                inventory.TryAddById(ResourceId, gained, chipColor);
            }

            return true;
        }

        private static Camera cachedMainCam;

        private void Update()
        {
            UpdateSharedChipsOncePerFrame();
            UpdateFlyingLootOncePerFrame();

            if (isDepleted && respawnTimerLabel != null && respawnTimerLabel.gameObject.activeSelf)
            {
                if (cachedMainCam == null) cachedMainCam = Camera.main;
                if (cachedMainCam != null)
                {
                    respawnTimerLabel.transform.rotation = cachedMainCam.transform.rotation;
                }
            }
        }

        private static void UpdateSharedChipsOncePerFrame()
        {
            if (lastChipUpdateFrame == Time.frameCount || ActiveChips.Count == 0) return;
            lastChipUpdateFrame = Time.frameCount;

            float dt = Time.deltaTime;
            for (int i = ActiveChips.Count - 1; i >= 0; i--)
            {
                ActiveChip c = ActiveChips[i];
                c.LifeRemaining -= dt;
                if (c.LifeRemaining <= 0f || c.Transform == null)
                {
                    if (c.Transform != null)
                    {
                        c.Transform.gameObject.SetActive(false);
                        ChipPool.Push(c.Transform);
                    }
                    ActiveChips.RemoveAt(i);
                    continue;
                }

                c.Velocity.y -= 15f * dt;
                c.Transform.position += c.Velocity * dt;
                c.Transform.Rotate(c.Spin * dt, Space.Self);
                if (c.LifeRemaining < 0.14f)
                {
                    c.Transform.localScale *= Mathf.Clamp01(c.LifeRemaining / 0.14f + 0.72f);
                }
                ActiveChips[i] = c;
            }
        }

        private void PlayHitFeedback()
        {
            if (punchCoroutine != null) StopCoroutine(punchCoroutine);
            punchCoroutine = StartCoroutine(HitShakeRoutine());
            SpawnChipBurst(count: 2, speedScale: 0.9f, scaleMult: 0.9f);
        }

        private void SpawnChipBurst(int count, float speedScale, float scaleMult)
        {
            // Replaced primitive-cube burst with HarvestParticlePool's 3D faceted rock/wood debris & textured VFX
        }

        private IEnumerator HitFlashRoutine()
        {
            if (cachedRenderers == null || cachedRenderers.Length == 0)
                cachedRenderers = visualRoot != null ? visualRoot.GetComponentsInChildren<Renderer>(true) : GetComponentsInChildren<Renderer>(true);
            if (cachedRenderers == null || cachedRenderers.Length == 0) yield break;

            sharedFlashBlock ??= new MaterialPropertyBlock();
            Color flashCol = RequiredTool == HarvestToolType.Axe
                ? new Color(1.0f, 0.94f, 0.78f, 1f)
                : new Color(1.0f, 0.98f, 0.92f, 1f);

            for (int i = 0; i < cachedRenderers.Length; i++)
            {
                var r = cachedRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(sharedFlashBlock);
                sharedFlashBlock.SetColor(BaseColorPropId, flashCol);
                sharedFlashBlock.SetColor(MainColorPropId, flashCol);
                r.SetPropertyBlock(sharedFlashBlock);
            }

            yield return new WaitForSeconds(0.065f);

            for (int i = 0; i < cachedRenderers.Length; i++)
            {
                var r = cachedRenderers[i];
                if (r == null) continue;
                r.SetPropertyBlock(null);
            }
        }

        private void EnsureStumpVisual()
        {
            if (stumpVisual != null) return;
            stumpVisual = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            stumpVisual.name = "CutTreeStump";
            Destroy(stumpVisual.GetComponent<Collider>());
            stumpVisual.transform.SetParent(transform, false);
            stumpVisual.transform.localPosition = new Vector3(0f, 0.16f, 0f);
            stumpVisual.transform.localScale = new Vector3(0.46f, 0.16f, 0.46f);
            if (sharedChipMat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (shader != null) sharedChipMat = new Material(shader);
            }
            var r = stumpVisual.GetComponent<Renderer>();
            if (r != null && sharedChipMat != null)
            {
                r.sharedMaterial = sharedChipMat;
                var mpb = new MaterialPropertyBlock();
                mpb.SetColor(BaseColorPropId, chipColor);
                mpb.SetColor(MainColorPropId, chipColor);
                r.SetPropertyBlock(mpb);
            }
            stumpVisual.SetActive(false);
        }

        private void SpawnFlyingLootArc(Transform target, int count)
        {
            if (target == null) return;
            if (sharedChipMat == null)
            {
                Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                if (shader != null) sharedChipMat = new Material(shader);
            }

            for (int i = 0; i < count; i++)
            {
                Transform orb = null;
                while (LootPool.Count > 0 && orb == null) orb = LootPool.Pop();
                if (orb == null)
                {
                    var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    go.name = "PooledFlyingLoot";
                    Destroy(go.GetComponent<Collider>());
                    orb = go.transform;
                }

                orb.gameObject.SetActive(true);
                Vector3 start = transform.position + Vector3.up * 0.85f + UnityEngine.Random.insideUnitSphere * 0.35f;
                orb.position = start;
                orb.localScale = Vector3.one * 0.18f;

                var r = orb.GetComponent<Renderer>();
                if (r != null && sharedChipMat != null)
                {
                    r.sharedMaterial = sharedChipMat;
                    var mpb = new MaterialPropertyBlock();
                    Color col = Color.Lerp(chipColor, new Color(1f, 0.88f, 0.45f), 0.35f);
                    mpb.SetColor(BaseColorPropId, col);
                    mpb.SetColor(MainColorPropId, col);
                    r.SetPropertyBlock(mpb);
                }

                ActiveLoot.Add(new FlyingLoot
                {
                    Transform = orb,
                    StartPos = start,
                    Target = target,
                    Elapsed = 0f,
                    Duration = 0.34f + i * 0.06f,
                    ArcHeight = 1.15f + i * 0.25f
                });
            }
        }

        private static void UpdateFlyingLootOncePerFrame()
        {
            if (lastLootUpdateFrame == Time.frameCount || ActiveLoot.Count == 0) return;
            lastLootUpdateFrame = Time.frameCount;

            float dt = Time.deltaTime;
            for (int i = ActiveLoot.Count - 1; i >= 0; i--)
            {
                FlyingLoot item = ActiveLoot[i];
                if (item.Transform == null || item.Target == null)
                {
                    ActiveLoot.RemoveAt(i);
                    continue;
                }

                item.Elapsed += dt;
                float t = Mathf.Clamp01(item.Elapsed / item.Duration);
                Vector3 endPos = item.Target.position + Vector3.up * 1.1f;
                Vector3 pos = Vector3.Lerp(item.StartPos, endPos, t * t);
                pos.y += Mathf.Sin(t * Mathf.PI) * item.ArcHeight;
                item.Transform.position = pos;
                item.Transform.Rotate(Vector3.one * (360f * dt));
                item.Transform.localScale = Vector3.one * Mathf.Lerp(0.19f, 0.06f, t);

                if (t >= 1f)
                {
                    item.Transform.gameObject.SetActive(false);
                    LootPool.Push(item.Transform);
                    ActiveLoot.RemoveAt(i);
                }
                else
                {
                    ActiveLoot[i] = item;
                }
            }
        }

        private void DepleteNode()
        {
            isDepleted = true;
            if (punchCoroutine != null)
            {
                StopCoroutine(punchCoroutine);
                punchCoroutine = null;
            }
            if (nodeCollider != null) nodeCollider.enabled = false;
            OnNodeDepleted?.Invoke(this);
            StartCoroutine(BreakAndRespawnRoutine());
        }

        private IEnumerator HitShakeRoutine()
        {
            float half = punchDuration * 0.5f;
            float t = 0f;
            Vector3 targetScale = initialScale * punchScale;
            Quaternion tiltRot = RequiredTool == HarvestToolType.Axe
                ? initialLocalRot * Quaternion.Euler(UnityEngine.Random.Range(-8f, 8f), 0f, UnityEngine.Random.Range(-10f, 10f))
                : initialLocalRot;
            Vector3 jitterPos = RequiredTool == HarvestToolType.Pickaxe
                ? initialLocalPos + new Vector3(UnityEngine.Random.Range(-0.08f, 0.08f), 0f, UnityEngine.Random.Range(-0.08f, 0.08f))
                : initialLocalPos;

            while (t < half)
            {
                t += Time.deltaTime;
                float k = t / half;
                visualRoot.localScale = Vector3.Lerp(initialScale, targetScale, k);
                visualRoot.localRotation = Quaternion.Slerp(initialLocalRot, tiltRot, k);
                visualRoot.localPosition = Vector3.Lerp(initialLocalPos, jitterPos, k);
                yield return null;
            }

            t = 0f;
            while (t < half)
            {
                t += Time.deltaTime;
                float k = t / half;
                visualRoot.localScale = Vector3.Lerp(targetScale, initialScale, k);
                visualRoot.localRotation = Quaternion.Slerp(tiltRot, initialLocalRot, k);
                visualRoot.localPosition = Vector3.Lerp(jitterPos, initialLocalPos, k);
                yield return null;
            }

            if (!isDepleted)
            {
                visualRoot.localScale = initialScale;
                visualRoot.localRotation = initialLocalRot;
                visualRoot.localPosition = initialLocalPos;
            }
        }

        private IEnumerator ScalePunchRoutine(float targetMultiplier)
        {
            float half = punchDuration * 0.5f;
            float t = 0f;
            Vector3 target = initialScale * targetMultiplier;

            while (t < half)
            {
                t += Time.deltaTime;
                visualRoot.localScale = Vector3.Lerp(initialScale, target, t / half);
                yield return null;
            }

            t = 0f;
            while (t < half)
            {
                t += Time.deltaTime;
                visualRoot.localScale = Vector3.Lerp(target, initialScale, t / half);
                yield return null;
            }

            if (!isDepleted) visualRoot.localScale = initialScale;
        }

        private IEnumerator BreakAndRespawnRoutine()
        {
            if (RequiredTool == HarvestToolType.Axe)
            {
                EnsureStumpVisual();
                if (stumpVisual != null) stumpVisual.SetActive(true);
                yield return PlayTreeFallAnimation();
            }
            else
            {
                yield return PlayStoneShatterAnimation();
            }

            visualRoot.localScale = Vector3.zero;
            visualRoot.localPosition = initialLocalPos;
            visualRoot.localRotation = initialLocalRot;

            bool showTimer = false;
            if (showTimer)
            {
                EnsureRespawnLabel();
                if (respawnTimerLabel != null)
                {
                    respawnTimerLabel.gameObject.SetActive(true);
                }
            }

            float remaining = respawnDuration;
            while (remaining > 0f)
            {
                remaining -= Time.deltaTime;
                yield return null;
            }

            if (stumpVisual != null) stumpVisual.SetActive(false);

            if (respawnTimerLabel != null)
            {
                respawnTimerLabel.gameObject.SetActive(false);
            }

            if (nodeCollider != null) nodeCollider.enabled = true;
            if (rockStages != null) rockStages.ResetToFull();

            float t = 0f;
            const float growTime = 0.45f;
            while (t < growTime)
            {
                t += Time.deltaTime;
                float p = Mathf.Clamp01(t / growTime);
                float c1 = 1.70158f;
                float c3 = c1 + 1f;
                float s = 1f + c3 * Mathf.Pow(p - 1f, 3f) + c1 * Mathf.Pow(p - 1f, 2f);
                visualRoot.localScale = initialScale * Mathf.Max(0f, s);
                yield return null;
            }

            visualRoot.localScale = initialScale;
            currentHits = maxHits;
            isDepleted = false;
        }

        private void EnsureRespawnLabel()
        {
            if (respawnTimerLabel != null) return;

            var labelGo = new GameObject("RespawnTimerLabel");
            labelGo.transform.SetParent(transform, false);
            labelGo.transform.localPosition = new Vector3(0f, 1.15f, 0f);

            respawnTimerLabel = labelGo.AddComponent<TextMesh>();
            respawnTimerLabel.alignment = TextAlignment.Center;
            respawnTimerLabel.anchor = TextAnchor.MiddleCenter;
            respawnTimerLabel.fontSize = 32;
            respawnTimerLabel.fontStyle = FontStyle.Bold;
            respawnTimerLabel.characterSize = 0.095f;
            respawnTimerLabel.color = new Color(0.92f, 0.96f, 1.00f);
        }

        private IEnumerator PlayTreeFallAnimation()
        {
            // Chopped tree accelerates sideways into a timber fall, bounces slightly, then shrinks away
            float fallAngle = UnityEngine.Random.Range(0f, 360f);
            Vector3 fallAxis = new Vector3(Mathf.Cos(fallAngle * Mathf.Deg2Rad), 0f, Mathf.Sin(fallAngle * Mathf.Deg2Rad));
            Quaternion fallenRot = Quaternion.AngleAxis(86f, fallAxis) * initialLocalRot;

            const float fallTime = 0.44f;
            float t = 0f;
            while (t < fallTime)
            {
                t += Time.deltaTime;
                float p = Mathf.Clamp01(t / fallTime);
                float easeIn = p * p; // Gravity acceleration
                visualRoot.localRotation = Quaternion.Slerp(initialLocalRot, fallenRot, easeIn);
                visualRoot.localPosition = initialLocalPos + Vector3.down * (easeIn * 0.14f);
                yield return null;
            }

            // Lightweight impact burst when trunk hits the ground
            SpawnChipBurst(count: 4, speedScale: 1.2f, scaleMult: 1.15f);

            const float fadeTime = 0.24f;
            t = 0f;
            while (t < fadeTime)
            {
                t += Time.deltaTime;
                float p = Mathf.Clamp01(t / fadeTime);
                visualRoot.localScale = Vector3.Lerp(initialScale, Vector3.zero, p * p);
                yield return null;
            }
        }

        private IEnumerator PlayStoneShatterAnimation()
        {
            // Rock vibrates violently, cracks apart with lightweight debris burst, and collapses inward
            SpawnChipBurst(count: 5, speedScale: 1.3f, scaleMult: 1.2f);

            const float shatterTime = 0.36f;
            float t = 0f;
            while (t < shatterTime)
            {
                t += Time.deltaTime;
                float p = Mathf.Clamp01(t / shatterTime);
                float shakeAmp = (1f - p) * 0.14f;
                visualRoot.localPosition = initialLocalPos + new Vector3(
                    UnityEngine.Random.Range(-shakeAmp, shakeAmp),
                    -p * 0.22f,
                    UnityEngine.Random.Range(-shakeAmp, shakeAmp));

                // Squash wide briefly on impact, then collapse to zero
                float sx = p < 0.28f ? Mathf.Lerp(1f, 1.18f, p / 0.28f) : Mathf.Lerp(1.18f, 0f, (p - 0.28f) / 0.72f);
                float sy = Mathf.Lerp(1f, 0f, p * p);
                visualRoot.localScale = new Vector3(initialScale.x * sx, initialScale.y * sy, initialScale.z * sx);
                yield return null;
            }
        }
    }
}
