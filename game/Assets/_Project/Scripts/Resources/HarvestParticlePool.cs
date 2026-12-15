using UnityEngine;
using UnityEngine.Rendering;

namespace LittleStorm.Resources
{
    /// <summary>
    /// Clean, mobile-optimized URP pooled particle emitter with proper alpha/additive materials,
    /// custom stylized textures (cloud dust, star sparks, leaves) and 3D faceted debris meshes.
    /// Zero opaque squares, zero per-hit allocations.
    /// </summary>
    public class HarvestParticlePool : MonoBehaviour
    {
        private static HarvestParticlePool instance;

        private ParticleSystem woodSplinterPS;
        private ParticleSystem leafPS;
        private ParticleSystem stoneChunkPS;
        private ParticleSystem sparkPS;
        private ParticleSystem dustPuffPS;
        private ParticleSystem dustRingPS;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => instance = null;

        private static HarvestParticlePool EnsureInstance()
        {
            if (instance != null) return instance;
            var go = new GameObject("_HarvestParticlePool");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<HarvestParticlePool>();
            instance.BuildSystems();
            return instance;
        }

        private void BuildSystems()
        {
            Texture2D dustTex  = BuildStylizedDustTex(128);
            Texture2D sparkTex = BuildStarSparkTex(128);
            Texture2D leafTex  = BuildStylizedLeafTex(128);

            Material dustMat  = CreateURPParticleMaterial("Mat_VFX_SoftDust", dustTex, additive: false);
            Material sparkMat = CreateURPParticleMaterial("Mat_VFX_StarSpark", sparkTex, additive: true);
            Material leafMat  = CreateURPParticleMaterial("Mat_VFX_StylizedLeaf", leafTex, additive: false);
            Material debrisMat = CreateURPDebrisMeshMaterial("Mat_VFX_Debris3D");

            // 1. 3D Faceted Low-Poly Stone Chunks (tumble with gravity, real 3D lighting, never flat squares)
            stoneChunkPS = CreateMeshDebrisEmitter("StoneChunks3D", debrisMat, BuildFacetedStoneMesh(),
                minSize: 0.065f, maxSize: 0.145f, minLife: 0.42f, maxLife: 0.72f, gravity: 2.2f, minSpeed: 2.2f, maxSpeed: 4.5f, radius: 0.34f);

            // 2. 3D Angled Wood Splinters
            woodSplinterPS = CreateMeshDebrisEmitter("WoodSplinters3D", debrisMat, BuildWoodSplinterMesh(),
                minSize: 0.07f, maxSize: 0.14f, minLife: 0.40f, maxLife: 0.65f, gravity: 1.7f, minSpeed: 2.0f, maxSpeed: 3.9f, radius: 0.28f);

            // 3. Textured Drifting Leaves (clean leaf silhouette with smooth alpha)
            leafPS = CreateBillboardEmitter("FallingLeaves", leafMat,
                minSize: 0.15f, maxSize: 0.25f, minLife: 0.85f, maxLife: 1.35f, gravity: 0.24f, minSpeed: 0.7f, maxSpeed: 1.6f, radius: 0.45f, spinSpeed: 3.2f);

            // 4. Additive 4-Point Pickaxe Sparks (crisp glowing streaks)
            sparkPS = CreateBillboardEmitter("PickSparks", sparkMat,
                minSize: 0.12f, maxSize: 0.22f, minLife: 0.16f, maxLife: 0.30f, gravity: 0.55f, minSpeed: 3.2f, maxSpeed: 5.8f, radius: 0.18f, spinSpeed: 6.0f);

            // 5. Airy Translucent Impact Dust Puff
            dustPuffPS = CreateBillboardEmitter("StoneDustPuff", dustMat,
                minSize: 0.22f, maxSize: 0.38f, minLife: 0.38f, maxLife: 0.62f, gravity: -0.14f, minSpeed: 0.45f, maxSpeed: 1.15f, radius: 0.24f, spinSpeed: 1.4f);

            // 6. Low Ground Dust Ring (for stage crack & final break only)
            dustRingPS = CreateDustRingEmitter("StoneDustRing", dustMat);

            ApplyDebrisShrink(stoneChunkPS);
            ApplyDebrisShrink(woodSplinterPS);
            ApplyLeafFade(leafPS);
            ApplySparkFade(sparkPS);
            ApplyDustSoftFade(dustPuffPS, peakAlpha: 0.34f);
            ApplyDustSoftFade(dustRingPS, peakAlpha: 0.36f);
        }

        private static Material CreateURPParticleMaterial(string matName, Texture2D tex, bool additive)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                         ?? Shader.Find("Particles/Standard Unlit")
                         ?? Shader.Find("Sprites/Default");

