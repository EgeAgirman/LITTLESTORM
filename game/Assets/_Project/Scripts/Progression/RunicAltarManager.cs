using System;
using System.Collections.Generic;
using LittleStorm.Core;
using LittleStorm.Player;
using UnityEngine;

namespace LittleStorm.Progression
{
    public enum RunicQuestType
    {
        None = 0,
        KillEnemies = 1,
        GatherResources = 2,
        UnlockParcels = 3
    }

    /// <summary>
    /// Manages Runic Altar (Kadim Rün Sunağı) trials, live progress tracking, permanent Health & Attack
    /// blessings, compact active-trial HUD tracker, and full SaveSystem persistence.
    /// </summary>
    public class RunicAltarManager : MonoBehaviour, ISaveable
    {
        public const float HealthBonusPerLevel = 20f;
        public const float AttackBonusPerLevel = 6f;

        public static RunicAltarManager Instance { get; private set; }

        private readonly HashSet<string> completedAltars = new();

        public int HealthLevel { get; private set; }
        public int AttackLevel { get; private set; }
        public string ActiveAltarId { get; private set; }
        public RunicQuestType ActiveQuestType { get; private set; } = RunicQuestType.None;
        public int ActiveProgress { get; private set; }
        public int ActiveTarget { get; private set; }

        public bool HasActiveQuest => !string.IsNullOrEmpty(ActiveAltarId) && ActiveQuestType != RunicQuestType.None;
        public bool IsActiveQuestComplete => HasActiveQuest && ActiveProgress >= ActiveTarget && ActiveTarget > 0;

        public float TotalHealthBonus => HealthLevel * HealthBonusPerLevel;
        public float TotalAttackBonus => AttackLevel * AttackBonusPerLevel;

        public event Action OnStateChanged;

        private GUIStyle trackerBoxStyle;
        private GUIStyle trackerTitleStyle;
        private GUIStyle trackerBodyStyle;
        private GUIStyle barBgStyle;
        private GUIStyle barFillStyle;
        private Texture2D trackerBgTex;
        private Texture2D barBgTex;
        private Texture2D barFillTex;

