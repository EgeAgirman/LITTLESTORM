using LittleStorm.Core;
using LittleStorm.Player;
using LittleStorm.Progression;
using LittleStorm.Resources;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Interactive Town Hall (Belediye Binası) station in Biome 1:
    /// automatically opens a full Character Stats & World Progress panel when the player
    /// steps onto the glowing front entrance pad, and closes when stepping out.
    /// </summary>
    public class TownHallStation : MonoBehaviour
    {
        public static TownHallStation ActiveHall { get; private set; }
        public static bool IsOpen => ActiveHall != null && ActiveHall.playerInside;

        private bool playerInside;
        private PlayerStats playerStats;
        private PlayerHealth playerHealth;
        private ToolUpgradeSystem toolUpgrades;
        private CarryInventory inventory;
        private ArchipelagoWorldGenerator worldGen;
        private Light porchLight;
        private Transform padRing;
        private Vector3 padRingBaseScale;

        private GUIStyle panelStyle;
        private GUIStyle cardStyle;
        private GUIStyle headerStyle;
        private GUIStyle subStyle;
        private GUIStyle cardTitleStyle;
        private GUIStyle rowLabelStyle;
        private GUIStyle rowValueStyle;
        private GUIStyle accentValueStyle;

        public void ConfigureVisuals(Light light, Transform ring)
        {
            porchLight = light;
            padRing = ring;
            if (padRing != null) padRingBaseScale = padRing.localScale;
        }

        private void OnDisable()
        {
            playerInside = false;
            if (ActiveHall == this) ActiveHall = null;
        }

        private void Update()
        {
            if (porchLight != null)
            {
                float pulse = 0.92f + 0.08f * Mathf.Sin(Time.time * 2.4f);
                float nightMul = StormController.Instance != null
                    ? Mathf.Lerp(1.0f, 1.85f, StormController.Instance.StormStrength)
                    : 1.0f;
                porchLight.intensity = 16f * pulse * nightMul;
            }

            if (padRing != null)
            {
                float s = 1.0f + 0.05f * Mathf.Sin(Time.time * 3.0f);
                padRing.localScale = new Vector3(padRingBaseScale.x * s, padRingBaseScale.y, padRingBaseScale.z * s);
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (!other.TryGetComponent<PlayerController>(out _)) return;

            if (playerStats == null) playerStats = other.GetComponent<PlayerStats>() ?? FindAnyObjectByType<PlayerStats>();
            if (playerHealth == null) playerHealth = other.GetComponent<PlayerHealth>() ?? FindAnyObjectByType<PlayerHealth>();
            if (toolUpgrades == null) toolUpgrades = other.GetComponent<ToolUpgradeSystem>() ?? FindAnyObjectByType<ToolUpgradeSystem>();
            if (inventory == null) inventory = other.GetComponent<CarryInventory>() ?? FindAnyObjectByType<CarryInventory>();
            if (worldGen == null) worldGen = FindAnyObjectByType<ArchipelagoWorldGenerator>();

            playerInside = true;
            ActiveHall = this;
        }

        private void OnTriggerExit(Collider other)
        {
            if (!other.TryGetComponent<PlayerController>(out _)) return;

            playerInside = false;
            if (ActiveHall == this) ActiveHall = null;
        }

        private void EnsureStyles()
        {
            if (panelStyle != null) return;

            Color oakTop = new Color(0.32f, 0.14f, 0.05f, 0.99f);
            Color oakBot = new Color(0.16f, 0.07f, 0.02f, 0.99f);
            Color oakRim = new Color(0.96f, 0.72f, 0.12f, 1.00f);

            Color stoneTop = new Color(0.08f, 0.22f, 0.24f, 0.99f);
            Color stoneBot = new Color(0.04f, 0.11f, 0.13f, 0.99f);
            Color stoneRim = new Color(0.24f, 0.78f, 0.72f, 1.00f);

            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = MakeRoundedTex(96, 64, 14, oakTop, oakBot, oakRim);
            panelStyle.border = new RectOffset(16, 16, 16, 16);
            panelStyle.padding = new RectOffset(18, 18, 14, 16);

            cardStyle = new GUIStyle(GUI.skin.box);
            cardStyle.normal.background = MakeRoundedTex(80, 64, 12, stoneTop, stoneBot, stoneRim);
            cardStyle.border = new RectOffset(14, 14, 14, 14);
            cardStyle.padding = new RectOffset(14, 14, 10, 12);

            headerStyle = new GUIStyle(GUI.skin.label) { fontSize = 21, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            headerStyle.normal.textColor = new Color(1.00f, 0.86f, 0.28f);

            subStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            subStyle.normal.textColor = new Color(0.96f, 0.92f, 0.80f);

            cardTitleStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
            cardTitleStyle.normal.textColor = new Color(1.00f, 0.82f, 0.24f);

            rowLabelStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold };
            rowLabelStyle.normal.textColor = new Color(0.94f, 0.91f, 0.82f);

            rowValueStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleRight };
            rowValueStyle.normal.textColor = Color.white;

            accentValueStyle = new GUIStyle(rowValueStyle);
            accentValueStyle.normal.textColor = new Color(0.38f, 0.96f, 0.42f);
        }

        private void OnGUI()
        {
            if (!playerInside || ActiveHall != this || !GameplayHUD.IsGameStarted) return;

            EnsureStyles();

            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.65f, 2.5f);
            float virtW = Screen.width / scale;
            float virtH = Screen.height / scale;

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            float width = Mathf.Min(820f, virtW - 140f);
            float height = 340f;
            Rect rect = new Rect((virtW - width) * 0.5f, (virtH - height) * 0.5f + 24f, width, height);

            GUILayout.BeginArea(rect, panelStyle);
            GUILayout.Label("🏛  BELEDİYE BİNASI — KARAKTER İSTATİSTİKLERİ", headerStyle);
            GUILayout.Label("Tüm savaş, hasat, savunma ve dünya ilerleme kayıtların", subStyle);
            GUILayout.Space(10);

            float colW = (width - 60f) / 3f;
            GUILayout.BeginHorizontal();

            // Column 1: Combat & Tools
            GUILayout.BeginVertical(cardStyle, GUILayout.Width(colW), GUILayout.Height(240f));
            GUILayout.Label("⚔  Savaş & Aletler", cardTitleStyle);
            GUILayout.Space(6);
            float combatDmg = playerStats != null ? playerStats.CombatDamage : 18f;
            float harvestDmg = playerStats != null ? playerStats.HarvestDamage : 1f;
            float harvestMul = playerStats != null ? playerStats.HarvestPowerMultiplier : 1f;
            int axeLv = toolUpgrades != null ? toolUpgrades.AxeLevel : 1;
            float axePow = toolUpgrades != null ? toolUpgrades.AxePower : 1f;
            int pickLv = toolUpgrades != null ? toolUpgrades.PickaxeLevel : 1;
            float pickPow = toolUpgrades != null ? toolUpgrades.PickaxePower : 1f;

            DrawRow("Savaş Hasarı", $"{combatDmg:0.0}", true);
            DrawRow("Hasat Hasarı", $"{harvestDmg:0.0}", false);
            DrawRow("Hasat Çarpanı", $"x{harvestMul:0.00}", true);
            DrawRow("Balta Seviyesi", $"Sv.{axeLv}  ({axePow:0.0})", false);
            DrawRow("Kazma Seviyesi", $"Sv.{pickLv}  ({pickPow:0.0})", false);
            GUILayout.EndVertical();

            GUILayout.Space(10);

            // Column 2: Vitality, Defense & Agility
            GUILayout.BeginVertical(cardStyle, GUILayout.Width(colW), GUILayout.Height(240f));
            GUILayout.Label("💚  Can, Savunma & Hız", cardTitleStyle);
            GUILayout.Space(6);
            float curHp = playerHealth != null ? playerHealth.CurrentHealth : 100f;
            float maxHp = playerStats != null ? playerStats.MaxHealth : 100f;
            float stormRes = playerStats != null ? playerStats.StormResistance * 100f : 0f;
            float anomRes = playerStats != null ? playerStats.AnomalyResistance * 100f : 0f;
            float moveSpd = playerStats != null ? playerStats.MoveSpeed : 6.5f;
            float dashCd = playerStats != null ? playerStats.DashCooldown : 1.6f;
            int curLoad = inventory != null ? inventory.CurrentLoad : 0;
            int cap = playerStats != null ? playerStats.CarryCapacity : 16;
            float magnet = playerStats != null ? playerStats.MagnetRadius : 3.2f;

            DrawRow("Can", $"{curHp:0} / {maxHp:0}", true);
            DrawRow("Fırtına Direnci", $"%{stormRes:0}", false);
            DrawRow("Anomali Direnci", $"%{anomRes:0}", false);
            DrawRow("Hareket Hızı", $"{moveSpd:0.0}", false);
            DrawRow("Dash Bekleme", $"{dashCd:0.00}s", false);
            DrawRow("Taşıma Yükü", $"{curLoad} / {cap}", false);
            DrawRow("Mıknatıs", $"{magnet:0.0}m", false);
            GUILayout.EndVertical();

            GUILayout.Space(10);

            // Column 3: World & Story Progress
            GUILayout.BeginVertical(cardStyle, GUILayout.Width(colW), GUILayout.Height(240f));
            GUILayout.Label("🌍  Dünya & İlerleme", cardTitleStyle);
            GUILayout.Space(6);
            var story = BiomeStoryManager.Instance;
            int parcels = worldGen != null ? worldGen.UnlockedParcelCount : 1;
            int unlockedBiomes = Mathf.Max(1, Mathf.CeilToInt(parcels / (float)ArchipelagoWorldGenerator.ParcelsPerBiome));
            int repairedCores = story != null ? story.RepairedBiomeCount : 0;
            int rescuedMasters = story != null ? story.RescuedMasterCount : 0;

            DrawRow("Açılan Parsel", $"{parcels}", true);
            DrawRow("Açılan Biyom", $"{unlockedBiomes} / {BiomeCatalog.TotalBiomes}", false);
            DrawRow("Onarılan Çekirdek", $"{repairedCores} / {BiomeCatalog.TotalBiomes}", true);
            DrawRow("Kurtarılan Usta", $"{rescuedMasters} / {BiomeStoryData.TotalMasters}", true);
            GUILayout.EndVertical();

            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            GUI.matrix = prevMatrix;
        }

        private void DrawRow(string label, string value, bool accent)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, rowLabelStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label(value, accent ? accentValueStyle : rowValueStyle);
            GUILayout.EndHorizontal();
        }

        private static Texture2D MakeRoundedTex(int w, int h, int r, Color top, Color bot, Color rim)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < h; y++)
            {
                float ty = (float)y / (h - 1);
                Color grad = Color.Lerp(bot, top, ty);
                for (int x = 0; x < w; x++)
                {
                    int dx = Mathf.Max(0, Mathf.Max(r - x, x - (w - 1 - r)));
                    int dy = Mathf.Max(0, Mathf.Max(r - y, y - (h - 1 - r)));
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > r + 0.5f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                    }
                    else if (dist > r - 2.0f || x < 2 || x >= w - 2 || y < 2 || y >= h - 2)
                    {
                        tex.SetPixel(x, y, rim);
                    }
                    else
                    {
                        tex.SetPixel(x, y, grad);
                    }
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
