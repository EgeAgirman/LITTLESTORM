using System.Collections.Generic;
using UnityEngine;

namespace LittleStorm.World
{
    public enum GroundTextureStyle
    {
        GrassEarth = 0,
        SandStone = 1,
        SnowFrost = 2,
        SwampMoss = 3,
        LavaBasalt = 4,
        CrystalCosmic = 5
    }

    /// <summary>
    /// Generates seamless tileable procedural PBR Albedo + Normal textures for parcel grounds,
    /// giving every biome rich soil, grass, stone, and pebble depth instead of flat solid color.
    /// </summary>
    public static class ProceduralGroundTextureFactory
    {
        private const int TexSize = 512;
        private const int FeatheredTexSize = 256;
        private static readonly Dictionary<int, (Texture2D albedo, Texture2D normal)> Cache = new();
        private static readonly Dictionary<int, Texture2D> FeatheredBlendCache = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache()
        {
            Cache.Clear();
            FeatheredBlendCache.Clear();
        }

        public static GroundTextureStyle GetStyleForBiome(BiomeSpec biome)
        {
            string n = biome.BiomeName ?? string.Empty;
            if (biome.Index == 4 || n.Contains("Buz") || n.Contains("Tundra") || n.Contains("Donmuş"))
                return GroundTextureStyle.SnowFrost;
            if (biome.Index == 9 || n.Contains("Lav") || n.Contains("Kül") || n.Contains("Obsidyen") || n.Contains("Bazalt"))
                return GroundTextureStyle.LavaBasalt;
            if (biome.Index == 5 || biome.Index == 8 || n.Contains("Bataklık") || n.Contains("Asit") || n.Contains("Zehir") || n.Contains("Mantar"))
                return GroundTextureStyle.SwampMoss;
            if (biome.Index == 7 || n.Contains("Bozkır") || n.Contains("Çöl") || n.Contains("Kanyon") || n.Contains("Savan") || n.Contains("Kireç"))
                return GroundTextureStyle.SandStone;
            if (biome.Index == 3 || biome.Index >= 40 || n.Contains("Kristal") || n.Contains("Ametist") || n.Contains("Kuantum") || n.Contains("Zaman") || n.Contains("Kozmik") || n.Contains("Hiçlik"))
                return GroundTextureStyle.CrystalCosmic;
            return GroundTextureStyle.GrassEarth;
        }

