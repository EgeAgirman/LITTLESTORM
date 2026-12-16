using System.Collections;
using LittleStorm.Combat;
using LittleStorm.Core;
using LittleStorm.Player;
using UnityEngine;

namespace LittleStorm.World
{
    public enum SakuraInteriorZoneMode
    {
        JacuzziSauna,
        DojoTraining
    }

    /// <summary>
    /// Interactive 2-Room Sakura Temple Interior stations:
    /// - RIGHT ROOM (Jacuzzi / Sauna Pool): Stepping onto the glowing ring shows "Havuza girilsin mi? [GİR]".
    ///   Clicking [GİR] hops the player into the bubbling turquoise jacuzzi to sit between two animated anime girls!
    /// - LEFT ROOM (Dojo Training): Stepping onto the glowing ring shows "Eğitime girilsin mi? [GİR]".
    ///   Clicking [GİR] places the player beside the Old White-Bearded Sensei for a synchronized wooden-board
    ///   striking animation (real player swing + Sensei staff strike + board recoil!) + free permanent Dojo trainings.
    /// </summary>
    public class SakuraTempleInteriorStation : MonoBehaviour
    {
        private static readonly int TriggerCombatHash = Animator.StringToHash("TriggerCombat");
        private static readonly int TriggerAxeHash = Animator.StringToHash("TriggerAxe");

        private static bool zenBlessingClaimed;
        private static bool dojoSwordClaimed;
        private static bool dojoWindClaimed;
        private static bool dojoHarmonyClaimed;

        private SakuraInteriorZoneMode mode;
        private bool playerInRing;
        private bool isActivityActive;
        private bool isEnteringAnim;
        private float exitCooldownUntil;

        private PlayerController cachedPlayer;
        private PlayerInputAdapter cachedInput;
        private PlayerStats playerStats;
        private PlayerHealth playerHealth;
        private Animator playerAnimator;

        private Transform ringVisual;
        private Vector3 ringBaseScale;
        private Transform activeAnchor;
        private Transform exitAnchor;

        // Jacuzzi references
        private Transform animeGirlLeft;
        private Transform animeGirlRight;
        private Vector3 girlLeftBasePos;
        private Vector3 girlRightBasePos;

        // Dojo references
        private Transform senseiRoot;
        private Transform senseiStaff;
        private Transform[] trainingBoards;
        private Vector3 senseiBasePos;
        private Quaternion senseiStaffBaseRot;
        private Quaternion[] boardBaseRots;
        private float strikeTimer;
        private float boardRecoilAmount;
        private int strikeCount;

        private GUIStyle panelStyle;
        private GUIStyle cardStyle;
        private GUIStyle headerStyle;
        private GUIStyle subStyle;
        private GUIStyle titleStyle;
        private GUIStyle bodyStyle;
        private GUIStyle btnReadyStyle;
        private GUIStyle btnExitStyle;
        private GUIStyle btnDoneStyle;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetClaims()
        {
            zenBlessingClaimed = false;
            dojoSwordClaimed = false;
            dojoWindClaimed = false;
            dojoHarmonyClaimed = false;
        }

        public void ConfigureJacuzzi(Transform ring, Transform jacuzziSeat, Transform exitSpot, Transform girlA, Transform girlB)
        {
            mode = SakuraInteriorZoneMode.JacuzziSauna;
            ringVisual = ring;
            if (ringVisual != null) ringBaseScale = ringVisual.localScale;
            activeAnchor = jacuzziSeat;
            exitAnchor = exitSpot;
            animeGirlLeft = girlA;
            animeGirlRight = girlB;
            if (animeGirlLeft != null) girlLeftBasePos = animeGirlLeft.localPosition;
            if (animeGirlRight != null) girlRightBasePos = animeGirlRight.localPosition;
        }

