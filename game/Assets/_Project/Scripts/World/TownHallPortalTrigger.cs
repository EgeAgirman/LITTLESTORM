using System.Collections;
using LittleStorm.Core;
using LittleStorm.Player;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Persistent DontDestroyOnLoad runner that executes the cinematic teleport coroutine and screen veil
    /// so BiomeDistanceCuller disabling distant parcels can NEVER kill a portal transition mid-flight.
    /// </summary>
    public class TownHallPortalRunner : MonoBehaviour
    {
        private static TownHallPortalRunner instance;
        private static Texture2D veilTex;
        private static GUIStyle titleStyle;
        private float activeVeilAlpha;
        private string activeBannerText;

        public static TownHallPortalRunner Instance
        {
            get
            {
                if (instance == null)
                {
                    var go = new GameObject("TownHallPortalRunner");
                    DontDestroyOnLoad(go);
                    instance = go.AddComponent<TownHallPortalRunner>();
                }
                return instance;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRunner()
        {
            instance = null;
        }

        public void BeginTeleport(PlayerController player, Vector3 destPos, float destYaw, bool toInterior, string bannerTitle)
        {
            StartCoroutine(RunTeleportSequence(player, destPos, destYaw, toInterior, bannerTitle));
        }

        private IEnumerator RunTeleportSequence(PlayerController player, Vector3 destPos, float destYaw, bool toInterior, string bannerTitle)
        {
            TownHallPortalTrigger.SetTransitionState(true, 2.0f);
            activeBannerText = bannerTitle;

            Camera cam = Camera.main;
            float origFov = cam != null ? cam.fieldOfView : 45f;
            var camRig = cam != null ? cam.GetComponentInParent<IsometricCameraRig>() : null;

            GameObject beamGo = CreateBeamEffect(player.transform.position);

            try
            {
                // Phase 1 (0.38s): Rising golden-emerald light beam + subtle camera zoom-in
                float t = 0f;
                const float beamDur = 0.38f;
                while (t < beamDur)
                {
                    t += Time.unscaledDeltaTime;
                    float k = Mathf.Clamp01(t / beamDur);
                    float ease = k * k * (3f - 2f * k);
                    if (beamGo != null && player != null)
                    {
                        beamGo.transform.position = player.transform.position + Vector3.up * (ease * 2.2f);
                        beamGo.transform.localScale = new Vector3(
                            Mathf.Lerp(0.6f, 2.2f, ease),
                            Mathf.Lerp(0.4f, 5.5f, ease),
                            Mathf.Lerp(0.6f, 2.2f, ease));
                    }
                    if (cam != null)
                    {
                        cam.fieldOfView = Mathf.Lerp(origFov, origFov - 7f, ease);
                    }
                    yield return null;
                }

                // Phase 2 (0.28s): Smooth luminous warm gold-ivory veil fade-in
                t = 0f;
                const float fadeInDur = 0.28f;
                while (t < fadeInDur)
                {
                    t += Time.unscaledDeltaTime;
                    activeVeilAlpha = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / fadeInDur));
                    yield return null;
                }
                activeVeilAlpha = 1f;

                if (beamGo != null) Destroy(beamGo);

                // Teleport player safely across the realm boundary
                if (player != null)
                {
                    var cc = player.GetComponent<CharacterController>();
                    if (cc != null) cc.enabled = false;
                    player.transform.position = destPos;
                    player.transform.rotation = Quaternion.Euler(0f, destYaw, 0f);
                    if (cc != null) cc.enabled = true;
                }

                TownHallPortalTrigger.SetInsideInterior(toInterior);

                if (camRig != null)
                {
                    camRig.transform.position = destPos;
                }
                if (cam != null) cam.fieldOfView = origFov;

                yield return new WaitForSecondsRealtime(0.20f);

                // Phase 3 (0.42s): Smooth veil fade-out revealing the new world!
                t = 0f;
                const float fadeOutDur = 0.42f;
                while (t < fadeOutDur)
                {
                    t += Time.unscaledDeltaTime;
                    activeVeilAlpha = Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(t / fadeOutDur));
                    yield return null;
                }
            }
            finally
            {
                if (beamGo != null) Destroy(beamGo);
                if (cam != null) cam.fieldOfView = origFov;
                activeVeilAlpha = 0f;
                TownHallPortalTrigger.SetTransitionState(false, 1.35f);
            }
        }

        private static GameObject CreateBeamEffect(Vector3 worldPos)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "TownHallTeleportBeam";
            if (go.TryGetComponent<Collider>(out var c)) Destroy(c);
            go.transform.position = worldPos;
            go.transform.localScale = new Vector3(0.6f, 0.4f, 0.6f);

            if (go.TryGetComponent<Renderer>(out var r))
            {
                Shader unlit = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
                var mat = new Material(unlit);
                if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
                if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
                if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
                if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                Color col = new Color(0.32f, 0.98f, 0.76f, 0.48f);
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
                if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
            }

            return go;
        }

        private void OnGUI()
        {
            if (activeVeilAlpha <= 0.005f) return;

            if (veilTex == null)
            {
                veilTex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                veilTex.SetPixel(0, 0, new Color(0.98f, 0.94f, 0.80f, 1f));
                veilTex.Apply();
            }

            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 36,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };
            }

            Color prevCol = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, activeVeilAlpha);
            GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), veilTex);

            if (!string.IsNullOrEmpty(activeBannerText))
            {
                titleStyle.normal.textColor = new Color(0.14f, 0.36f, 0.22f, activeVeilAlpha);
                GUI.Label(new Rect(0f, Screen.height * 0.42f, Screen.width, 80f), activeBannerText, titleStyle);
            }
            GUI.color = prevCol;
        }
    }

    /// <summary>
    /// Interactive teleport circle for both Town Hall and Sakura Temple:
    /// detects player entry reliably via both proximity check and trigger collider,
    /// and delegates the cinematic transition to the persistent TownHallPortalRunner.
    /// </summary>
    public class TownHallPortalTrigger : MonoBehaviour
    {
        public static bool IsPlayerInsideTownHall { get; private set; }
        public static bool IsTransitioning { get; private set; }
        private static float globalCooldownUntil;
        private static PlayerController cachedPlayer;

        private Vector3 destinationWorldPos;
        private float destinationYaw;
        private bool entersInterior;
        private string bannerTitle;
        private Transform ringVisual;
        private Vector3 ringBaseScale;
        private const float TriggerRadius = 1.65f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsPlayerInsideTownHall = false;
            IsTransitioning = false;
            globalCooldownUntil = 0f;
            cachedPlayer = null;
        }

        internal static void SetTransitionState(bool transitioning, float cooldownSeconds)
        {
            IsTransitioning = transitioning;
            globalCooldownUntil = Time.unscaledTime + cooldownSeconds;
        }

        internal static void SetInsideInterior(bool inside)
        {
            IsPlayerInsideTownHall = inside;
        }

        public void Configure(Vector3 destPos, float destYaw, bool toInterior, string title, Transform ring = null)
        {
            destinationWorldPos = destPos;
            destinationYaw = destYaw;
            entersInterior = toInterior;
            bannerTitle = title;
            ringVisual = ring;
            if (ringVisual != null) ringBaseScale = ringVisual.localScale;
        }

        private void Update()
        {
            if (ringVisual != null)
            {
                float s = 1.0f + 0.06f * Mathf.Sin(Time.time * 3.2f);
                ringVisual.localScale = new Vector3(ringBaseScale.x * s, ringBaseScale.y, ringBaseScale.z * s);
            }

            if (IsTransitioning || Time.unscaledTime < globalCooldownUntil || !GameplayHUD.IsGameStarted) return;

            if (cachedPlayer == null) cachedPlayer = FindAnyObjectByType<PlayerController>();
            if (cachedPlayer == null) return;

            Vector3 pPos = cachedPlayer.transform.position;
            Vector3 myPos = transform.position;
            float dx = pPos.x - myPos.x;
            float dz = pPos.z - myPos.z;
            float dy = Mathf.Abs(pPos.y - myPos.y);

            if (dy < 3.0f && (dx * dx + dz * dz) <= TriggerRadius * TriggerRadius)
            {
                TownHallPortalRunner.Instance.BeginTeleport(cachedPlayer, destinationWorldPos, destinationYaw, entersInterior, bannerTitle);
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            if (IsTransitioning || Time.unscaledTime < globalCooldownUntil || !GameplayHUD.IsGameStarted) return;
            if (!other.TryGetComponent<PlayerController>(out var player)) return;

            cachedPlayer = player;
            TownHallPortalRunner.Instance.BeginTeleport(player, destinationWorldPos, destinationYaw, entersInterior, bannerTitle);
        }
    }
}