        public static (Texture2D albedo, Texture2D normal) GetOrCreateTextures(BiomeSpec biome)
        {
            if (Cache.TryGetValue(biome.Index, out var existing) && existing.albedo != null && existing.normal != null)
            {
                return existing;
            }

            GroundTextureStyle style = GetStyleForBiome(biome);
            Color baseCol = biome.GroundColor;
            Color soilCol = ComputeSecondaryColor(baseCol, style);
            Color accentCol = ComputeAccentColor(baseCol, biome.StoneColor, style);

            var heightMap = new float[TexSize * TexSize];
            var albedoColors = new Color[TexSize * TexSize];
            int seed = (biome.Index + 1) * 7919 + (int)style * 313;

            for (int y = 0; y < TexSize; y++)
            {
                float v = y / (float)TexSize;
                for (int x = 0; x < TexSize; x++)
                {
                    float u = x / (float)TexSize;

                    // Rich multi-octave organic noise (macro patches + medium relief + fine grain + ultra-fine detail)
                    float nMacro = TileableNoise(u, v, 4, seed);
                    float nMid   = TileableNoise(u, v, 10, seed + 41);
                    float nFine  = TileableNoise(u, v, 24, seed + 97);
                    float nMicro = TileableNoise(u, v, 48, seed + 211);
                    float nPebble = TileableNoise(u, v, 18, seed + 173);

                    float h = nMacro * 0.40f + nMid * 0.30f + nFine * 0.18f + nMicro * 0.12f;

                    // Clean, harmonious macro patch blend (gentle tonal variation, zero harsh blotchy color shifts!)
                    float patchMask = Mathf.SmoothStep(0.24f, 0.78f, nMacro * 0.72f + nMid * 0.28f);
                    Color c = Color.Lerp(soilCol, baseCol, Mathf.Lerp(0.35f, 1.0f, patchMask));

                    switch (style)
                    {
                        case GroundTextureStyle.GrassEarth:
                        {
                            // Smooth, cohesive grass tufts & soft organic meadow variation matching the biome's true color
                            float blade = TileableNoise(u * 2.0f, v * 0.90f, 16, seed + 307);
                            float tuft = Mathf.SmoothStep(0.38f, 0.84f, blade * 0.55f + nFine * 0.45f);
                            Color lushTip = Color.Lerp(baseCol, new Color(Mathf.Min(1f, baseCol.r * 1.14f), Mathf.Min(1f, baseCol.g * 1.16f), Mathf.Min(1f, baseCol.b * 1.08f)), 0.50f);
                            c = Color.Lerp(c, lushTip, tuft * 0.30f);
                            h += tuft * 0.16f;

                            // Biome 2 (Autumn Maple Forest): warm forest loam + soft olive-moss grass patches
                            if (biome.Index == 1)
                            {
                                Color warmSoil  = new Color(0.36f, 0.25f, 0.14f);
                                Color oliveMoss = new Color(0.42f, 0.48f, 0.20f);
                                Color goldGrass = new Color(0.56f, 0.48f, 0.20f);
                                c = Color.Lerp(warmSoil, oliveMoss, Mathf.SmoothStep(0.24f, 0.78f, nMacro * 0.70f + nMid * 0.30f));
                                c = Color.Lerp(c, goldGrass, tuft * 0.36f);
                            }
                            // Biome 3 (Sakura Biome): bright sunlit spring meadow greens organically interwoven with soft pink sakura petals & flowers!
                            else if (biome.Index == 2)
                            {
                                Color freshSpringGreen = new Color(0.48f, 0.84f, 0.40f);
                                Color softMeadowGreen  = new Color(0.34f, 0.72f, 0.32f);
                                c = Color.Lerp(softMeadowGreen, freshSpringGreen, Mathf.SmoothStep(0.22f, 0.82f, nMacro * 0.65f + tuft * 0.35f));

                                // Soft organic fallen sakura petal carpets interwoven into the bright spring grass
                                float petalBed   = TileableNoise(u, v, 8, seed + 419);
                                float flowerSoft = TileableNoise(u, v, 22, seed + 521);
                                float petalSpec  = TileableNoise(u + 0.31f, v + 0.17f, 40, seed + 733);

                                float carpetMask = Mathf.SmoothStep(0.44f, 0.78f, petalBed * 0.62f + flowerSoft * 0.38f);
                                Color softPinkWash = Color.Lerp(new Color(0.98f, 0.74f, 0.86f), new Color(1.00f, 0.86f, 0.92f), nFine);
                                c = Color.Lerp(c, softPinkWash, carpetMask * 0.52f);

                                if (petalSpec > 0.70f && petalBed > 0.35f)
                                {
                                    float fMask = Mathf.InverseLerp(0.70f, 0.88f, petalSpec);
                                    Color petalDot = Color.Lerp(new Color(1.00f, 0.60f, 0.80f), new Color(1.00f, 0.88f, 0.94f), flowerSoft);
                                    c = Color.Lerp(c, petalDot, fMask * 0.78f);
                                    h += fMask * 0.12f;
                                }
                            }
                            // Biome 11 (Ladin Ormanı): Nordic alpine pine-needle floor + deep spruce moss & warm bark humus
                            else if (biome.Index == 10)
                            {
                                Color deepPineMoss = new Color(0.16f, 0.40f, 0.22f);
                                Color freshAlpineMoss = new Color(0.24f, 0.54f, 0.28f);
                                Color pineNeedleSoil = new Color(0.36f, 0.24f, 0.14f);
                                Color warmNeedleFleck = new Color(0.52f, 0.34f, 0.18f);

                                float mossBed = Mathf.SmoothStep(0.32f, 0.78f, nMacro * 0.62f + nMid * 0.38f);
                                c = Color.Lerp(pineNeedleSoil, deepPineMoss, mossBed);
                                c = Color.Lerp(c, freshAlpineMoss, tuft * mossBed * 0.55f);

                                float needleNoise = TileableNoise(u * 1.4f, v * 1.4f, 34, seed + 1117);
                                if (needleNoise > 0.68f)
                                {
                                    float nMask = Mathf.InverseLerp(0.68f, 0.88f, needleNoise);
                                    c = Color.Lerp(c, warmNeedleFleck, nMask * 0.58f);
                                    h += nMask * 0.10f;
                                }
                            }
                            // Biome 12 (Mercan Resifi): sunlit tropical coral sand ripples + turquoise tide shallows & shell flecks
                            else if (biome.Index == 11)
                            {
                                Color warmReefSand = new Color(0.92f, 0.86f, 0.68f);
                                Color wetLagoonTeal = new Color(0.24f, 0.78f, 0.76f);
                                Color deepTurquoise = new Color(0.14f, 0.64f, 0.68f);
                                Color coralShellFleck = new Color(0.98f, 0.56f, 0.58f);

                                float ripple = Mathf.Sin((u * 10f + nMid * 1.8f) * Mathf.PI * 2f) * 0.5f + 0.5f;
                                float tideZone = Mathf.SmoothStep(0.34f, 0.78f, nMacro * 0.65f + nMid * 0.35f);
                                c = Color.Lerp(warmReefSand, wetLagoonTeal, tideZone * 0.72f);
                                c = Color.Lerp(c, deepTurquoise, Mathf.SmoothStep(0.62f, 0.92f, tideZone) * 0.45f);
                                c = Color.Lerp(c, Color.white, ripple * 0.08f);

                                float shellNoise = TileableNoise(u * 1.5f, v * 1.5f, 36, seed + 1223);
                                if (shellNoise > 0.78f)
                                {
                                    float sMask = Mathf.InverseLerp(0.78f, 0.94f, shellNoise);
                                    c = Color.Lerp(c, coralShellFleck, sMask * 0.65f);
                                }
                                h += ripple * 0.12f - tideZone * 0.08f;
                            }
                            // Biome 13 (Zümrüt Bambu Vadisi): rich emerald moss floor, jade earth & fallen bamboo leaves
                            else if (biome.Index == 12)
                            {
                                Color deepMoss = new Color(0.14f, 0.44f, 0.20f);
                                Color lushEmerald = new Color(0.24f, 0.62f, 0.28f);
                                Color jadeEarth = new Color(0.18f, 0.34f, 0.22f);
                                Color sunlitLeaf = new Color(0.48f, 0.76f, 0.32f);

                                c = Color.Lerp(deepMoss, lushEmerald, Mathf.SmoothStep(0.22f, 0.80f, nMacro * 0.62f + tuft * 0.38f));

                                float earthPatch = TileableNoise(u, v, 6, seed + 1319);
                                float earthMask = Mathf.SmoothStep(0.54f, 0.82f, earthPatch);
                                c = Color.Lerp(c, jadeEarth, earthMask * 0.52f);

                                float leafFleck = TileableNoise(u + 0.23f, v + 0.41f, 34, seed + 1361);
                                if (leafFleck > 0.76f)
                                {
                                    float lMask = Mathf.InverseLerp(0.76f, 0.92f, leafFleck);
                                    c = Color.Lerp(c, sunlitLeaf, lMask * 0.62f);
                                }
                                h += tuft * 0.10f - earthMask * 0.06f;
                            }
                            // Biome 14 (Çark Vadisi): riveted weathered bronze-copper plates, patina seams & warm brass dust
                            else if (biome.Index == 13)
                            {
                                Color bronzeBase = new Color(0.38f, 0.26f, 0.17f);
                                Color copperWarm = new Color(0.58f, 0.36f, 0.20f);
                                Color patinaSeam = new Color(0.18f, 0.56f, 0.50f);
                                Color brassGleam = new Color(0.86f, 0.66f, 0.22f);

                                c = Color.Lerp(bronzeBase, copperWarm, Mathf.SmoothStep(0.25f, 0.80f, nMacro * 0.65f + tuft * 0.35f));

                                // Subtle tiled riveted bronze paving grid
                                float gx = Mathf.Abs(Mathf.Repeat(u * 8f, 1f) - 0.5f) * 2f;
                                float gy = Mathf.Abs(Mathf.Repeat(v * 8f, 1f) - 0.5f) * 2f;
                                float seam = Mathf.SmoothStep(0.86f, 0.98f, Mathf.Max(gx, gy));
                                c = Color.Lerp(c, patinaSeam, seam * 0.55f);

                                float gleamNoise = TileableNoise(u + 0.17f, v + 0.31f, 24, seed + 1409);
                                if (gleamNoise > 0.74f && seam < 0.3f)
                                {
                                    c = Color.Lerp(c, brassGleam, Mathf.InverseLerp(0.74f, 0.92f, gleamNoise) * 0.52f);
                                }
                                h += (1f - seam) * 0.12f;
                            }
                            else
                            {
                                float flowerNoise = TileableNoise(u, v, 28, seed + 521);
                                if (flowerNoise > 0.86f)
                                {
                                    float fMask = Mathf.InverseLerp(0.86f, 0.95f, flowerNoise);
                                    Color blossomCol = biome.Index == 6
                                        ? new Color(1.00f, 0.90f, 0.64f)
                                        : Color.Lerp(lushTip, new Color(0.96f, 0.94f, 0.76f), 0.35f);
                                    c = Color.Lerp(c, blossomCol, fMask * 0.52f);
                                    h += fMask * 0.10f;
                                }
                            }
                            break;
                        }
                        case GroundTextureStyle.SandStone:
                        {
                            // Clean wind-carved desert sand dunes & warm baked sandstone strata
                            float warp = (nMacro - 0.5f) * 1.5f + (nMid - 0.5f) * 0.45f;
                            float ripple = 0.5f + 0.5f * Mathf.Sin((u * 9f + v * 3.5f + warp) * Mathf.PI * 2f);
                            ripple = Mathf.SmoothStep(0.18f, 0.82f, ripple);
                            Color ridgeCol = Color.Lerp(baseCol, new Color(1.0f, 0.92f, 0.74f), 0.26f);
                            c = Color.Lerp(c, ridgeCol, ripple * 0.30f);
                            h += ripple * 0.24f;
                            break;
                        }
                        case GroundTextureStyle.SnowFrost:
                        {
                            // Clean sculpted snowdrifts & subtle glacial ice sheen
                            float drift = 0.5f + 0.5f * Mathf.Sin((u * 4.5f - v * 2.5f + nMacro * 1.3f) * Mathf.PI * 2f);
                            float frostVein = 1f - Mathf.Abs(nMid * 2f - 1f);
                            float iceMask = Mathf.SmoothStep(0.72f, 0.96f, frostVein * 0.7f + nFine * 0.3f);
                            c = Color.Lerp(c, new Color(0.97f, 0.99f, 1.00f), drift * 0.28f);
                            c = Color.Lerp(c, accentCol, iceMask * 0.26f);
                            h += drift * 0.20f - iceMask * 0.08f;
                            break;
                        }
                        case GroundTextureStyle.SwampMoss:
                        {
                            if (biome.Index == 8)
                            {
                                // Biome 9 (Acid Valley): mostly decayed brown-charcoal earth with subtle corroded crevices
                                float mudCrack = TileableVoronoiEdge(u, v, 5, seed + 511);
                                float fissure = 1f - Mathf.SmoothStep(0.02f, 0.13f, mudCrack);
                                Color darkRot = new Color(0.16f, 0.14f, 0.10f);
                                Color dampClay = new Color(0.30f, 0.25f, 0.16f);
                                c = Color.Lerp(darkRot, dampClay, patchMask);
                                float seepageZone = Mathf.SmoothStep(0.64f, 0.88f, nMacro);
                                c = Color.Lerp(c, new Color(0.36f, 0.74f, 0.12f), fissure * seepageZone * 0.55f);
                                h += patchMask * 0.15f - fissure * 0.18f;
                            }
                            else if (biome.Index == 5)
                            {
                                // Biome 6 (Misty Mossy Swamp): dark damp peat mud + lush emerald moss cushions & glowing turquoise spore flecks
                                float mossPad = Mathf.SmoothStep(0.38f, 0.78f, nMid * 0.65f + nFine * 0.35f);
                                Color wetMud = new Color(0.13f, 0.14f, 0.10f);
                                Color emeraldMoss = new Color(0.20f, 0.48f, 0.26f);
                                Color tealSpore = new Color(0.18f, 0.78f, 0.56f);
                                c = Color.Lerp(wetMud, baseCol, patchMask * 0.75f + 0.15f);
                                c = Color.Lerp(c, emeraldMoss, mossPad * 0.55f);
                                float sporeFleck = Mathf.SmoothStep(0.84f, 0.96f, nFine);
                                c = Color.Lerp(c, tealSpore, sporeFleck * 0.48f);
                                h += mossPad * 0.24f - (1f - patchMask) * 0.08f;
                            }
                            else
                            {
                                // Clean velvety moss cushions & damp forest peat
                                float mossPad = Mathf.SmoothStep(0.42f, 0.80f, nMid * 0.65f + nFine * 0.35f);
                                Color brightMoss = Color.Lerp(baseCol, new Color(0.38f, 0.62f, 0.24f), 0.28f);
                                c = Color.Lerp(c, brightMoss, mossPad * 0.34f);
                                h += mossPad * 0.20f;
                            }
                            break;
                        }
                        case GroundTextureStyle.LavaBasalt:
                        {
                            // Biome 10: Clean, realistic dark volcanic basalt & charcoal ash ground (lava ponds are 3D per-parcel!)
                            float ridge = 1f - Mathf.Abs(nMid * 2f - 1f);
                            float rockStrata = Mathf.SmoothStep(0.32f, 0.88f, ridge * 0.60f + nFine * 0.40f);
                            Color deepBasalt  = new Color(0.10f, 0.095f, 0.105f);
                            Color charcoalAsh = new Color(0.21f, 0.195f, 0.190f);
                            Color warmCinder  = new Color(0.26f, 0.21f, 0.18f);
                            c = Color.Lerp(deepBasalt, charcoalAsh, patchMask * 0.82f);
                            c = Color.Lerp(c, warmCinder, rockStrata * 0.28f);
                            h = h * 0.65f + rockStrata * 0.35f;
                            break;
                        }
                        case GroundTextureStyle.CrystalCosmic:
                        {
                            // Smooth mineral slate plates & subtle luminous crystalline veins
                            float edgeDist = TileableVoronoiEdge(u, v, 5, seed + 613);
                            float vein = 1f - Mathf.SmoothStep(0.01f, 0.09f, edgeDist);
                            float ridge = 1f - Mathf.Abs(nMid * 2f - 1f);
                            float strata = Mathf.SmoothStep(0.45f, 0.90f, ridge * 0.60f + nFine * 0.40f);
                            if (biome.Index == 3)
                            {
                                // Biome 4 (Purple Crystalline Amethyst Realm): deep amethyst slate + glowing violet crystal veins & shimmering crystal flecks
                                Color deepAmethystSlate = new Color(0.16f, 0.10f, 0.28f);
                                Color royalVioletRock   = new Color(0.32f, 0.16f, 0.52f);
                                c = Color.Lerp(deepAmethystSlate, royalVioletRock, patchMask * 0.80f);
                                c = Color.Lerp(c, new Color(0.56f, 0.28f, 0.88f), strata * 0.34f);
                                c = Color.Lerp(c, new Color(0.86f, 0.54f, 1.00f), vein * 0.58f);
                                float crystalGlint = TileableNoise(u, v, 34, seed + 773);
                                if (crystalGlint > 0.82f)
                                {
                                    float gFade = Mathf.InverseLerp(0.82f, 0.94f, crystalGlint);
                                    c = Color.Lerp(c, new Color(0.95f, 0.72f, 1.00f), gFade * 0.78f);
                                    h += gFade * 0.16f;
                                }
                                h += strata * 0.22f + vein * 0.20f;
                            }
                            else
                            {
                                c = Color.Lerp(c, Color.Lerp(soilCol, accentCol, 0.38f), strata * 0.28f);
                                c = Color.Lerp(c, Color.Lerp(accentCol, Color.white, 0.30f), vein * 0.36f);
                                h += strata * 0.20f + vein * 0.14f;
                            }
                            break;
                        }
                    }

                    // Subtle natural surface grain (keeps biome colors pure & clean)
                    float grainAmp = style == GroundTextureStyle.LavaBasalt ? 0.08f : 0.09f;
                    float grain = ((nFine - 0.5f) * 0.6f + (nMicro - 0.5f) * 0.4f) * grainAmp;
                    c = new Color(
                        Mathf.Clamp01(c.r + grain),
                        Mathf.Clamp01(c.g + grain),
                        Mathf.Clamp01(c.b + grain),
                        1f);

                    // Subtle embedded pebbles/flecks (skip on volcanic ash so ground stays clean dark basalt)
                    if (style != GroundTextureStyle.LavaBasalt)
                    {
                        float pebbleThresh = style == GroundTextureStyle.CrystalCosmic ? 0.78f : 0.83f;
                        if (nPebble > pebbleThresh)
                        {
                            float pMask = Mathf.InverseLerp(pebbleThresh, 0.94f, nPebble);
                            c = Color.Lerp(c, accentCol, pMask * 0.55f);
                            h += pMask * 0.22f;
                        }
                    }

                    int idx = y * TexSize + x;
                    heightMap[idx] = h;
                    albedoColors[idx] = c;
                }
            }

            // Biome 2 (Autumn Maple Forest): stamp rich carpet of fallen crimson, orange & golden maple leaves!
            if (biome.Index == 1)
            {
                StampBiome2AutumnLeaves(albedoColors, heightMap, seed + 823);
            }
            // Biome 3 (Sakura Biome): stamp crisp, recognizable 5-petal pink Sakura flower patterns & fallen petals!
            if (biome.Index == 2)
            {
                StampBiome3SakuraFlowerPatterns(albedoColors, heightMap, seed + 911);
            }

            var albedoTex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, true)
            {
                name = $"ProcGround_Albedo_{biome.Index}",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                mipMapBias = -0.35f
            };
            albedoTex.SetPixels(albedoColors);
            albedoTex.Apply(true, true);