        public void ConfigureDojo(Transform ring, Transform trainingSpot, Transform exitSpot, Transform sensei, Transform staff, Transform[] boards)
        {
            mode = SakuraInteriorZoneMode.DojoTraining;
            ringVisual = ring;
            if (ringVisual != null) ringBaseScale = ringVisual.localScale;
            activeAnchor = trainingSpot;
            exitAnchor = exitSpot;
            senseiRoot = sensei;
            senseiStaff = staff;
            trainingBoards = boards;
            if (senseiRoot != null) senseiBasePos = senseiRoot.localPosition;
            if (senseiStaff != null) senseiStaffBaseRot = senseiStaff.localRotation;
            if (trainingBoards != null)
            {
                boardBaseRots = new Quaternion[trainingBoards.Length];
                for (int i = 0; i < trainingBoards.Length; i++)
                {
                    if (trainingBoards[i] != null) boardBaseRots[i] = trainingBoards[i].localRotation;
                }
            }
        }

        private void Update()
        {
            float t = Time.time;

            // Gentle pulsing ground ring
            if (ringVisual != null)
            {
                float s = 1.0f + 0.06f * Mathf.Sin(t * 3.2f);
                ringVisual.localScale = new Vector3(ringBaseScale.x * s, ringBaseScale.y, ringBaseScale.z * s);
            }

            // Animate the 2 cute anime girls relaxing in the bubbling jacuzzi
            if (animeGirlLeft != null)
            {
                float bob = Mathf.Sin(t * 2.3f) * 0.035f;
                animeGirlLeft.localPosition = girlLeftBasePos + new Vector3(0f, bob, 0f);
                animeGirlLeft.localRotation = Quaternion.Euler(0f, 165f + Mathf.Sin(t * 1.4f) * 8f, Mathf.Sin(t * 1.8f) * 3f);
            }
            if (animeGirlRight != null)
            {
                float bob = Mathf.Sin(t * 2.5f + 1.1f) * 0.035f;
                animeGirlRight.localPosition = girlRightBasePos + new Vector3(0f, bob, 0f);
                animeGirlRight.localRotation = Quaternion.Euler(0f, 195f + Mathf.Sin(t * 1.5f + 0.8f) * 8f, Mathf.Sin(t * 1.9f + 0.6f) * 3f);
            }

            // Animate Old White-Bearded Sensei & wooden training boards recoil
            if (senseiRoot != null)
            {
                if (isActivityActive)
                {
                    float lunge = Mathf.Max(0f, Mathf.Sin(t * 6.8f)) * 0.14f;
                    senseiRoot.localPosition = senseiBasePos + new Vector3(0f, Mathf.Abs(Mathf.Sin(t * 6.8f)) * 0.06f, lunge);
                    if (senseiStaff != null)
                    {
                        float swing = Mathf.Sin(t * 6.8f) * 42f;
                        senseiStaff.localRotation = senseiStaffBaseRot * Quaternion.Euler(swing, 0f, 0f);
                    }
                }
                else
                {
                    senseiRoot.localPosition = senseiBasePos + new Vector3(0f, Mathf.Sin(t * 2.0f) * 0.025f, 0f);
                    if (senseiStaff != null)
                    {
                        senseiStaff.localRotation = senseiStaffBaseRot * Quaternion.Euler(Mathf.Sin(t * 1.8f) * 5f, 0f, 0f);
                    }
                }
            }

            if (boardRecoilAmount > 0.001f && trainingBoards != null)
            {
                boardRecoilAmount = Mathf.MoveTowards(boardRecoilAmount, 0f, Time.deltaTime * 4.5f);
                float tilt = Mathf.Sin(boardRecoilAmount * Mathf.PI) * 24f;
                for (int i = 0; i < trainingBoards.Length; i++)
                {
                    if (trainingBoards[i] != null)
                    {
                        trainingBoards[i].localRotation = boardBaseRots[i] * Quaternion.Euler(tilt, 0f, 0f);
                    }
                }
            }

            if (!GameplayHUD.IsGameStarted) return;

            if (cachedPlayer == null)
            {
                cachedPlayer = FindAnyObjectByType<PlayerController>();
                if (cachedPlayer != null)
                {
                    cachedInput = cachedPlayer.GetComponent<PlayerInputAdapter>() ?? FindAnyObjectByType<PlayerInputAdapter>();
                    playerStats = cachedPlayer.GetComponent<PlayerStats>() ?? FindAnyObjectByType<PlayerStats>();
                    playerHealth = cachedPlayer.GetComponent<PlayerHealth>() ?? FindAnyObjectByType<PlayerHealth>();
                    playerAnimator = cachedPlayer.GetComponentInChildren<Animator>();
                }
            }
            if (cachedPlayer == null) return;

            if (isEnteringAnim) return;

            if (isActivityActive)
            {
                UpdateActiveActivity(t);
                return;
            }

            if (Time.unscaledTime < exitCooldownUntil)
            {
                playerInRing = false;
                return;
            }

            // Detect standing in the glowing entrance ground ring to show the "Girilsin mi?" prompt
            Vector3 pPos = cachedPlayer.transform.position;
            Vector3 myPos = transform.position;
            float dx = pPos.x - myPos.x;
            float dz = pPos.z - myPos.z;
            playerInRing = Mathf.Abs(pPos.y - myPos.y) < 3f && (dx * dx + dz * dz) <= 1.95f * 1.95f;
        }