            var mat = new Material(shader) { name = matName };
            if (tex != null)
            {
                if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", tex);
                mat.mainTexture = tex;
            }
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white);

            // Full URP Transparent pipeline setup (guarantees zero opaque squares!)
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f); // 1 = Transparent
            if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", additive ? 2f : 0f); // 0=Alpha, 2=Additive
            if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0f);
            if (mat.HasProperty("_ZWrite")) mat.SetInt("_ZWrite", 0);
            if (mat.HasProperty("_Cull")) mat.SetInt("_Cull", (int)CullMode.Off);

            if (mat.HasProperty("_SrcBlend")) mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            if (mat.HasProperty("_DstBlend")) mat.SetInt("_DstBlend", (int)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (mat.HasProperty("_SrcBlendAlpha")) mat.SetInt("_SrcBlendAlpha", (int)BlendMode.One);
            if (mat.HasProperty("_DstBlendAlpha")) mat.SetInt("_DstBlendAlpha", (int)BlendMode.OneMinusSrcAlpha);

            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            if (additive) mat.EnableKeyword("_BLENDMODE_ADD");
            else mat.DisableKeyword("_BLENDMODE_ADD");

            mat.SetOverrideTag("RenderType", "Transparent");
            mat.renderQueue = (int)RenderQueue.Transparent;
            return mat;
        }

        private static Material CreateURPDebrisMeshMaterial(string matName)
        {
            // Particles/Lit supports per-particle startColor via vertex color cleanly in URP!
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Lit")
                         ?? Shader.Find("Universal Render Pipeline/Particles/SimpleLit")
                         ?? Shader.Find("Universal Render Pipeline/Particles/Unlit")
                         ?? Shader.Find("Standard");

            var mat = new Material(shader) { name = matName };
            if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 0f); // Opaque solid 3D chunk
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.08f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0.0f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            return mat;
        }

        private ParticleSystem CreateBillboardEmitter(
            string psName, Material mat,
            float minSize, float maxSize, float minLife, float maxLife,
            float gravity, float minSpeed, float maxSpeed, float radius, float spinSpeed)
        {
            var go = new GameObject(psName);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 96;
            main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
            main.startSpeed = new ParticleSystem.MinMaxCurve(minSpeed, maxSpeed);
            main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
            main.gravityModifier = gravity;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            var emission = ps.emission;
            emission.enabled = false;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = radius;

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-spinSpeed, spinSpeed);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
            return ps;
        }

        private ParticleSystem CreateMeshDebrisEmitter(
            string psName, Material mat, Mesh mesh,
            float minSize, float maxSize, float minLife, float maxLife,
            float gravity, float minSpeed, float maxSpeed, float radius)
        {
            var go = new GameObject(psName);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 96;
            main.startLifetime = new ParticleSystem.MinMaxCurve(minLife, maxLife);
            main.startSpeed = new ParticleSystem.MinMaxCurve(minSpeed, maxSpeed);
            main.startSize = new ParticleSystem.MinMaxCurve(minSize, maxSize);
            main.gravityModifier = gravity;
            main.startRotation3D = true;
            main.startRotationX = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationY = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startRotationZ = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            var emission = ps.emission;
            emission.enabled = false;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = radius;

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.separateAxes = true;
            rot.x = new ParticleSystem.MinMaxCurve(-7f, 7f);
            rot.y = new ParticleSystem.MinMaxCurve(-7f, 7f);
            rot.z = new ParticleSystem.MinMaxCurve(-7f, 7f);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Mesh;
            rend.mesh = mesh;
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
            return ps;
        }

        private ParticleSystem CreateDustRingEmitter(string psName, Material mat)
        {
            var go = new GameObject(psName);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 64;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.42f, 0.68f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.9f, 2.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.28f, 0.46f);
            main.gravityModifier = -0.08f;
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            var emission = ps.emission;
            emission.enabled = false;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.42f;
            shape.rotation = new Vector3(90f, 0f, 0f);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode = ParticleSystemRenderMode.Billboard;
            rend.sharedMaterial = mat;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows = false;
            return ps;
        }

        private static void ApplyDebrisShrink(ParticleSystem ps)
        {
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1.0f),
                new Keyframe(0.72f, 0.92f),
                new Keyframe(1f, 0.0f)));
        }

        private static void ApplySparkFade(ParticleSystem ps)
        {
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1.0f),
                new Keyframe(0.45f, 0.70f),
                new Keyframe(1f, 0.0f)));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.96f, 0.78f), 0f), new GradientColorKey(new Color(1f, 0.68f, 0.22f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
        }

        private static void ApplyLeafFade(ParticleSystem ps)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0.95f, 0f), new GradientAlphaKey(0.85f, 0.7f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
        }

        private static void ApplyDustSoftFade(ParticleSystem ps, float peakAlpha)
        {
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 0.55f),
                new Keyframe(0.45f, 1.15f),
                new Keyframe(1f, 1.55f)));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var grad = new Gradient();
            grad.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(peakAlpha, 0.15f), new GradientAlphaKey(0f, 1f) });
            col.color = grad;
        }

        public static void PlayTreeHit(Vector3 pos, Color barkColor, bool isBreak = false)
        {
            var mgr = EnsureInstance();
            int splinters = isBreak ? 9 : 4;
            int leaves    = isBreak ? 8 : 3;

            Color woodCol = Color.Lerp(barkColor, new Color(0.76f, 0.54f, 0.28f), 0.5f);
            EmitAt(mgr.woodSplinterPS, pos + Vector3.up * 0.85f, woodCol, splinters);

            Color leafCol = new Color(0.28f, 0.72f, 0.26f, 1f);
            EmitAt(mgr.leafPS, pos + Vector3.up * 2.0f, leafCol, leaves);
        }

        public static void PlayStoneHit(Vector3 pos, Color stoneColor, bool isBreak = false)
        {
            var mgr = EnsureInstance();
            // Clean, crisp, tasteful counts — never spammy or foggy!
            int chunks = isBreak ? 10 : 4;
            int sparks = isBreak ? 6 : 3;
            int dust   = isBreak ? 4 : 2;

            Vector3 hitPos = pos + Vector3.up * 0.85f;
            Color chunkCol = Color.Lerp(stoneColor, new Color(0.56f, 0.59f, 0.63f), 0.35f);
            Color dustCol  = Color.Lerp(stoneColor, new Color(0.86f, 0.88f, 0.90f), 0.65f);

            EmitAt(mgr.stoneChunkPS, hitPos, chunkCol, chunks);
            EmitAt(mgr.sparkPS, hitPos + Vector3.up * 0.08f, new Color(1f, 0.92f, 0.58f, 1f), sparks);
            EmitAt(mgr.dustPuffPS, hitPos, dustCol, dust);

            if (isBreak)
            {
                EmitAt(mgr.dustRingPS, pos + Vector3.up * 0.20f, dustCol, 6);
            }
        }

        public static void PlayStoneStageBreak(Vector3 pos, Color stoneColor, int stageIndex)
        {
            var mgr = EnsureInstance();
            bool finalBreak = stageIndex >= 4;

            float heightY = stageIndex switch
            {
                1 => 1.10f,
                2 => 0.78f,
                3 => 0.45f,
                _ => 0.38f
            };

            int chunkCount    = finalBreak ? 10 : 6;
            int sparkCount    = finalBreak ? 5 : 4;
            int dustRingCount = finalBreak ? 6 : 4;

            Color chunkCol = Color.Lerp(stoneColor, new Color(0.54f, 0.57f, 0.62f), 0.35f);
            Color dustCol  = Color.Lerp(stoneColor, new Color(0.86f, 0.88f, 0.90f), 0.68f);

            EmitAt(mgr.stoneChunkPS, pos + Vector3.up * heightY, chunkCol, chunkCount);
            EmitAt(mgr.sparkPS, pos + Vector3.up * (heightY + 0.06f), new Color(1f, 0.94f, 0.62f, 1f), sparkCount);
            EmitAt(mgr.dustRingPS, pos + Vector3.up * 0.20f, dustCol, dustRingCount);
        }

        private static void EmitAt(ParticleSystem ps, Vector3 worldPos, Color color, int count)
        {
            if (ps == null || count <= 0) return;
            ps.transform.position = worldPos;
            var ep = new ParticleSystem.EmitParams
            {
                startColor = color,
                applyShapeToPosition = true
            };
            ps.Emit(ep, count);
        }

        private static Mesh BuildFacetedStoneMesh()
        {
            var mesh = new Mesh { name = "VFX_FacetedStoneChunk" };
            Vector3[] v =
            {
                new Vector3( 0.00f,  0.52f,  0.04f),
                new Vector3( 0.46f,  0.10f,  0.30f),
                new Vector3(-0.38f,  0.16f,  0.36f),
                new Vector3(-0.44f, -0.06f, -0.34f),
                new Vector3( 0.42f,  0.02f, -0.32f),
                new Vector3( 0.04f, -0.44f,  0.00f)
            };
            int[] idx =
            {
                0, 1, 2,  0, 2, 3,  0, 3, 4,  0, 4, 1,
                5, 2, 1,  5, 3, 2,  5, 4, 3,  5, 1, 4
            };
            return BuildFlatShadedMesh(mesh, v, idx);
        }

        private static Mesh BuildWoodSplinterMesh()
        {
            var mesh = new Mesh { name = "VFX_WoodSplinter" };
            Vector3[] v =
            {
                new Vector3( 0.00f,  0.65f,  0.00f),
                new Vector3( 0.16f,  0.05f,  0.10f),
                new Vector3(-0.14f,  0.08f,  0.12f),
                new Vector3(-0.15f, -0.04f, -0.10f),
                new Vector3( 0.14f,  0.00f, -0.11f),
                new Vector3( 0.00f, -0.60f,  0.00f)
            };
            int[] idx =
            {
                0, 1, 2,  0, 2, 3,  0, 3, 4,  0, 4, 1,
                5, 2, 1,  5, 3, 2,  5, 4, 3,  5, 1, 4
            };
            return BuildFlatShadedMesh(mesh, v, idx);
        }

        private static Mesh BuildFlatShadedMesh(Mesh mesh, Vector3[] verts, int[] indices)
        {
            Vector3[] flatV = new Vector3[indices.Length];
            int[] flatT = new int[indices.Length];
            for (int i = 0; i < indices.Length; i++)
            {
                flatV[i] = verts[indices[i]];
                flatT[i] = i;
            }
            mesh.vertices = flatV;
            mesh.triangles = flatT;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Texture2D BuildStylizedDustTex(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            Vector2[] lobes =
            {
                new Vector2(0.50f, 0.50f),
                new Vector2(0.38f, 0.54f),
                new Vector2(0.62f, 0.52f),
                new Vector2(0.48f, 0.39f),
                new Vector2(0.54f, 0.62f)
            };
            float[] radii = { 0.30f, 0.22f, 0.22f, 0.20f, 0.19f };

            for (int y = 0; y < size; y++)
            {
                float v = (y + 0.5f) / size;
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size;
                    float density = 0f;
                    for (int i = 0; i < lobes.Length; i++)
                    {
                        float d = Vector2.Distance(new Vector2(u, v), lobes[i]) / radii[i];
                        float w = Mathf.Clamp01(1f - d * d);
                        density = Mathf.Max(density, w * w);
                    }
                    // Smooth edge fade to guarantee zero square border
                    float edgeDist = Vector2.Distance(new Vector2(u, v), new Vector2(0.5f, 0.5f)) * 2f;
                    float edgeFade = Mathf.Clamp01((0.96f - edgeDist) / 0.20f);
                    float a = Mathf.Clamp01(density * edgeFade);
                    float shade = Mathf.Lerp(0.84f, 1.0f, density);
                    tex.SetPixel(x, y, new Color(shade, shade, shade, a));
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D BuildStarSparkTex(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
            {
                float ny = ((y + 0.5f) / size - 0.5f) * 2f;
                for (int x = 0; x < size; x++)
                {
                    float nx = ((x + 0.5f) / size - 0.5f) * 2f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float core = Mathf.Clamp01(1f - r / 0.34f);
                    core *= core;

                    float hRay = Mathf.Clamp01(1f - Mathf.Abs(ny) / 0.11f) * Mathf.Clamp01(1f - Mathf.Abs(nx) / 0.88f);
                    float vRay = Mathf.Clamp01(1f - Mathf.Abs(nx) / 0.11f) * Mathf.Clamp01(1f - Mathf.Abs(ny) / 0.88f);
                    float val = Mathf.Clamp01(core + Mathf.Max(hRay, vRay) * 0.85f);
                    float edge = Mathf.Clamp01((0.96f - r) / 0.18f);
                    float a = Mathf.Clamp01(val * edge);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            return tex;
        }

        private static Texture2D BuildStylizedLeafTex(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
            {
                float ny = ((y + 0.5f) / size - 0.5f) * 2f; // -1..1 along leaf length
                for (int x = 0; x < size; x++)
                {
                    float nx = ((x + 0.5f) / size - 0.5f) * 2f;
                    // Pointed leaf silhouette width profile along ny
                    float t = Mathf.Clamp01((ny + 0.85f) / 1.70f);
                    float halfW = Mathf.Sin(t * Mathf.PI) * 0.46f * (1f - 0.22f * t);
                    float dist = Mathf.Abs(nx) - halfW;
                    float insideY = (ny >= -0.85f && ny <= 0.85f) ? 1f : 0f;
                    float a = insideY * Mathf.Clamp01((-dist + 0.04f) / 0.08f);
                    float vein = 1f - 0.18f * Mathf.Clamp01(1f - Mathf.Abs(nx) / 0.05f);
                    float shade = Mathf.Lerp(0.82f, 1.0f, t) * vein;
                    tex.SetPixel(x, y, new Color(shade, shade, shade, a));
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