            float normalStrength = style switch
            {
                GroundTextureStyle.LavaBasalt => 4.2f,
                GroundTextureStyle.CrystalCosmic => 3.8f,
                GroundTextureStyle.SandStone => 3.2f,
                _ => 3.0f
            };
            Texture2D normalTex = BuildNormalMap(heightMap, $"ProcGround_Normal_{biome.Index}", strength: normalStrength);

            var pair = (albedoTex, normalTex);
            Cache[biome.Index] = pair;
            return pair;
        }

        /// <summary>
        /// Generates a feathered, organically noise-masked version of a biome's ground texture
        /// so neighboring biome borders blend softly into each other with zero hard lines.
        /// </summary>
        public static Texture2D GetOrCreateFeatheredBlendTexture(BiomeSpec biome)
        {
            if (FeatheredBlendCache.TryGetValue(biome.Index, out var existing) && existing != null)
            {
                return existing;
            }

            GroundTextureStyle style = GetStyleForBiome(biome);
            Color baseCol = biome.GroundColor;
            Color soilCol = ComputeSecondaryColor(baseCol, style);
            Color accentCol = ComputeAccentColor(baseCol, biome.StoneColor, style);

            var pixels = new Color[FeatheredTexSize * FeatheredTexSize];
            int seed = (biome.Index + 1) * 7919 + (int)style * 313;

            for (int y = 0; y < FeatheredTexSize; y++)
            {
                float v = y / (float)(FeatheredTexSize - 1);
                float dy = (v - 0.5f) * 2f; // -1..+1 across border
                for (int x = 0; x < FeatheredTexSize; x++)
                {
                    float u = x / (float)(FeatheredTexSize - 1);
                    float dx = (u - 0.5f) * 2f; // -1..+1 along border edge

                    float nMacro = TileableNoise(u, v, 4, seed);
                    float nMid = TileableNoise(u, v, 10, seed + 41);
                    float nFine = TileableNoise(u, v, 24, seed + 97);

                    float patchMask = Mathf.SmoothStep(0.30f, 0.72f, nMacro * 0.70f + nMid * 0.30f);
                    Color c = Color.Lerp(soilCol, baseCol, patchMask);
                    float grain = (nFine - 0.5f) * 0.14f;
                    c = new Color(
                        Mathf.Clamp01(c.r + grain),
                        Mathf.Clamp01(c.g + grain),
                        Mathf.Clamp01(c.b + grain),
                        1f);

                    if (nMid > 0.78f)
                    {
                        c = Color.Lerp(c, accentCol, Mathf.InverseLerp(0.78f, 0.92f, nMid) * 0.65f);
                    }

                    // Organic noise-warped soft falloff toward all 4 edges (strongest along the seam center dy=0)
                    float noiseWarp = (nMacro * 0.65f + nMid * 0.35f - 0.5f) * 0.68f;
                    float distAcross = Mathf.Abs(dy) + noiseWarp;
                    float distAlong = Mathf.Abs(dx) + (nMid - 0.5f) * 0.25f;

                    float fadeAcross = 1f - Mathf.SmoothStep(0.14f, 0.94f, distAcross);
                    float fadeAlong = 1f - Mathf.SmoothStep(0.66f, 0.98f, distAlong);
                    c.a = Mathf.Clamp01(fadeAcross * fadeAlong * 0.92f);

                    pixels[y * FeatheredTexSize + x] = c;
                }
            }

            var tex = new Texture2D(FeatheredTexSize, FeatheredTexSize, TextureFormat.RGBA32, true)
            {
                name = $"ProcGround_FeatheredBlend_{biome.Index}",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4
            };
            tex.SetPixels(pixels);
            tex.Apply(true, true);
            FeatheredBlendCache[biome.Index] = tex;
            return tex;
        }