        private void UpdateActiveActivity(float t)
        {
            if (activeAnchor != null)
            {
                var cc = cachedPlayer.GetComponent<CharacterController>();
                if (cc != null && cc.enabled) cc.enabled = false;

                if (mode == SakuraInteriorZoneMode.JacuzziSauna)
                {
                    // Gentle buoyant water bob sitting waist-deep in the jacuzzi between the 2 anime girls!
                    float bob = Mathf.Sin(t * 2.4f) * 0.03f;
                    cachedPlayer.transform.position = activeAnchor.position + new Vector3(0f, bob, 0f);
                    cachedPlayer.transform.rotation = activeAnchor.rotation;
                    if (playerHealth != null) playerHealth.Heal(32f * Time.deltaTime);
                }
                else
                {
                    // Synchronized wooden-board striking training alongside Old Sensei!
                    cachedPlayer.transform.position = activeAnchor.position;
                    cachedPlayer.transform.rotation = activeAnchor.rotation;

                    strikeTimer -= Time.deltaTime;
                    if (strikeTimer <= 0f)
                    {
                        strikeTimer = 0.92f;
                        strikeCount++;
                        if (playerAnimator != null)
                        {
                            playerAnimator.ResetTrigger(TriggerCombatHash);
                            playerAnimator.ResetTrigger(TriggerAxeHash);
                            playerAnimator.SetTrigger((strikeCount % 2 == 0) ? TriggerCombatHash : TriggerAxeHash);
                        }
                        StartCoroutine(TriggerBoardRecoilDelayed(0.20f));
                    }
                }
            }

            // Moving joystick/WASD exits the jacuzzi or dojo training smoothly
            if (Time.unscaledTime > exitCooldownUntil && cachedInput != null && cachedInput.MoveAxis.sqrMagnitude > 0.22f)
            {
                LeaveActivity();
            }
        }

        private IEnumerator TriggerBoardRecoilDelayed(float delay)
        {
            yield return new WaitForSeconds(delay);
            boardRecoilAmount = 1.0f;
            if (trainingBoards != null && trainingBoards.Length > 0 && trainingBoards[0] != null)
            {
                CombatFeedbackManager.ShowDamageNumber(trainingBoards[0].position + Vector3.up * 1.4f, 18f, isPlayerHit: false, isCritical: (strikeCount % 3 == 0));
            }
        }

