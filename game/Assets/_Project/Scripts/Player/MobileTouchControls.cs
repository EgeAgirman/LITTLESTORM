using LittleStorm.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace LittleStorm.Player
{
    /// <summary>
    /// Landscape mobile touch controls: floating left-thumb virtual joystick + right-thumb circular Dash button.
    /// Works with both Touchscreen (phone) and Mouse drag (Editor testing) using 1280x720 virtual scaling + SafeArea.
    /// </summary>
    public class MobileTouchControls : MonoBehaviour
    {
        private const float RefWidth = 1280f;
        private const float RefHeight = 720f;
        private const float StickRadius = 64f;
        private const float KnobRadius = 26f;

        private PlayerInputAdapter inputAdapter;
        private PlayerController playerController;

        private bool stickActive;
        private int activeTouchId = -1;
        private Vector2 stickOriginGui;
        private Vector2 stickCurrentGui;

        private Texture2D ringTex;
        private Texture2D knobTex;
        private Texture2D dashReadyTex;
        private Texture2D dashCoolTex;
        private GUIStyle dashLabelStyle;

        private void Update()
        {
            if (!GameplayHUD.IsGameStarted || GameplayHUD.IsModalOpen)
            {
                ResetStick();
                return;
            }

            if (inputAdapter == null) inputAdapter = FindAnyObjectByType<PlayerInputAdapter>();
            if (playerController == null) playerController = FindAnyObjectByType<PlayerController>();
            if (inputAdapter == null) return;

            float scale = GetUiScale();
            float virtW = Screen.width / scale;
            float virtH = Screen.height / scale;

            bool handledTouch = HandleTouchscreen(scale, virtW, virtH);
            if (!handledTouch)
            {
                HandleMouseFallback(scale, virtW, virtH);
            }
        }

        private bool HandleTouchscreen(float scale, float virtW, float virtH)
        {
            var ts = Touchscreen.current;
            if (ts == null) return false;

            bool anyTouch = false;
            var touches = ts.touches;
            for (int i = 0; i < touches.Count; i++)
            {
                TouchControl t = touches[i];
                var phase = t.phase.ReadValue();
                if (phase == UnityEngine.InputSystem.TouchPhase.None) continue;
                anyTouch = true;

                int tid = t.touchId.ReadValue();
                Vector2 screenPos = t.position.ReadValue();
                Vector2 guiPos = new Vector2(screenPos.x / scale, (Screen.height - screenPos.y) / scale);

                if (phase == UnityEngine.InputSystem.TouchPhase.Began)
                {
                    // Left half of landscape screen (below top HUD) activates floating joystick
                    if (!stickActive && guiPos.x < virtW * 0.52f && guiPos.y > 110f)
                    {
                        stickActive = true;
                        activeTouchId = tid;
                        stickOriginGui = guiPos;
                        stickCurrentGui = guiPos;
                    }
                    else if (GetDashButtonRect(virtW, virtH, scale).Contains(guiPos))
                    {
                        inputAdapter.TriggerVirtualDash();
                    }
                }
                else if (stickActive && tid == activeTouchId)
                {
                    if (phase == UnityEngine.InputSystem.TouchPhase.Ended || phase == UnityEngine.InputSystem.TouchPhase.Canceled)
                    {
                        ResetStick();
                    }
                    else
                    {
                        UpdateStickPosition(guiPos);
                    }
                }
            }

            if (!anyTouch && stickActive && activeTouchId != -1)
            {
                ResetStick();
            }

            return anyTouch;
        }

        private void HandleMouseFallback(float scale, float virtW, float virtH)
        {
            var mouse = Mouse.current;
            if (mouse == null) return;

            Vector2 screenPos = mouse.position.ReadValue();
            Vector2 guiPos = new Vector2(screenPos.x / scale, (Screen.height - screenPos.y) / scale);

            if (mouse.leftButton.wasPressedThisFrame)
            {
                if (guiPos.x < virtW * 0.45f && guiPos.y > 140f)
                {
                    stickActive = true;
                    activeTouchId = -1;
                    stickOriginGui = guiPos;
                    stickCurrentGui = guiPos;
                }
            }
            else if (mouse.leftButton.isPressed && stickActive && activeTouchId == -1)
            {
                UpdateStickPosition(guiPos);
            }
            else if (mouse.leftButton.wasReleasedThisFrame && stickActive && activeTouchId == -1)
            {
                ResetStick();
            }
        }

        private void UpdateStickPosition(Vector2 guiPos)
        {
            Vector2 delta = guiPos - stickOriginGui;
            Vector2 clamped = Vector2.ClampMagnitude(delta, StickRadius);
            stickCurrentGui = stickOriginGui + clamped;

            // GUI Y is down, world move Y is up
            Vector2 axis = new Vector2(clamped.x / StickRadius, -clamped.y / StickRadius);
            inputAdapter.SetVirtualMoveInput(axis);
        }

        private void ResetStick()
        {
            stickActive = false;
            activeTouchId = -1;
            if (inputAdapter != null) inputAdapter.SetVirtualMoveInput(Vector2.zero);
        }

        private void EnsureTextures()
        {
            if (ringTex != null) return;

            ringTex = MakeReticleRingTex(128, new Color(0.38f, 0.22f, 0.08f, 0.48f), new Color(0.98f, 0.76f, 0.28f, 0.94f), 4f);
            knobTex = MakeCircleTex(64, new Color(1.00f, 0.78f, 0.26f, 0.96f), new Color(0.52f, 0.28f, 0.08f, 0.98f), 4f);
            dashReadyTex = MakeReticleRingTex(128, new Color(0.16f, 0.76f, 0.28f, 0.96f), new Color(0.68f, 1.00f, 0.44f, 0.98f), 5f);
            dashCoolTex = MakeCircleTex(128, new Color(0.22f, 0.30f, 0.36f, 0.76f), new Color(0.62f, 0.74f, 0.82f, 0.62f), 3f);

            dashLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
            dashLabelStyle.normal.textColor = Color.white;
        }

        private void OnGUI()
        {
            if (!GameplayHUD.IsGameStarted) return;
            EnsureTextures();

            float scale = GetUiScale();
            float virtW = Screen.width / scale;
            float virtH = Screen.height / scale;

            Matrix4x4 prevMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));

            // 1. Virtual Joystick (active position or subtle resting hint in bottom-left)
            float safeLeft = Screen.safeArea.xMin / scale;
            Vector2 origin = stickActive ? stickOriginGui : new Vector2(safeLeft + 115f, virtH - 115f);
            Vector2 knob = stickActive ? stickCurrentGui : origin;

            Color prevCol = GUI.color;
            GUI.color = stickActive ? Color.white : new Color(1f, 1f, 1f, 0.42f);
            GUI.DrawTexture(new Rect(origin.x - StickRadius, origin.y - StickRadius, StickRadius * 2f, StickRadius * 2f), ringTex);
            GUI.DrawTexture(new Rect(knob.x - KnobRadius, knob.y - KnobRadius, KnobRadius * 2f, KnobRadius * 2f), knobTex);
            GUI.color = prevCol;

            // 2. Right-Thumb Circular DASH Button
            Rect dashRect = GetDashButtonRect(virtW, virtH, scale);
            float cd = playerController != null ? playerController.DashCooldownNormalized : 0f;
            bool ready = cd <= 0.01f;
            GUI.DrawTexture(dashRect, ready ? dashReadyTex : dashCoolTex);
            if (GUI.Button(dashRect, ready ? "DASH" : $"{Mathf.CeilToInt(cd * 100f)}%", dashLabelStyle))
            {
                if (inputAdapter != null) inputAdapter.TriggerVirtualDash();
            }

            GUI.matrix = prevMatrix;
        }

        private static Rect GetDashButtonRect(float virtW, float virtH, float scale)
        {
            float safeRight = (Screen.width - Screen.safeArea.xMax) / scale;
            const float size = 94f;
            return new Rect(virtW - safeRight - size - 36f, virtH - size - 40f, size, size);
        }

        private static float GetUiScale()
        {
            return Mathf.Clamp(Mathf.Min(Screen.width / RefWidth, Screen.height / RefHeight), 0.65f, 2.5f);
        }

        private static Texture2D MakeReticleRingTex(int size, Color fill, Color neon, float borderWidth)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float r = (size - 2) * 0.5f;
            float innerRingR = r * 0.78f;
            float cx = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - cx;
                    float dy = y - cx;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > r + 0.75f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                        continue;
                    }

                    float alpha = Mathf.Clamp01(r + 0.75f - dist);
                    bool isOuter = dist > r - borderWidth;
                    bool isInner = Mathf.Abs(dist - innerRingR) < 1.25f;
                    bool isTick = dist > r * 0.68f && (Mathf.Abs(dx) < 1.6f || Mathf.Abs(dy) < 1.6f);

                    Color c = fill;
                    if (isOuter || isTick) c = neon;
                    else if (isInner) c = new Color(neon.r, neon.g, neon.b, neon.a * 0.45f);
                    c.a *= alpha;
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D MakeCircleTex(int size, Color fill, Color border, float borderWidth)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            float r = (size - 2) * 0.5f;
            float cx = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x - cx;
                    float dy = y - cx;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist > r + 0.75f)
                    {
                        tex.SetPixel(x, y, Color.clear);
                    }
                    else
                    {
                        float alpha = Mathf.Clamp01(r + 0.75f - dist);
                        Color c = dist > r - borderWidth ? border : fill;
                        c.a *= alpha;
                        tex.SetPixel(x, y, c);
                    }
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