        /// <summary>
        /// Stamps a rich, realistic carpet of fallen crimson-red, burnt-orange, and golden-amber maple leaves
        /// seamlessly across Biome 2's 512x512 warm forest soil & mossy grass ground texture.
        /// </summary>
        private static void StampBiome2AutumnLeaves(Color[] albedo, float[] heightMap, int seed)
        {
            var rng = new System.Random(seed);
            Color[] palette =
            {
                new Color(0.84f, 0.16f, 0.08f), // Deep crimson maple
                new Color(0.96f, 0.40f, 0.07f), // Fiery burnt orange
                new Color(1.00f, 0.72f, 0.14f), // Sunlit golden amber
                new Color(0.68f, 0.22f, 0.08f), // Russet chestnut leaf
            };

            // 230 crisp pointed 5-lobed fallen autumn maple leaves scattered organically in clusters
            for (int f = 0; f < 230; f++)
            {
                float cx = (float)(rng.NextDouble() * TexSize);
                float cy = (float)(rng.NextDouble() * TexSize);
                float radius = 4.5f + (float)rng.NextDouble() * 6.5f;
                float rot = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                Color leafCol = palette[f % palette.Length];
                Color tipCol = Color.Lerp(leafCol, new Color(1.00f, 0.84f, 0.24f), 0.28f);

                int pad = Mathf.CeilToInt(radius) + 2;
                int ix0 = Mathf.FloorToInt(cx) - pad;
                int iy0 = Mathf.FloorToInt(cy) - pad;
                int ix1 = Mathf.FloorToInt(cx) + pad;
                int iy1 = Mathf.FloorToInt(cy) + pad;

                for (int py = iy0; py <= iy1; py++)
                {
                    int wy = ((py % TexSize) + TexSize) % TexSize;
                    float dy = py - cy;
                    for (int px = ix0; px <= ix1; px++)
                    {
                        float dx = px - cx;
                        float dist = Mathf.Sqrt(dx * dx + dy * dy);
                        if (dist > radius + 1f) continue;

                        float ang = Mathf.Atan2(dy, dx) + rot;
                        // Pointed 5-lobed maple leaf silhouette
                        float leafRad = radius * (0.56f + 0.44f * Mathf.Abs(Mathf.Cos(ang * 2.5f)));
                        if (dist > leafRad) continue;

                        int wx = ((px % TexSize) + TexSize) % TexSize;
                        int idx = wy * TexSize + wx;

                        float edgeFade = 1f - Mathf.SmoothStep(leafRad * 0.70f, leafRad, dist);
                        Color col = Color.Lerp(leafCol, tipCol, dist / Mathf.Max(0.001f, leafRad));
                        albedo[idx] = Color.Lerp(albedo[idx], col, edgeFade * 0.88f);
                        heightMap[idx] += edgeFade * 0.14f;
                    }
                }
            }
        }

