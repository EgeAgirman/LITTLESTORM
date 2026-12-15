using LittleStorm.Core;
using LittleStorm.World;
using UnityEngine;

namespace LittleStorm.Player
{
    /// <summary>
    /// Renders a bold, high-contrast 3D directional arrow hovering directly above the player's head,
    /// pointing smoothly toward the active parcel unlock pad whenever the player moves away from it.
    /// </summary>
    public class PlayerUnlockPointerArrow : MonoBehaviour
    {
        [Header("Visibility & Placement")]
        [SerializeField] private float showDistance = 10.5f;
        [SerializeField] private float hideDistance = 8.5f;
        [SerializeField] private float hoverHeight = 3.25f;
        [SerializeField] private float arrowScale = 0.62f;

        private ArchipelagoWorldGenerator worldGenerator;
        private Transform arrowRoot;
        private Transform arrowVisual;
        private TextMesh distanceLabel;
        private bool isShowing;

        private void Start()
        {
            worldGenerator = FindAnyObjectByType<ArchipelagoWorldGenerator>();
            BuildArrowVisual();
            SetVisible(false);
        }

        private void LateUpdate()
        {
            if (arrowRoot == null) return;

            if (!GameplayHUD.IsGameStarted)
            {
                SetVisible(false);
                return;
            }

            if (worldGenerator == null)
            {
                worldGenerator = FindAnyObjectByType<ArchipelagoWorldGenerator>();
                if (worldGenerator == null) return;
            }

            Transform pad = worldGenerator.ActiveUnlockPadTransform;
            if (pad == null)
            {
                SetVisible(false);
                return;
            }

            Vector3 toPad = pad.position - transform.position;
            toPad.y = 0f;
            float dist = toPad.magnitude;

            if (!isShowing && dist >= showDistance) SetVisible(true);
            else if (isShowing && dist <= hideDistance) SetVisible(false);

            if (!isShowing || toPad.sqrMagnitude < 0.001f) return;

            Vector3 dir = toPad / dist;
            Quaternion targetRot = Quaternion.LookRotation(dir, Vector3.up);

            // Hover directly above the player's head in world space (decoupled from player yaw)
            float bobY = Mathf.Sin(Time.time * 4.2f) * 0.14f;
            arrowRoot.position = transform.position + Vector3.up * (hoverHeight + bobY);
            arrowRoot.rotation = Quaternion.Slerp(arrowRoot.rotation, targetRot, Time.deltaTime * 12f);

            // Smooth forward thrust pulse
            float wave = Mathf.Sin(Time.time * 5.0f);
            float thrust = wave * 0.16f;
            float scalePulse = 1f + 0.05f * wave;
            arrowVisual.localPosition = new Vector3(0f, 0f, thrust);
            arrowVisual.localScale = Vector3.one * (arrowScale * scalePulse);

            if (distanceLabel != null)
            {
                distanceLabel.text = $"{Mathf.RoundToInt(dist)}m";
                if (Camera.main != null)
                {
                    distanceLabel.transform.rotation = Quaternion.LookRotation(
                        distanceLabel.transform.position - Camera.main.transform.position);
                }
            }
        }

        private void OnDestroy()
        {
            if (arrowRoot != null) Destroy(arrowRoot.gameObject);
        }

        private void SetVisible(bool visible)
        {
            isShowing = visible;
            if (arrowRoot != null && arrowRoot.gameObject.activeSelf != visible)
            {
                arrowRoot.gameObject.SetActive(visible);
            }
        }

        private void BuildArrowVisual()
        {
            arrowRoot = new GameObject("PlayerUnlockPointerArrow").transform;
            arrowVisual = new GameObject("ArrowMeshGroup").transform;
            arrowVisual.SetParent(arrowRoot, false);

            Mesh mainMesh = BuildFacetedChevronMesh(1.0f);

            // Single bold sunlit golden-yellow sculpted arrow
            Material goldMat = CreateUnlitMaterial(new Color(1.00f, 0.82f, 0.22f));
            var mainGo = new GameObject("ArrowBody");
            mainGo.transform.SetParent(arrowVisual, false);
            mainGo.AddComponent<MeshFilter>().sharedMesh = mainMesh;
            var mainMr = mainGo.AddComponent<MeshRenderer>();
            mainMr.sharedMaterial = goldMat;
            mainMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // High-contrast deep espresso outline backing so the arrow pops against grass, snow, sand, and lava
            Material outlineMat = CreateUnlitMaterial(new Color(0.14f, 0.09f, 0.06f));
            var outlineGo = new GameObject("ArrowOutline");
            outlineGo.transform.SetParent(arrowVisual, false);
            outlineGo.transform.localPosition = new Vector3(0f, -0.05f, -0.02f);
            outlineGo.transform.localScale = new Vector3(1.14f, 0.85f, 1.12f);
            outlineGo.AddComponent<MeshFilter>().sharedMesh = mainMesh;
            var outlineMr = outlineGo.AddComponent<MeshRenderer>();
            outlineMr.sharedMaterial = outlineMat;
            outlineMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // Crisp warm sunlit gold distance readout floating neatly above
            var labelGo = new GameObject("DistanceLabel");
            labelGo.transform.SetParent(arrowRoot, false);
            labelGo.transform.localPosition = new Vector3(0f, 0.44f, 0f);
            distanceLabel = labelGo.AddComponent<TextMesh>();
            distanceLabel.alignment = TextAlignment.Center;
            distanceLabel.anchor = TextAnchor.MiddleCenter;
            distanceLabel.fontSize = 36;
            distanceLabel.fontStyle = FontStyle.Bold;
            distanceLabel.characterSize = 0.082f;
            distanceLabel.color = new Color(1.00f, 0.94f, 0.64f);
        }

        private static Material CreateUnlitMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit")
                            ?? Shader.Find("Unlit/Color")
                            ?? Shader.Find("Standard");
            var mat = new Material(shader);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            return mat;
        }

        private static Mesh BuildFacetedChevronMesh(float scale)
        {
            // Sculpted swept-wing 3D diamond chevron pointing along +Z with a raised central ridge
            Vector3[] verts =
            {
                new Vector3( 0.00f,  0.00f,  1.15f) * scale, // 0: sharp front tip
                new Vector3( 0.82f,  0.00f, -0.45f) * scale, // 1: swept right wingtip
                new Vector3( 0.00f,  0.00f, -0.10f) * scale, // 2: inner rear notch
                new Vector3(-0.82f,  0.00f, -0.45f) * scale, // 3: swept left wingtip
                new Vector3( 0.00f,  0.22f,  0.22f) * scale, // 4: raised top ridge peak
                new Vector3( 0.00f, -0.16f,  0.22f) * scale, // 5: beveled bottom ridge peak
            };

            int[] tris =
            {
                // Top faceted faces
                4, 0, 1,
                4, 1, 2,
                4, 2, 3,
                4, 3, 0,
                // Bottom faceted faces
                5, 1, 0,
                5, 2, 1,
                5, 3, 2,
                5, 0, 3
            };

            var mesh = new Mesh { name = "FacetedChevronArrowMesh" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