        private void StartEnterActivity()
        {
            if (isEnteringAnim || isActivityActive || cachedPlayer == null || activeAnchor == null) return;
            StartCoroutine(HopIntoActivityRoutine());
        }

        private IEnumerator HopIntoActivityRoutine()
        {
            isEnteringAnim = true;
            playerInRing = false;

            var cc = cachedPlayer.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;

            Vector3 startPos = cachedPlayer.transform.position;
            Quaternion startRot = cachedPlayer.transform.rotation;
            Vector3 endPos = activeAnchor.position;
            Quaternion endRot = activeAnchor.rotation;

            float t = 0f;
            const float dur = 0.45f;
            while (t < dur)
            {
                t += Time.deltaTime;
                float k = Mathf.Clamp01(t / dur);
                float ease = k * k * (3f - 2f * k);
                float arc = Mathf.Sin(k * Mathf.PI) * 0.75f;
                cachedPlayer.transform.position = Vector3.Lerp(startPos, endPos, ease) + Vector3.up * arc;
                cachedPlayer.transform.rotation = Quaternion.Slerp(startRot, endRot, ease);
                yield return null;
            }

            cachedPlayer.transform.position = endPos;
            cachedPlayer.transform.rotation = endRot;

            isEnteringAnim = false;
            isActivityActive = true;
            strikeTimer = 0.15f;
            exitCooldownUntil = Time.unscaledTime + 0.75f;

            if (mode == SakuraInteriorZoneMode.JacuzziSauna && !zenBlessingClaimed && playerStats != null)
            {
                zenBlessingClaimed = true;
                playerStats.AddTempleBlessing(0f, 0.5f, 0f, 0.10f, 0f);
                GameplayHUD.ShowNotice("♨ Jakuzi Keyfi Kutsaması: +0.5 Hız & +%10 Fırtına Direnci!");
            }
        }

        private void LeaveActivity()
        {
            isActivityActive = false;
            playerInRing = false;
            exitCooldownUntil = Time.unscaledTime + 1.35f;

            if (cachedPlayer != null)
            {
                var cc = cachedPlayer.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                if (exitAnchor != null) cachedPlayer.transform.position = exitAnchor.position;
                if (cc != null) cc.enabled = true;
            }
        }