        /// <summary>
        /// Stamps crisp, seamlessly-tiled 5-petal pink Sakura flower patterns (with golden centers)
        /// and scattered fallen petals directly onto Biome 3's 512x512 spring meadow ground texture.
        /// </summary>
        private static void StampBiome3SakuraFlowerPatterns(Color[] albedo, float[] heightMap, int seed)
        {
            var rng = new System.Random(seed);

            // 1. Stamp 110 crisp 5-petal Sakura flowers across the tile (wrapping seamlessly at borders)
            for (int f = 0; f < 110; f++)
            {
                float cx = (float)(rng.NextDouble() * TexSize);
                float cy = (float)(rng.NextDouble() * TexSize);
                float radius = 5.5f + (float)rng.NextDouble() * 6.5f; // 5.5..12 px clear flower diameter
                float rot = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                int tone = f % 3;
                Color petalCol = tone == 0
                    ? new Color(1.00f, 0.56f, 0.78f)
                    : (tone == 1 ? new Color(1.00f, 0.72f, 0.86f) : new Color(1.00f, 0.86f, 0.94f));
                Color edgeCol = Color.Lerp(petalCol, new Color(0.92f, 0.42f, 0.66f), 0.35f);
                Color centerCol = new Color(1.00f, 0.86f, 0.24f);

                int pad = Mathf.CeilToInt(radius) + 2;
                int ix0 = Mathf.FloorToInt(cx) - pad;
                int iy0 = Mathf.FloorToInt(cy) - pad;
                int ix1 = Mathf.FloorToInt(cx) + pad;
                int iy1 = Mathf.FloorToInt(cy) + pad;

                for (int py = iy0; py <= iy1; py++)
                {
                    int wy = ((py % TexSize) + TexSize) % TexSize;
                    float dy = py - cy;
                    for (int px = ix0; px <= ix1; px++)
                    {
                        float dx = px - cx;
                        float dist = Mathf.Sqrt(dx * dx + dy * dy);
                        if (dist > radius + 1f) continue;

                        float ang = Mathf.Atan2(dy, dx) + rot;
                        // Iconic 5-petal scalloped Sakura silhouette
                        float petalRad = radius * (0.62f + 0.38f * Mathf.Cos(ang * 5f));
                        if (dist > petalRad) continue;

                        int wx = ((px % TexSize) + TexSize) % TexSize;
                        int idx = wy * TexSize + wx;

                        float edgeFade = 1f - Mathf.SmoothStep(petalRad * 0.72f, petalRad, dist);
                        float normR = dist / Mathf.Max(0.001f, petalRad);
                        Color flowerCol = Color.Lerp(petalCol, edgeCol, normR * 0.45f);

                        // Warm golden pollen center dot
                        float centerR = radius * 0.24f;
                        if (dist < centerR)
                        {
                            float cBlend = 1f - Mathf.SmoothStep(centerR * 0.45f, centerR, dist);
                            flowerCol = Color.Lerp(flowerCol, centerCol, cBlend);
                        }

                        albedo[idx] = Color.Lerp(albedo[idx], flowerCol, edgeFade * 0.92f);
                        heightMap[idx] += edgeFade * 0.16f;
                    }
                }
            }

            // 2. Scatter 160 tiny fallen oval pink Sakura petals between the flowers
            for (int p = 0; p < 160; p++)
            {
                float cx = (float)(rng.NextDouble() * TexSize);
                float cy = (float)(rng.NextDouble() * TexSize);
                float rx = 2.6f + (float)rng.NextDouble() * 2.4f;
                float ry = rx * 0.58f;
                float rot = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                float cosR = Mathf.Cos(rot);
                float sinR = Mathf.Sin(rot);
                Color col = (p % 2 == 0) ? new Color(1.00f, 0.74f, 0.87f) : new Color(1.00f, 0.60f, 0.80f);

                int pad = Mathf.CeilToInt(rx) + 1;
                for (int dy = -pad; dy <= pad; dy++)
                {
                    int wy = ((Mathf.FloorToInt(cy) + dy) % TexSize + TexSize) % TexSize;
                    for (int dx = -pad; dx <= pad; dx++)
                    {
                        float lx = (dx * cosR - dy * sinR) / rx;
                        float ly = (dx * sinR + dy * cosR) / ry;
                        float d = lx * lx + ly * ly;
                        if (d > 1f) continue;

                        int wx = ((Mathf.FloorToInt(cx) + dx) % TexSize + TexSize) % TexSize;
                        int idx = wy * TexSize + wx;
                        float a = 1f - Mathf.SmoothStep(0.45f, 1.0f, d);
                        albedo[idx] = Color.Lerp(albedo[idx], col, a * 0.85f);
                        heightMap[idx] += a * 0.08f;
                    }
                }
            }
        }

