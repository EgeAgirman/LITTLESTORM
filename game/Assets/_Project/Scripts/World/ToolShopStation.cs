using LittleStorm.Core;
using LittleStorm.Data;
using LittleStorm.Player;
using LittleStorm.Progression;
using LittleStorm.Resources;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Blacksmith / Tool Upgrade Stall with an animated NPC standing behind the counter.
    /// When the player enters the interaction zone in front of the stall, the NPC turns to greet
    /// the player and the Tool Upgrade Shop UI opens so Axe & Pickaxe can be upgraded.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class ToolShopStation : MonoBehaviour
    {
        public static ToolShopStation ActiveShop { get; private set; }

        [SerializeField] private Transform npcRoot;
        [SerializeField] private Transform npcVisual;
        [SerializeField] private Transform npcRightArm;
        [SerializeField] private TextMesh signLabel;
        [SerializeField] private Renderer ringRenderer;

        private Transform playerTransform;
        private ToolUpgradeSystem toolUpgrades;
        private CarryInventory inventory;
        private bool playerInside;
        private float forgePulseTimer;
        private Vector3 npcBaseLocalPos;
        private Quaternion npcBaseLocalRot;

        private GUIStyle panelStyle;
        private GUIStyle headerStyle;
        private GUIStyle subStyle;
        private GUIStyle axeCardStyle;
        private GUIStyle pickCardStyle;
        private GUIStyle labelStyle;
        private GUIStyle statStyle;
        private GUIStyle okStyle;
        private GUIStyle warnStyle;
        private GUIStyle buttonReadyStyle;
        private GUIStyle buttonDisabledStyle;

        public bool IsPlayerInside => playerInside;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            ActiveShop = null;
        }

        public void Configure(Transform npc, Transform visual, Transform rightArm, TextMesh label, Renderer interactionRing)
        {
            npcRoot = npc;
            npcVisual = visual;
            npcRightArm = rightArm;
            signLabel = label;
            ringRenderer = interactionRing;

            if (npcVisual != null) npcBaseLocalPos = npcVisual.localPosition;
            if (npcRoot != null) npcBaseLocalRot = npcRoot.localRotation;
        }

        private void Awake()
        {
            if (TryGetComponent<Collider>(out var col)) col.isTrigger = true;
            if (npcVisual != null) npcBaseLocalPos = npcVisual.localPosition;
            if (npcRoot != null) npcBaseLocalRot = npcRoot.localRotation;
        }

        private void OnDisable()
        {
            if (ActiveShop == this) ActiveShop = null;
            playerInside = false;
        }

        private Camera cachedCam;

        private void Update()
        {
            if (signLabel != null)
            {
                if (cachedCam == null) cachedCam = Camera.main;
                if (cachedCam != null) signLabel.transform.rotation = cachedCam.transform.rotation;
            }

            if (forgePulseTimer > 0f)
            {
                forgePulseTimer = Mathf.Max(0f, forgePulseTimer - Time.deltaTime);
            }

            AnimateNpc();
        }

        private void AnimateNpc()
        {
            if (npcVisual != null)
            {
                float speed = forgePulseTimer > 0f ? 14f : (playerInside ? 4.5f : 2.2f);
                float amp = forgePulseTimer > 0f ? 0.10f : 0.04f;
                float bob = Mathf.Sin(Time.time * speed) * amp;
                npcVisual.localPosition = npcBaseLocalPos + new Vector3(0f, bob, 0f);
            }

            if (npcRightArm != null)
            {
                float swing = forgePulseTimer > 0f
                    ? Mathf.Sin(Time.time * 24f) * 42f
                    : (playerInside ? Mathf.Sin(Time.time * 4f) * 10f : Mathf.Sin(Time.time * 1.8f) * 4f);
                npcRightArm.localRotation = Quaternion.Euler(swing - 18f, 0f, 0f);
            }

            if (npcRoot != null)
            {
                Quaternion targetRot = npcBaseLocalRot;
                if (playerInside && playerTransform != null)
                {
                    Vector3 toPlayer = playerTransform.position - npcRoot.position;
                    toPlayer.y = 0f;
                    if (toPlayer.sqrMagnitude > 0.01f)
                    {
                        Quaternion worldLook = Quaternion.LookRotation(toPlayer.normalized, Vector3.up);
                        targetRot = Quaternion.Inverse(npcRoot.parent.rotation) * worldLook;
                    }
                }
                npcRoot.localRotation = Quaternion.Slerp(npcRoot.localRotation, targetRot, Time.deltaTime * 6f);
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!other.TryGetComponent<PlayerController>(out _)) return;

            playerInside = true;
            playerTransform = other.transform;
            if (toolUpgrades == null) toolUpgrades = other.GetComponent<ToolUpgradeSystem>() ?? FindAnyObjectByType<ToolUpgradeSystem>();
            if (inventory == null) inventory = other.GetComponent<CarryInventory>() ?? FindAnyObjectByType<CarryInventory>();
            ActiveShop = this;
        }

        private void OnTriggerExit(Collider other)
        {
            if (!other.TryGetComponent<PlayerController>(out _)) return;

            playerInside = false;
            if (ActiveShop == this) ActiveShop = null;
        }

        private void EnsureStyles()
        {
            if (panelStyle != null) return;

            Color oakTop = new Color(0.32f, 0.14f, 0.05f, 0.99f);
            Color oakBot = new Color(0.16f, 0.07f, 0.02f, 0.99f);
            Color oakRim = new Color(0.96f, 0.72f, 0.12f, 1.00f);
            Color mossAccent = new Color(0.20f, 0.84f, 0.28f, 1.00f);

            Color stoneTop = new Color(0.08f, 0.22f, 0.24f, 0.99f);
            Color stoneBot = new Color(0.04f, 0.11f, 0.13f, 0.99f);
            Color stoneRim = new Color(0.24f, 0.78f, 0.72f, 1.00f);

            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = MakeWoodPlankTex(96, 64, 14, oakTop, oakBot, oakRim, mossAccent, true);
            panelStyle.border = new RectOffset(18, 18, 18, 18);
            panelStyle.padding = new RectOffset(18, 18, 14, 16);

            // Axe card: Warm carved oak-honey plank
            axeCardStyle = new GUIStyle(GUI.skin.box);
            axeCardStyle.normal.background = MakeWoodPlankTex(
                80, 64, 12,
                new Color(0.46f, 0.20f, 0.05f, 0.99f),
                new Color(0.24f, 0.09f, 0.02f, 0.99f),
                oakRim,
                Color.clear, false);
            axeCardStyle.border = new RectOffset(14, 14, 14, 14);
            axeCardStyle.padding = new RectOffset(14, 14, 12, 12);

            // Pickaxe card: Vivid azure-teal carved stone
            pickCardStyle = new GUIStyle(GUI.skin.box);
            pickCardStyle.normal.background = MakeCarvedStoneTex(80, 64, 12, stoneTop, stoneBot, stoneRim, mossAccent);
            pickCardStyle.border = new RectOffset(14, 14, 14, 14);
            pickCardStyle.padding = new RectOffset(14, 14, 12, 12);

            headerStyle = new GUIStyle(GUI.skin.label) { fontSize = 21, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            headerStyle.normal.textColor = new Color(1f, 0.94f, 0.42f);

            subStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            subStyle.normal.textColor = new Color(1.00f, 0.95f, 0.78f);

            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            labelStyle.normal.textColor = new Color(1.00f, 0.99f, 0.94f);

            statStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            statStyle.normal.textColor = new Color(1.00f, 0.95f, 0.80f);

            okStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            okStyle.normal.textColor = new Color(0.46f, 1.00f, 0.48f);

            warnStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            warnStyle.normal.textColor = new Color(1f, 0.44f, 0.34f);

            buttonReadyStyle = new GUIStyle(GUI.skin.button) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            buttonReadyStyle.normal.background = MakeWoodPlankTex(
                64, 36, 10,
                new Color(0.12f, 0.66f, 0.22f, 1.00f),
                new Color(0.05f, 0.38f, 0.11f, 1.00f),
                new Color(0.54f, 0.98f, 0.42f, 1.00f),
                Color.clear, false);
            buttonReadyStyle.hover.background = MakeWoodPlankTex(
                64, 36, 10,
                new Color(0.18f, 0.80f, 0.28f, 1f),
                new Color(0.08f, 0.50f, 0.15f, 1f),
                new Color(0.76f, 1.00f, 0.60f, 1.00f),
                Color.clear, false);
            buttonReadyStyle.active.background = buttonReadyStyle.hover.background;
            buttonReadyStyle.border = new RectOffset(12, 12, 12, 12);
            buttonReadyStyle.normal.textColor = Color.white;
            buttonReadyStyle.hover.textColor = Color.white;

            buttonDisabledStyle = new GUIStyle(buttonReadyStyle);
            buttonDisabledStyle.normal.background = MakeCarvedStoneTex(
                64, 36, 10,
                new Color(0.22f, 0.23f, 0.22f, 0.88f),
                new Color(0.14f, 0.15f, 0.14f, 0.92f),
                new Color(0.44f, 0.46f, 0.44f, 0.45f),
                Color.clear);
            buttonDisabledStyle.hover.background = buttonDisabledStyle.normal.background;
            buttonDisabledStyle.normal.textColor = new Color(0.66f, 0.64f, 0.58f);
        }

        private void OnGUI()
        {
            if (!playerInside || ActiveShop != this || toolUpgrades == null || !GameplayHUD.IsGameStarted) return;

            EnsureStyles();

            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.65f, 2.5f);
            float virtW = Screen.width / scale;
            float virtH = Screen.height / scale;

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            float safeBottom = Screen.safeArea.yMin / scale;
            float width = Mathf.Clamp(virtW - 120f, 460f, 600f);
            float height = 306f;
            float y = Mathf.Max(90f, virtH - safeBottom - height - 58f);
            Rect rect = new Rect((virtW - width) * 0.5f, y, width, height);

            GUILayout.BeginArea(rect, panelStyle);
            GUILayout.Label("🪓  ORMAN DEMİRCİ TEZGÂHI  ⛏", headerStyle);
            GUILayout.Label("Baltanı ve kazmanı güçlendirerek yeni doğa biyomlarını aç", subStyle);
            GUILayout.Space(8);

            float cardW = (width - 56f) * 0.5f;
            GUILayout.BeginHorizontal();
            DrawUpgradeCard("BALTA", HarvestToolType.Axe, toolUpgrades.AxeLevel, toolUpgrades.AxePower, axeCardStyle, cardW);
            GUILayout.Space(12);
            DrawUpgradeCard("KAZMA", HarvestToolType.Pickaxe, toolUpgrades.PickaxeLevel, toolUpgrades.PickaxePower, pickCardStyle, cardW);
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
            GUI.matrix = prevMatrix;
        }

        private void DrawUpgradeCard(string title, HarvestToolType tool, int level, float power, GUIStyle style, float cardW)
        {
            GUILayout.BeginVertical(style, GUILayout.Width(cardW), GUILayout.Height(196f));

            GUILayout.BeginHorizontal();
            GUILayout.Label(title, labelStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label($"Sv.{level}", level >= ToolUpgradeSystem.MaxToolLevel ? okStyle : headerStyle);
            GUILayout.EndHorizontal();

            if (level >= ToolUpgradeSystem.MaxToolLevel)
            {
                GUILayout.Label($"Güç: {power:0.0}", statStyle);
                GUILayout.FlexibleSpace();
                GUILayout.Label("★  MAKSİMUM SEVİYE", okStyle);
                GUILayout.EndVertical();
                return;
            }

            float nextPower = 1.0f + level * 1.35f;
            GUILayout.Label($"Güç  {power:0.0}  →  {nextPower:0.0}", statStyle);
            GUILayout.Space(6);

            if (!toolUpgrades.IsBiomeUnlockedForUpgrade(level))
            {
                GUILayout.FlexibleSpace();
                GUILayout.Label($"🔒  Sv.{level + 1} için Biyom {level}'i aç", warnStyle);
                GUILayout.FlexibleSpace();
                GUILayout.EndVertical();
                return;
            }

            var cost = toolUpgrades.GetNextUpgradeCost(tool);
            int ownedWood = inventory != null ? inventory.GetCountById(cost.woodId) : 0;
            int ownedStone = inventory != null ? inventory.GetCountById(cost.stoneId) : 0;

            bool hasWood = ownedWood >= cost.woodCost;
            bool hasStone = ownedStone >= cost.stoneCost;
            GUILayout.Label($"{(hasWood ? "✓" : "•")}  {cost.woodName}:  {ownedWood} / {cost.woodCost}", hasWood ? okStyle : warnStyle);
            GUILayout.Label($"{(hasStone ? "✓" : "•")}  {cost.stoneName}:  {ownedStone} / {cost.stoneCost}", hasStone ? okStyle : warnStyle);

            GUILayout.FlexibleSpace();

            bool canAfford = toolUpgrades.CanUpgrade(tool);
            if (GUILayout.Button(canAfford ? $"GELİŞTİR  →  Sv.{level + 1}" : "KAYNAK EKSİK", canAfford ? buttonReadyStyle : buttonDisabledStyle, GUILayout.Height(38)))
            {
                if (canAfford && toolUpgrades.TryUpgrade(tool))
                {
                    forgePulseTimer = 1.0f;
                    int newLevel = toolUpgrades.GetToolLevel(tool);
                    GameplayHUD.ShowNotice($"{title} Sv.{newLevel} seviyesine yükseldi!", 2.4f);
                }
            }
            GUILayout.EndVertical();
        }

        private static Texture2D MakeWoodPlankTex(int w, int h, int radius, Color topCol, Color botCol, Color borderCol, Color mossCol, bool addMossTop)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float r = Mathf.Min(radius, Mathf.Min(w, h) * 0.42f);
            for (int y = 0; y < h; y++)
            {
                float ty = y / (float)Mathf.Max(1, h - 1);
                Color baseGrad = Color.Lerp(botCol, topCol, ty);
                for (int x = 0; x < w; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Max(r - x, x - (w - 1 - r)));
                    float dy = Mathf.Max(0f, Mathf.Max(r - y, y - (h - 1 - r)));
                    float edgeDist = Mathf.Sqrt(dx * dx + dy * dy) - r;
                    if (edgeDist > 0.75f) { tex.SetPixel(x, y, Color.clear); continue; }

                    float grain = Mathf.Sin(y * 0.65f + Mathf.Sin(x * 0.14f) * 2.2f) * 0.5f + 0.5f;
                    Color c = Color.Lerp(baseGrad * 0.86f, baseGrad * 1.14f, grain);
                    c.a = baseGrad.a;

                    if (addMossTop && mossCol.a > 0.01f)
                    {
                        float mossDepth = 3.5f + Mathf.Sin(x * 0.35f) * 2.2f;
                        if (h - 1 - y < mossDepth && edgeDist <= -0.2f) c = Color.Lerp(c, mossCol, 0.78f);
                    }
                    if (edgeDist > -1.8f) c = Color.Lerp(c, borderCol, borderCol.a);
                    c.a *= Mathf.Clamp01(0.75f - edgeDist);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeCarvedStoneTex(int w, int h, int radius, Color topCol, Color botCol, Color borderCol, Color mossCol)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float r = Mathf.Min(radius, Mathf.Min(w, h) * 0.42f);
            for (int y = 0; y < h; y++)
            {
                float ty = y / (float)Mathf.Max(1, h - 1);
                Color baseGrad = Color.Lerp(botCol, topCol, ty);
                for (int x = 0; x < w; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Max(r - x, x - (w - 1 - r)));
                    float dy = Mathf.Max(0f, Mathf.Max(r - y, y - (h - 1 - r)));
                    float edgeDist = Mathf.Sqrt(dx * dx + dy * dy) - r;
                    if (edgeDist > 0.75f) { tex.SetPixel(x, y, Color.clear); continue; }

                    float hash = Mathf.Repeat(Mathf.Sin(x * 12.9898f + y * 78.233f) * 43758.5453f, 1f);
                    Color c = Color.Lerp(baseGrad * 0.88f, baseGrad * 1.14f, hash);
                    c.a = baseGrad.a;

                    if (mossCol.a > 0.01f && y > h - 6 && (x < 14 || x > w - 15))
                        c = Color.Lerp(c, mossCol, Mathf.Clamp01((y - (h - 6)) / 5f) * 0.65f);
                    if (edgeDist > -1.7f) c = Color.Lerp(c, borderCol, borderCol.a);
                    c.a *= Mathf.Clamp01(0.75f - edgeDist);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
