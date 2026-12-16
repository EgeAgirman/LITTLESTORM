using LittleStorm.Core;
using LittleStorm.Player;
using LittleStorm.Progression;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Interactive Runic Obelisk station (Kadim Rün Sunağı).
    /// Offers a biome-scaled trial quest (Kill Enemies / Gather Resources / Unlock Parcels).
    /// Once completed, lets the player permanently boost Max Health (+20) or Attack Damage (+6).
    /// </summary>
    public class RunicAltarStation : MonoBehaviour
    {
        private string altarId;
        private int biomeIndex;
        private RunicQuestType questType;
        private int questTarget;
        private float triggerRadius = 3.2f;

        private Transform crystalTransform;
        private Transform outerHaloTransform;
        private Transform innerHaloTransform;
        private ParticleSystem motesPs;
        private Vector3 crystalBaseLocalPos;
        private Material glowMat;
        private Material ringMat;
        private Color dormantColor;
        private Transform playerTransform;
        private bool playerInside;

        private GUIStyle cardStyle;
        private GUIStyle innerChipStyle;
        private GUIStyle titleStyle;
        private GUIStyle bodyStyle;
        private GUIStyle subStyle;
        private GUIStyle barBgStyle;
        private GUIStyle barFillStyle;
        private GUIStyle primaryBtnStyle;
        private GUIStyle healthBtnStyle;
        private GUIStyle attackBtnStyle;
        private Texture2D cardBgTex;
        private Texture2D innerChipTex;
        private Texture2D barBgTex;
        private Texture2D barFillTex;
        private Texture2D btnBgTex;
        private Texture2D healthBtnTex;
        private Texture2D attackBtnTex;

        public void Configure(
            string id,
            int biomeIdx,
            RunicQuestType type,
            int targetCount,
            Transform floatingCrystal,
            Material runeGlowMat,
            Material groundRingMat,
            Color baseGlowColor,
            Transform outerHalo = null,
            Transform innerHalo = null,
            ParticleSystem runeMotes = null)
        {
            altarId = id;
            biomeIndex = biomeIdx;
            questType = type;
            questTarget = targetCount;
            crystalTransform = floatingCrystal;
            outerHaloTransform = outerHalo;
            innerHaloTransform = innerHalo;
            motesPs = runeMotes;
            if (crystalTransform != null)
                crystalBaseLocalPos = crystalTransform.localPosition;
            glowMat = runeGlowMat;
            ringMat = groundRingMat;
            dormantColor = baseGlowColor;

            RunicAltarManager.EnsureInstance();
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            float t = Time.time;
            if (crystalTransform != null)
            {
                crystalTransform.localPosition = crystalBaseLocalPos + Vector3.up * (Mathf.Sin(t * 2.2f) * 0.16f);
                crystalTransform.Rotate(Vector3.up, 44f * dt, Space.World);
            }
            if (outerHaloTransform != null)
            {
                outerHaloTransform.localPosition = crystalBaseLocalPos + Vector3.up * (Mathf.Sin(t * 2.2f) * 0.16f);
                outerHaloTransform.Rotate(new Vector3(14f, 52f, 8f) * dt, Space.Self);
            }
            if (innerHaloTransform != null)
            {
                innerHaloTransform.localPosition = crystalBaseLocalPos + Vector3.up * (Mathf.Sin(t * 2.2f) * 0.16f);
                innerHaloTransform.Rotate(new Vector3(-18f, -68f, 12f) * dt, Space.Self);
            }

            UpdateVisualGlow();

            if (playerTransform == null)
            {
                var pc = FindAnyObjectByType<PlayerController>();
                if (pc != null) playerTransform = pc.transform;
                if (playerTransform == null) return;
            }

            Vector3 delta = playerTransform.position - transform.position;
            delta.y = 0f;
            playerInside = delta.sqrMagnitude <= triggerRadius * triggerRadius;
        }

        private void UpdateVisualGlow()
        {
            if (glowMat == null && ringMat == null) return;
            var mgr = RunicAltarManager.Instance;
            if (mgr == null) return;

            Color targetCol;
            if (mgr.IsAltarCompleted(altarId))
            {
                targetCol = new Color(0.28f, 0.94f, 0.68f, 1f);
            }
            else if (mgr.IsAltarActive(altarId) && mgr.IsActiveQuestComplete)
            {
                float pulse = 0.80f + 0.25f * Mathf.Sin(Time.time * 5.2f);
                targetCol = new Color(1.00f, 0.84f, 0.22f, 1f) * pulse;
            }
            else if (mgr.IsAltarActive(altarId))
            {
                float pulse = 0.78f + 0.22f * Mathf.Sin(Time.time * 3.0f);
                targetCol = new Color(0.30f, 0.86f, 1.00f, 1f) * pulse;
            }
            else
            {
                float pulse = 0.82f + 0.18f * Mathf.Sin(Time.time * 1.8f);
                targetCol = dormantColor * pulse;
            }

            if (glowMat != null)
            {
                if (glowMat.HasProperty("_BaseColor")) glowMat.SetColor("_BaseColor", targetCol);
                if (glowMat.HasProperty("_EmissionColor")) glowMat.SetColor("_EmissionColor", targetCol * 1.45f);
            }
            if (ringMat != null)
            {
                Color ringCol = new Color(targetCol.r, targetCol.g, targetCol.b, 0.78f);
                if (ringMat.HasProperty("_BaseColor")) ringMat.SetColor("_BaseColor", ringCol);
            }
            if (motesPs != null)
            {
                var main = motesPs.main;
                main.startColor = new Color(targetCol.r, targetCol.g, targetCol.b, 0.85f);
            }
        }

        private void OnGUI()
        {
            if (!playerInside || !GameplayHUD.IsGameStarted || GameplayHUD.IsModalOpen) return;

            var mgr = RunicAltarManager.EnsureInstance();
            EnsureStyles();

            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.65f, 2.5f);
            float virtW = Screen.width / scale;
            float virtH = Screen.height / scale;
            float safeBottom = Screen.safeArea.yMin / scale;

            Matrix4x4 prev = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            float cardW = Mathf.Clamp(virtW - 120f, 400f, 470f);
            float cardH = 252f;
            float x = (virtW - cardW) * 0.5f;
            float y = Mathf.Max(90f, virtH - safeBottom - cardH - 64f);

            GUI.Box(new Rect(x, y, cardW, cardH), GUIContent.none, cardStyle);
            GUILayout.BeginArea(new Rect(x + 22f, y + 16f, cardW - 44f, cardH - 32f));

            GUILayout.Label($"🪨  KADİM RÜN SUNAĞI  •  Biyom {biomeIndex + 1}", titleStyle);
            GUILayout.Space(8f);

            if (mgr.IsAltarCompleted(altarId))
            {
                GUILayout.BeginVertical(innerChipStyle);
                GUILayout.Label("✨ Bu sunak uyandırıldı ve kadim gücünü sana bahşetti.", bodyStyle);
                GUILayout.Space(6f);
                GUILayout.Label($"Toplam Rün Güçlerin:   ❤️ +{mgr.TotalHealthBonus:0} Can    |    ⚔️ +{mgr.TotalAttackBonus:0} Saldırı", subStyle);
                GUILayout.EndVertical();
            }
            else if (mgr.IsAltarActive(altarId))
            {
                if (mgr.IsActiveQuestComplete)
                {
                    GUILayout.BeginVertical(innerChipStyle);
                    GUILayout.Label("✨ Sınav Tamamlandı! Kalıcı rün gücünü seç:", bodyStyle);
                    GUILayout.EndVertical();
                    GUILayout.Space(12f);
                    GUILayout.BeginHorizontal();
                    if (GUILayout.Button($"❤️  +{RunicAltarManager.HealthBonusPerLevel:0} Maks. Can", healthBtnStyle, GUILayout.Height(50f)))
                    {
                        mgr.ClaimReward(altarId, chooseHealth: true);
                    }
                    GUILayout.Space(12f);
                    if (GUILayout.Button($"⚔️  +{RunicAltarManager.AttackBonusPerLevel:0} Saldırı", attackBtnStyle, GUILayout.Height(50f)))
                    {
                        mgr.ClaimReward(altarId, chooseHealth: false);
                    }
                    GUILayout.EndHorizontal();
                }
                else
                {
                    GUILayout.BeginVertical(innerChipStyle);
                    GUILayout.Label($"Aktif Sınav:  {RunicAltarManager.GetQuestTitle(mgr.ActiveQuestType, mgr.ActiveTarget)}", bodyStyle);
                    GUILayout.Space(6f);
                    float fillNorm = mgr.ActiveTarget > 0 ? Mathf.Clamp01((float)mgr.ActiveProgress / mgr.ActiveTarget) : 0f;
                    Rect barRect = GUILayoutUtility.GetRect(cardW - 80f, 14f);
                    GUI.Box(barRect, GUIContent.none, barBgStyle);
                    if (fillNorm > 0.001f)
                    {
                        Rect fillRect = new Rect(barRect.x + 1f, barRect.y + 1f, (barRect.width - 2f) * fillNorm, barRect.height - 2f);
                        GUI.Box(fillRect, GUIContent.none, barFillStyle);
                    }
                    GUILayout.Space(4f);
                    GUILayout.Label($"İlerleme:  {mgr.ActiveProgress} / {mgr.ActiveTarget}", subStyle);
                    GUILayout.EndVertical();
                    GUILayout.Space(6f);
                    GUILayout.Label("Sınav bitince sunağa dönüp ❤️ Can veya ⚔️ Saldırı seçebilirsin.", subStyle);
                }
            }
            else
            {
                GUILayout.BeginVertical(innerChipStyle);
                GUILayout.Label($"Sınav:  {RunicAltarManager.GetQuestTitle(questType, questTarget)}", bodyStyle);
                GUILayout.Space(4f);
                GUILayout.Label("Ödül:  ❤️ +20 Maksimum Can   veya   ⚔️ +6 Saldırı Hasarı", subStyle);
                GUILayout.EndVertical();
                GUILayout.Space(12f);
                string btnLabel = mgr.HasActiveQuest ? "⚡  Bu Sınava Geç (Aktifi Değiştir)" : "⚡  Sınavı Kabul Et";
                if (GUILayout.Button(btnLabel, primaryBtnStyle, GUILayout.Height(46f)))
                {
                    mgr.AcceptQuest(altarId, questType, questTarget);
                }
            }

            GUILayout.EndArea();
            GUI.matrix = prev;
        }

        private void EnsureStyles()
        {
            if (cardStyle != null) return;

            // Exact match to GameplayHUD palette: Deep Mahogany-Oak, Forest-Teal Slate, Burnished Gold & Emerald/Crimson buttons
            cardBgTex = RunicAltarManager.MakeRoundedBevelTex(
                96, 64, 14,
                new Color(0.32f, 0.14f, 0.05f, 0.99f),
                new Color(0.16f, 0.07f, 0.02f, 0.99f),
                new Color(0.96f, 0.72f, 0.12f, 1.00f));

            innerChipTex = RunicAltarManager.MakeRoundedBevelTex(
                64, 48, 10,
                new Color(0.08f, 0.22f, 0.24f, 0.98f),
                new Color(0.04f, 0.11f, 0.13f, 0.98f),
                new Color(0.24f, 0.78f, 0.72f, 1.00f));

            barBgTex = RunicAltarManager.MakeRoundedBevelTex(
                32, 16, 4,
                new Color(0.03f, 0.07f, 0.09f, 0.96f),
                new Color(0.05f, 0.11f, 0.13f, 0.96f),
                new Color(0.24f, 0.66f, 0.62f, 0.90f));

            barFillTex = RunicAltarManager.MakeRoundedBevelTex(
                32, 16, 4,
                new Color(1.00f, 0.84f, 0.20f, 1.00f),
                new Color(0.88f, 0.52f, 0.06f, 1.00f),
                new Color(1.00f, 0.94f, 0.56f, 1.00f));

            btnBgTex = RunicAltarManager.MakeRoundedBevelTex(
                64, 40, 10,
                new Color(0.84f, 0.48f, 0.06f, 1.00f),
                new Color(0.56f, 0.26f, 0.02f, 1.00f),
                new Color(1.00f, 0.84f, 0.22f, 1.00f));

            healthBtnTex = RunicAltarManager.MakeRoundedBevelTex(
                64, 40, 10,
                new Color(0.14f, 0.58f, 0.24f, 1.00f),
                new Color(0.07f, 0.34f, 0.14f, 1.00f),
                new Color(0.36f, 0.96f, 0.42f, 1.00f));

            attackBtnTex = RunicAltarManager.MakeRoundedBevelTex(
                64, 40, 10,
                new Color(0.76f, 0.14f, 0.12f, 1.00f),
                new Color(0.46f, 0.06f, 0.06f, 1.00f),
                new Color(1.00f, 0.44f, 0.30f, 1.00f));

            cardStyle = new GUIStyle(GUI.skin.box);
            cardStyle.normal.background = cardBgTex;
            cardStyle.border = new RectOffset(16, 16, 16, 16);

            innerChipStyle = new GUIStyle(GUI.skin.box);
            innerChipStyle.normal.background = innerChipTex;
            innerChipStyle.border = new RectOffset(12, 12, 12, 12);
            innerChipStyle.padding = new RectOffset(14, 14, 10, 10);

            barBgStyle = new GUIStyle(GUI.skin.box);
            barBgStyle.normal.background = barBgTex;
            barBgStyle.border = new RectOffset(5, 5, 4, 4);

            barFillStyle = new GUIStyle(GUI.skin.box);
            barFillStyle.normal.background = barFillTex;
            barFillStyle.border = new RectOffset(5, 5, 4, 4);

            titleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 18,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            titleStyle.normal.textColor = new Color(1.00f, 0.82f, 0.20f, 1f);

            bodyStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                wordWrap = true,
                alignment = TextAnchor.MiddleCenter
            };
            bodyStyle.normal.textColor = new Color(1.00f, 0.97f, 0.88f, 1f);

            subStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                wordWrap = true,
                alignment = TextAnchor.MiddleCenter
            };
            subStyle.normal.textColor = new Color(0.96f, 0.86f, 0.56f, 1f);

            primaryBtnStyle = MakeButtonStyle(btnBgTex);
            healthBtnStyle = MakeButtonStyle(healthBtnTex);
            attackBtnStyle = MakeButtonStyle(attackBtnTex);
        }

        private static GUIStyle MakeButtonStyle(Texture2D bg)
        {
            var s = new GUIStyle(GUI.skin.button)
            {
                fontSize = 15,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            s.border = new RectOffset(12, 12, 12, 12);
            s.normal.background = bg;
            s.hover.background = bg;
            s.active.background = bg;
            s.normal.textColor = new Color(1.00f, 0.97f, 0.88f, 1f);
            s.hover.textColor = new Color(1.00f, 0.92f, 0.52f, 1f);
            return s;
        }
    }
}
