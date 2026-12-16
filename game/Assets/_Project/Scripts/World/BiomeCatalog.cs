using UnityEngine;

namespace LittleStorm.World
{
    public struct BiomeSpec
    {
        public int Index; // 0..49
        public string BiomeName;
        public string WoodId;
        public string WoodName;
        public string StoneId;
        public string StoneName;
        public Color GroundColor;
        public Color BarkColor;
        public Color FoliageColor;
        public Color StoneColor;
        public int RequiredToolLevel;
        public float NodeDurability;
        public float TreeRespawnSeconds;
        public float StoneRespawnSeconds;
    }

    /// <summary>
    /// Procedural 50-biome progression catalog: each biome has a unique name,
    /// distinct tree & stone resource type, palette, durability, and mandatory tool tier (1..50).
    /// </summary>
    public static class BiomeCatalog
    {
        public const int TotalBiomes = 50;

        private static readonly string[] BiomeNames =
        {
            "Yeşil Çayır", "Meşe Korusu", "Kireç Yaylası", "Kızıl Çam Ormanı", "Granit Sırtı",
            "Karanlık Bataklık", "Şeker Diyarı", "Kuru Bozkır", "Asit Vadisi", "Lav & Kül Ovası",
            "Ladin Ormanı", "Mercan Resifi", "Zümrüt Bambu Vadisi", "Çark Vadisi", "Fırtına Bazaltı",
            "Obsidyen Geçidi", "Buzul Kıyısı", "Kuzey Tundra", "Kristal Mağarası", "Ametist Çölü",
            "Kızıl Kanyon", "Sülfür Krateri", "Safir Gölü", "Karanlık Orman", "Titanyum Platosu",
            "Yakut Zirvesi", "Kobalt Koyu", "Mistik Mantarlık", "Lav Kıyısı", "Gölge Vadisi",
            "Platin Bozkırı", "Kuvars Tepesi", "Bambu Adası", "Mercan Kayalığı", "Yıldırım Ovası",
            "Rüzgâr Sarpı", "Ay Taşı Platosu", "Güneş Çölü", "Zehirli Koru", "Buz Kristali",
            "Karanlık Bazalt", "Eter Yaylası", "Kızıl Nebula", "Yıldız Taşı", "Göktaşı Krateri",
            "Kuantum Kıyısı", "Zaman Vadisi", "Hiper Kristal", "Hiçlik Sınırı", "Kozmik Çekirdek"
        };

        private static readonly string[] WoodRoots =
        {
            "Meşe", "Gürgen", "Kavak", "Kızıl Çam", "Karaçam",
            "Söğüt", "Kehribar Dal", "Kızıl Sedir", "Dağ Sediri", "Kül Ağacı",
            "Demir Ağacı", "Bataklık Söğüdü", "Akasya", "Gümüş Huş", "Fırtına Odunu",
            "Kara Abanoz", "Buz Çamı", "Tundra Huşu", "Kristal Dal", "Ametist Kök",
            "Kızıl Servi", "Kükürt Dalı", "Safir Çamı", "Gölge Meşesi", "Titanyum Kök",
            "Yakut Ağacı", "Kobalt Sediri", "Dev Mantar", "Lav Kökü", "Karanlık Dal",
            "Platin Huşu", "Kuvars Dalı", "Dev Bambu", "Mercan Ağacı", "Yıldırım Meşesi",
            "Fırtına Servisi", "Ay Söğüdü", "Güneş Palmiyesi", "Zehirli Kök", "Donmuş Sedir",
            "Kara Bazalt Dalı", "Eter Ağacı", "Nebula Kökü", "Yıldız Dalı", "Meteor Ağacı",
            "Kuantum Kök", "Kronos Dalı", "Hiper Ağaç", "Hiçlik Kökü", "Kozmik Odun"
        };