        private void EnsureStyles()
        {
            if (panelStyle != null) return;

            Color redTop = new Color(0.42f, 0.08f, 0.10f, 0.99f);
            Color redBot = new Color(0.22f, 0.04f, 0.06f, 0.99f);
            Color goldRim = new Color(0.98f, 0.76f, 0.16f, 1.00f);

            Color cardTop = new Color(0.16f, 0.10f, 0.12f, 0.98f);
            Color cardBot = new Color(0.09f, 0.06f, 0.08f, 0.99f);

            panelStyle = new GUIStyle(GUI.skin.box);
            panelStyle.normal.background = MakeBoxTex(96, 64, 14, redTop, redBot, goldRim);
            panelStyle.border = new RectOffset(16, 16, 16, 16);
            panelStyle.padding = new RectOffset(18, 18, 14, 16);

            cardStyle = new GUIStyle(GUI.skin.box);
            cardStyle.normal.background = MakeBoxTex(80, 64, 12, cardTop, cardBot, goldRim);
            cardStyle.border = new RectOffset(14, 14, 14, 14);
            cardStyle.padding = new RectOffset(14, 14, 12, 12);

            headerStyle = new GUIStyle(GUI.skin.label) { fontSize = 21, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            headerStyle.normal.textColor = new Color(1.00f, 0.86f, 0.28f);

            subStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            subStyle.normal.textColor = new Color(0.98f, 0.94f, 0.88f);

            titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            titleStyle.normal.textColor = new Color(1.00f, 0.84f, 0.30f);

            bodyStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, wordWrap = true };
            bodyStyle.normal.textColor = Color.white;

            btnReadyStyle = new GUIStyle(GUI.skin.button) { fontSize = 16, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            btnReadyStyle.normal.background = MakeBoxTex(64, 36, 10, new Color(0.14f, 0.68f, 0.26f, 1f), new Color(0.06f, 0.42f, 0.14f, 1f), new Color(0.56f, 0.98f, 0.46f, 1f));
            btnReadyStyle.hover.background = MakeBoxTex(64, 36, 10, new Color(0.20f, 0.80f, 0.32f, 1f), new Color(0.10f, 0.52f, 0.18f, 1f), Color.white);
            btnReadyStyle.border = new RectOffset(12, 12, 12, 12);
            btnReadyStyle.normal.textColor = Color.white;
            btnReadyStyle.hover.textColor = Color.white;

            btnExitStyle = new GUIStyle(btnReadyStyle);
            btnExitStyle.normal.background = MakeBoxTex(64, 36, 10, new Color(0.74f, 0.16f, 0.18f, 1f), new Color(0.46f, 0.08f, 0.10f, 1f), new Color(1.00f, 0.46f, 0.40f, 1f));
            btnExitStyle.hover.background = MakeBoxTex(64, 36, 10, new Color(0.88f, 0.22f, 0.22f, 1f), new Color(0.58f, 0.12f, 0.12f, 1f), Color.white);

            btnDoneStyle = new GUIStyle(btnReadyStyle);
            btnDoneStyle.normal.background = MakeBoxTex(64, 36, 10, new Color(0.22f, 0.20f, 0.22f, 0.95f), new Color(0.14f, 0.12f, 0.14f, 0.95f), new Color(0.55f, 0.52f, 0.55f, 0.8f));
            btnDoneStyle.hover.background = btnDoneStyle.normal.background;
            btnDoneStyle.normal.textColor = new Color(0.75f, 0.92f, 0.75f);
        }

        private void OnGUI()
        {
            if (!GameplayHUD.IsGameStarted || (!playerInRing && !isActivityActive)) return;

            EnsureStyles();

            float scale = Mathf.Clamp(Mathf.Min(Screen.width / 1280f, Screen.height / 720f), 0.65f, 2.5f);
            float virtW = Screen.width / scale;
            float virtH = Screen.height / scale;

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            // 1. Entry Confirmation Prompt ("Havuza girilsin mi?" / "Eğitime girilsin mi?")
            if (playerInRing && !isActivityActive)
            {
                float w = 480f;
                float h = 158f;
                GUILayout.BeginArea(new Rect((virtW - w) * 0.5f, virtH - h - 26f, w, h), panelStyle);
                if (mode == SakuraInteriorZoneMode.JacuzziSauna)
                {
                    GUILayout.Label("♨  HAVUZA GİRİLSİN Mİ?", headerStyle);
                    GUILayout.Space(4);
                    GUILayout.Label("Sıcak jakuzide iki anime kızıyla birlikte oturup canını doldur", subStyle);
                }
                else
                {
                    GUILayout.Label("🥋  EĞİTİME GİRİLSİN Mİ?", headerStyle);
                    GUILayout.Space(4);
                    GUILayout.Label("Yaşlı Sensei ile birlikte tahtalara vurarak ücretsiz güçlen", subStyle);
                }
                GUILayout.Space(10);
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("▶  GİR", btnReadyStyle, GUILayout.Width(175f), GUILayout.Height(40f)))
                {
                    StartEnterActivity();
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.EndArea();
            }
            // 2. Active Jacuzzi Sitting UI
            else if (isActivityActive && mode == SakuraInteriorZoneMode.JacuzziSauna)
            {
                float w = 520f;
                float h = 148f;
                GUILayout.BeginArea(new Rect((virtW - w) * 0.5f, virtH - h - 22f, w, h), panelStyle);
                GUILayout.Label("♨  SAKURA JAKUZİ & SAUNA KEYFİ", headerStyle);
                GUILayout.Space(4);
                GUILayout.Label("Sıcak jakuzide canın hızla yenileniyor (+32 Can/sn)  •  Yürüyerek veya Çık ile çıkabilirsin", subStyle);
                GUILayout.Space(8);
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Havuzdan Çık", btnExitStyle, GUILayout.Width(180f), GUILayout.Height(36f)))
                {
                    LeaveActivity();
                }
                GUILayout.FlexibleSpace();
                GUILayout.EndHorizontal();
                GUILayout.EndArea();
            }
            // 3. Active Dojo Training UI (with Old Sensei striking boards alongside you!)
            else if (isActivityActive && mode == SakuraInteriorZoneMode.DojoTraining)
            {
                float w = Mathf.Min(800f, virtW - 140f);
                float h = 305f;
                GUILayout.BeginArea(new Rect((virtW - w) * 0.5f, virtH - h - 20f, w, h), panelStyle);
                GUILayout.BeginHorizontal();
                GUILayout.FlexibleSpace();
                GUILayout.Label("🥋  SENSEI İLE TAHTA KIRMA EĞİTİMİ", headerStyle);
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Çık", btnExitStyle, GUILayout.Width(76f), GUILayout.Height(32f)))
                {
                    LeaveActivity();
                }
                GUILayout.EndHorizontal();
                GUILayout.Label("Yaşlı Sensei ile birlikte eğitim yapıyorsun! Ücretsiz kalıcı bonuslarını al:", subStyle);
                GUILayout.Space(8);

                float colW = (w - 60f) / 3f;
                GUILayout.BeginHorizontal();
                DrawDojoCard("⚔  Savaş Ustası", "Kalıcı +8 Savaş Hasarı", dojoSwordClaimed, colW, () =>
                {
                    dojoSwordClaimed = true;
                    if (playerStats != null) playerStats.AddTempleBlessing(8f, 0f, 0f, 0f, 0f);
                });
                GUILayout.Space(10);
                DrawDojoCard("💨  Rüzgâr Adımı", "-0.25s Dash & +0.6 Hız", dojoWindClaimed, colW, () =>
                {
                    dojoWindClaimed = true;
                    if (playerStats != null) playerStats.AddTempleBlessing(0f, 0.6f, 0.25f, 0f, 0f);
                });
                GUILayout.Space(10);
                DrawDojoCard("🌸  Hasat Uyumu", "+%20 Hasat & +%10 Direnç", dojoHarmonyClaimed, colW, () =>
                {
                    dojoHarmonyClaimed = true;
                    if (playerStats != null) playerStats.AddTempleBlessing(0f, 0f, 0f, 0.10f, 0.20f);
                });
                GUILayout.EndHorizontal();
                GUILayout.EndArea();
            }

            GUI.matrix = prevMatrix;
        }

        private void DrawDojoCard(string title, string desc, bool claimed, float width, System.Action onClaim)
        {
            GUILayout.BeginVertical(cardStyle, GUILayout.Width(width), GUILayout.Height(180f));
            GUILayout.Label(title, titleStyle);
            GUILayout.Space(8);
            GUILayout.Label(desc, bodyStyle);
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(claimed ? "✓  ALINDI" : "ÜCRETSİZ AL", claimed ? btnDoneStyle : btnReadyStyle, GUILayout.Height(38f)))
            {
                if (!claimed)
                {
                    onClaim?.Invoke();
                    GameplayHUD.ShowNotice($"⛩ {title} eğitimi tamamlandı!");
                }
            }
            GUILayout.EndVertical();
        }

        private static Texture2D MakeBoxTex(int w, int h, int r, Color top, Color bot, Color rim)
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
                    if (dist > r + 0.5f) tex.SetPixel(x, y, Color.clear);
                    else if (dist > r - 2.0f || x < 2 || x >= w - 2 || y < 2 || y >= h - 2) tex.SetPixel(x, y, rim);
                    else tex.SetPixel(x, y, grad);
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