        private static Color ComputeSecondaryColor(Color baseCol, GroundTextureStyle style)
        {
            return style switch
            {
                GroundTextureStyle.GrassEarth => Color.Lerp(baseCol * 0.70f, new Color(0.36f, 0.24f, 0.14f), 0.42f),
                GroundTextureStyle.SandStone => Color.Lerp(baseCol * 0.78f, new Color(0.56f, 0.36f, 0.18f), 0.35f),
                GroundTextureStyle.SnowFrost => Color.Lerp(baseCol * 0.86f, new Color(0.46f, 0.68f, 0.92f), 0.35f),
                GroundTextureStyle.SwampMoss => Color.Lerp(baseCol * 0.65f, new Color(0.14f, 0.20f, 0.10f), 0.45f),
                GroundTextureStyle.LavaBasalt => baseCol * 0.58f,
                GroundTextureStyle.CrystalCosmic => Color.Lerp(baseCol * 0.56f, new Color(0.07f, 0.17f, 0.30f), 0.48f),
                _ => baseCol * 0.72f
            };
        }

        private static Color ComputeAccentColor(Color baseCol, Color stoneCol, GroundTextureStyle style)
        {
            return style switch
            {
                GroundTextureStyle.SnowFrost => new Color(0.58f, 0.80f, 0.98f),
                GroundTextureStyle.LavaBasalt => new Color(0.95f, 0.32f, 0.06f),
                GroundTextureStyle.CrystalCosmic => Color.Lerp(stoneCol, Color.white, 0.25f),
                _ => Color.Lerp(stoneCol, baseCol, 0.25f)
            };
        }