        private static readonly string[] StoneRoots =
        {
            "Kireçtaşı", "Kumtaşı", "Çakmaktaşı", "Granit", "Kuvarsit",
            "Arduvaz", "Kehribar Taşı", "Bakır Cevheri", "Mermer", "Volkanik Tüf",
            "Demir Cevheri", "Yeşim Taşı", "Altın Damarı", "Gümüş Cevheri", "Bazalt Cevheri",
            "Obsidyen", "Buzul Taşı", "Permafrost", "Saf Kristal", "Ametist",
            "Kızıl Kaya", "Sülfür Taşı", "Safir", "Gölge Taşı", "Titanyum",
            "Yakut", "Kobalt", "Fosfor Taşı", "Magma Taşı", "Karanlık Cevher",
            "Platin", "Gül Kuvars", "Yeşil Mermer", "Mercan Taşı", "Fulgurit",
            "Rüzgâr Taşı", "Ay Taşı", "Güneş Taşı", "Malakit", "Buz Elması",
            "Siyah Elmas", "Eter Kristali", "Nebula Taşı", "Yıldız Cevheri", "Göktaşı",
            "Kuantum Taşı", "Zaman Kristali", "Hiper Cevher", "Hiçlik Taşı", "Kozmik Cevher"
        };

        public static BiomeSpec GetBiome(int index)
        {
            int idx = Mathf.Clamp(index, 0, TotalBiomes - 1);

            // Rich, vibrant, balanced-contrast color progression across all 50 biomes (no washed-out pastels)
            float hue = (0.31f + idx * 0.073f) % 1f;
            Color ground = Color.HSVToRGB(hue, Mathf.Lerp(0.66f, 0.86f, (idx % 5) / 4f), Mathf.Lerp(0.64f, 0.44f, (idx % 7) / 6f));
            Color bark = Color.HSVToRGB((hue + 0.08f) % 1f, 0.62f, Mathf.Lerp(0.42f, 0.28f, (idx % 4) / 3f));
            Color foliage = Color.HSVToRGB((hue + 0.04f) % 1f, 0.82f, Mathf.Lerp(0.54f, 0.76f, (idx % 6) / 5f));
            Color stone = Color.HSVToRGB((hue + 0.52f) % 1f, Mathf.Lerp(0.24f, 0.56f, (idx % 5) / 4f), Mathf.Lerp(0.64f, 0.38f, (idx % 6) / 5f));

            // Hand-tuned vibrant hero palettes for early biomes
            if (idx == 0) // Yeşil Çayır — lush emerald meadow
            {
                ground = new Color(0.22f, 0.62f, 0.16f);
                bark = new Color(0.38f, 0.22f, 0.11f);
                foliage = new Color(0.14f, 0.56f, 0.15f);
                stone = new Color(0.58f, 0.60f, 0.56f);
            }
            else if (idx == 1) // Biyom 2 (Sonbahar Akçaağaç Ormanı) — warm forest earth, olive moss & crimson-gold maple foliage
            {
                ground = new Color(0.42f, 0.34f, 0.18f);
                bark = new Color(0.30f, 0.17f, 0.09f);
                foliage = new Color(0.96f, 0.42f, 0.08f);
                stone = new Color(0.68f, 0.54f, 0.38f);
            }
            else if (idx == 2) // Biyom 3 (Sakura Biyomu) — bright sunlit spring meadow green & harmonious sakura pink
            {
                ground = new Color(0.42f, 0.78f, 0.36f);
                bark = new Color(0.32f, 0.17f, 0.16f);
                foliage = new Color(1.00f, 0.72f, 0.85f);
                stone = new Color(0.66f, 0.68f, 0.74f);
            }
            else if (idx == 3) // Biyom 4 — Purple Sakura & Blue-Purple Mystic Slate
            {
                ground = new Color(0.26f, 0.24f, 0.56f);
                bark = new Color(0.28f, 0.16f, 0.24f);
                foliage = new Color(0.68f, 0.26f, 0.90f);
                stone = new Color(0.34f, 0.42f, 0.88f);
            }
            else if (idx == 4) // Granit Sırtı — crisp glacier blue-white
            {
                ground = new Color(0.76f, 0.88f, 0.98f);
                bark = new Color(0.22f, 0.22f, 0.30f);
                foliage = new Color(0.66f, 0.84f, 0.98f);
                stone = new Color(0.54f, 0.74f, 0.92f);
            }
            else if (idx == 5) // Karanlık Bataklık — deep mossy mud & emerald/turquoise glow
            {
                ground = new Color(0.19f, 0.27f, 0.17f);
                bark = new Color(0.20f, 0.15f, 0.11f);
                foliage = new Color(0.16f, 0.54f, 0.34f);
                stone = new Color(0.24f, 0.30f, 0.26f);
            }
            else if (idx == 6) // Şeker Diyarı — vivid magenta & berry
            {
                ground = new Color(0.96f, 0.24f, 0.62f);
                bark = new Color(0.94f, 0.90f, 0.96f);
                foliage = new Color(0.98f, 0.14f, 0.46f);
                stone = new Color(0.94f, 0.14f, 0.24f);
            }
            else if (idx == 7) // Kuru Bozkır — warm ochre-terracotta
            {
                ground = new Color(0.88f, 0.66f, 0.32f);
                bark = new Color(0.42f, 0.26f, 0.14f);
                foliage = new Color(0.96f, 0.44f, 0.06f);
                stone = new Color(0.92f, 0.38f, 0.08f);
            }
            else if (idx == 8) // Asit Vadisi — decayed brown-olive earth & rotted mossy-toxic forest
            {
                ground = new Color(0.26f, 0.24f, 0.17f);
                bark = new Color(0.24f, 0.20f, 0.12f);
                foliage = new Color(0.28f, 0.44f, 0.16f);
                stone = new Color(0.20f, 0.22f, 0.18f);
            }
            else if (idx == 9) // Lav & Kül Ovası — volcanic charcoal & molten orange
            {
                ground = new Color(0.14f, 0.07f, 0.06f);
                bark = new Color(0.12f, 0.10f, 0.12f);
                foliage = new Color(1.00f, 0.32f, 0.04f);
                stone = new Color(0.98f, 0.24f, 0.04f);
            }
            else if (idx == 10) // Ladin Ormanı — Nordic pine-needle moss & alpine granite
            {
                ground = new Color(0.22f, 0.44f, 0.24f);
                bark = new Color(0.34f, 0.20f, 0.11f);
                foliage = new Color(0.14f, 0.48f, 0.26f);
                stone = new Color(0.44f, 0.46f, 0.48f);
            }
            else if (idx == 11) // Mercan Resifi — sunlit tropical turquoise seabed & vibrant coral
            {
                ground = new Color(0.42f, 0.80f, 0.76f);
                bark = new Color(0.76f, 0.72f, 0.62f);
                foliage = new Color(0.96f, 0.36f, 0.40f);
                stone = new Color(0.78f, 0.75f, 0.66f);
            }
            else if (idx == 12) // Zümrüt Bambu Vadisi — deep emerald bamboo forest & gray mountain slate
            {
                ground = new Color(0.18f, 0.56f, 0.26f);
                bark = new Color(0.22f, 0.58f, 0.24f);
                foliage = new Color(0.14f, 0.62f, 0.26f);
                stone = new Color(0.46f, 0.48f, 0.50f);
            }
            else if (idx == 13) // Çark Vadisi — Antique Brass & Copper Steampunk Valley
            {
                ground = new Color(0.46f, 0.32f, 0.20f);
                bark = new Color(0.68f, 0.36f, 0.18f);
                foliage = new Color(0.92f, 0.72f, 0.22f);
                stone = new Color(0.32f, 0.38f, 0.36f);
            }

            // Snappy, mobile-friendly respawn durations scaling proportionally across all 50 biomes
            float treeRespawn = Mathf.Clamp(12f + idx * 1.2f, 12f, 75f);
            float stoneRespawn = Mathf.Clamp(18f + idx * 1.5f, 18f, 95f);

            return new BiomeSpec
            {
                Index = idx,
                BiomeName = BiomeNames[idx],
                WoodId = $"wood_{idx}",
                WoodName = WoodRoots[idx],
                StoneId = $"stone_{idx}",
                StoneName = StoneRoots[idx],
                GroundColor = ground,
                BarkColor = bark,
                FoliageColor = foliage,
                StoneColor = stone,
                RequiredToolLevel = idx + 1,
                NodeDurability = 3.5f + idx * 3.2f,
                TreeRespawnSeconds = treeRespawn,
                StoneRespawnSeconds = stoneRespawn
            };
        }

        public static string GetResourceDisplayName(string resourceId)
        {
            if (string.IsNullOrEmpty(resourceId)) return "";
            if (resourceId.StartsWith("wood_") && int.TryParse(resourceId.Substring(5), out int wIdx))
            {
                return GetBiome(wIdx).WoodName;
            }
            if (resourceId.StartsWith("stone_") && int.TryParse(resourceId.Substring(6), out int sIdx))
            {
                return GetBiome(sIdx).StoneName;
            }
            return resourceId;
        }
    }
}
