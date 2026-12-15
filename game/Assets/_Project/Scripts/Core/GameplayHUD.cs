using LittleStorm.Data;
using LittleStorm.Player;
using LittleStorm.Progression;
using LittleStorm.Resources;
using LittleStorm.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace LittleStorm.Core
{
    /// <summary>
    /// Clean runtime HUD and Title Screen overlay for the 50-biome archipelago.
    /// Displays a "Click to Start" entry screen on launch, then shows active & previous
    /// biome resources, tool levels, day/night status, and gameplay notices.
    /// </summary>
    public class GameplayHUD : MonoBehaviour
    {
        private static string noticeMessage;
        private static float noticeTimer;

        public static bool IsGameStarted { get; private set; }

        [SerializeField] private CarryInventory inventory;
        [SerializeField] private ToolUpgradeSystem toolUpgrades;

        private PlayerHealth playerHealth;
        private PlayerStats playerStats;
        private float displayedHealthNorm = 1f;
        private float damageTrailNorm = 1f;
        private float titleFadeAlpha = 1f;
        private float titleOpenUnscaledTime;
        private bool isArchiveOpen;
        private bool isSettingsOpen;
        private bool isMarketOpen;
        private bool isBagOpen;
        private bool isIntroStoryOpen;
        private int introStoryPage;
        private int lastAnnouncedAct = -1;
        private bool showAboutSection;
        private Vector2 archiveScroll;
        private Vector2 bagScroll;
        private const string AboutPlaceholderText = "Hakkımda metni buraya eklenecek.";

        private static readonly (string title, string body)[] IntroStoryPages =
        {
            (
                "BÖLÜM I — PARÇALANAN BİYOSFER",
                "Bir zamanlar tüm ormanları, dağları ve denizleri bir arada tutan Kadim Biyosfer parçalandı.\nBüyük Fırtına hızla yaklaşıyor ve geriye kalan adaları tek tek yutmaya çalışıyor..."
            ),
            (
                "50 BİYOM & 10 KAYIP USTA",
                "Her biyomun son (8.) parselinde bozulmuş bir Çekirdek ve onu koruyan muhafızlar var.\nHer 5 biyomda bir, fırtınada kaybolmuş kadim bir Usta seni bekliyor — onları kurtarırsan sana kalıcı güçler verecekler."
            ),
            (
                "GÖREVİN BAŞLIYOR",
                "Ağaç kes, taş topla ve Demirci Tezgâhı'nda baltanla kazmanı güçlendir.\nYeni adaları aç, Çekirdekleri onar ve Büyük Fırtına'yı sonsuza dek durdur!"
            )
        };

        private GUIStyle panelStyle;
        private GUIStyle pillStyle;
        private GUIStyle pillWarmStyle;
        private GUIStyle pillDangerStyle;
        private GUIStyle pillSafeStyle;
        private GUIStyle titleStyle;
        private GUIStyle textStyle;
        private GUIStyle mutedStyle;
        private GUIStyle accentStyle;
        private GUIStyle warnStyle;
        private GUIStyle safeStyle;
        private GUIStyle noticeStyle;
        private GUIStyle storyCardStyle;
        private GUIStyle smallButtonStyle;
        private GUIStyle hpLabelStyle;
        private GUIStyle hpBgStyle;
        private GUIStyle hpFillStyle;
        private GUIStyle hpWarnFillStyle;
        private GUIStyle hpLowFillStyle;
        private GUIStyle hpTrailStyle;
        private GUIStyle centerBoldStyle;
        private GUIStyle centerSubStyle;
        private GUIStyle darkHeaderStyle;
        private GUIStyle closeButtonStyle;
        private GUIStyle toggleOnStyle;
        private GUIStyle toggleOffStyle;
        private GUIStyle chipStyle;
        private Texture2D modalBackdropTex;
        private Texture2D accentBarTex;
        private Texture2D goldAccentBarTex;
        private Texture2D scanGlowTex;
        private Texture2D heartIconTex;
        private Texture2D hpBgTex;
        private Texture2D hpFillTex;
        private Texture2D hpWarnFillTex;
        private Texture2D hpLowFillTex;
        private Texture2D hpTrailTex;
        private Texture2D dividerTex;
        private Texture2D woodDotTex;
        private Texture2D stoneDotTex;
        private Texture2D progressBgTex;
        private Texture2D progressFillTex;

        private GUIStyle overlayBgStyle;
        private GUIStyle splashCardStyle;
        private GUIStyle gameTitleStyle;

        private const string PrefTutorialDone = "LS_TutorialDone";
        private bool confirmNewGame;
        private bool tutorialDone;
        private int tutorialStep; // 0 = Move, 1 = Harvest, 2 = Unlock Parcel
        private Vector3 tutorialStartPos;
        private bool tutorialPosCaptured;
        private Transform cachedPlayerTransform;
        private ArchipelagoWorldGenerator cachedWorldGen;
        private GUIStyle gameSubtitleStyle;
        private GUIStyle splashHintStyle;
        private GUIStyle startButtonStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsGameStarted = false;
            noticeMessage = null;
            noticeTimer = 0f;
        }

        public static void ShowNotice(string message, float duration = 2.0f)
        {
            noticeMessage = message;
            noticeTimer = duration;
        }

        private void Awake()
        {
            IsGameStarted = false;
            titleFadeAlpha = 1f;
            titleOpenUnscaledTime = Time.unscaledTime;
            Time.timeScale = 0f;
        }

        private void Start()
        {
            if (inventory == null) inventory = FindAnyObjectByType<CarryInventory>();
            if (toolUpgrades == null) toolUpgrades = FindAnyObjectByType<ToolUpgradeSystem>();
            playerHealth = FindAnyObjectByType<PlayerHealth>();
            playerStats = FindAnyObjectByType<PlayerStats>();
        }

        private void OnDestroy()
        {
            Time.timeScale = 1f;
        }

        private void Update()
        {
            if (playerHealth != null)
            {
                float target = Mathf.Clamp01(playerHealth.NormalizedHealth);
                displayedHealthNorm = Mathf.Lerp(displayedHealthNorm, target, Time.unscaledDeltaTime * 14f);
                if (damageTrailNorm < displayedHealthNorm)
                    damageTrailNorm = displayedHealthNorm;
                else
                    damageTrailNorm = Mathf.Lerp(damageTrailNorm, displayedHealthNorm, Time.unscaledDeltaTime * 3.5f);
            }

            if (IsGameStarted && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
            {
                isSettingsOpen = !isSettingsOpen;
                if (isSettingsOpen)
                {
                    isArchiveOpen = false;
                    isMarketOpen = false;
                    isBagOpen = false;
                }
            }
            if (IsGameStarted && Keyboard.current != null && Keyboard.current.bKey.wasPressedThisFrame)
            {
                isBagOpen = !isBagOpen;
                if (isBagOpen)
                {
                    isArchiveOpen = false;
                    isMarketOpen = false;
                    isSettingsOpen = false;
                }
            }

            // Direct New Input System click/tap fallback for Start button on Title Screen
            if (!IsGameStarted && TryGetPointerDownGuiPos(out Vector2 guiPos, out float virtW, out float virtH, out _))
            {
                if (Time.unscaledTime - titleOpenUnscaledTime > 0.20f)
                {
                    float cardH = 340f;
                    float cy = (virtH - cardH) * 0.5f;
                    Rect btnRect = new Rect((virtW - 280f) * 0.5f, cy + 224f, 280f, 58f);
                    if (btnRect.Contains(guiPos))
                    {
                        StartGame();
                        return;
                    }
                }
            }

            if (!IsGameStarted)
            {
                if (isSettingsOpen) return;

                if (Time.unscaledTime - titleOpenUnscaledTime > 0.20f)
                {
                    if (Keyboard.current != null && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.numpadEnterKey.wasPressedThisFrame || Keyboard.current.spaceKey.wasPressedThisFrame))
                    {
                        StartGame();
                        return;
                    }
                }
                return;
            }

            if (titleFadeAlpha > 0f)
            {
                titleFadeAlpha = Mathf.MoveTowards(titleFadeAlpha, 0f, Time.unscaledDeltaTime * 3.2f);
            }

            // True Pause when Settings/Pause modal is open during gameplay
            float desiredTimeScale = isSettingsOpen ? 0f : 1f;
            if (!Mathf.Approximately(Time.timeScale, desiredTimeScale))
            {
                Time.timeScale = desiredTimeScale;
            }

            if (noticeTimer > 0f) noticeTimer -= Time.unscaledDeltaTime;

            UpdateTutorialProgress();

            if (Keyboard.current != null && Keyboard.current.jKey.wasPressedThisFrame)
            {
                isArchiveOpen = !isArchiveOpen;
                if (isArchiveOpen) isSettingsOpen = false;
            }
        }

        private static bool TryGetPointerDownGuiPos(out Vector2 guiPos, out float virtW, out float virtH, out float scale)
        {
            scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.65f, 2.5f);
            virtW = Screen.width / scale;
            virtH = Screen.height / scale;
            guiPos = Vector2.zero;

            if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame)
            {
                Vector2 sp = Touchscreen.current.primaryTouch.position.ReadValue();
                guiPos = new Vector2(sp.x / scale, (Screen.height - sp.y) / scale);
                return true;
            }
            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                Vector2 sp = Mouse.current.position.ReadValue();
                guiPos = new Vector2(sp.x / scale, (Screen.height - sp.y) / scale);
                return true;
            }
            return false;
        }

        private void StartGame()
        {
            if (IsGameStarted) return;
            IsGameStarted = true;
            isIntroStoryOpen = true;
            introStoryPage = 0;
            Time.timeScale = 1f;
        }

        private void EnsureStyles()
        {
            if (panelStyle != null && overlayBgStyle != null && splashCardStyle != null && startButtonStyle != null) return;

            // Palette: Rich Deep Mahogany-Oak, Deep Forest-Teal Slate, Saturated Emerald & Burnished Gold
            Color oakTop = new Color(0.32f, 0.14f, 0.05f, 0.99f);
            Color oakBot = new Color(0.16f, 0.07f, 0.02f, 0.99f);
            Color oakRim = new Color(0.96f, 0.72f, 0.12f, 1.00f);

            Color stoneTop = new Color(0.08f, 0.22f, 0.24f, 0.99f);
            Color stoneBot = new Color(0.04f, 0.11f, 0.13f, 0.99f);
            Color stoneRim = new Color(0.24f, 0.78f, 0.72f, 1.00f);
            Color mossAccent = new Color(0.20f, 0.84f, 0.28f, 1.00f);

            Color creamText = new Color(1.00f, 0.97f, 0.88f, 1f);
            Color warmSubText = new Color(0.96f, 0.82f, 0.50f, 1f);
            Color leafLight = new Color(0.36f, 0.96f, 0.38f, 1f);
            Color amberSun = new Color(1.00f, 0.80f, 0.16f, 1f);
            Color berryWarn = new Color(1.00f, 0.32f, 0.28f, 1f);

            // Main panels: Sunlit Golden-Oak Wood with vibrant emerald moss accent
            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = MakeWoodPlankTex(96, 64, 12, oakTop, oakBot, oakRim, mossAccent, true);
            panelStyle.border = new RectOffset(16, 16, 16, 16);
            panelStyle.padding = new RectOffset(14, 14, 10, 12);

            // Stone pill: Vivid Azure-Teal Carved Stone
            pillStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleLeft, fontSize = 15, fontStyle = FontStyle.Bold };
            pillStyle.normal.background = MakeCarvedStoneTex(64, 36, 10, stoneTop, stoneBot, stoneRim, mossAccent);
            pillStyle.border = new RectOffset(12, 12, 12, 12);
            pillStyle.padding = new RectOffset(10, 10, 4, 4);
            pillStyle.normal.textColor = creamText;

            // Wood chip: Sunlit Golden-Oak Plaque
            chipStyle = new GUIStyle(pillStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 15 };
            chipStyle.normal.background = MakeWoodPlankTex(64, 34, 9, oakTop, oakBot, oakRim, Color.clear, false);
            chipStyle.normal.textColor = creamText;

            // Rich Amber-Gold Sun/Warning plaque
            pillWarmStyle = new GUIStyle(pillStyle);
            pillWarmStyle.normal.background = MakeWoodPlankTex(
                64, 36, 10,
                new Color(0.84f, 0.42f, 0.04f, 0.99f),
                new Color(0.54f, 0.22f, 0.02f, 0.99f),
                new Color(1.00f, 0.80f, 0.16f, 1.00f),
                Color.clear, false);
            pillWarmStyle.normal.textColor = creamText;

            // Storm / Danger deep crimson stone plaque
            pillDangerStyle = new GUIStyle(pillStyle);
            pillDangerStyle.normal.background = MakeCarvedStoneTex(
                64, 36, 10,
                new Color(0.76f, 0.10f, 0.14f, 0.99f),
                new Color(0.46f, 0.04f, 0.07f, 0.99f),
                new Color(1.00f, 0.38f, 0.32f, 1.00f),
                Color.clear);
            pillDangerStyle.normal.textColor = creamText;

            // Rich Saturated Forest Emerald Safe plaque
            pillSafeStyle = new GUIStyle(pillStyle);
            pillSafeStyle.normal.background = MakeWoodPlankTex(
                64, 36, 10,
                new Color(0.12f, 0.62f, 0.20f, 0.99f),
                new Color(0.05f, 0.36f, 0.10f, 0.99f),
                new Color(0.48f, 0.96f, 0.36f, 1.00f),
                Color.clear, false);
            pillSafeStyle.normal.textColor = creamText;

            // Deep Saturated Forest Emerald Header Bar
            darkHeaderStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleLeft, fontSize = 18, fontStyle = FontStyle.Bold };
            darkHeaderStyle.normal.background = MakeWoodPlankTex(
                96, 40, 10,
                new Color(0.08f, 0.44f, 0.18f, 0.99f),
                new Color(0.04f, 0.24f, 0.09f, 0.99f),
                oakRim,
                Color.clear, false);
            darkHeaderStyle.border = new RectOffset(12, 12, 10, 10);
            darkHeaderStyle.padding = new RectOffset(14, 14, 6, 6);
            darkHeaderStyle.normal.textColor = new Color(1.00f, 0.99f, 0.86f);

            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
            titleStyle.normal.textColor = creamText;

            textStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
            textStyle.normal.textColor = creamText;

            mutedStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold };
            mutedStyle.normal.textColor = warmSubText;

            accentStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            accentStyle.normal.textColor = amberSun;

            warnStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            warnStyle.normal.textColor = berryWarn;

            safeStyle = new GUIStyle(GUI.skin.label) { fontSize = 15, fontStyle = FontStyle.Bold };
            safeStyle.normal.textColor = leafLight;

            centerBoldStyle = new GUIStyle(titleStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 18 };
            centerSubStyle = new GUIStyle(mutedStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 14 };

            noticeStyle = new GUIStyle(GUI.skin.box) { fontSize = 18, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            noticeStyle.normal.background = MakeWoodPlankTex(
                96, 44, 12,
                new Color(0.10f, 0.22f, 0.38f, 0.99f),
                new Color(0.05f, 0.11f, 0.22f, 0.99f),
                oakRim,
                mossAccent, true);
            noticeStyle.border = new RectOffset(16, 16, 12, 12);
            noticeStyle.normal.textColor = creamText;

            storyCardStyle = new GUIStyle(GUI.skin.box) { wordWrap = true };
            storyCardStyle.normal.background = MakeWoodPlankTex(96, 64, 14, oakTop, oakBot, oakRim, mossAccent, true);
            storyCardStyle.border = new RectOffset(18, 18, 18, 18);
            storyCardStyle.padding = new RectOffset(20, 20, 16, 18);

            // Warm Oak & Forest Moss Action Buttons
            smallButtonStyle = new GUIStyle(GUI.skin.button) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            smallButtonStyle.normal.background = MakeWoodPlankTex(
                64, 34, 9,
                new Color(0.48f, 0.22f, 0.06f, 0.99f),
                new Color(0.28f, 0.11f, 0.02f, 0.99f),
                oakRim,
                Color.clear, false);
            smallButtonStyle.hover.background = MakeWoodPlankTex(
                64, 34, 9,
                new Color(0.14f, 0.68f, 0.22f, 1.00f),
                new Color(0.06f, 0.40f, 0.12f, 1.00f),
                new Color(0.54f, 0.98f, 0.42f, 1.00f),
                Color.clear, false);
            smallButtonStyle.active.background = smallButtonStyle.hover.background;
            smallButtonStyle.border = new RectOffset(12, 12, 10, 10);
            smallButtonStyle.normal.textColor = creamText;
            smallButtonStyle.hover.textColor = Color.white;

            closeButtonStyle = new GUIStyle(smallButtonStyle) { fontSize = 16 };
            closeButtonStyle.normal.background = MakeCarvedStoneTex(
                36, 36, 8,
                new Color(0.58f, 0.18f, 0.18f, 0.98f),
                new Color(0.40f, 0.10f, 0.10f, 0.99f),
                new Color(0.84f, 0.48f, 0.44f, 0.90f),
                Color.clear);
            closeButtonStyle.hover.background = MakeCarvedStoneTex(
                36, 36, 8,
                new Color(0.74f, 0.24f, 0.22f, 1f),
                new Color(0.52f, 0.14f, 0.14f, 1f),
                Color.white,
                Color.clear);
            closeButtonStyle.normal.textColor = creamText;

            toggleOnStyle = new GUIStyle(pillSafeStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 15 };
            toggleOffStyle = new GUIStyle(pillDangerStyle) { alignment = TextAnchor.MiddleCenter, fontSize = 15 };

            hpLabelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 15, fontStyle = FontStyle.Bold };
            hpLabelStyle.normal.textColor = creamText;

            hpBgTex = MakeCarvedStoneTex(48, 30, 12, stoneTop, stoneBot, stoneRim, mossAccent);
            hpBgStyle = new GUIStyle(GUI.skin.box);
            hpBgStyle.normal.background = hpBgTex;
            hpBgStyle.border = new RectOffset(14, 14, 12, 12);

            hpFillTex = MakeRoundedLeafBarTex(40, 26, 10, new Color(0.18f, 0.86f, 0.26f, 1f), new Color(0.06f, 0.56f, 0.14f, 1f));
            hpWarnFillTex = MakeRoundedLeafBarTex(40, 26, 10, new Color(0.98f, 0.68f, 0.06f, 1f), new Color(0.82f, 0.38f, 0.02f, 1f));
            hpLowFillTex = MakeRoundedLeafBarTex(40, 26, 10, new Color(0.94f, 0.16f, 0.18f, 1f), new Color(0.64f, 0.04f, 0.08f, 1f));
            hpTrailTex = MakeRoundedLeafBarTex(40, 26, 10, new Color(1.00f, 0.98f, 0.72f, 0.92f), new Color(0.98f, 0.88f, 0.50f, 0.85f));

            hpFillStyle = new GUIStyle(GUI.skin.box) { border = new RectOffset(11, 11, 10, 10) };
            hpFillStyle.normal.background = hpFillTex;
            hpWarnFillStyle = new GUIStyle(GUI.skin.box) { border = new RectOffset(11, 11, 10, 10) };
            hpWarnFillStyle.normal.background = hpWarnFillTex;
            hpLowFillStyle = new GUIStyle(GUI.skin.box) { border = new RectOffset(11, 11, 10, 10) };
            hpLowFillStyle.normal.background = hpLowFillTex;
            hpTrailStyle = new GUIStyle(GUI.skin.box) { border = new RectOffset(11, 11, 10, 10) };
            hpTrailStyle.normal.background = hpTrailTex;

            dividerTex = MakeTex(new Color(1.00f, 0.84f, 0.44f, 0.48f));
            modalBackdropTex = MakeTex(new Color(0.04f, 0.10f, 0.08f, 0.58f));
            accentBarTex = MakeTex(mossAccent);
            goldAccentBarTex = MakeTex(amberSun);
            scanGlowTex = MakeTex(new Color(0.10f, 1.00f, 0.40f, 0.38f));

            // Custom hand-drawn procedural nature icons (Wood Log, Granite Rock, Ruby Heart)
            woodDotTex = MakeLogIconTex(24);
            stoneDotTex = MakeRockIconTex(24);
            heartIconTex = MakeHeartIconTex(24);

            progressBgTex = MakeCarvedStoneTex(32, 10, 4, stoneTop, stoneBot, stoneRim, Color.clear);
            progressFillTex = MakeLeafBarTex(32, 10, new Color(0.36f, 0.80f, 0.38f, 1f), new Color(0.20f, 0.62f, 0.42f, 1f));

            overlayBgStyle = new GUIStyle();
            overlayBgStyle.normal.background = MakeVerticalGradientTex(
                new Color(0.08f, 0.14f, 0.09f, 0.46f),
                new Color(0.05f, 0.07f, 0.04f, 0.78f));

            splashCardStyle = new GUIStyle(GUI.skin.box);
            splashCardStyle.normal.background = MakeWoodPlankTex(96, 96, 18, oakTop, oakBot, oakRim, mossAccent, true);
            splashCardStyle.border = new RectOffset(22, 22, 22, 22);
            splashCardStyle.padding = new RectOffset(32, 32, 28, 28);

            gameTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 60,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            gameTitleStyle.normal.textColor = new Color(1.00f, 0.90f, 0.56f);

            gameSubtitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            gameSubtitleStyle.normal.textColor = leafLight;

            splashHintStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 17,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true
            };
            splashHintStyle.normal.textColor = new Color(1.00f, 0.99f, 0.96f, 1f);

            startButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 23,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            startButtonStyle.normal.background = MakeWoodPlankTex(
                64, 48, 14,
                new Color(0.12f, 0.66f, 0.22f, 1f),
                new Color(0.05f, 0.38f, 0.11f, 1f),
                new Color(0.54f, 0.98f, 0.42f, 1.00f),
                Color.clear, false);
            startButtonStyle.hover.background = MakeWoodPlankTex(
                64, 48, 14,
                new Color(0.18f, 0.80f, 0.28f, 1f),
                new Color(0.08f, 0.50f, 0.15f, 1f),
                Color.white,
                Color.clear, false);
            startButtonStyle.active.background = startButtonStyle.hover.background;
            startButtonStyle.border = new RectOffset(18, 18, 14, 14);
            startButtonStyle.normal.textColor = Color.white;
            startButtonStyle.hover.textColor = Color.white;
        }

        private void OnGUI()
        {
            EnsureStyles();

            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.65f, 2.5f);
            float virtW = Screen.width / scale;
            float virtH = Screen.height / scale;

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            if (IsGameStarted)
            {
                DrawGameplayHUD(virtW, virtH, scale);
                if (!isIntroStoryOpen && !isSettingsOpen && !isMarketOpen && !isBagOpen && !isArchiveOpen && !tutorialDone)
                {
                    DrawTutorialBanner(virtW, virtH);
                }
            }

            if (!IsGameStarted || titleFadeAlpha > 0.01f)
            {
                DrawTitleScreen(virtW, virtH);
            }

            if (IsGameStarted && isIntroStoryOpen)
            {
                DrawIntroStoryModal(virtW, virtH);
            }
            else if (IsGameStarted && isSettingsOpen)
            {
                DrawSettingsModal(virtW, virtH);
            }
            else if (IsGameStarted && isMarketOpen)
            {
                DrawMarketModal(virtW, virtH);
            }
            else if (IsGameStarted && isBagOpen)
            {
                DrawBagModal(virtW, virtH);
            }

            GUI.matrix = prevMatrix;
        }

        private void DrawTitleScreen(float virtW, float virtH)
        {
            Color prevColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, titleFadeAlpha);

            // Translucent atmospheric backdrop so the live 3D island shines behind the title
            GUI.Box(new Rect(0f, 0f, virtW, virtH), GUIContent.none, overlayBgStyle);

            float cardW = Mathf.Min(610f, virtW - 80f);
            float cardH = 348f;
            float cx = (virtW - cardW) * 0.5f;
            float cy = (virtH - cardH) * 0.5f;

            GUI.Box(new Rect(cx, cy, cardW, cardH), GUIContent.none, splashCardStyle);

            // Top forest emblem badge
            float badgeW = 300f;
            GUI.Box(new Rect((virtW - badgeW) * 0.5f, cy + 20f, badgeW, 30f), "  🌿   50 DOĞA BİYOMU  •  AĞAÇ & TAŞ", darkHeaderStyle);

            // Hero Title with deep wood-carved shadow
            Rect titleRect = new Rect(cx, cy + 64f, cardW, 64f);
            GUI.color = new Color(0.08f, 0.04f, 0.02f, 0.65f * titleFadeAlpha);
            GUI.Label(new Rect(titleRect.x, titleRect.y + 3f, titleRect.width, titleRect.height), "LITTLE STORM", gameTitleStyle);
            GUI.color = new Color(1f, 1f, 1f, titleFadeAlpha);
            GUI.Label(titleRect, "LITTLE STORM", gameTitleStyle);

            GUI.Label(new Rect(cx + 24f, cy + 128f, cardW - 48f, 26f), "Parçalanmış Doğayı Onar, Ormanları & Kayıp Ustaları Kurtar", gameSubtitleStyle);

            // 3 natural wood/stone feature chips
            float chipW = 166f;
            float gap = 12f;
            float totalChipW = chipW * 3f + gap * 2f;
            float chipX = (virtW - totalChipW) * 0.5f;
            float chipY = cy + 166f;
            GUI.Box(new Rect(chipX, chipY, chipW, 32f), "🌲  50 Benzersiz Biyom", pillStyle);
            GUI.Box(new Rect(chipX + chipW + gap, chipY, chipW, 32f), "🪓  11 Balta & Kazma", chipStyle);
            GUI.Box(new Rect(chipX + (chipW + gap) * 2f, chipY, chipW, 32f), "🪨  10 Kayıp Usta", pillStyle);

            // Lush Forest Green Start Button
            float pulse = 0.92f + 0.08f * Mathf.Sin(Time.unscaledTime * 3.8f);
            float btnW = 290f;
            float btnH = 58f;
            Rect btnRect = new Rect((virtW - btnW) * 0.5f, cy + 220f, btnW, btnH);
            GUI.color = new Color(1f, 1f, 1f, titleFadeAlpha * pulse);
            if (GUI.Button(btnRect, "▶   MACERAYA BAŞLA", startButtonStyle))
            {
                StartGame();
            }
            GUI.color = new Color(1f, 1f, 1f, titleFadeAlpha);

            GUI.Label(new Rect(cx, cy + 294f, cardW, 24f), "Sol Joystick: Hareket   •   Sağ Buton: Dash", centerSubStyle);

            GUI.color = prevColor;
        }

        private void DrawGameplayHUD(float virtW, float virtH, float scale)
        {
            var story = BiomeStoryManager.Instance;
            var anomalyCtrl = BiomeAnomalyController.Instance;

            int unlockedBiomeIdx = toolUpgrades != null ? toolUpgrades.HighestUnlockedBiomeIndex : 0;
            int standingBiomeIdx = story != null ? story.CurrentPlayerBiomeIndex : unlockedBiomeIdx;
            BiomeSpec standingBiome = BiomeCatalog.GetBiome(standingBiomeIdx);
            StoryActSpec act = BiomeStoryData.GetActForBiome(standingBiomeIdx);

            // ── TOP-LEFT: Carved Wood & Mossy Stone Survival Cluster ──
            float safeLeft = Screen.safeArea.xMin / scale;
            float safeRight = (Screen.width - Screen.safeArea.xMax) / scale;
            float lx = safeLeft + 16f;
            float ly = 14f;
            float rowW = 276f;

            // 1. 9-Sliced Mossy Stone Vitality Bar (100% edge-to-edge 9-sliced fill + clean heart icon)
            if (playerHealth != null)
            {
                Rect hpRect = new Rect(lx, ly, rowW, 30f);
                GUI.Box(hpRect, GUIContent.none, hpBgStyle);

                float barLeft = hpRect.x + 2f;
                float barTop = hpRect.y + 2f;
                float barW = hpRect.width - 4f;
                float barH = hpRect.height - 4f;

                float trailW = Mathf.Max(0f, barW * damageTrailNorm);
                if (trailW > 4f)
                {
                    GUI.Box(new Rect(barLeft, barTop, trailW, barH), GUIContent.none, hpTrailStyle);
                }
                float fillW = Mathf.Max(0f, barW * displayedHealthNorm);
                if (fillW > 4f)
                {
                    GUIStyle activeHpStyle = displayedHealthNorm > 0.50f
                        ? hpFillStyle
                        : (displayedHealthNorm > 0.25f ? hpWarnFillStyle : hpLowFillStyle);
                    GUI.Box(new Rect(barLeft, barTop, fillW, barH), GUIContent.none, activeHpStyle);
                }

                if (heartIconTex != null)
                {
                    GUI.DrawTexture(new Rect(hpRect.x + 8f, hpRect.y + 5f, 20f, 20f), heartIconTex);
                }
                GUI.Label(hpRect, $"{Mathf.CeilToInt(playerHealth.CurrentHealth)} / {Mathf.CeilToInt(playerHealth.MaxHealth)}", hpLabelStyle);
                ly += 36f;
            }

            // 2. Handcrafted Wood Log & Stone Rock Pouches (Custom Drawn Icons!)
            if (inventory != null)
            {
                BiomeSpec activeSpec = BiomeCatalog.GetBiome(unlockedBiomeIdx);
                int woodCount = inventory.GetCountById(activeSpec.WoodId);
                int stoneCount = inventory.GetCountById(activeSpec.StoneId);

                Rect woodRect = new Rect(lx, ly, 134f, 34f);
                Rect stoneRect = new Rect(lx + 142f, ly, 134f, 34f);

                // Wood resource on oak plaque
                GUI.Box(woodRect, GUIContent.none, chipStyle);
                if (woodDotTex != null) GUI.DrawTexture(new Rect(woodRect.x + 8f, woodRect.y + 6f, 22f, 22f), woodDotTex);
                GUI.Label(new Rect(woodRect.x + 34f, woodRect.y + 6f, woodRect.width - 38f, 22f), $"{activeSpec.WoodName}: {woodCount}", textStyle);

                // Stone resource on chiseled mossy stone plaque
                GUI.Box(stoneRect, GUIContent.none, pillStyle);
                if (stoneDotTex != null) GUI.DrawTexture(new Rect(stoneRect.x + 8f, stoneRect.y + 6f, 22f, 22f), stoneDotTex);
                GUI.Label(new Rect(stoneRect.x + 34f, stoneRect.y + 6f, stoneRect.width - 38f, 22f), $"{activeSpec.StoneName}: {stoneCount}", textStyle);
                ly += 40f;

                if (unlockedBiomeIdx > 0)
                {
                    BiomeSpec prev = BiomeCatalog.GetBiome(unlockedBiomeIdx - 1);
                    int pw = inventory.GetCountById(prev.WoodId);
                    int ps = inventory.GetCountById(prev.StoneId);
                    if (pw > 0 || ps > 0)
                    {
                        GUI.Box(new Rect(lx, ly, rowW, 26f), $"  B.{unlockedBiomeIdx}  {prev.WoodName}: {pw}  ·  {prev.StoneName}: {ps}", pillStyle);
                        ly += 32f;
                    }
                }
            }

            // 3. Carved Oak Axe & Chiseled Stone Pickaxe Tool Tags
            if (toolUpgrades != null)
            {
                GUI.Box(new Rect(lx, ly, 134f, 28f), $"🪓  Balta  Sv.{toolUpgrades.AxeLevel}", chipStyle);
                GUI.Box(new Rect(lx + 142f, ly, 134f, 28f), $"  ⛏  Kazma  Sv.{toolUpgrades.PickaxeLevel}", pillStyle);
                ly += 34f;
            }

            // 4. Contextual Nature Status Banner
            if (ToolShopStation.ActiveShop != null)
            {
                GUI.Box(new Rect(lx, ly, rowW, 28f), "  🌿  Demirci Tezgâhı Açık", pillSafeStyle);
            }
            else if (anomalyCtrl != null && anomalyCtrl.ActiveAnomaly != BiomeAnomalyType.None && !anomalyCtrl.IsProtectedByTower && !anomalyCtrl.IsInRepairedSanctuary)
            {
                GUI.Box(new Rect(lx, ly, rowW, 28f), $"  ▲  {BiomeStoryData.GetAnomalyDisplayName(anomalyCtrl.ActiveAnomaly)} (-{anomalyCtrl.CurrentTotalDps:0.0}/s)", pillDangerStyle);
            }

            // ── TOP-CENTER: Carved Wooden Trail Signpost with Mossy Vine Progress ──
            float signW = 390f;
            Rect signRect = new Rect((virtW - signW) * 0.5f, 12f, signW, 64f);
            GUI.Box(signRect, GUIContent.none, panelStyle);

            int repaired = story != null ? story.RepairedBiomeCount : 0;
            int rescued = story != null ? story.RescuedMasterCount : 0;
            GUI.Label(new Rect(signRect.x, signRect.y + 6f, signRect.width, 24f), $"🌿  BİYOM {standingBiomeIdx + 1}  ·  {standingBiome.BiomeName}", centerBoldStyle);
            GUI.Label(new Rect(signRect.x, signRect.y + 29f, signRect.width, 20f), $"Çekirdek {repaired}/50   •   Usta {rescued}/10", centerSubStyle);

            Rect progBg = new Rect(signRect.x + 22f, signRect.y + signRect.height - 10f, signRect.width - 44f, 5f);
            GUI.DrawTexture(progBg, progressBgTex);
            float progW = progBg.width * Mathf.Clamp01((standingBiomeIdx + 1f) / BiomeCatalog.TotalBiomes);
            if (progW > 1f) GUI.DrawTexture(new Rect(progBg.x, progBg.y, progW, progBg.height), progressFillTex);

            // ── TOP-RIGHT: Wooden Plaque Buttons (Çanta, Market, Arşiv, Ayarlar) + Nature Weather Plaque ──
            float btnW = 86f;
            float btnGap = 6f;
            float dockW = btnW * 4f + btnGap * 3f;
            float rx = virtW - safeRight - dockW - 16f;
            float ry = 14f;
            if (GUI.Button(new Rect(rx, ry, btnW, 34f), isBagOpen ? "✕ Çanta" : "🎒 Çanta", smallButtonStyle))
            {
                isBagOpen = !isBagOpen;
                if (isBagOpen) { isArchiveOpen = false; isSettingsOpen = false; isMarketOpen = false; }
            }
            if (GUI.Button(new Rect(rx + (btnW + btnGap), ry, btnW, 34f), isMarketOpen ? "✕ Market" : "🛒 Market", smallButtonStyle))
            {
                isMarketOpen = !isMarketOpen;
                if (isMarketOpen) { isArchiveOpen = false; isSettingsOpen = false; isBagOpen = false; }
            }
            if (GUI.Button(new Rect(rx + (btnW + btnGap) * 2f, ry, btnW, 34f), isArchiveOpen ? "✕ Arşiv" : "📜 Arşiv", smallButtonStyle))
            {
                isArchiveOpen = !isArchiveOpen;
                if (isArchiveOpen) { isSettingsOpen = false; isMarketOpen = false; isBagOpen = false; }
            }
            if (GUI.Button(new Rect(rx + (btnW + btnGap) * 3f, ry, btnW, 34f), isSettingsOpen ? "✕ Ayar" : "⚙ Ayarlar", smallButtonStyle))
            {
                isSettingsOpen = !isSettingsOpen;
                if (isSettingsOpen) { isArchiveOpen = false; isMarketOpen = false; isBagOpen = false; }
            }

            if (StormController.Instance != null)
            {
                StormPhase phase = StormController.Instance.CurrentPhase;
                int sec = Mathf.CeilToInt(StormController.Instance.PhaseTimeRemaining);
                string label = phase switch
                {
                    StormPhase.Calm => $"  ☀  Sakin Doğa  ·  {sec}s",
                    StormPhase.Warning => $"  ⚡  Fırtına Yaklaşıyor  ·  {sec}s",
                    StormPhase.ActiveStorm => $"  ⛈  FIRTINA  ·  {sec}s",
                    _ => ""
                };
                GUIStyle wStyle = phase == StormPhase.ActiveStorm ? pillDangerStyle : (phase == StormPhase.Warning ? pillWarmStyle : pillSafeStyle);
                GUI.Box(new Rect(rx, ry + 40f, dockW, 32f), label, wStyle);
            }

            // Live Act Transition Celebration
            if (story != null)
            {
                if (lastAnnouncedAct == -1) lastAnnouncedAct = act.ActNumber;
                else if (act.ActNumber != lastAnnouncedAct)
                {
                    lastAnnouncedAct = act.ActNumber;
                    story.ShowStoryBanner(act.ActTitle, act.ActSummary, 7.5f);
                }
            }

            // Compact Live Quest Tracker right below the weather plaque
            if (!isIntroStoryOpen)
            {
                bool curRepaired = story != null && story.IsBiomeRepaired(standingBiomeIdx);
                string objectiveLine = curRepaired
                    ? $"🎯  Biyom {Mathf.Min(BiomeCatalog.TotalBiomes, standingBiomeIdx + 2)} kapısını aç"
                    : $"🎯  Biyom {standingBiomeIdx + 1} Çekirdeğini onar";

                string masterHint = "";
                for (int mIdx = 0; mIdx < BiomeStoryData.TotalMasters; mIdx++)
                {
                    MasterNpcSpec ms = BiomeStoryData.GetMaster(mIdx);
                    if (story != null && story.IsMasterRescued(mIdx)) continue;
                    masterHint = ms.RescueBiomeIndex == standingBiomeIdx
                        ? $"★  Usta {ms.Name} bu biyomda!"
                        : $"✦  Sonraki Usta: Biyom {ms.RescueBiomeIndex + 1} ({ms.Name})";
                    break;
                }
                if (string.IsNullOrEmpty(masterHint)) masterHint = "★  Tüm Ustalar Kurtarıldı!";

                Rect questRect = new Rect(rx, ry + 78f, dockW, 86f);
                GUI.Box(questRect, GUIContent.none, panelStyle);
                GUI.Label(new Rect(questRect.x + 12f, questRect.y + 8f, questRect.width - 24f, 23f), act.ActTitle, accentStyle);
                GUI.Label(new Rect(questRect.x + 12f, questRect.y + 31f, questRect.width - 24f, 23f), objectiveLine, textStyle);
                GUI.Label(new Rect(questRect.x + 12f, questRect.y + 54f, questRect.width - 24f, 23f), masterHint, safeStyle);
            }

            if (noticeTimer > 0f && !string.IsNullOrEmpty(noticeMessage))
            {
                GUI.Box(new Rect((virtW - 440f) * 0.5f, 82f, 440f, 44f), noticeMessage, noticeStyle);
            }

            // Bottom-center: Story Banner or Nearby Rescued Master NPC Dialogue (leaves room for thumb controls)
            if (story != null && story.StoryBannerTimer > 0f && !string.IsNullOrEmpty(story.ActiveStoryBannerTitle))
            {
                float w = Mathf.Min(590f, virtW - 300f);
                GUILayout.BeginArea(new Rect((virtW - w) * 0.5f, virtH - 134f, w, 116f), storyCardStyle);
                GUILayout.Label(story.ActiveStoryBannerTitle, titleStyle);
                GUILayout.Space(4);
                GUILayout.Label(story.ActiveStoryBannerBody, splashHintStyle);
                GUILayout.EndArea();
            }
            else if (RescuedMasterNPC.ActiveNearbyMaster != null)
            {
                MasterNpcSpec m = RescuedMasterNPC.ActiveNearbyMaster.Spec;
                float w = Mathf.Min(560f, virtW - 300f);
                GUILayout.BeginArea(new Rect((virtW - w) * 0.5f, virtH - 128f, w, 110f), storyCardStyle);
                GUILayout.Label($"{m.Name} — {m.Title}   (Aktif Bonus: {m.BuffLabel})", safeStyle);
                GUILayout.Space(4);
                GUILayout.Label($"\"{m.HubDialogue}\"", splashHintStyle);
                GUILayout.EndArea();
            }

            if (isArchiveOpen)
            {
                DrawStoryArchiveModal(story, act, virtW, virtH);
            }
        }

        private void DrawStoryArchiveModal(BiomeStoryManager story, StoryActSpec currentAct, float virtW, float virtH)
        {
            if (modalBackdropTex != null) GUI.DrawTexture(new Rect(0f, 0f, virtW, virtH), modalBackdropTex);

            float w = Mathf.Min(650f, virtW - 80f);
            float h = Mathf.Min(470f, virtH - 96f);
            GUILayout.BeginArea(new Rect((virtW - w) * 0.5f, (virtH - h) * 0.5f, w, h), storyCardStyle);

            GUILayout.BeginHorizontal(darkHeaderStyle);
            GUILayout.Label("📜  KOZMİK BİYOSFER ARŞİVİ & USTALAR", darkHeaderStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("✕", closeButtonStyle, GUILayout.Width(32), GUILayout.Height(28))) isArchiveOpen = false;
            GUILayout.EndHorizontal();

            GUILayout.Space(8);
            GUILayout.Label($"{currentAct.ActTitle}: {currentAct.ActSummary}", textStyle);

            if (playerStats != null)
            {
                GUILayout.Label(
                    $"Aktif Bonuslar — Savaş: {playerStats.CombatDamage:0} | Anomali Direnci: %{(playerStats.AnomalyResistance * 100f):0} | Fırtına Direnci: %{(playerStats.StormResistance * 100f):0} | Hasat: x{playerStats.HarvestPowerMultiplier:0.00}",
                    safeStyle);
            }

            DrawDivider();
            archiveScroll = GUILayout.BeginScrollView(archiveScroll);

            GUILayout.Label("— Kurtarılan Ustalar (Her 5 Biyomda 1) —", accentStyle);
            for (int i = 0; i < BiomeStoryData.TotalMasters; i++)
            {
                MasterNpcSpec m = BiomeStoryData.GetMaster(i);
                bool rescued = story != null && story.IsMasterRescued(i);
                string line = rescued
                    ? $"✓ [KURTARILDI] {m.Name} ({m.Title}) — {m.BuffLabel}"
                    : $"• [KİLİTLİ - Biyom {m.RescueBiomeIndex + 1}] ???";
                GUILayout.Label(line, rescued ? safeStyle : mutedStyle);
            }

            GUILayout.Space(10);
            GUILayout.Label("— Açılan Arşiv Kayıtları —", accentStyle);
            if (story == null || story.UnlockedLogOrder.Count == 0)
            {
                GUILayout.Label("Henüz çekirdek onarılmadı. Bir biyomun 8. parselindeki Çekirdeği onar!", warnStyle);
            }
            else
            {
                for (int i = story.UnlockedLogOrder.Count - 1; i >= 0; i--)
                {
                    int bIdx = story.UnlockedLogOrder[i];
                    GUILayout.Label($"• {BiomeStoryData.GetArchiveLog(bIdx)}", textStyle);
                }
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawIntroStoryModal(float virtW, float virtH)
        {
            if (modalBackdropTex != null) GUI.DrawTexture(new Rect(0f, 0f, virtW, virtH), modalBackdropTex);

            int page = Mathf.Clamp(introStoryPage, 0, IntroStoryPages.Length - 1);
            var entry = IntroStoryPages[page];

            float w = Mathf.Min(600f, virtW - 80f);
            float h = 264f;
            GUILayout.BeginArea(new Rect((virtW - w) * 0.5f, (virtH - h) * 0.5f, w, h), storyCardStyle);

            GUILayout.BeginHorizontal(darkHeaderStyle);
            GUILayout.Label($"🌿  {entry.title}", darkHeaderStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label($"{page + 1} / {IntroStoryPages.Length}", accentStyle);
            GUILayout.EndHorizontal();

            GUILayout.Space(12);
            GUILayout.Label(entry.body, splashHintStyle);
            GUILayout.FlexibleSpace();
            DrawDivider();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Atla", smallButtonStyle, GUILayout.Width(96f), GUILayout.Height(34f)))
            {
                isIntroStoryOpen = false;
            }
            GUILayout.FlexibleSpace();
            bool isLast = page >= IntroStoryPages.Length - 1;
            if (GUILayout.Button(isLast ? "▶  Başla!" : "Devam  ▶", startButtonStyle, GUILayout.Width(160f), GUILayout.Height(36f)))
            {
                if (isLast) isIntroStoryOpen = false;
                else introStoryPage++;
            }
            GUILayout.EndHorizontal();

            GUILayout.EndArea();
        }

        private void DrawBagModal(float virtW, float virtH)
        {
            if (modalBackdropTex != null) GUI.DrawTexture(new Rect(0f, 0f, virtW, virtH), modalBackdropTex);

            float w = Mathf.Min(560f, virtW - 80f);
            float h = Mathf.Min(450f, virtH - 96f);
            GUILayout.BeginArea(new Rect((virtW - w) * 0.5f, (virtH - h) * 0.5f, w, h), storyCardStyle);

            GUILayout.BeginHorizontal(darkHeaderStyle);
            GUILayout.Label("🎒  ÇANTA  —  TÜM BİYOM MATERYALLERİ", darkHeaderStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("✕", closeButtonStyle, GUILayout.Width(32), GUILayout.Height(28)))
                isBagOpen = false;
            GUILayout.EndHorizontal();

            int unlockedMax = toolUpgrades != null ? toolUpgrades.HighestUnlockedBiomeIndex : 0;
            int totalCarried = inventory != null ? inventory.CurrentLoad : 0;
            GUILayout.Space(6);
            GUILayout.Label($"Toplam Taşınan: {totalCarried} Materyal   •   Açılan Biyom: {unlockedMax + 1} / {BiomeCatalog.TotalBiomes}", accentStyle);
            DrawDivider();

            bagScroll = GUILayout.BeginScrollView(bagScroll);

            bool anyRow = false;
            for (int b = unlockedMax; b >= 0; b--)
            {
                BiomeSpec spec = BiomeCatalog.GetBiome(b);
                int woodAmt = inventory != null ? inventory.GetCountById(spec.WoodId) : 0;
                int stoneAmt = inventory != null ? inventory.GetCountById(spec.StoneId) : 0;
                anyRow = true;

                GUIStyle rowBoxStyle = (b == unlockedMax) ? chipStyle : pillStyle;
                GUILayout.BeginHorizontal(rowBoxStyle, GUILayout.Height(36f));
                GUILayout.Label($"B.{b + 1}  {spec.BiomeName}", b == unlockedMax ? accentStyle : titleStyle, GUILayout.Width(190f));
                GUILayout.FlexibleSpace();
                GUILayout.Label($"🪵 {spec.WoodName}: {woodAmt}", woodAmt > 0 ? textStyle : mutedStyle, GUILayout.Width(135f));
                GUILayout.Label($"🪨 {spec.StoneName}: {stoneAmt}", stoneAmt > 0 ? textStyle : mutedStyle, GUILayout.Width(135f));
                GUILayout.EndHorizontal();
                GUILayout.Space(4);
            }

            if (!anyRow)
            {
                GUILayout.Label("Çantan şu an boş. Ağaç keserek veya taş kırarak materyal topla!", centerSubStyle);
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawMarketModal(float virtW, float virtH)
        {
            if (modalBackdropTex != null) GUI.DrawTexture(new Rect(0f, 0f, virtW, virtH), modalBackdropTex);

            float w = Mathf.Min(430f, virtW - 80f);
            float h = 224f;
            GUILayout.BeginArea(new Rect((virtW - w) * 0.5f, (virtH - h) * 0.5f, w, h), storyCardStyle);

            GUILayout.BeginHorizontal(darkHeaderStyle);
            GUILayout.Label("🛒  MARKET", darkHeaderStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("✕", closeButtonStyle, GUILayout.Width(32), GUILayout.Height(28)))
                isMarketOpen = false;
            GUILayout.EndHorizontal();

            GUILayout.FlexibleSpace();
            GUILayout.Label("Yakında gelecek!", centerBoldStyle);
            GUILayout.Space(6);
            GUILayout.Label("Özel paketler, görünümler ve güçlendirmeler çok yakında burada olacak.", centerSubStyle);
            GUILayout.FlexibleSpace();
            GUILayout.EndArea();
        }

        private void DrawSettingsModal(float virtW, float virtH)
        {
            if (modalBackdropTex != null) GUI.DrawTexture(new Rect(0f, 0f, virtW, virtH), modalBackdropTex);

            float w = Mathf.Min(470f, virtW - 80f);
            float baseH = IsGameStarted ? (confirmNewGame ? 452f : 420f) : 314f;
            float h = showAboutSection ? baseH + 90f : baseH;
            GUILayout.BeginArea(new Rect((virtW - w) * 0.5f, (virtH - h) * 0.5f, w, h), storyCardStyle);

            GUILayout.BeginHorizontal(darkHeaderStyle);
            GUILayout.Label(IsGameStarted ? "⏸  DURAKLATILDI & AYARLAR" : "⚙  AYARLAR", darkHeaderStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("✕", closeButtonStyle, GUILayout.Width(32), GUILayout.Height(28)))
            {
                isSettingsOpen = false;
                confirmNewGame = false;
            }
            GUILayout.EndHorizontal();

            if (IsGameStarted)
            {
                GUILayout.Space(8);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("▶  Oyuna Devam Et", pillSafeStyle, GUILayout.Height(36)))
                {
                    isSettingsOpen = false;
                    confirmNewGame = false;
                }
                GUILayout.Space(8);
                if (GUILayout.Button("💾  Şimdi Kaydet", smallButtonStyle, GUILayout.Width(160), GUILayout.Height(36)))
                {
                    if (SaveSystem.Instance != null)
                    {
                        SaveSystem.Instance.Save();
                        ShowNotice("💾 Oyun başarıyla kaydedildi!");
                    }
                    else
                    {
                        ShowNotice("Kayıt sistemi hazır değil.");
                    }
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(6);
                if (!confirmNewGame)
                {
                    if (GUILayout.Button("🗑  Yeni Oyun (Kaydı Sıfırla)", pillDangerStyle, GUILayout.Height(32)))
                    {
                        confirmNewGame = true;
                    }
                }
                else
                {
                    GUILayout.BeginHorizontal(chipStyle);
                    GUILayout.Label("Tüm ilerleme silinsin mi?", warnStyle);
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button("✓ Evet, Sıfırla", pillDangerStyle, GUILayout.Width(118), GUILayout.Height(28)))
                    {
                        ResetAndStartNewGame();
                    }
                    GUILayout.Space(6);
                    if (GUILayout.Button("Vazgeç", smallButtonStyle, GUILayout.Width(76), GUILayout.Height(28)))
                    {
                        confirmNewGame = false;
                    }
                    GUILayout.EndHorizontal();
                }
            }

            GUILayout.Space(10);

            // 1. Ses Efektleri (SFX)
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Ses Efektleri  ({Mathf.RoundToInt(GameAudioManager.SfxVolume * 100f)}%)", textStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(GameAudioManager.SfxEnabled ? "AÇIK" : "KAPALI", GameAudioManager.SfxEnabled ? toggleOnStyle : toggleOffStyle, GUILayout.Width(86), GUILayout.Height(28)))
            {
                GameAudioManager.SetSfxEnabled(!GameAudioManager.SfxEnabled);
            }
            GUILayout.EndHorizontal();
            float newSfx = GUILayout.HorizontalSlider(GameAudioManager.SfxVolume, 0f, 1f);
            if (!Mathf.Approximately(newSfx, GameAudioManager.SfxVolume))
                GameAudioManager.SetSfxVolume(newSfx);

            GUILayout.Space(10);

            // 2. Müzik
            GUILayout.BeginHorizontal();
            GUILayout.Label($"Müzik  ({Mathf.RoundToInt(GameAudioManager.MusicVolume * 100f)}%)", textStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(GameAudioManager.MusicEnabled ? "AÇIK" : "KAPALI", GameAudioManager.MusicEnabled ? toggleOnStyle : toggleOffStyle, GUILayout.Width(86), GUILayout.Height(28)))
            {
                GameAudioManager.SetMusicEnabled(!GameAudioManager.MusicEnabled);
            }
            GUILayout.EndHorizontal();
            float newMusic = GUILayout.HorizontalSlider(GameAudioManager.MusicVolume, 0f, 1f);
            if (!Mathf.Approximately(newMusic, GameAudioManager.MusicVolume))
                GameAudioManager.SetMusicVolume(newMusic);

            DrawDivider();

            // 3. Hakkımda (About)
            if (GUILayout.Button(showAboutSection ? "▲  Hakkımda (Gizle)" : "▼  Hakkımda", smallButtonStyle, GUILayout.Height(34)))
            {
                showAboutSection = !showAboutSection;
            }

            if (showAboutSection)
            {
                GUILayout.Space(8);
                GUILayout.BeginVertical(chipStyle);
                GUILayout.Label(AboutPlaceholderText, splashHintStyle);
                GUILayout.EndVertical();
            }

            GUILayout.EndArea();
        }

        private void ResetAndStartNewGame()
        {
            if (SaveSystem.Instance != null)
            {
                SaveSystem.Instance.DeleteSave();
            }
            PlayerPrefs.DeleteKey(PrefTutorialDone);
            PlayerPrefs.Save();
            confirmNewGame = false;
            isSettingsOpen = false;
            IsGameStarted = false;
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        private void UpdateTutorialProgress()
        {
            if (tutorialDone) return;
            if (PlayerPrefs.GetInt(PrefTutorialDone, 0) == 1)
            {
                tutorialDone = true;
                return;
            }
            if (isIntroStoryOpen) return;

            if (cachedPlayerTransform == null)
            {
                var pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) cachedPlayerTransform = pc.transform;
            }
            if (cachedWorldGen == null)
            {
                cachedWorldGen = FindAnyObjectByType<ArchipelagoWorldGenerator>();
            }

            if (tutorialStep == 0 && cachedPlayerTransform != null)
            {
                if (!tutorialPosCaptured)
                {
                    tutorialStartPos = cachedPlayerTransform.position;
                    tutorialPosCaptured = true;
                }
                else if ((cachedPlayerTransform.position - tutorialStartPos).sqrMagnitude > 2.5f * 2.5f)
                {
                    tutorialStep = 1;
                }
            }
            else if (tutorialStep == 1)
            {
                if (inventory != null && inventory.CurrentLoad > 0)
                {
                    tutorialStep = 2;
                }
            }
            else if (tutorialStep == 2)
            {
                if (cachedWorldGen != null && cachedWorldGen.UnlockedParcelCount > 1)
                {
                    CompleteTutorial();
                }
            }
        }

        private void CompleteTutorial()
        {
            tutorialDone = true;
            PlayerPrefs.SetInt(PrefTutorialDone, 1);
            PlayerPrefs.Save();
        }

        private void DrawTutorialBanner(float virtW, float virtH)
        {
            string tip = tutorialStep switch
            {
                0 => "İPUCU (1/3)  •  WASD / Ok tuşları ile yürü, Space ile hızlı atıl!",
                1 => "İPUCU (2/3)  •  Ağaçlara veya taşlara yaklaşarak otomatik kaynak topla!",
                _ => "İPUCU (3/3)  •  Sarı okun gösterdiği kapıya gidip yeni parsel aç!"
            };

            float w = Mathf.Min(560f, virtW - 60f);
            float h = 44f;
            Rect r = new Rect((virtW - w) * 0.5f, virtH - h - 18f, w, h);

            GUI.Box(r, GUIContent.none, noticeStyle);
            GUI.Label(new Rect(r.x + 14f, r.y + 6f, r.width - 54f, r.height - 12f), tip, centerBoldStyle);
            if (GUI.Button(new Rect(r.xMax - 36f, r.y + 8f, 28f, 28f), "✕", closeButtonStyle))
            {
                CompleteTutorial();
            }
        }

        private void DrawResourcePill(Rect rect, Texture2D dotTex, string label, int count)
        {
            GUI.Box(rect, GUIContent.none, pillStyle);
            if (dotTex != null)
                GUI.DrawTexture(new Rect(rect.x + 10f, rect.y + (rect.height - 12f) * 0.5f, 12f, 12f), dotTex);
            GUI.Label(new Rect(rect.x + 28f, rect.y + 5f, rect.width - 36f, rect.height - 8f), $"{label}  {count}", textStyle);
        }

        private void DrawDivider()
        {
            GUILayout.Space(4);
            Rect r = GUILayoutUtility.GetRect(10f, 1f, GUILayout.ExpandWidth(true));
            if (dividerTex != null) GUI.DrawTexture(r, dividerTex);
            GUILayout.Space(4);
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
                    if (edgeDist > 0.75f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    // Organic horizontal wood grain waves
                    float grain = Mathf.Sin(y * 0.65f + Mathf.Sin(x * 0.14f) * 2.2f) * 0.5f + 0.5f;
                    float fineGrain = Mathf.Sin(y * 1.9f + x * 0.08f) * 0.5f + 0.5f;
                    Color c = Color.Lerp(baseGrad * 0.86f, baseGrad * 1.14f, grain * 0.7f + fineGrain * 0.3f);
                    c.a = baseGrad.a;

                    // Subtle moss crest along top edge
                    if (addMossTop && mossCol.a > 0.01f)
                    {
                        float mossDepth = 3.5f + Mathf.Sin(x * 0.35f) * 2.2f + Mathf.Cos(x * 0.8f) * 1.1f;
                        if (h - 1 - y < mossDepth && edgeDist <= -0.2f)
                        {
                            c = Color.Lerp(c, mossCol, 0.78f);
                        }
                    }

                    bool isBorder = edgeDist > -1.8f;
                    if (isBorder)
                    {
                        c = Color.Lerp(c, borderCol, borderCol.a);
                    }
                    else if (y >= h - 3)
                    {
                        c = Color.Lerp(c, Color.white, 0.12f);
                    }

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
                    if (edgeDist > 0.75f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    // Organic granite speckles
                    float hash = Mathf.Repeat(Mathf.Sin(x * 12.9898f + y * 78.233f) * 43758.5453f, 1f);
                    Color c = Color.Lerp(baseGrad * 0.88f, baseGrad * 1.15f, hash);
                    c.a = baseGrad.a;

                    // Subtle moss patches in upper corners
                    if (mossCol.a > 0.01f && y > h - 6 && (x < 14 || x > w - 15))
                    {
                        float mossMask = Mathf.Clamp01((y - (h - 6)) / 5f);
                        c = Color.Lerp(c, mossCol, mossMask * 0.65f);
                    }

                    if (edgeDist > -1.7f)
                    {
                        c = Color.Lerp(c, borderCol, borderCol.a);
                    }
                    c.a *= Mathf.Clamp01(0.75f - edgeDist);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeRoundedLeafBarTex(int w, int h, int radius, Color topCol, Color botCol)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float r = Mathf.Min(radius, Mathf.Min(w, h) * 0.48f);
            for (int y = 0; y < h; y++)
            {
                float t = y / (float)Mathf.Max(1, h - 1);
                Color baseCol = Color.Lerp(botCol, topCol, t);
                if (y >= h - 4) baseCol = Color.Lerp(baseCol, Color.white, 0.28f);
                for (int x = 0; x < w; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Max(r - x, x - (w - 1 - r)));
                    float dy = Mathf.Max(0f, Mathf.Max(r - y, y - (h - 1 - r)));
                    float edgeDist = Mathf.Sqrt(dx * dx + dy * dy) - r;
                    if (edgeDist > 0.75f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                    }
                    else
                    {
                        Color c = baseCol;
                        c.a *= Mathf.Clamp01(0.75f - edgeDist);
                        tex.SetPixel(x, y, c);
                    }
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeLeafBarTex(int w, int h, Color topCol, Color botCol)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            for (int y = 0; y < h; y++)
            {
                float t = y / (float)Mathf.Max(1, h - 1);
                Color c = Color.Lerp(botCol, topCol, t);
                if (y >= h - 3) c = Color.Lerp(c, Color.white, 0.25f);
                for (int x = 0; x < w; x++)
                {
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeLogIconTex(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            float cx = (size - 1) * 0.5f;
            float r = size * 0.44f;
            Color bark = new Color(0.36f, 0.20f, 0.09f, 1f);
            Color woodLight = new Color(0.92f, 0.72f, 0.42f, 1f);
            Color woodRing = new Color(0.68f, 0.44f, 0.20f, 1f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cx) * (y - cx));
                    if (d > r + 0.6f) { tex.SetPixel(x, y, Color.clear); continue; }
                    Color c = d > r - 2.3f ? bark : (Mathf.Sin(d * 2.1f) > 0.25f ? woodRing : woodLight);
                    c.a = Mathf.Clamp01(r + 0.6f - d);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeRockIconTex(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            float cx = (size - 1) * 0.5f;
            float r = size * 0.43f;
            Color rockTop = new Color(0.74f, 0.79f, 0.82f, 1f);
            Color rockMid = new Color(0.50f, 0.55f, 0.59f, 1f);
            Color rockDark = new Color(0.28f, 0.32f, 0.35f, 1f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - cx) / r;
                    float dy = (y - cx) / (r * 0.85f);
                    float ang = Mathf.Atan2(dy, dx);
                    float facet = 0.88f + 0.12f * Mathf.Cos(ang * 5f + 0.4f);
                    float d = Mathf.Sqrt(dx * dx + dy * dy) / facet;
                    if (d > 1.05f) { tex.SetPixel(x, y, Color.clear); continue; }
                    Color c = d > 0.84f ? rockDark : (y > cx + 1 ? rockTop : rockMid);
                    c.a = Mathf.Clamp01((1.05f - d) * 6f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeHeartIconTex(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            float cx = (size - 1) * 0.5f;
            Color heartBright = new Color(0.98f, 0.28f, 0.28f, 1f);
            Color heartDeep = new Color(0.72f, 0.10f, 0.14f, 1f);
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - cx) / (size * 0.36f);
                    float ny = (y - cx) / (size * 0.36f) - 0.12f;
                    float eq = Mathf.Pow(nx * nx + ny * ny - 1f, 3f) - nx * nx * ny * ny * ny;
                    if (eq > 0.08f) { tex.SetPixel(x, y, Color.clear); continue; }
                    Color c = Color.Lerp(heartDeep, heartBright, Mathf.Clamp01((ny + 1f) * 0.55f));
                    if (nx < -0.15f && ny > 0.15f && eq < -0.15f) c = Color.Lerp(c, Color.white, 0.45f);
                    c.a = Mathf.Clamp01((0.08f - eq) * 6f);
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeTex(Color col)
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, col);
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeVerticalGradientTex(Color topColor, Color bottomColor)
        {
            const int h = 64;
            var tex = new Texture2D(1, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < h; y++)
            {
                float t = y / (float)(h - 1);
                tex.SetPixel(0, y, Color.Lerp(bottomColor, topColor, t));
            }
            tex.Apply();
            return tex;
        }
    }
}