        private static float TileableNoise(float u, float v, int period, int seed)
        {
            float fx = u * period;
            float fy = v * period;
            int x0 = Mathf.FloorToInt(fx) % period;
            int y0 = Mathf.FloorToInt(fy) % period;
            if (x0 < 0) x0 += period;
            if (y0 < 0) y0 += period;
            int x1 = (x0 + 1) % period;
            int y1 = (y0 + 1) % period;

            float tx = fx - Mathf.Floor(fx);
            float ty = fy - Mathf.Floor(fy);
            // Smooth C2 quintic interpolation for silky, zero-blocky organic noise
            float sx = tx * tx * tx * (tx * (tx * 6f - 15f) + 10f);
            float sy = ty * ty * ty * (ty * (ty * 6f - 15f) + 10f);

            float h00 = Hash01(x0, y0, seed);
            float h10 = Hash01(x1, y0, seed);
            float h01 = Hash01(x0, y1, seed);
            float h11 = Hash01(x1, y1, seed);

            float nx0 = Mathf.Lerp(h00, h10, sx);
            float nx1 = Mathf.Lerp(h01, h11, sx);
            return Mathf.Lerp(nx0, nx1, sy);
        }

        private static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFu) / 65535f;
            }
        }

        /// <summary>
        /// Tileable Voronoi edge distance (F2 - F1) for crisp basalt lava cracks and crystal mineral plates.
        /// </summary>
        private static float TileableVoronoiEdge(float u, float v, int cells, int seed)
        {
            float fx = u * cells;
            float fy = v * cells;
            int ix = Mathf.FloorToInt(fx);
            int iy = Mathf.FloorToInt(fy);

            float d1 = 99f;
            float d2 = 99f;

            for (int oy = -1; oy <= 1; oy++)
            {
                for (int ox = -1; ox <= 1; ox++)
                {
                    int cx = (ix + ox) % cells;
                    int cy = (iy + oy) % cells;
                    if (cx < 0) cx += cells;
                    if (cy < 0) cy += cells;

                    float px = (ix + ox) + 0.15f + 0.70f * Hash01(cx, cy, seed);
                    float py = (iy + oy) + 0.15f + 0.70f * Hash01(cx, cy, seed + 997);
                    float dx = px - fx;
                    float dy = py - fy;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist < d1)
                    {
                        d2 = d1;
                        d1 = dist;
                    }
                    else if (dist < d2)
                    {
                        d2 = dist;
                    }
                }
            }

            return Mathf.Clamp01(d2 - d1);
        }

        private static Texture2D BuildNormalMap(float[] heightMap, string name, float strength)
        {
            var normals = new Color[TexSize * TexSize];
            for (int y = 0; y < TexSize; y++)
            {
                int ym = (y - 1 + TexSize) % TexSize;
                int yp = (y + 1) % TexSize;
                for (int x = 0; x < TexSize; x++)
                {
                    int xm = (x - 1 + TexSize) % TexSize;
                    int xp = (x + 1) % TexSize;

                    float dx = (heightMap[y * TexSize + xp] - heightMap[y * TexSize + xm]) * strength;
                    float dy = (heightMap[yp * TexSize + x] - heightMap[ym * TexSize + x]) * strength;

                    Vector3 n = new Vector3(-dx, -dy, 1f).normalized;
                    normals[y * TexSize + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }

            var tex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, true, linear: true)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 8,
                mipMapBias = -0.35f
            };
            tex.SetPixels(normals);
            tex.Apply(true, true);
            return tex;
        }
    }
}
