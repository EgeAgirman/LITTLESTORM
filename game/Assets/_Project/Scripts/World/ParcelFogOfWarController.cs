using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace LittleStorm.World
{
    /// <summary>
    /// Clash-of-Clans / Don't-Starve-Inspired Layered Cloud-Sea Fog of War:
    /// - Locked parcels sit flush edge-to-edge with unlocked terrain using exact jittered polygon corners,
    ///   rendered as soft mist-washed organic terrain beneath a living dappled cloud-shadow veil
    ///   (never flat black/empty blocks).
    /// - 3 continuous, overlapping, feathered cloud strata (Base Mist Deck, Mid Cloud Sea, Sunlit Crown)
    ///   merge seamlessly via world-space fBM noise in LittleStorm/URP_StylizedCloudSprite.
    /// - On RevealParcel: the cloud-shadow veil recedes smoothly across the newly unlocked island along a
    ///   linear soft-gradient front (URP_CloudShadowSweep), while the 3 cloud layers drift slowly back
    ///   tier-by-tier and organically dissolve/evaporate into wispy tendrils!
    /// </summary>
    public class ParcelFogOfWarController : MonoBehaviour
    {
        private struct CloudLayerSheet
        {
            public Transform Transform;
            public SpriteRenderer Renderer;
            public Vector3 BaseLocalPos;
            public Vector3 BaseScale;
            public Vector3 LateralDriftDir;
            public Color BaseColor;
            public float TargetAlpha;
            public int Tier; // 0 = Base Mist Deck, 1 = Mid Cloud Sea, 2 = Sunlit Upper Layer
            public float DriftSpeed;
            public float DriftRadius;
            public float Phase;
            public float BaseRoll;
        }

        private class FogCanopy
        {
            public Vector2Int Coord;
            public Vector3 WorldCenter;
            public Transform Root;
            public GameObject GhostTerrainObj;
            public GameObject ShadowVeilObj;
            public MeshRenderer ShadowVeilRenderer;
            public CloudLayerSheet[] Sheets;
            public bool IsDissipating;
            public float DissipateTimer;
            public float FadeInTimer;
            public Vector3 SweepDir;
        }

        private const float DissipateDuration = 2.40f;
        private const float FadeInDuration = 0.85f;
        private const float DefaultHexRadius = 10.5f;

        private static Sprite[] sharedCloudSprites;
        private static Material sharedSpriteMat;
        private static Material sharedShadowSweepMat;
        private static Material sharedGhostCliffMat;
        private static readonly Dictionary<int, Material> ghostTopMatCache = new();

        private static readonly int DissolveId       = Shader.PropertyToID("_Dissolve");
        private static readonly int SweepProgressId  = Shader.PropertyToID("_SweepProgress");
        private static readonly int SweepOriginId    = Shader.PropertyToID("_SweepOrigin");
        private static readonly int SweepDirId       = Shader.PropertyToID("_SweepDir");
        private static readonly int SweepSpanId      = Shader.PropertyToID("_SweepSpan");
        private static readonly int GradientWidthId  = Shader.PropertyToID("_GradientWidth");

        private readonly Dictionary<Vector2Int, FogCanopy> canopies = new();
        private readonly List<FogCanopy> dissipatingList = new();
        private MaterialPropertyBlock sharedMpb;
        private Quaternion cachedCloudRot = Quaternion.Euler(52f, 45f, 0f);
        private Camera cachedCam;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            sharedCloudSprites = null;
            sharedSpriteMat = null;
            sharedShadowSweepMat = null;
            sharedGhostCliffMat = null;
            ghostTopMatCache.Clear();
        }

        private void Awake()
        {
            sharedMpb = new MaterialPropertyBlock();
        }

        /// <summary>
        /// Generates 4 ultra-soft, wide, wispy painterly cloud-bank sprites (256x256 RGBA) designed to overlap
        /// into lush continuous cloud layers rather than harsh individual circles.
        /// </summary>
        private static Sprite[] GetOrCreateCloudSprites()
        {
            if (sharedCloudSprites != null && sharedCloudSprites.Length == 4 && sharedCloudSprites[0] != null)
                return sharedCloudSprites;

            Vector4[][] recipes =
            {
                // 0: Wide Silky Cloud Blanket (broad soft horizontal expanse)
                new[]
                {
                    new Vector4(0.50f, 0.48f, 0.40f, 0.28f),
                    new Vector4(0.24f, 0.46f, 0.26f, 0.22f),
                    new Vector4(0.76f, 0.47f, 0.26f, 0.22f),
                    new Vector4(0.38f, 0.58f, 0.26f, 0.22f),
                    new Vector4(0.62f, 0.57f, 0.26f, 0.22f),
                },
                // 1: Lush Multi-Billow Bank (overlapping mid-sea layer)
                new[]
                {
                    new Vector4(0.48f, 0.46f, 0.36f, 0.26f),
                    new Vector4(0.28f, 0.50f, 0.24f, 0.22f),
                    new Vector4(0.70f, 0.48f, 0.25f, 0.22f),
                    new Vector4(0.48f, 0.62f, 0.28f, 0.24f),
                    new Vector4(0.35f, 0.58f, 0.20f, 0.18f),
                    new Vector4(0.63f, 0.59f, 0.20f, 0.18f),
                },
                // 2: Sweeping Feathered Mist Veil (wide wispy stratus sheet)
                new[]
                {
                    new Vector4(0.50f, 0.50f, 0.44f, 0.22f),
                    new Vector4(0.25f, 0.49f, 0.26f, 0.18f),
                    new Vector4(0.75f, 0.51f, 0.26f, 0.18f),
                    new Vector4(0.42f, 0.57f, 0.24f, 0.17f),
                    new Vector4(0.60f, 0.56f, 0.24f, 0.17f),
                },
                // 3: Soft Sunlit Crown Drift (airy top cloud cap)
                new[]
                {
                    new Vector4(0.50f, 0.49f, 0.34f, 0.26f),
                    new Vector4(0.30f, 0.47f, 0.24f, 0.21f),
                    new Vector4(0.70f, 0.48f, 0.24f, 0.21f),
                    new Vector4(0.47f, 0.61f, 0.25f, 0.21f),
                    new Vector4(0.60f, 0.58f, 0.22f, 0.19f),
                }
            };

            sharedCloudSprites = new Sprite[recipes.Length];
            for (int i = 0; i < recipes.Length; i++)
            {
                Texture2D tex = BuildSilkyCloudTexture(256, recipes[i], seedOffset: i * 23.1f);
                sharedCloudSprites[i] = Sprite.Create(
                    tex,
                    new Rect(0f, 0f, tex.width, tex.height),
                    new Vector2(0.5f, 0.50f),
                    pixelsPerUnit: 100f,
                    extrude: 0u,
                    meshType: SpriteMeshType.FullRect);
                sharedCloudSprites[i].name = $"CloudStratumSprite_{i}";
            }

            return sharedCloudSprites;
        }

        private static Texture2D BuildSilkyCloudTexture(int size, Vector4[] lobes, float seedOffset)
        {
            var pixels = new Color[size * size];

            for (int y = 0; y < size; y++)
            {
                float v = y / (float)(size - 1);
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)(size - 1);

                    // Multi-octave organic wispy perturbation so edges feel like soft painted vapor, never hard circles
                    float n1 = Mathf.PerlinNoise(u * 3.6f + seedOffset, v * 3.6f + seedOffset * 0.7f) - 0.5f;
                    float n2 = Mathf.PerlinNoise(u * 7.8f + seedOffset * 1.7f, v * 7.8f + 5.1f) - 0.5f;
                    float n3 = Mathf.PerlinNoise(u * 15.0f + 2.3f, v * 15.0f + seedOffset) - 0.5f;
                    float wu = u + n1 * 0.075f + n2 * 0.030f + n3 * 0.010f;
                    float wv = v + n1 * 0.075f + n2 * 0.030f + n3 * 0.010f;

                    // Soft additive/smooth-max Gaussian accumulation for velvety density gradient!
                    float accum = 0f;
                    float topLight = 0f;

                    for (int i = 0; i < lobes.Length; i++)
                    {
                        Vector4 lb = lobes[i];
                        float dx = (wu - lb.x) / lb.z;
                        float dy = (wv - lb.y) / lb.w;
                        float d2 = dx * dx + dy * dy;
                        float g = Mathf.Exp(-d2 * 1.85f);
                        accum += g * 0.62f;

                        float lobeLit = Mathf.Clamp01(0.48f + dy * 0.42f - dx * 0.16f) * g;
                        topLight = Mathf.Max(topLight, lobeLit);
                    }

                    // Broad smooth elliptical fade to guaranteed 0 alpha well before texture borders
                    float ex = (u - 0.5f) * 2f;
                    float ey = (v - 0.5f) * 2f;
                    float radialFade = 1f - Mathf.SmoothStep(0.55f, 0.98f, Mathf.Sqrt(ex * ex + ey * ey));

                    float alpha = Mathf.SmoothStep(0.06f, 0.85f, accum) * radialFade;

                    // Airy sunlit ivory crown -> soft sky-mist base (bright, clean, never muddy!)
                    float vertShade = Mathf.Clamp01((v - 0.18f) / 0.65f);
                    float lit = Mathf.Clamp01(vertShade * 0.58f + topLight * 0.54f + n1 * 0.10f);

                    Color shadowBase = new Color(0.84f, 0.91f, 0.98f, 1f);
                    Color creamCrown = new Color(1.00f, 0.995f, 0.985f, 1f);
                    Color col = Color.Lerp(shadowBase, creamCrown, lit);
                    col.a = alpha;

                    pixels[y * size + x] = col;
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = $"SilkyCloudTex_{seedOffset:F0}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            tex.SetPixels(pixels);
            tex.Apply(true, false);
            return tex;
        }

        private static Material GetOrCreateSpriteMaterial()
        {
            if (sharedSpriteMat != null) return sharedSpriteMat;
            Shader sh = Shader.Find("LittleStorm/URP_StylizedCloudSprite")
                     ?? Shader.Find("Sprites/Default");
            sharedSpriteMat = new Material(sh) { name = "Mat_CloudSeaStratum" };
            return sharedSpriteMat;
        }

        private static Material GetOrCreateShadowSweepMaterial()
        {
            if (sharedShadowSweepMat != null) return sharedShadowSweepMat;
            Shader sh = Shader.Find("LittleStorm/URP_CloudShadowSweep")
                     ?? Shader.Find("Universal Render Pipeline/Unlit");
            sharedShadowSweepMat = new Material(sh) { name = "Mat_CloudShadowSweep" };
            return sharedShadowSweepMat;
        }

        /// <summary>
        /// Airy, semi-transparent mist-washed ghost terrain for locked parcels inside an unlocked biome.
        /// </summary>
        private static Material[] GetOrCreateMistyGhostMaterials(Color biomeTint)
        {
            int key = ((int)(biomeTint.r * 10) << 8) ^ ((int)(biomeTint.g * 10) << 4) ^ (int)(biomeTint.b * 10);
            if (!ghostTopMatCache.TryGetValue(key, out Material topMat) || topMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit")
                         ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                         ?? Shader.Find("Standard");
                topMat = new Material(sh) { name = "Mat_MistyUnexploredTop" };

                Color mistWash = new Color(0.68f, 0.80f, 0.90f, 1f);
                Color finalTop = Color.Lerp(biomeTint, mistWash, 0.58f);
                finalTop.a = 0.34f; // Subtle, airy translucency
                ConfigureTransparentGhostMat(topMat, finalTop);
                ghostTopMatCache[key] = topMat;
            }

            if (sharedGhostCliffMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit")
                         ?? Shader.Find("Universal Render Pipeline/Simple Lit")
                         ?? Shader.Find("Standard");
                sharedGhostCliffMat = new Material(sh) { name = "Mat_MistyUnexploredCliff" };
                Color cliffCol = new Color(0.46f, 0.56f, 0.66f, 0.26f);
                ConfigureTransparentGhostMat(sharedGhostCliffMat, cliffCol);
            }

            return new[] { topMat, sharedGhostCliffMat };
        }

        private static void ConfigureTransparentGhostMat(Material mat, Color col)
        {
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", col);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", col);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.05f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", 0f);
            if (mat.HasProperty("_SrcBlend")) mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (mat.HasProperty("_ZWrite")) mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent - 10;
        }

        private static Mesh BuildExactGhostPolygonMesh(Vector3[] localCorners)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var topTris = new List<int>();
            var cliffTris = new List<int>();

            Vector3 centroid = Vector3.zero;
            for (int i = 0; i < 6; i++) centroid += localCorners[i];
            centroid /= 6f;

            const float topY = -0.02f;
            const float midY = -1.40f;
            const float botY = -4.00f;

            Vector3[] topRing = new Vector3[6];
            Vector3[] midRing = new Vector3[6];
            Vector3[] botRing = new Vector3[6];

            for (int i = 0; i < 6; i++)
            {
                Vector3 c = localCorners[i];
                Vector3 tapered = Vector3.Lerp(centroid, c, 0.82f);
                topRing[i] = new Vector3(c.x, topY, c.z);
                midRing[i] = new Vector3(c.x, midY, c.z);
                botRing[i] = new Vector3(tapered.x, botY, tapered.z);
            }

            // Submesh 0: Softly faceted gentle terrain top (clean flat edges so zero seam gaps)
            int centerIdx = verts.Count;
            verts.Add(new Vector3(centroid.x, topY + 0.08f, centroid.z));
            norms.Add(Vector3.up);
            for (int i = 0; i < 6; i++)
            {
                verts.Add(topRing[i]);
                norms.Add(Vector3.up);
            }
            for (int i = 0; i < 6; i++)
            {
                int next = (i + 1) % 6;
                topTris.Add(centerIdx);
                topTris.Add(centerIdx + 1 + i);
                topTris.Add(centerIdx + 1 + next);
            }

            // Submesh 1: Rocky tapered cliff foundation matching real islands
            for (int i = 0; i < 6; i++)
            {
                int next = (i + 1) % 6;
                AddQuad(verts, norms, cliffTris, topRing[i], midRing[i], midRing[next], topRing[next]);
                AddQuad(verts, norms, cliffTris, midRing[i], botRing[i], botRing[next], midRing[next]);
            }

            var mesh = new Mesh { name = "MistyGhostParcelMesh", subMeshCount = 2 };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTriangles(topTris, 0);
            mesh.SetTriangles(cliffTris, 1);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildShadowVeilMesh(Vector3[] localCorners)
        {
            // Subdivided 2-ring hex mesh hovering gently above terrain so linear gradient sweep has smooth coverage
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var tris = new List<int>();

            Vector3 centroid = Vector3.zero;
            for (int i = 0; i < 6; i++) centroid += localCorners[i];
            centroid /= 6f;

            const float veilY = 0.26f;
            verts.Add(new Vector3(centroid.x, veilY, centroid.z));
            norms.Add(Vector3.up);

            // Slightly expanded outer edge (1.03x) so shadow sweeps smoothly over the border seam too
            for (int i = 0; i < 6; i++)
            {
                Vector3 c = Vector3.Lerp(centroid, localCorners[i], 1.03f);
                verts.Add(new Vector3(c.x, veilY, c.z));
                norms.Add(Vector3.up);
            }
            for (int i = 0; i < 6; i++)
            {
                int next = (i + 1) % 6;
                tris.Add(0);
                tris.Add(1 + i);
                tris.Add(1 + next);
            }

            var mesh = new Mesh { name = "CloudShadowSweepVeilMesh" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void AddQuad(List<Vector3> verts, List<Vector3> norms, List<int> tris,
            Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Vector3 n = Vector3.Cross(b - a, c - a).normalized;
            int idx = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            verts.Add(d);
            norms.Add(n);
            norms.Add(n);
            norms.Add(n);
            norms.Add(n);
            tris.Add(idx);
            tris.Add(idx + 1);
            tris.Add(idx + 2);
            tris.Add(idx);
            tris.Add(idx + 2);
            tris.Add(idx + 3);
        }

        public void EnsureFogOnLockedParcel(Vector2Int coord, Vector3 worldPos, Color biomeTint, Vector3[] worldCorners = null)
        {
            if (canopies.ContainsKey(coord)) return;
            if (sharedMpb == null) sharedMpb = new MaterialPropertyBlock();

            var sprites = GetOrCreateCloudSprites();
            var spriteMat = GetOrCreateSpriteMaterial();
            var shadowMat = GetOrCreateShadowSweepMaterial();

            var root = new GameObject($"CloudFogParcel_{coord.x}_{coord.y}").transform;
            root.SetParent(transform, false);
            root.position = worldPos;

            Vector3[] localCorners = new Vector3[6];
            if (worldCorners != null && worldCorners.Length == 6)
            {
                for (int i = 0; i < 6; i++)
                    localCorners[i] = new Vector3(worldCorners[i].x - worldPos.x, 0f, worldCorners[i].z - worldPos.z);
            }
            else
            {
                for (int i = 0; i < 6; i++)
                {
                    float rad = (i * 60f) * Mathf.Deg2Rad;
                    localCorners[i] = new Vector3(Mathf.Sin(rad) * DefaultHexRadius, 0f, Mathf.Cos(rad) * DefaultHexRadius);
                }
            }

            int seed = coord.x * 92821 ^ coord.y * 68917;
            var rng = new System.Random(seed);

            // Default outward sweep direction (from origin toward this parcel; overridden with exact parent direction on Reveal)
            Vector3 awayDir = new Vector3(worldPos.x, 0f, worldPos.z);
            float distFromOrigin = awayDir.magnitude;
            if (distFromOrigin > 0.1f) awayDir /= distFromOrigin;
            else awayDir = new Vector3(0.707f, 0f, 0.707f);

            // 1. Soft mist-washed organic terrain base (seamless edge-to-edge with unlocked land)
            var ghostGo = new GameObject("MistyUnexploredTerrain");
            ghostGo.transform.SetParent(root, false);
            ghostGo.AddComponent<MeshFilter>().sharedMesh = BuildExactGhostPolygonMesh(localCorners);
            var ghostMr = ghostGo.AddComponent<MeshRenderer>();
            ghostMr.sharedMaterials = GetOrCreateMistyGhostMaterials(biomeTint);
            ghostMr.shadowCastingMode = ShadowCastingMode.Off;
            ghostMr.receiveShadows = false;

            // 2. Living Dappled Cloud Shadow Veil (URP_CloudShadowSweep) — recedes in a smooth linear gradient on Reveal!
            var veilGo = new GameObject("CloudShadowVeil");
            veilGo.transform.SetParent(root, false);
            veilGo.AddComponent<MeshFilter>().sharedMesh = BuildShadowVeilMesh(localCorners);
            var veilMr = veilGo.AddComponent<MeshRenderer>();
            veilMr.sharedMaterial = shadowMat;
            veilMr.shadowCastingMode = ShadowCastingMode.Off;
            veilMr.receiveShadows = false;
            ApplyShadowSweepProps(veilMr, worldPos, awayDir, 0f);

            // 3. Elevated Soft Painterly Mist Canopy (hovers cleanly ABOVE the parcel, never glued to the floor)
            //    10 broad silky overlapping cloud strata: 1 full lower mist deck + 6 perimeter veil sheets + 3 sunlit upper wisps
            const int totalSheets = 10;
            var sheets = new CloudLayerSheet[totalSheets];
            UpdateCloudRotation();

            for (int i = 0; i < totalSheets; i++)
            {
                int tier;
                Vector3 localPos;
                float scaleX;
                float scaleY;
                Color baseCol;
                float targetAlpha;
                int spriteIdx;

                if (i == 0)
                {
                    // Tier 0 (Central Elevated Mist Deck): Covers the core of the parcel cleanly from above
                    tier = 0;
                    localPos = new Vector3(0f, 2.55f, 0f);
                    scaleX = 9.4f;
                    scaleY = 9.0f;
                    baseCol = new Color(0.86f, 0.92f, 0.98f, 1f);
                    targetAlpha = 0.78f;
                    spriteIdx = 0;
                }
                else if (i <= 6)
                {
                    // Tier 1 (6 Perimeter Cloud Blanket Sheets): Hovering high over each hex sector for full edge-to-edge coverage
                    tier = 1;
                    int cornerIdx = i - 1;
                    Vector3 cornerDir = localCorners[cornerIdx];
                    localPos = new Vector3(
                        cornerDir.x * 0.44f,
                        3.15f + (cornerIdx % 2) * 0.28f,
                        cornerDir.z * 0.44f);
                    scaleX = 6.2f + (float)rng.NextDouble() * 0.9f;
                    scaleY = 5.6f + (float)rng.NextDouble() * 0.8f;
                    baseCol = new Color(0.92f, 0.96f, 1.00f, 1f);
                    targetAlpha = 0.72f;
                    spriteIdx = (cornerIdx % 2 == 0) ? 1 : 2;
                }
                else
                {
                    // Tier 2 (3 Airy Sunlit Upper Crown Wisps): Drifting gracefully highest above the parcel
                    tier = 2;
                    int crownIdx = i - 7;
                    float ang = (crownIdx / 3f) * Mathf.PI * 2f + 0.4f;
                    float dist = 1.9f + (float)rng.NextDouble() * 0.9f;
                    localPos = new Vector3(
                        Mathf.Cos(ang) * dist,
                        4.05f + crownIdx * 0.22f,
                        Mathf.Sin(ang) * dist);
                    scaleX = 5.8f + (float)rng.NextDouble() * 1.1f;
                    scaleY = 5.1f + (float)rng.NextDouble() * 0.9f;
                    baseCol = new Color(0.98f, 0.99f, 1.00f, 1f);
                    targetAlpha = 0.64f;
                    spriteIdx = 3;
                }

                var go = new GameObject($"CloudMistLayer_{tier}_{i}");
                go.transform.SetParent(root, false);
                go.transform.localPosition = localPos;
                float baseRoll = (float)(rng.NextDouble() * 32.0 - 16.0);
                go.transform.rotation = cachedCloudRot * Quaternion.Euler(0f, 0f, baseRoll);
                Vector3 baseScale = new Vector3(scaleX, scaleY, 1f);
                go.transform.localScale = baseScale;

                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = sprites[spriteIdx];
                sr.sharedMaterial = spriteMat;
                sr.sortingOrder = 10 + tier * 10 + i;
                sr.color = new Color(baseCol.r, baseCol.g, baseCol.b, 0f);
                ApplyCloudDissolveProps(sr, worldPos, awayDir, 0f, 0f);

                Vector3 lat = new Vector3(localPos.x, 0f, localPos.z);
                if (lat.sqrMagnitude < 0.05f)
                {
                    float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                    lat = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                }
                else lat.Normalize();

                sheets[i] = new CloudLayerSheet
                {
                    Transform = go.transform,
                    Renderer = sr,
                    BaseLocalPos = localPos,
                    BaseScale = baseScale,
                    LateralDriftDir = lat,
                    BaseColor = baseCol,
                    TargetAlpha = targetAlpha,
                    Tier = tier,
                    DriftSpeed = tier == 2 ? 0.36f : (tier == 1 ? 0.27f : 0.19f),
                    DriftRadius = tier == 2 ? 0.55f : (tier == 1 ? 0.38f : 0.22f),
                    Phase = (float)rng.NextDouble() * Mathf.PI * 2f,
                    BaseRoll = baseRoll
                };
            }

            canopies[coord] = new FogCanopy
            {
                Coord = coord,
                WorldCenter = worldPos,
                Root = root,
                GhostTerrainObj = ghostGo,
                ShadowVeilObj = veilGo,
                ShadowVeilRenderer = veilMr,
                Sheets = sheets,
                IsDissipating = false,
                DissipateTimer = 0f,
                FadeInTimer = 0f,
                SweepDir = awayDir
            };
        }

        public void RevealParcel(Vector2Int coord, Vector3? revealFromWorldPos = null, bool instant = false)
        {
            if (!canopies.TryGetValue(coord, out FogCanopy canopy)) return;
            canopies.Remove(coord);

            if (instant)
            {
                if (canopy.Root != null)
                    Destroy(canopy.Root.gameObject);
                return;
            }

            // Calculate linear sweep direction from the unlocked neighbor/player side toward the far edge of this parcel!
            if (revealFromWorldPos.HasValue)
            {
                Vector3 dir = canopy.WorldCenter - revealFromWorldPos.Value;
                dir.y = 0f;
                if (dir.sqrMagnitude > 0.25f)
                    canopy.SweepDir = dir.normalized;
            }

            // Hide solid ghost terrain immediately (real unlocked island replaces it seamlessly),
            // while ShadowVeilObj stays on top of the new island and sweeps smoothly away in a linear gradient!
            if (canopy.GhostTerrainObj != null)
                canopy.GhostTerrainObj.SetActive(false);

            canopy.IsDissipating = true;
            canopy.DissipateTimer = 0f;
            dissipatingList.Add(canopy);
        }

        private void UpdateCloudRotation()
        {
            if (cachedCam == null) cachedCam = Camera.main;
            if (cachedCam != null)
            {
                // Clean near-horizontal canopy orientation so elevated mist hovers smoothly above parcels without ground clipping
                Vector3 camEuler = cachedCam.transform.eulerAngles;
                cachedCloudRot = Quaternion.Euler(Mathf.Lerp(camEuler.x, 86f, 0.72f), camEuler.y, 0f);
            }
        }

        private void ApplyShadowSweepProps(Renderer r, Vector3 origin, Vector3 dir, float progress)
        {
            if (r == null) return;
            if (sharedMpb == null) sharedMpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(sharedMpb);
            sharedMpb.SetVector(SweepOriginId, new Vector4(origin.x, origin.y, origin.z, 1f));
            sharedMpb.SetVector(SweepDirId, new Vector4(dir.x, 0f, dir.z, 0f));
            sharedMpb.SetFloat(SweepProgressId, progress);
            sharedMpb.SetFloat(SweepSpanId, 21.0f);
            sharedMpb.SetFloat(GradientWidthId, 0.44f);
            r.SetPropertyBlock(sharedMpb);
        }

        private void ApplyCloudDissolveProps(SpriteRenderer sr, Vector3 origin, Vector3 dir, float sweepProg, float dissolve)
        {
            if (sr == null) return;
            if (sharedMpb == null) sharedMpb = new MaterialPropertyBlock();
            sr.GetPropertyBlock(sharedMpb);
            sharedMpb.SetVector(SweepOriginId, new Vector4(origin.x, origin.y, origin.z, 1f));
            sharedMpb.SetVector(SweepDirId, new Vector4(dir.x, 0f, dir.z, 0f));
            sharedMpb.SetFloat(SweepSpanId, 20.0f);
            sharedMpb.SetFloat(SweepProgressId, sweepProg);
            sharedMpb.SetFloat(DissolveId, dissolve);
            sr.SetPropertyBlock(sharedMpb);
        }

        private Camera cachedMainCam;

        private void Update()
        {
            UpdateCloudRotation();
            float now = Time.time;
            bool skipIdleClouds = Application.isMobilePlatform && (Time.frameCount & 1) == 1;
            if (cachedMainCam == null) cachedMainCam = Camera.main;
            Vector3 camPos = cachedMainCam != null ? cachedMainCam.transform.position : Vector3.zero;
            bool hasCam = cachedMainCam != null;
            float animCullSqr = Application.isMobilePlatform ? 56f * 56f : 76f * 76f;
            float hideCullSqr = Application.isMobilePlatform ? 74f * 74f : 96f * 96f;

            if (!skipIdleClouds)
            {
                foreach (var kvp in canopies)
                {
                    FogCanopy c = kvp.Value;
                    if (c.Root == null || c.Sheets == null) continue;

                    if (hasCam)
                    {
                        float dx = c.WorldCenter.x - camPos.x;
                        float dz = c.WorldCenter.z - camPos.z;
                        float d2 = dx * dx + dz * dz;
                        bool shouldShow = d2 <= hideCullSqr;
                        if (c.Root.gameObject.activeSelf != shouldShow) c.Root.gameObject.SetActive(shouldShow);
                        if (!shouldShow || d2 > animCullSqr) continue;
                    }

                    float fadeK = 1f;
                    if (c.FadeInTimer < FadeInDuration)
                    {
                        c.FadeInTimer = Mathf.Min(FadeInDuration, c.FadeInTimer + Time.deltaTime * (Application.isMobilePlatform ? 2f : 1f));
                        fadeK = Mathf.SmoothStep(0f, 1f, c.FadeInTimer / FadeInDuration);
                    }

                    for (int i = 0; i < c.Sheets.Length; i++)
                    {
                        ref CloudLayerSheet s = ref c.Sheets[i];
                        if (s.Transform == null) continue;

                        float t = now * s.DriftSpeed + s.Phase;
                        Vector3 offset = new Vector3(
                            Mathf.Sin(t) * s.DriftRadius,
                            Mathf.Cos(t * 0.9f) * 0.12f,
                            Mathf.Cos(t * 0.78f) * s.DriftRadius);

                        s.Transform.localPosition = s.BaseLocalPos + offset;
                        s.Transform.rotation = cachedCloudRot * Quaternion.Euler(0f, 0f, s.BaseRoll + Mathf.Sin(t * 0.32f) * 4f);

                        float breathe = 1f + Mathf.Sin(t * 0.7f) * 0.035f;
                        s.Transform.localScale = s.BaseScale * breathe;

                        if (s.Renderer != null)
                        {
                            Color col = s.BaseColor;
                            col.a = s.TargetAlpha * fadeK;
                            s.Renderer.color = col;
                        }
                    }
                }
            }

            // Slow, Cinematic Linear + Gradient Cloud Pullback, Organic Wispy Dissolve & Receding Shadow!
            for (int i = dissipatingList.Count - 1; i >= 0; i--)
            {
                FogCanopy c = dissipatingList[i];
                c.DissipateTimer += Time.deltaTime;
                float totalT = Mathf.Clamp01(c.DissipateTimer / DissipateDuration);

                // 1. Linear soft-gradient cloud shadow receding smoothly across the newly unlocked land
                float shadowT = Mathf.Clamp01((c.DissipateTimer - 0.10f) / (DissipateDuration * 0.84f));
                float shadowEase = shadowT * shadowT * (3f - 2f * shadowT); // silky smoothstep linear sweep
                ApplyShadowSweepProps(c.ShadowVeilRenderer, c.WorldCenter, c.SweepDir, shadowEase);

                // 2. Layered clouds slowly pulling back along sweepDir while dissolving organically into wisps
                if (c.Root != null && c.Sheets != null)
                {
                    for (int k = 0; k < c.Sheets.Length; k++)
                    {
                        ref CloudLayerSheet s = ref c.Sheets[k];
                        if (s.Transform == null) continue;

                        // Smooth staggered parting: Upper sunlit layer glides away first -> Mid Canopy -> Lower Mist Deck
                        float layerDelay = (2 - s.Tier) * 0.14f;
                        float layerDur = Mathf.Max(0.6f, DissipateDuration - layerDelay);
                        float lt = Mathf.Clamp01((c.DissipateTimer - layerDelay) / layerDur);
                        float smooth = lt * lt * (3f - 2f * lt);

                        // Graceful elevated dispersion: rises gently, glides outward, expands softly & dissolves into wispy vapor
                        float pullbackDist = s.Tier == 2 ? 3.8f : (s.Tier == 1 ? 2.9f : 2.1f);
                        float liftHeight   = s.Tier == 2 ? 2.6f : (s.Tier == 1 ? 2.0f : 1.4f);
                        float sidePart     = s.Tier == 2 ? 1.6f : (s.Tier == 1 ? 1.2f : 0.7f);

                        s.Transform.localPosition = s.BaseLocalPos
                            + c.SweepDir * (smooth * pullbackDist)
                            + s.LateralDriftDir * (smooth * sidePart)
                            + Vector3.up * (smooth * liftHeight);

                        s.Transform.rotation = cachedCloudRot * Quaternion.Euler(0f, 0f, s.BaseRoll + smooth * 10f);
                        s.Transform.localScale = s.BaseScale * (1f + smooth * 0.18f);

                        if (s.Renderer != null)
                        {
                            float sweepProg = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt * 1.10f));
                            float dissolve = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((lt - 0.12f) / 0.88f));
                            ApplyCloudDissolveProps(s.Renderer, c.WorldCenter, c.SweepDir, sweepProg, dissolve);

                            Color col = s.BaseColor;
                            col.a = s.TargetAlpha * Mathf.Clamp01(1f - Mathf.Pow(lt, 1.55f));
                            s.Renderer.color = col;
                        }
                    }
                }

                if (totalT >= 1f)
                {
                    if (c.Root != null) Destroy(c.Root.gameObject);
                    dissipatingList.RemoveAt(i);
                }
            }
        }
    }
}
