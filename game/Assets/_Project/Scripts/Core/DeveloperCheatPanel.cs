using LittleStorm.Player;
using LittleStorm.Progression;
using LittleStorm.Resources;
using LittleStorm.World;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LittleStorm.Core
{
    /// <summary>
    /// In-game Developer Mode panel (active in Editor & Development Builds).
    /// Toggle with F1 or the bottom-right [DEV] button to easily add, set, or clear
    /// resources for any of the 50 biomes, plus quick tool level shortcuts.
    /// </summary>
    public class DeveloperCheatPanel : MonoBehaviour
    {
        private bool isOpen;
        private int selectedBiomeIdx;
        private string customAmountText = "100";

        private CarryInventory inventory;
        private ToolUpgradeSystem toolUpgrades;
        private ArchipelagoWorldGenerator worldGen;
        private PlayerController playerController;

        private GUIStyle panelStyle;
        private GUIStyle titleStyle;
        private GUIStyle labelStyle;
        private GUIStyle buttonStyle;
        private GUIStyle toggleBtnStyle;
        private GUIStyle textFieldStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void BootstrapInDevMode()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (FindAnyObjectByType<DeveloperCheatPanel>() != null) return;
            var go = new GameObject("_DeveloperCheatPanel");
            DontDestroyOnLoad(go);
            go.AddComponent<DeveloperCheatPanel>();
#endif
        }

        private void Update()
        {
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (Keyboard.current != null && Keyboard.current.f1Key.wasPressedThisFrame)
            {
                isOpen = !isOpen;
                if (isOpen) SyncToActiveBiome();
            }
#endif
        }

        private void EnsureReferences()
        {
            if (inventory == null) inventory = FindAnyObjectByType<CarryInventory>();
            if (toolUpgrades == null) toolUpgrades = FindAnyObjectByType<ToolUpgradeSystem>();
            if (worldGen == null) worldGen = FindAnyObjectByType<ArchipelagoWorldGenerator>();
            if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();
        }

        private void SyncToActiveBiome()
        {
            EnsureReferences();
            if (toolUpgrades != null)
            {
                selectedBiomeIdx = Mathf.Clamp(toolUpgrades.HighestUnlockedBiomeIndex, 0, BiomeCatalog.TotalBiomes - 1);
            }
        }

        private void EnsureStyles()
        {
            if (panelStyle != null && toggleBtnStyle != null && textFieldStyle != null) return;

            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = MakeTex(new Color(0.32f, 0.18f, 0.07f, 0.96f));
            panelStyle.padding = new RectOffset(14, 14, 12, 12);

            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            titleStyle.normal.textColor = new Color(0.48f, 1.00f, 0.42f);

            labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, fontStyle = FontStyle.Bold };
            labelStyle.normal.textColor = new Color(1.00f, 0.98f, 0.90f);

            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 12, fontStyle = FontStyle.Bold };
            buttonStyle.normal.textColor = new Color(1.00f, 0.98f, 0.90f);

            toggleBtnStyle = new GUIStyle(GUI.skin.button) { fontSize = 12, fontStyle = FontStyle.Bold };
            toggleBtnStyle.normal.background = MakeTex(new Color(0.46f, 0.26f, 0.10f, 0.96f));
            toggleBtnStyle.hover.background = MakeTex(new Color(0.16f, 0.74f, 0.26f, 0.99f));
            toggleBtnStyle.normal.textColor = new Color(1.00f, 0.92f, 0.52f);
            toggleBtnStyle.hover.textColor = Color.white;

            textFieldStyle = new GUIStyle(GUI.skin.textField) { fontSize = 13, alignment = TextAnchor.MiddleCenter };
        }

        private void OnGUI()
        {
#if !(UNITY_EDITOR || DEVELOPMENT_BUILD)
            return;
#endif
            if (!GameplayHUD.IsGameStarted) return;

            EnsureStyles();
            EnsureReferences();

            // Discreet bottom-right toggle button
            Rect toggleRect = new Rect(Screen.width - 126f, Screen.height - 44f, 110f, 30f);
            if (GUI.Button(toggleRect, isOpen ? "DEV [Kapat]" : "DEV [F1]", toggleBtnStyle))
            {
                isOpen = !isOpen;
                if (isOpen) SyncToActiveBiome();
            }

            if (!isOpen) return;

            float w = 360f;
            float h = 562f;
            Rect panelRect = new Rect(Screen.width - w - 16f, Screen.height - h - 54f, w, h);

            GUILayout.BeginArea(panelRect, panelStyle);
            GUILayout.Label("GELİŞTİRİCİ PANELİ — KAYNAK YÖNETİMİ", titleStyle);
            GUILayout.Space(6);

            // Biome selector
            BiomeSpec biome = BiomeCatalog.GetBiome(selectedBiomeIdx);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("◀", buttonStyle, GUILayout.Width(34), GUILayout.Height(24)))
            {
                selectedBiomeIdx = (selectedBiomeIdx - 1 + BiomeCatalog.TotalBiomes) % BiomeCatalog.TotalBiomes;
            }
            GUILayout.Label($"Biyom {selectedBiomeIdx + 1}/{BiomeCatalog.TotalBiomes}: {biome.BiomeName}", titleStyle);
            if (GUILayout.Button("▶", buttonStyle, GUILayout.Width(34), GUILayout.Height(24)))
            {
                selectedBiomeIdx = (selectedBiomeIdx + 1) % BiomeCatalog.TotalBiomes;
            }
            if (GUILayout.Button("Aktif", buttonStyle, GUILayout.Width(48), GUILayout.Height(24)))
            {
                SyncToActiveBiome();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(6);

            // Custom amount input
            GUILayout.BeginHorizontal();
            GUILayout.Label("Miktar:", labelStyle, GUILayout.Width(54));
            customAmountText = GUILayout.TextField(customAmountText, 6, textFieldStyle, GUILayout.Width(80), GUILayout.Height(22));
            if (GUILayout.Button("10", buttonStyle, GUILayout.Height(22))) customAmountText = "10";
            if (GUILayout.Button("50", buttonStyle, GUILayout.Height(22))) customAmountText = "50";
            if (GUILayout.Button("250", buttonStyle, GUILayout.Height(22))) customAmountText = "250";
            if (GUILayout.Button("999", buttonStyle, GUILayout.Height(22))) customAmountText = "999";
            GUILayout.EndHorizontal();

            int amount = Mathf.Max(1, int.TryParse(customAmountText, out int parsed) ? parsed : 100);
            GUILayout.Space(8);

            if (inventory != null)
            {
                DrawResourceRow(biome.WoodName, biome.WoodId, biome.BarkColor, amount);
                GUILayout.Space(4);
                DrawResourceRow(biome.StoneName, biome.StoneId, biome.StoneColor, amount);

                GUILayout.Space(8);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button($"Bu Biyoma +{amount}", buttonStyle, GUILayout.Height(26)))
                {
                    inventory.TryAddById(biome.WoodId, amount, biome.BarkColor);
                    inventory.TryAddById(biome.StoneId, amount, biome.StoneColor);
                }
                if (GUILayout.Button($"Tüm 50 Biyoma +{amount}", buttonStyle, GUILayout.Height(26)))
                {
                    for (int b = 0; b < BiomeCatalog.TotalBiomes; b++)
                    {
                        var spec = BiomeCatalog.GetBiome(b);
                        inventory.TryAddById(spec.WoodId, amount, spec.BarkColor);
                        inventory.TryAddById(spec.StoneId, amount, spec.StoneColor);
                    }
                    GameplayHUD.ShowNotice($"Tüm biyomlara +{amount} kaynak eklendi!", 2f);
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(4);
                if (GUILayout.Button("Tüm Kaynakları Sıfırla", buttonStyle, GUILayout.Height(24)))
                {
                    inventory.ClearAll();
                    GameplayHUD.ShowNotice("Tüm kaynaklar sıfırlandı.", 1.8f);
                }
            }

            GUILayout.Space(10);
            GUILayout.Label("ALET SEVİYESİ HIZLI AYAR", titleStyle);
            if (toolUpgrades != null)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button($"Balta +1 (Sv.{toolUpgrades.AxeLevel})", buttonStyle, GUILayout.Height(26)))
                {
                    toolUpgrades.SetToolLevelsDev(toolUpgrades.AxeLevel + 1, toolUpgrades.PickaxeLevel);
                }
                if (GUILayout.Button($"Kazma +1 (Sv.{toolUpgrades.PickaxeLevel})", buttonStyle, GUILayout.Height(26)))
                {
                    toolUpgrades.SetToolLevelsDev(toolUpgrades.AxeLevel, toolUpgrades.PickaxeLevel + 1);
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(4);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Aletleri Sv.1 Yap", buttonStyle, GUILayout.Height(24)))
                {
                    toolUpgrades.SetToolLevelsDev(1, 1);
                }
                if (GUILayout.Button("Aletleri Sv.50 (Maks) Yap", buttonStyle, GUILayout.Height(24)))
                {
                    toolUpgrades.SetToolLevelsDev(ToolUpgradeSystem.MaxToolLevel, ToolUpgradeSystem.MaxToolLevel);
                }
                GUILayout.EndHorizontal();
            }

            if (worldGen != null)
            {
                GUILayout.Space(10);
                GUILayout.Label("BİYOM AÇMA & IŞINLANMA", titleStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button($"Biyom {selectedBiomeIdx + 1}'i Aç & Git", buttonStyle, GUILayout.Height(26)))
                {
                    worldGen.UnlockUpToBiomeDev(selectedBiomeIdx, teleportPlayer: true);
                }
                if (GUILayout.Button("Sonraki Biyomu Aç", buttonStyle, GUILayout.Height(26)))
                {
                    worldGen.UnlockNextBiomeDev(teleportPlayer: true);
                    selectedBiomeIdx = worldGen.HighestSpawnedBiomeIndex;
                }
                GUILayout.EndHorizontal();

                GUILayout.Space(4);
                if (GUILayout.Button("+1 Sonraki Parseli Aç", buttonStyle, GUILayout.Height(24)))
                {
                    worldGen.UnlockNextParcelDev();
                    selectedBiomeIdx = worldGen.HighestSpawnedBiomeIndex;
                }
            }

            if (playerController != null)
            {
                GUILayout.Space(10);
                GUILayout.Label($"HAREKET HIZI (x{playerController.DevSpeedMultiplier:0.##})", titleStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("x1 (Normal)", buttonStyle, GUILayout.Height(24)))
                {
                    playerController.SetDevSpeedMultiplier(1f);
                }
                if (GUILayout.Button("x2", buttonStyle, GUILayout.Height(24)))
                {
                    playerController.SetDevSpeedMultiplier(2f);
                }
                if (GUILayout.Button("x3", buttonStyle, GUILayout.Height(24)))
                {
                    playerController.SetDevSpeedMultiplier(3f);
                }
                if (GUILayout.Button("x5", buttonStyle, GUILayout.Height(24)))
                {
                    playerController.SetDevSpeedMultiplier(5f);
                }
                if (GUILayout.Button("+1x", buttonStyle, GUILayout.Height(24)))
                {
                    playerController.SetDevSpeedMultiplier(playerController.DevSpeedMultiplier + 1f);
                }
                GUILayout.EndHorizontal();
            }

            if (StormController.Instance != null)
            {
                GUILayout.Space(10);
                GUILayout.Label("ZAMAN / GECE - SABAH", titleStyle);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("☀  Sabah Yap", buttonStyle, GUILayout.Height(26)))
                {
                    StormController.Instance.SetMorningDev();
                    GameplayHUD.ShowNotice("Sabah oldu! (Sakin Doğa)", 1.8f);
                }
                if (GUILayout.Button("🌙  Gece Yap", buttonStyle, GUILayout.Height(26)))
                {
                    StormController.Instance.SetNightDev();
                    GameplayHUD.ShowNotice("Gece oldu! (Fırtına)", 1.8f);
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.EndArea();
        }

        private void DrawResourceRow(string displayName, string resId, Color color, int amount)
        {
            int current = inventory.GetCountById(resId);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"{displayName}: {current}", labelStyle, GUILayout.Width(135));
            if (GUILayout.Button($"+{amount}", buttonStyle, GUILayout.Height(24)))
            {
                inventory.TryAddById(resId, amount, color);
            }
            if (GUILayout.Button($"={amount}", buttonStyle, GUILayout.Height(24)))
            {
                inventory.SetCountById(resId, amount, color);
            }
            if (GUILayout.Button("0", buttonStyle, GUILayout.Width(28), GUILayout.Height(24)))
            {
                inventory.SetCountById(resId, 0, color);
            }
            GUILayout.EndHorizontal();
        }

        private static Texture2D MakeTex(Color col)
        {
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, col);
            tex.Apply();
            return tex;
        }
    }
}
