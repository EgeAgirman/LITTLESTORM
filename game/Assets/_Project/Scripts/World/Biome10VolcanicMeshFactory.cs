using System.Collections.Generic;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Procedural organic 3D mesh generator for Biome 10 (Lava & Ash Plains):
    /// - Smooth tapered curved leafless charred trees (Bezier spline tubes, zero Lego cylinders)
    /// - Sculpted 80-face volcanic basalt boulders with recessed glowing magma fissures (zero cubes)
    /// - Irregular organic shoreline lava ponds with raised cooled basalt crust rims
    /// - Continuous sculpted 3D mountain volcano with concave crater, jagged rim, and gully lava rivers
    /// </summary>
    public static class Biome10VolcanicMeshFactory
    {
        private static readonly Dictionary<int, Mesh> TreeMeshCache = new();
        private static readonly Dictionary<int, Mesh> RockMeshCache = new();
        private static readonly Dictionary<int, Mesh> VolcanoMeshCache = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCaches()
        {
            TreeMeshCache.Clear();
            RockMeshCache.Clear();
            VolcanoMeshCache.Clear();
        }

        public static Mesh GetOrCreateCharredTreeMesh(int variant)
        {
            int key = Mathf.Abs(variant) % 4;
            if (TreeMeshCache.TryGetValue(key, out Mesh cached) && cached != null) return cached;

            var rng = new System.Random(104729 + key * 7919);
            var verts = new List<Vector3>();
            var tris = new List<int>();

            float leanX = (float)(rng.NextDouble() * 0.48 - 0.24);
            float leanZ = (float)(rng.NextDouble() * 0.48 - 0.24);

            // 1. Main organic curved & twisting trunk (flared root base -> narrow gnarled crown)
            Vector3 p0 = Vector3.zero;
            Vector3 p1 = new Vector3(leanX * 0.65f, 1.35f, leanZ * 0.65f);
            Vector3 p2 = new Vector3(leanX * 0.20f, 2.75f, -leanZ * 0.35f);
            AddCurvedTaperedTube(verts, tris, p0, p1, p2, 0.36f, 0.14f, 8, 7, 0.045f, rng);

            // 2. 4 flared roots curving organically into the ground
            for (int r = 0; r < 4; r++)
            {
                float ang = (r * 90f + (float)rng.NextDouble() * 34f - 17f) * Mathf.Deg2Rad;
                Vector3 rp0 = new Vector3(Mathf.Cos(ang) * 0.12f, 0.55f, Mathf.Sin(ang) * 0.12f);
                Vector3 rp1 = new Vector3(Mathf.Cos(ang) * 0.42f, 0.24f, Mathf.Sin(ang) * 0.42f);
                Vector3 rp2 = new Vector3(Mathf.Cos(ang) * 0.72f, -0.06f, Mathf.Sin(ang) * 0.72f);
                AddCurvedTaperedTube(verts, tris, rp0, rp1, rp2, 0.16f, 0.04f, 5, 5, 0.02f, rng);
            }

            // 3. 5 primary curving gnarled dead branches + 2 forked twigs each (100% leafless)
            for (int b = 0; b < 5; b++)
            {
                float tStart = 0.58f + (b / 4f) * 0.36f;
                Vector3 bStart = EvalQuadBezier(p0, p1, p2, tStart);
                float ang = (b * 72f + key * 29f + (float)rng.NextDouble() * 24f - 12f) * Mathf.Deg2Rad;
                float reach = 1.05f + (float)rng.NextDouble() * 0.55f;
                float rise = 0.85f + (float)rng.NextDouble() * 0.65f;

                Vector3 dir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 bMid = bStart + dir * (reach * 0.55f) + new Vector3(0f, rise * 0.38f, 0f);
                Vector3 bEnd = bStart + dir * reach + new Vector3(0f, rise, 0f);
                float startRad = Mathf.Lerp(0.13f, 0.085f, b / 4f);
                AddCurvedTaperedTube(verts, tris, bStart, bMid, bEnd, startRad, 0.028f, 6, 6, 0.025f, rng);

                // Forked secondary twig A
                Vector3 tA0 = EvalQuadBezier(bStart, bMid, bEnd, 0.56f);
                float angA = ang + (b % 2 == 0 ? 0.55f : -0.55f);
                Vector3 dirA = new Vector3(Mathf.Cos(angA), 0f, Mathf.Sin(angA));
                Vector3 tA1 = tA0 + dirA * 0.34f + new Vector3(0f, 0.24f, 0f);
                Vector3 tA2 = tA0 + dirA * 0.64f + new Vector3(0f, 0.62f, 0f);
                AddCurvedTaperedTube(verts, tris, tA0, tA1, tA2, 0.058f, 0.012f, 5, 4, 0.014f, rng);

                // Forked secondary twig B near tip
                Vector3 tB0 = EvalQuadBezier(bStart, bMid, bEnd, 0.82f);
                float angB = ang + (b % 2 == 0 ? -0.48f : 0.48f);
                Vector3 dirB = new Vector3(Mathf.Cos(angB), 0f, Mathf.Sin(angB));
                Vector3 tB1 = tB0 + dirB * 0.22f + new Vector3(0f, 0.16f, 0f);
                Vector3 tB2 = tB0 + dirB * 0.44f + new Vector3(0f, 0.44f, 0f);
                AddCurvedTaperedTube(verts, tris, tB0, tB1, tB2, 0.042f, 0.010f, 4, 4, 0.010f, rng);
            }

            var mesh = BuildFlatShadedSingleMesh($"VolcanicCharredTree_{key}", verts, tris);
            TreeMeshCache[key] = mesh;
            return mesh;
        }

        /// <summary>
        /// Sculpted 80-face organic volcanic basalt boulder (Submesh 0) with recessed glowing magma fissures (Submesh 1).
        /// </summary>
        public static Mesh GetOrCreateVolcanicRockMesh(int variant)
        {
            int key = Mathf.Abs(variant) % 3;
            if (RockMeshCache.TryGetValue(key, out Mesh cached) && cached != null) return cached;

            var baseVerts = new List<Vector3>();
            var baseTris = new List<int>();
            BuildSubdividedIcosahedron(baseVerts, baseTris, subdivisions: 1); // 80 organic triangular facets

            float seedOff = 13.7f + key * 27.3f;
            var displaced = new Vector3[baseVerts.Count];
            var fissureScore = new float[baseVerts.Count];

            for (int i = 0; i < baseVerts.Count; i++)
            {
                Vector3 d = baseVerts[i].normalized;
                float n1 = Perlin3(d * 1.85f + new Vector3(seedOff, seedOff * 0.5f, 2.1f));
                float n2 = Perlin3(d * 3.80f + new Vector3(4.3f, seedOff, 9.2f));
                // Ridged volcanic fracture noise: sharp crevices where magma peeks through!
                float ridge = Mathf.Abs(n1 * 2f - 1f);
                fissureScore[i] = 1f - Mathf.SmoothStep(0.05f, 0.26f, ridge);

                float radius = 0.88f + n1 * 0.34f + (n2 - 0.5f) * 0.18f - fissureScore[i] * 0.10f;
                Vector3 p = new Vector3(d.x * radius * 1.12f, d.y * radius * 0.92f + 0.56f, d.z * radius * 1.06f);
                // Natural flat-seated rocky base so boulder sits solidly on the ground
                if (p.y < 0.04f) p.y = Mathf.Lerp(p.y, 0.02f, 0.78f);
                displaced[i] = p;
            }

            var outVerts = new List<Vector3>(baseTris.Count);
            var basaltTris = new List<int>();
            var magmaTris = new List<int>();

            for (int t = 0; t < baseTris.Count; t += 3)
            {
                int i0 = baseTris[t];
                int i1 = baseTris[t + 1];
                int i2 = baseTris[t + 2];

                int start = outVerts.Count;
                outVerts.Add(displaced[i0]);
                outVerts.Add(displaced[i1]);
                outVerts.Add(displaced[i2]);

                float avgFissure = (fissureScore[i0] + fissureScore[i1] + fissureScore[i2]) / 3f;
                float avgY = (displaced[i0].y + displaced[i1].y + displaced[i2].y) / 3f;
                // Only crevices on the mid/upper sides glow with molten magma; rest is dark sculpted basalt
                if (avgFissure > 0.42f && avgY > 0.22f && avgY < 1.18f)
                {
                    magmaTris.Add(start);
                    magmaTris.Add(start + 1);
                    magmaTris.Add(start + 2);
                }
                else
                {
                    basaltTris.Add(start);
                    basaltTris.Add(start + 1);
                    basaltTris.Add(start + 2);
                }
            }

            var mesh = new Mesh { name = $"SculptedVolcanicRock_{key}", subMeshCount = 2 };
            mesh.SetVertices(outVerts);
            mesh.SetTriangles(basaltTris, 0);
            mesh.SetTriangles(magmaTris, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            RockMeshCache[key] = mesh;
            return mesh;
        }

        /// <summary>
        /// Unique organic irregular shoreline lava pond mesh:
        /// Submesh 0 = raised cooled basalt rock rim collar; Submesh 1 = recessed glowing molten lava pool.
        /// </summary>
        public static Mesh BuildOrganicLavaPondMesh(int seed, float avgRadius)
        {
            const int segs = 24;
            float seedOff = (seed & 0xFFF) * 0.137f;

            var innerRing = new Vector3[segs];
            var rimPeakRing = new Vector3[segs];
            var outerRing = new Vector3[segs];

            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * Mathf.PI * 2f;
                float ca = Mathf.Cos(ang);
                float sa = Mathf.Sin(ang);

                // Multi-frequency organic shoreline wobble (never a circle!)
                float wobble =
                    Mathf.PerlinNoise(ca * 1.15f + seedOff, sa * 1.15f + seedOff) * 0.55f +
                    Mathf.PerlinNoise(ca * 2.60f + seedOff * 1.7f, sa * 2.60f + 5.1f) * 0.25f;
                float r = avgRadius * (0.68f + wobble * 0.68f);

                innerRing[i]   = new Vector3(ca * r, 0.042f, sa * r);
                rimPeakRing[i] = new Vector3(ca * (r + 0.24f), 0.105f + wobble * 0.05f, sa * (r + 0.24f));
                outerRing[i]   = new Vector3(ca * (r + 0.54f), -0.01f, sa * (r + 0.54f));
            }

            var verts = new List<Vector3>();
            var rimTris = new List<int>();
            var lavaTris = new List<int>();

            Vector3 center = new Vector3(0f, 0.052f, 0f);
            for (int i = 0; i < segs; i++)
            {
                int next = (i + 1) % segs;
                // Submesh 1: Glowing molten lava pool surface
                AddFlatTri(verts, lavaTris, center, innerRing[next], innerRing[i]);

                // Submesh 0: Raised cooled volcanic crust rim (inner slope + outer slope)
                AddFlatQuad(verts, rimTris, innerRing[i], innerRing[next], rimPeakRing[next], rimPeakRing[i]);
                AddFlatQuad(verts, rimTris, rimPeakRing[i], rimPeakRing[next], outerRing[next], outerRing[i]);
            }

            var mesh = new Mesh { name = $"OrganicLavaPond_{seed}", subMeshCount = 2 };
            mesh.SetVertices(verts);
            mesh.SetTriangles(rimTris, 0);
            mesh.SetTriangles(lavaTris, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>
        /// Continuous sculpted 3D mountain Volcano mesh with concave slopes, jagged crater rim,
        /// hollowed interior crater bowl, glowing summit lava lake, and 3 natural lava gullies flowing down the flanks.
        /// </summary>
        public static Mesh GetOrCreateVolcanoMesh(int variant)
        {
            int key = Mathf.Abs(variant) % 2;
            if (VolcanoMeshCache.TryGetValue(key, out Mesh cached) && cached != null) return cached;

            const int radSegs = 28;
            const int heightRings = 10; // 0 = base, 7 = crater rim, 8..9 = inner crater bowl
            float seedOff = 41.2f + key * 37.9f;

            // 3 natural gully angles where molten lava streams down the volcano slopes
            float[] lavaAngles = { 0.45f + key * 0.5f, 2.55f + key * 0.5f, 4.65f + key * 0.5f };

            var grid = new Vector3[heightRings, radSegs];
            var isLavaVertex = new bool[heightRings, radSegs];

            for (int r = 0; r < heightRings; r++)
            {
                for (int s = 0; s < radSegs; s++)
                {
                    float ang = (s / (float)radSegs) * Mathf.PI * 2f;
                    float ca = Mathf.Cos(ang);
                    float sa = Mathf.Sin(ang);

                    // Check proximity to one of the 3 lava gullies
                    float minGullyDiff = 99f;
                    for (int g = 0; g < lavaAngles.Length; g++)
                    {
                        float diff = Mathf.Abs(Mathf.DeltaAngle(ang * Mathf.Rad2Deg, lavaAngles[g] * Mathf.Rad2Deg)) * Mathf.Deg2Rad;
                        if (diff < minGullyDiff) minGullyDiff = diff;
                    }
                    float gullyMask = 1f - Mathf.SmoothStep(0.08f, 0.24f, minGullyDiff);

                    float nMacro = Mathf.PerlinNoise(ca * 1.4f + seedOff + r * 0.18f, sa * 1.4f + seedOff + r * 0.14f);
                    float nDetail = Mathf.PerlinNoise(ca * 3.2f + r * 0.45f, sa * 3.2f + seedOff);

                    float radius;
                    float y;

                    if (r <= 7)
                    {
                        // Outer concave mountain slope rising to jagged crater rim
                        float t = r / 7f;
                        float baseRad = Mathf.Lerp(3.55f, 1.18f, Mathf.Pow(t, 0.72f));
                        float ridgeAmp = Mathf.Lerp(0.55f, 0.20f, t);
                        radius = baseRad + (nMacro - 0.45f) * ridgeAmp - gullyMask * 0.22f * Mathf.Sin(t * Mathf.PI);

                        float rimJagged = (r == 7) ? ((nDetail - 0.5f) * 0.65f - gullyMask * 0.42f) : (nDetail - 0.5f) * 0.18f;
                        y = Mathf.Pow(t, 1.15f) * 5.65f + rimJagged;
                        if (r == 0) y = -0.10f; // anchor cleanly into ground

                        isLavaVertex[r, s] = (gullyMask > 0.58f && r >= 1 && r <= 7);
                    }
                    else if (r == 8)
                    {
                        // Inner crater wall plunging down into the volcano throat
                        radius = 0.88f + (nDetail - 0.5f) * 0.10f;
                        y = 4.68f;
                        isLavaVertex[r, s] = false;
                    }
                    else
                    {
                        // Molten lava lake ring at bottom of crater bowl
                        radius = 0.78f;
                        y = 4.55f;
                        isLavaVertex[r, s] = true;
                    }

                    grid[r, s] = new Vector3(ca * radius, y, sa * radius);
                }
            }

            var verts = new List<Vector3>();
            var rockTris = new List<int>();
            var lavaTris = new List<int>();

            for (int r = 0; r < heightRings - 1; r++)
            {
                for (int s = 0; s < radSegs; s++)
                {
                    int next = (s + 1) % radSegs;
                    Vector3 a = grid[r, s];
                    Vector3 b = grid[r, next];
                    Vector3 c = grid[r + 1, next];
                    Vector3 d = grid[r + 1, s];

                    bool lavaFace = (r <= 7 && (isLavaVertex[r, s] && isLavaVertex[r + 1, s])) || (r == 8 && false);
                    if (lavaFace)
                        AddFlatQuad(verts, lavaTris, a, d, c, b);
                    else
                        AddFlatQuad(verts, rockTris, a, d, c, b);
                }
            }

            // Cap the glowing molten lava lake in the center of the crater
            Vector3 craterCenter = new Vector3(0f, 4.64f, 0f);
            for (int s = 0; s < radSegs; s++)
            {
                int next = (s + 1) % radSegs;
                AddFlatTri(verts, lavaTris, craterCenter, grid[heightRings - 1, next], grid[heightRings - 1, s]);
            }

            var mesh = new Mesh { name = $"RealisticVolcano_{key}", subMeshCount = 2 };
            mesh.SetVertices(verts);
            mesh.SetTriangles(rockTris, 0);
            mesh.SetTriangles(lavaTris, 1);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            VolcanoMeshCache[key] = mesh;
            return mesh;
        }

        private static Vector3 EvalQuadBezier(Vector3 p0, Vector3 p1, Vector3 p2, float t)
        {
            float u = 1f - t;
            return u * u * p0 + 2f * u * t * p1 + t * t * p2;
        }

        private static void AddCurvedTaperedTube(
            List<Vector3> verts,
            List<int> tris,
            Vector3 p0,
            Vector3 p1,
            Vector3 p2,
            float startRadius,
            float endRadius,
            int rings,
            int sides,
            float jitter,
            System.Random rng)
        {
            var ringPts = new Vector3[rings + 1, sides];
            for (int r = 0; r <= rings; r++)
            {
                float t = r / (float)rings;
                Vector3 center = EvalQuadBezier(p0, p1, p2, t);
                Vector3 tangent = (EvalQuadBezier(p0, p1, p2, Mathf.Min(1f, t + 0.04f)) - EvalQuadBezier(p0, p1, p2, Mathf.Max(0f, t - 0.04f))).normalized;
                if (tangent.sqrMagnitude < 0.001f) tangent = Vector3.up;

                Vector3 right = Vector3.Cross(tangent, Mathf.Abs(tangent.y) > 0.92f ? Vector3.forward : Vector3.up).normalized;
                Vector3 forward = Vector3.Cross(right, tangent).normalized;

                float rad = Mathf.Lerp(startRadius, endRadius, Mathf.Pow(t, 0.85f));
                for (int s = 0; s < sides; s++)
                {
                    float ang = (s / (float)sides) * Mathf.PI * 2f + t * 0.55f;
                    float j = 1f + (float)(rng.NextDouble() * 2.0 - 1.0) * jitter * 4f;
                    ringPts[r, s] = center + (right * Mathf.Cos(ang) + forward * Mathf.Sin(ang)) * (rad * j);
                }
            }

            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < sides; s++)
                {
                    int next = (s + 1) % sides;
                    AddFlatQuad(verts, tris, ringPts[r, s], ringPts[r + 1, s], ringPts[r + 1, next], ringPts[r, next]);
                }
            }

            // Pointed tapered cap at branch tip
            Vector3 tip = EvalQuadBezier(p0, p1, p2, 1f) + (p2 - p1).normalized * (endRadius * 1.4f);
            for (int s = 0; s < sides; s++)
            {
                int next = (s + 1) % sides;
                AddFlatTri(verts, tris, ringPts[rings, s], tip, ringPts[rings, next]);
            }
        }

        private static void AddFlatTri(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c)
        {
            int idx = verts.Count;
            verts.Add(a);
            verts.Add(b);
            verts.Add(c);
            tris.Add(idx);
            tris.Add(idx + 1);
            tris.Add(idx + 2);
        }

        private static void AddFlatQuad(List<Vector3> verts, List<int> tris, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            AddFlatTri(verts, tris, a, b, c);
            AddFlatTri(verts, tris, a, c, d);
        }

        private static Mesh BuildFlatShadedSingleMesh(string name, List<Vector3> verts, List<int> tris)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float Perlin3(Vector3 p)
        {
            float xy = Mathf.PerlinNoise(p.x, p.y);
            float yz = Mathf.PerlinNoise(p.y, p.z);
            float zx = Mathf.PerlinNoise(p.z, p.x);
            return (xy + yz + zx) / 3f;
        }

        private static void BuildSubdividedIcosahedron(List<Vector3> verts, List<int> tris, int subdivisions)
        {
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            verts.AddRange(new[]
            {
                new Vector3(-1,  t,  0).normalized, new Vector3( 1,  t,  0).normalized,
                new Vector3(-1, -t,  0).normalized, new Vector3( 1, -t,  0).normalized,
                new Vector3( 0, -1,  t).normalized, new Vector3( 0,  1,  t).normalized,
                new Vector3( 0, -1, -t).normalized, new Vector3( 0,  1, -t).normalized,
                new Vector3( t,  0, -1).normalized, new Vector3( t,  0,  1).normalized,
                new Vector3(-t,  0, -1).normalized, new Vector3(-t,  0,  1).normalized
            });
            tris.AddRange(new[]
            {
                0,11,5,  0,5,1,   0,1,7,   0,7,10,  0,10,11,
                1,5,9,   5,11,4,  11,10,2, 10,7,6,  7,1,8,
                3,9,4,   3,4,2,   3,2,6,   3,6,8,   3,8,9,
                4,9,5,   2,4,11,  6,2,10,  8,6,7,   9,8,1
            });

            var midCache = new Dictionary<long, int>();
            int GetMid(int a, int b)
            {
                long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                if (midCache.TryGetValue(key, out int idx)) return idx;
                Vector3 m = ((verts[a] + verts[b]) * 0.5f).normalized;
                idx = verts.Count;
                verts.Add(m);
                midCache[key] = idx;
                return idx;
            }

            for (int s = 0; s < subdivisions; s++)
            {
                var nextTris = new List<int>(tris.Count * 4);
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int v0 = tris[i], v1 = tris[i + 1], v2 = tris[i + 2];
                    int a = GetMid(v0, v1);
                    int b = GetMid(v1, v2);
                    int c = GetMid(v2, v0);
                    nextTris.AddRange(new[] { v0, a, c, v1, b, a, v2, c, b, a, b, c });
                }
                tris.Clear();
                tris.AddRange(nextTris);
            }
        }
    }
}