        public static RunicAltarManager EnsureInstance()
        {
            if (Instance != null) return Instance;
            var existing = FindAnyObjectByType<RunicAltarManager>();
            if (existing != null)
            {
                Instance = existing;
                return existing;
            }
            var go = new GameObject("_RunicAltarManager");
            Instance = go.AddComponent<RunicAltarManager>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        public bool IsAltarCompleted(string altarId)
        {
            return !string.IsNullOrEmpty(altarId) && completedAltars.Contains(altarId);
        }

        public bool IsAltarActive(string altarId)
        {
            return HasActiveQuest && ActiveAltarId == altarId;
        }

        public bool AcceptQuest(string altarId, RunicQuestType questType, int targetCount)
        {
            if (string.IsNullOrEmpty(altarId) || IsAltarCompleted(altarId)) return false;
            if (questType == RunicQuestType.None || targetCount <= 0) return false;

            ActiveAltarId = altarId;
            ActiveQuestType = questType;
            ActiveProgress = 0;
            ActiveTarget = targetCount;

            GameplayHUD.ShowNotice($"🪨 Rün Sınavı Başladı: {GetQuestTitle(questType, targetCount)}", 3.2f);
            OnStateChanged?.Invoke();
            SaveSystem.Instance?.Save();
            return true;
        }

        public bool ClaimReward(string altarId, bool chooseHealth)
        {
            if (!IsAltarActive(altarId) || !IsActiveQuestComplete) return false;

            completedAltars.Add(altarId);
            if (chooseHealth)
            {
                HealthLevel++;
            }
            else
            {
                AttackLevel++;
            }

            ActiveAltarId = string.Empty;
            ActiveQuestType = RunicQuestType.None;
            ActiveProgress = 0;
            ActiveTarget = 0;

            ApplyBonusesToPlayer(healToFull: chooseHealth);

            string rewardText = chooseHealth
                ? $"❤️ +{HealthBonusPerLevel:0} Maksimum Can Kazanıldı! (Toplam +{TotalHealthBonus:0})"
                : $"⚔️ +{AttackBonusPerLevel:0} Saldırı Hasarı Kazanıldı! (Toplam +{TotalAttackBonus:0})";
            GameplayHUD.ShowNotice($"✨ Rün Sunağı Uyandı! {rewardText}", 3.6f);

            OnStateChanged?.Invoke();
            SaveSystem.Instance?.Save();
            return true;
        }

        public static void NotifyEnemyDefeated()
        {
            if (Instance == null) return;
            Instance.AddProgress(RunicQuestType.KillEnemies, 1);
        }

        public static void NotifyResourceGathered(int amount)
        {
            if (Instance == null || amount <= 0) return;
            Instance.AddProgress(RunicQuestType.GatherResources, amount);
        }

        public static void NotifyParcelUnlocked()
        {
            if (Instance == null) return;
            Instance.AddProgress(RunicQuestType.UnlockParcels, 1);
        }

        private void AddProgress(RunicQuestType type, int delta)
        {
            if (!HasActiveQuest || ActiveQuestType != type || IsActiveQuestComplete) return;

            ActiveProgress = Mathf.Min(ActiveTarget, ActiveProgress + delta);
            OnStateChanged?.Invoke();

            if (IsActiveQuestComplete)
            {
                GameplayHUD.ShowNotice("✨ Rün Sınavı Tamamlandı! Sunağa dönüp gücünü seç!", 3.6f);
                SaveSystem.Instance?.Save();
            }
        }

        private void ApplyBonusesToPlayer(bool healToFull)
        {
            var stats = FindAnyObjectByType<PlayerStats>();
            if (stats != null)
            {
                stats.ApplyRunicAltarBonuses(TotalHealthBonus, TotalAttackBonus);
            }

            if (healToFull)
            {
                var health = FindAnyObjectByType<PlayerHealth>();
                if (health != null)
                {
                    health.Heal(health.MaxHealth);
                }
            }
        }

        public static string GetQuestTitle(RunicQuestType type, int target)
        {
            return type switch
            {
                RunicQuestType.KillEnemies => $"{target} Düşman Yen",
                RunicQuestType.GatherResources => $"{target} Kaynak Topla",
                RunicQuestType.UnlockParcels => $"{target} Yeni Parsel Aç",
                _ => "Rün Sınavı"
            };
        }

        public void CaptureState(GameSaveData data)
        {
            if (data == null) return;
            data.runicHealthLevel = HealthLevel;
            data.runicAttackLevel = AttackLevel;
            data.completedRunicAltarIds.Clear();
            foreach (string id in completedAltars)
            {
                data.completedRunicAltarIds.Add(id);
            }
            data.activeRunicAltarId = ActiveAltarId ?? string.Empty;
            data.activeRunicQuestType = (int)ActiveQuestType;
            data.activeRunicQuestProgress = ActiveProgress;
            data.activeRunicQuestTarget = ActiveTarget;
        }

        public void RestoreState(GameSaveData data)
        {
            if (data == null) return;
            HealthLevel = Mathf.Max(0, data.runicHealthLevel);
            AttackLevel = Mathf.Max(0, data.runicAttackLevel);
            completedAltars.Clear();
            if (data.completedRunicAltarIds != null)
            {
                for (int i = 0; i < data.completedRunicAltarIds.Count; i++)
                {
                    if (!string.IsNullOrEmpty(data.completedRunicAltarIds[i]))
                        completedAltars.Add(data.completedRunicAltarIds[i]);
                }
            }

            ActiveAltarId = data.activeRunicAltarId ?? string.Empty;
            ActiveQuestType = (RunicQuestType)Mathf.Clamp(data.activeRunicQuestType, 0, 3);
            ActiveProgress = Mathf.Max(0, data.activeRunicQuestProgress);
            ActiveTarget = Mathf.Max(0, data.activeRunicQuestTarget);

            ApplyBonusesToPlayer(healToFull: false);
            OnStateChanged?.Invoke();
        }

        private void OnGUI()
        {
            if (!GameplayHUD.IsGameStarted || GameplayHUD.IsModalOpen || !HasActiveQuest) return;

            EnsureTrackerStyles();

            // Match GameplayHUD exact scale & right-column dock alignment (placed cleanly below Story Quest Tracker)
            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.65f, 2.5f);
            float virtW = Screen.width / scale;
            float safeRight = (Screen.width - Screen.safeArea.xMax) / scale;

            Matrix4x4 prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            float boxW = 362f; // Exact match to GameplayHUD right dockW (86*4 + 6*3)
            float boxH = 84f;
            float x = virtW - safeRight - boxW - 16f;
            float y = 200f; // Directly below GameplayHUD Story Quest Tracker (14 + 78 + 100 + 8)

            GUI.Box(new Rect(x, y, boxW, boxH), GUIContent.none, trackerBoxStyle);
            GUILayout.BeginArea(new Rect(x + 14f, y + 9f, boxW - 28f, boxH - 18f));
            if (IsActiveQuestComplete)
            {
                GUILayout.Label("✨ RÜN SINAVI TAMAMLANDI!", trackerTitleStyle);
                GUILayout.Space(2f);
                GUILayout.Label("Sunağa dön → ❤️ Can / ⚔️ Saldırı seç", trackerBodyStyle);
            }
            else
            {
                GUILayout.Label("🪨 RÜN SINAVI", trackerTitleStyle);
                GUILayout.Space(2f);
                GUILayout.Label($"{GetQuestTitle(ActiveQuestType, ActiveTarget)}   ({ActiveProgress} / {ActiveTarget})", trackerBodyStyle);
            }

            GUILayout.Space(5f);
            float fillNorm = ActiveTarget > 0 ? Mathf.Clamp01((float)ActiveProgress / ActiveTarget) : 0f;
            Rect barRect = GUILayoutUtility.GetRect(boxW - 28f, 10f);
            GUI.Box(barRect, GUIContent.none, barBgStyle);
            if (fillNorm > 0.001f)
            {
                Rect fillRect = new Rect(barRect.x + 1f, barRect.y + 1f, (barRect.width - 2f) * fillNorm, barRect.height - 2f);
                GUI.Box(fillRect, GUIContent.none, barFillStyle);
            }
            GUILayout.EndArea();

            GUI.matrix = prev;
        }

