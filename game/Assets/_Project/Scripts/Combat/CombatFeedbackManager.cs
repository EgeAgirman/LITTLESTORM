using LittleStorm.Core;
using UnityEngine;

namespace LittleStorm.Combat
{
    /// <summary>
    /// Zero-allocation pooled floating damage numbers and player damage screen-edge vignette flash.
    /// Automatically initializes on first combat event.
    /// </summary>
    public class CombatFeedbackManager : MonoBehaviour
    {
        private struct DamagePopup
        {
            public bool Active;
            public Vector3 WorldPos;
            public string Text;
            public Color Color;
            public float Timer;
            public float Duration;
            public float DriftX;
            public bool IsBig;
        }

        private const int PoolSize = 24;

        private static CombatFeedbackManager instance;

        private readonly DamagePopup[] pool = new DamagePopup[PoolSize];
        private int nextSlot;
        private float damageFlashAlpha;
        private Camera cachedCam;
        private GUIStyle popupStyle;
        private GUIStyle popupShadowStyle;
        private Texture2D vignetteTex;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
        }

        private static CombatFeedbackManager EnsureInstance()
        {
            if (instance != null) return instance;
            var go = new GameObject("_CombatFeedbackManager");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<CombatFeedbackManager>();
            return instance;
        }

        public static void ShowDamageNumber(Vector3 worldPos, float amount, bool isPlayerHit, bool isCritical = false)
        {
            var mgr = EnsureInstance();
            int idx = mgr.nextSlot;
            mgr.nextSlot = (mgr.nextSlot + 1) % PoolSize;

            int rounded = Mathf.Max(1, Mathf.RoundToInt(amount));
            mgr.pool[idx] = new DamagePopup
            {
                Active = true,
                WorldPos = worldPos + new Vector3(Random.Range(-0.35f, 0.35f), 1.65f, Random.Range(-0.35f, 0.35f)),
                Text = isPlayerHit ? $"-{rounded}" : $"-{rounded}",
                Color = isPlayerHit
                    ? new Color(1.00f, 0.24f, 0.24f, 1f)
                    : (isCritical ? new Color(1.00f, 0.92f, 0.20f, 1f) : new Color(1.00f, 0.98f, 0.88f, 1f)),
                Timer = 0f,
                Duration = isPlayerHit ? 0.95f : 0.80f,
                DriftX = Random.Range(-0.45f, 0.45f),
                IsBig = isCritical || isPlayerHit
            };
        }

        public static void TriggerPlayerDamageFlash(float intensity = 0.52f)
        {
            var mgr = EnsureInstance();
            mgr.damageFlashAlpha = Mathf.Clamp(Mathf.Max(mgr.damageFlashAlpha, intensity), 0f, 0.72f);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (damageFlashAlpha > 0f)
            {
                damageFlashAlpha = Mathf.Max(0f, damageFlashAlpha - dt * 1.85f);
            }

            for (int i = 0; i < PoolSize; i++)
            {
                if (!pool[i].Active) continue;
                pool[i].Timer += dt;
                pool[i].WorldPos.y += dt * 1.35f;
                pool[i].WorldPos.x += pool[i].DriftX * dt * 0.45f;
                if (pool[i].Timer >= pool[i].Duration)
                {
                    pool[i].Active = false;
                }
            }
        }

        private void EnsureStyles()
        {
            if (popupStyle == null)
            {
                popupStyle = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.MiddleCenter,
                    fontStyle = FontStyle.Bold,
                    fontSize = 20
                };
                popupShadowStyle = new GUIStyle(popupStyle);
                popupShadowStyle.normal.textColor = new Color(0f, 0f, 0f, 0.85f);
            }

            if (vignetteTex == null)
            {
                vignetteTex = BuildRedEdgeVignetteTex(64);
            }
        }

        private static Texture2D BuildRedEdgeVignetteTex(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)(size - 1)) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)(size - 1)) * 2f - 1f;
                    float dist = Mathf.Sqrt(nx * nx + ny * ny);
                    float edge = Mathf.SmoothStep(0.58f, 1.38f, dist);
                    px[y * size + x] = new Color(0.95f, 0.08f, 0.10f, edge * 0.85f);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            return tex;
        }

        private void OnGUI()
        {
            if (!GameplayHUD.IsGameStarted) return;
            EnsureStyles();

            // 1. Subtle red screen-edge damage vignette flash
            if (damageFlashAlpha > 0.01f && vignetteTex != null)
            {
                Color prev = GUI.color;
                GUI.color = new Color(1f, 1f, 1f, damageFlashAlpha);
                GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), vignetteTex, ScaleMode.StretchToFill);
                GUI.color = prev;
            }

            // 2. Pooled floating damage numbers
            if (cachedCam == null) cachedCam = Camera.main;
            if (cachedCam == null) return;

            for (int i = 0; i < PoolSize; i++)
            {
                if (!pool[i].Active) continue;
                Vector3 sp = cachedCam.WorldToScreenPoint(pool[i].WorldPos);
                if (sp.z <= 0.1f) continue;

                float t = Mathf.Clamp01(pool[i].Timer / pool[i].Duration);
                float alpha = 1f - Mathf.Pow(t, 2.2f);
                float pop = t < 0.15f ? Mathf.Lerp(0.75f, 1.25f, t / 0.15f) : Mathf.Lerp(1.25f, 0.95f, (t - 0.15f) / 0.85f);
                int fontSize = Mathf.RoundToInt((pool[i].IsBig ? 23f : 19f) * pop);

                float sx = sp.x;
                float sy = Screen.height - sp.y;
                Rect r = new Rect(sx - 55f, sy - 20f, 110f, 40f);

                popupShadowStyle.fontSize = fontSize;
                popupShadowStyle.normal.textColor = new Color(0f, 0f, 0f, alpha * 0.85f);
                GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), pool[i].Text, popupShadowStyle);

                popupStyle.fontSize = fontSize;
                Color c = pool[i].Color;
                c.a = alpha;
                popupStyle.normal.textColor = c;
                GUI.Label(r, pool[i].Text, popupStyle);
            }
        }
    }
}
