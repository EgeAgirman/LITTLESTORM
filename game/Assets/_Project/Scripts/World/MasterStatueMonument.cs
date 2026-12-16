using LittleStorm.Core;
using LittleStorm.Player;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Interactive Ancient Master Statue on the Starting Island (Biome 1, Parcel 0).
    /// - Dormant: Weathered mossy stone with dim bronze runic emblem.
    /// - Awakened (once this Master is rescued in their biome): Transforms into gleaming sunlit marble & gold
    ///   with the Master's signature aura glow and warm sacred light!
    /// - Proximity Lore: Shows the Master's name, title, lost biome (or active buff) when the player approaches.
    /// </summary>
    public class MasterStatueMonument : MonoBehaviour
    {
        private MasterNpcSpec master;
        private MeshRenderer[] statueRenderers;
        private Material dormantStoneMat;
        private Material dormantMossMat;
        private Material dormantEmblemMat;
        private Material awakenedStoneMat;
        private Material awakenedGoldMat;
        private Material awakenedAuraMat;
        private Light auraLight;
        private GameObject linkedUnlockPad;
        private Transform statueVisualRoot;
        private Collider statueCollider;
        private bool isAwakened;
        private bool isConstructed;
        private bool isRising;
        private float riseTimer;
        private const float RiseDuration = 1.35f;

        public void SetLinkedUnlockPad(GameObject padObj)
        {
            linkedUnlockPad = padObj;
            if (isConstructed && linkedUnlockPad != null)
            {
                Destroy(linkedUnlockPad);
                linkedUnlockPad = null;
            }
        }

        public void PrepareForConstruction(Transform visualRoot, Collider col, bool alreadyBuilt)
        {
            statueVisualRoot = visualRoot;
            statueCollider = col;
            isConstructed = alreadyBuilt;

            if (alreadyBuilt)
            {
                if (statueVisualRoot != null)
                {
                    statueVisualRoot.gameObject.SetActive(true);
                    statueVisualRoot.localPosition = Vector3.zero;
                    statueVisualRoot.localScale = Vector3.one * 1.05f;
                }
                if (statueCollider != null) statueCollider.enabled = true;
                ApplyState(true);
            }
            else
            {
                if (statueVisualRoot != null) statueVisualRoot.gameObject.SetActive(false);
                if (statueCollider != null) statueCollider.enabled = false;
                ApplyState(false);
            }
        }

        public void BuildAndAwakenWithAnimation()
        {
            isConstructed = true;
            isRising = true;
            riseTimer = 0f;

            if (linkedUnlockPad != null)
            {
                Destroy(linkedUnlockPad);
                linkedUnlockPad = null;
            }
            if (statueCollider != null) statueCollider.enabled = true;
            if (statueVisualRoot != null)
            {
                statueVisualRoot.gameObject.SetActive(true);
                statueVisualRoot.localPosition = new Vector3(0f, -2.5f, 0f);
                statueVisualRoot.localScale = Vector3.one * 0.4f;
            }
            ApplyState(true);
        }

        private Transform playerTransform;
        private PlayerHealth playerHealth;
        private bool playerNear;
        private const float SanctuaryAuraRadius = 7.5f;
        private const float SanctuaryHealPerSecond = 5.5f;

        private static MasterStatueMonument activeNearestStatue;
        private static float activeNearestDistSq = float.MaxValue;
        private static int lastNearestFrame = -1;

        private static GUIStyle cardStyle;
        private static GUIStyle titleStyle;
        private static GUIStyle subStyle;
        private static GUIStyle buffStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            activeNearestStatue = null;
            activeNearestDistSq = float.MaxValue;
            lastNearestFrame = -1;
            cardStyle = null;
        }

        public void Configure(
            MasterNpcSpec spec,
            MeshRenderer[] renderers,
            Material dStone,
            Material dMoss,
            Material dEmblem,
            Material aStone,
            Material aGold,
            Material aAura)
        {
            master = spec;
            statueRenderers = renderers;
            dormantStoneMat = dStone;
            dormantMossMat = dMoss;
            dormantEmblemMat = dEmblem;
            awakenedStoneMat = aStone;
            awakenedGoldMat = aGold;
            awakenedAuraMat = aAura;

            var lightGo = new GameObject("MasterAuraLight");
            lightGo.transform.SetParent(transform, false);
            lightGo.transform.localPosition = new Vector3(0f, 2.35f, 0f);
            auraLight = lightGo.AddComponent<Light>();
            auraLight.type = LightType.Point;
            auraLight.color = Color.Lerp(master.RobeColor, new Color(1.00f, 0.84f, 0.34f), 0.42f);
            auraLight.intensity = 0f;
            auraLight.range = 8.5f;
            auraLight.shadows = LightShadows.None;
            auraLight.enabled = false;

            bool alreadyRescued = BiomeStoryManager.Instance != null && BiomeStoryManager.Instance.IsMasterRescued(master.MasterIndex);
            ApplyState(alreadyRescued);
        }

        private void OnEnable()
        {
            if (BiomeStoryManager.Instance != null)
            {
                BiomeStoryManager.Instance.OnMasterRescued += HandleMasterRescued;
                if (BiomeStoryManager.Instance.IsMasterRescued(master.MasterIndex) && !isAwakened)
                {
                    ApplyState(true);
                }
            }
        }

        private void OnDisable()
        {
            if (BiomeStoryManager.Instance != null)
            {
                BiomeStoryManager.Instance.OnMasterRescued -= HandleMasterRescued;
            }
            if (activeNearestStatue == this)
            {
                activeNearestStatue = null;
            }
        }

        private void HandleMasterRescued(MasterNpcSpec rescued)
        {
            if (rescued.MasterIndex == master.MasterIndex)
            {
                ApplyState(true);
            }
        }

        private void ApplyState(bool awakened)
        {
            isAwakened = awakened;
            if (statueRenderers != null)
            {
                for (int i = 0; i < statueRenderers.Length; i++)
                {
                    var mr = statueRenderers[i];
                    if (mr == null) continue;
                    int mc = mr.sharedMaterials.Length;
                    if (mc >= 3)
                    {
                        mr.sharedMaterials = awakened
                            ? new[] { awakenedStoneMat, awakenedGoldMat, awakenedAuraMat }
                            : new[] { dormantStoneMat, dormantMossMat, dormantEmblemMat };
                    }
                    else
                    {
                        mr.sharedMaterial = awakened ? awakenedStoneMat : dormantStoneMat;
                    }
                }
            }

            if (auraLight != null)
            {
                auraLight.enabled = awakened;
                auraLight.intensity = awakened ? 6.5f : 0f;
            }
        }

        private void Update()
        {
            if (!GameplayHUD.IsGameStarted) return;

            if (isRising && statueVisualRoot != null)
            {
                riseTimer += Time.deltaTime;
                float t = Mathf.Clamp01(riseTimer / RiseDuration);
                // Smooth cubic ease-out rise from the earth with subtle celebratory pop
                float ease = 1f - Mathf.Pow(1f - t, 3f);
                float pop = 1f + Mathf.Sin(t * Mathf.PI) * 0.10f;
                statueVisualRoot.localPosition = new Vector3(0f, Mathf.Lerp(-2.5f, 0f, ease), 0f);
                statueVisualRoot.localScale = Vector3.one * (Mathf.Lerp(0.45f, 1.05f, ease) * pop);
                if (t >= 1f)
                {
                    statueVisualRoot.localPosition = Vector3.zero;
                    statueVisualRoot.localScale = Vector3.one * 1.05f;
                    isRising = false;
                }
            }

            if (!isConstructed) return;

            if (isAwakened && auraLight != null)
            {
                auraLight.intensity = 5.8f + Mathf.Sin(Time.time * 2.4f + master.MasterIndex) * 1.1f;
            }

            if (playerTransform == null)
            {
                var pc = FindAnyObjectByType<PlayerController>();
                if (pc != null)
                {
                    playerTransform = pc.transform;
                    pc.TryGetComponent(out playerHealth);
                }
                if (playerTransform == null) return;
            }

            if (lastNearestFrame != Time.frameCount)
            {
                lastNearestFrame = Time.frameCount;
                activeNearestStatue = null;
                activeNearestDistSq = 2.85f * 2.85f;
            }

            Vector3 d = playerTransform.position - transform.position;
            d.y = 0f;
            float sqr = d.sqrMagnitude;

            // Constructed Master Statue radiates a safe sanctuary healing aura (+5.5 HP/s within 7.5m)!
            if (isAwakened && sqr <= SanctuaryAuraRadius * SanctuaryAuraRadius && playerHealth != null && playerHealth.CurrentHealth < playerHealth.MaxHealth)
            {
                playerHealth.Heal(SanctuaryHealPerSecond * Time.deltaTime);
            }

            if (sqr < activeNearestDistSq)
            {
                activeNearestDistSq = sqr;
                activeNearestStatue = this;
            }
            playerNear = (activeNearestStatue == this);
        }

        private static void EnsureGuiStyles()
        {
            if (cardStyle != null) return;

            var bgTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            var col = new Color(0.10f, 0.14f, 0.18f, 0.90f);
            bgTex.SetPixels(new[] { col, col, col, col });
            bgTex.Apply();

            cardStyle = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(14, 14, 10, 10)
            };
            cardStyle.normal.background = bgTex;

            titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            titleStyle.normal.textColor = new Color(1.00f, 0.90f, 0.42f, 1f);

            subStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true
            };
            subStyle.normal.textColor = new Color(0.95f, 0.96f, 0.98f, 1f);

            buffStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            buffStyle.normal.textColor = new Color(0.45f, 1.00f, 0.56f, 1f);
        }

        private void OnGUI()
        {
            if (!GameplayHUD.IsGameStarted || !isConstructed || !playerNear || activeNearestStatue != this) return;
            EnsureGuiStyles();

            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.65f, 2.5f);
            float virtW = Screen.width / scale;
            float virtH = Screen.height / scale;

            Matrix4x4 prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            float safeBottom = Screen.safeArea.yMin / scale;
            float w = Mathf.Min(500f, virtW - 60f);
            float h = isAwakened ? 116f : 104f;
            Rect r = new Rect((virtW - w) * 0.5f, Mathf.Max(90f, virtH - safeBottom - h - 72f), w, h);

            GUILayout.BeginArea(r, cardStyle);
            string badge = isAwakened ? "✨ UYANDIRILMIŞ USTA HEYKELİ" : "🗿 KADİM USTA HEYKELİ";
            GUILayout.Label($"{badge}  •  {master.Name} ({master.Title})", titleStyle);

            if (isAwakened)
            {
                GUILayout.Label($"Aktif Güç: {master.BuffLabel}  •  ✨ Şifa Aurası (+5.5 HP/sn)", buffStyle);
                GUILayout.Label($"\"{master.HubDialogue}\"", subStyle);
            }
            else
            {
                GUILayout.Label($"🔒 Biyom {master.RescueBiomeIndex + 1}'de fırtınada kayıp — Onu kurtardığında heykel uyanır!", subStyle);
                GUILayout.Label($"Kurtarma Ödülü: {master.BuffLabel}", buffStyle);
            }
            GUILayout.EndArea();

            GUI.matrix = prev;
        }
    }
}