        private void EnsureTrackerStyles()
        {
            if (trackerBoxStyle != null) return;

            trackerBgTex = MakeRoundedBevelTex(
                96, 64, 12,
                new Color(0.08f, 0.22f, 0.24f, 0.97f),
                new Color(0.04f, 0.11f, 0.13f, 0.97f),
                new Color(0.96f, 0.72f, 0.12f, 1.00f));

            barBgTex = MakeRoundedBevelTex(
                32, 16, 4,
                new Color(0.03f, 0.07f, 0.09f, 0.95f),
                new Color(0.05f, 0.11f, 0.13f, 0.95f),
                new Color(0.24f, 0.60f, 0.58f, 0.85f));

            barFillTex = MakeRoundedBevelTex(
                32, 16, 4,
                new Color(1.00f, 0.84f, 0.20f, 1.00f),
                new Color(0.88f, 0.52f, 0.06f, 1.00f),
                new Color(1.00f, 0.92f, 0.52f, 1.00f));

            trackerBoxStyle = new GUIStyle(GUI.skin.box);
            trackerBoxStyle.normal.background = trackerBgTex;
            trackerBoxStyle.border = new RectOffset(14, 14, 14, 14);

            barBgStyle = new GUIStyle(GUI.skin.box);
            barBgStyle.normal.background = barBgTex;
            barBgStyle.border = new RectOffset(5, 5, 4, 4);

            barFillStyle = new GUIStyle(GUI.skin.box);
            barFillStyle.normal.background = barFillTex;
            barFillStyle.border = new RectOffset(5, 5, 4, 4);

            trackerTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                fontStyle = FontStyle.Bold
            };
            trackerTitleStyle.normal.textColor = new Color(1.00f, 0.82f, 0.20f, 1f);

            trackerBodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold
            };
            trackerBodyStyle.normal.textColor = new Color(1.00f, 0.97f, 0.88f, 1f);
        }

        public static Texture2D MakeRoundedBevelTex(int w, int h, int radius, Color topCol, Color botCol, Color rimCol)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;

            float r = radius;
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / Mathf.Max(1, h - 1);
                Color grad = Color.Lerp(botCol, topCol, v);
                for (int x = 0; x < w; x++)
                {
                    float dx = Mathf.Max(0f, Mathf.Max(r - x, x - (w - 1 - r)));
                    float dy = Mathf.Max(0f, Mathf.Max(r - y, y - (h - 1 - r)));
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > r + 0.5f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                    }
                    else
                    {
                        float alphaEdge = Mathf.Clamp01(r + 0.5f - dist);
                        bool isBorder = dist >= r - 2.1f || x < 2 || x >= w - 2 || y < 2 || y >= h - 2;
                        Color c = isBorder ? rimCol : grad;
                        if (!isBorder && y == h - 3)
                        {
                            c = Color.Lerp(c, Color.white, 0.16f);
                        }
                        c.a *= alphaEdge;
                        tex.SetPixel(x, y, c);
                    }
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
