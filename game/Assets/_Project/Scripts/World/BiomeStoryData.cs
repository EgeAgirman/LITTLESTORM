using UnityEngine;

namespace LittleStorm.World
{
    public enum BiomeAnomalyType
    {
        None = 0,
        SporeMire = 1,
        SugarSurge = 2,
        ToxicCorrosion = 3,
        ThermalScorch = 4,
        CryoFrost = 5,
        ShadowDrain = 6,
        VoidTimeRift = 7
    }

    public enum MasterBuffType
    {
        MaxHealth = 0,
        MoveSpeed = 1,
        CombatDamage = 2,
        AnomalyResistance = 3,
        StormResistance = 4,
        HarvestPower = 5,
        DashCooldown = 6
    }

    public struct BiomeDifficultySpec
    {
        public int BiomeIndex;
        public float HazardDps;
        public float MoveSpeedMultiplier;
        public float StormDamageMultiplier;
        public int EnemyCountPerOuterParcel;
        public float EnemyHealth;
        public float EnemyDamage;
        public float EnemySpeed;
        public float GuardianHealth;
        public float GuardianDamage;
        public int CoreWoodCost;
        public int CoreStoneCost;
    }

    public struct StoryActSpec
    {
        public int ActNumber; // 1..5
        public string ActTitle;
        public string ActSummary;
        public Color AccentColor;
    }

    public struct MasterNpcSpec
    {
        public int MasterIndex; // 0..9
        public int RescueBiomeIndex; // 4, 9, 14, ..., 49
        public string Name;
        public string Title;
        public MasterBuffType BuffType;
        public float BuffValue;
        public string BuffLabel;
        public string RescueDialogue;
        public string HubDialogue;
        public Color RobeColor;
    }

    /// <summary>
    /// Central narrative, anomaly, Master NPC, and per-biome difficulty scaling catalog
    /// for the 50-biome "Shattered Biosphere Archive" storyline.
    /// </summary>
    public static class BiomeStoryData
    {
        public const int TotalActs = 5;
        public const int TotalMasters = 10;

        private static readonly StoryActSpec[] Acts =
        {
            new StoryActSpec
            {
                ActNumber = 1,
                ActTitle = "Bölüm I: Kırık Biyosfer",
                ActSummary = "Yıldız Arşivi parçalandı. İlk ekosistemler bozulmaya başlıyor; çekirdekleri onar ve fırtınayı geri it.",
                AccentColor = new Color(0.45f, 0.90f, 0.45f)
            },
            new StoryActSpec
            {
                ActNumber = 2,
                ActTitle = "Bölüm II: Element Çatlağı",
                ActSummary = "İklim regülatörleri çöktü. Buzullar, maden dağları ve fırtına bazaltları kontrolsüz enerji saçıyor.",
                AccentColor = new Color(0.42f, 0.80f, 1.00f)
            },
            new StoryActSpec
            {
                ActNumber = 3,
                ActTitle = "Bölüm III: Gölge Arşivi",
                ActSummary = "Bozulan veri akışları gölge muhafızlarına dönüştü. Eski koruyucular artık seni tehdit sanıyor.",
                AccentColor = new Color(0.86f, 0.44f, 0.96f)
            },
            new StoryActSpec
            {
                ActNumber = 4,
                ActTitle = "Bölüm IV: Kadim Yankılar",
                ActSummary = "Unutulmuş uygarlıkların anı odaları entropiye direniyor. Güneş, ay ve yıldırım kayıtları dengesiz.",
                AccentColor = new Color(1.00f, 0.78f, 0.34f)
            },
            new StoryActSpec
            {
                ActNumber = 5,
                ActTitle = "Bölüm V: Kozmik Çekirdek",
                ActSummary = "Zaman ve mekân eriyor. En dış sınırdaki Kozmik Çekirdek'i uyandırarak Büyük Fırtına'yı durdur.",
                AccentColor = new Color(1.00f, 0.38f, 0.48f)
            }
        };

        private static readonly MasterNpcSpec[] Masters =
        {
            new MasterNpcSpec
            {
                MasterIndex = 0, RescueBiomeIndex = 4,
                Name = "Ozan", Title = "Buzul Muhafızı",
                BuffType = MasterBuffType.AnomalyResistance, BuffValue = 0.14f, BuffLabel = "+%14 Soğuk & Anomali Direnci",
                RescueDialogue = "Buzul Sırtı'ndan beni kurtardın! Soğuk ve biyom anomalileri artık seni çok daha az etkiler.",
                HubDialogue = "Her onardığın çekirdek o biyomun zehrini şifaya çevirir.",
                RobeColor = new Color(0.42f, 0.86f, 1.00f)
            },
            new MasterNpcSpec
            {
                MasterIndex = 1, RescueBiomeIndex = 9,
                Name = "Külhan", Title = "Lav Demircisi",
                BuffType = MasterBuffType.CombatDamage, BuffValue = 14f, BuffLabel = "+14 Magma Savaş Hasarı",
                RescueDialogue = "Lav ovasının ateşini baltana işledim! Artık düşmanlara çok daha sert vuracaksın.",
                HubDialogue = "Ölürsen üstündeki tüm kaynaklar fırtınada kaybolur. Işık Kuleleri'ni kullan!",
                RobeColor = new Color(1.00f, 0.36f, 0.08f)
            },
            new MasterNpcSpec
            {
                MasterIndex = 2, RescueBiomeIndex = 14,
                Name = "Bora", Title = "Fırtına Gözcüsü",
                BuffType = MasterBuffType.StormResistance, BuffValue = 0.16f, BuffLabel = "+%16 Fırtına Kalkanı",
                RescueDialogue = "Bu fırtına Arşiv'in silinme dalgası! Sana güçlü bir fırtına direnç mührü verdim.",
                HubDialogue = "Biyom yükseldikçe fırtına daha sert vurur. Kule ışığından fazla uzaklaşma.",
                RobeColor = new Color(0.28f, 0.62f, 0.98f)
            },
            new MasterNpcSpec
            {
                MasterIndex = 3, RescueBiomeIndex = 19,
                Name = "Lina", Title = "Kristal Simyacısı",
                BuffType = MasterBuffType.HarvestPower, BuffValue = 0.20f, BuffLabel = "+%20 Kristal Hasat Hızı",
                RescueDialogue = "Ametist rezonansı artık seninle! Aletlerin tüm ağaç ve kayaları çok daha hızlı kıracak.",
                HubDialogue = "Bu adadaki Şeker Diyarı bile eski bir çocuğun kaydedilmiş anısıydı...",
                RobeColor = new Color(0.80f, 0.36f, 0.98f)
            },
            new MasterNpcSpec
            {
                MasterIndex = 4, RescueBiomeIndex = 24,
                Name = "Demir", Title = "Titanyum Kâşifi",
                BuffType = MasterBuffType.CombatDamage, BuffValue = 18f, BuffLabel = "+18 Titanyum Savaş Hasarı",
                RescueDialogue = "Titanyum zırh ve silah dengeni yükselttim! Muhafızlar artık karşında duramaz.",
                HubDialogue = "Her biyomun 8. parselindeki Muhafız'ı yenmeden çekirdeği tamir edemezsin.",
                RobeColor = new Color(0.68f, 0.76f, 0.86f)
            },
            new MasterNpcSpec
            {
                MasterIndex = 5, RescueBiomeIndex = 29,
                Name = "Sera", Title = "Gölge İzci",
                BuffType = MasterBuffType.MoveSpeed, BuffValue = 1.00f, BuffLabel = "+1.0 Gölge Hareket Hızı",
                RescueDialogue = "Gölge Vadisi'nin çevikliğini sana aktardım — rüzgâr gibi hızlı hareket edeceksin.",
                HubDialogue = "Hızlı koş, Dash ile muhafızların kırmızı alan saldırısından sıyrıl!",
                RobeColor = new Color(0.56f, 0.28f, 0.86f)
            },
            new MasterNpcSpec
            {
                MasterIndex = 6, RescueBiomeIndex = 34,
                Name = "Tufan", Title = "Yıldırım Mühendisi",
                BuffType = MasterBuffType.DashCooldown, BuffValue = 0.28f, BuffLabel = "-0.28s Yıldırım Dash",
                RescueDialogue = "Yıldırım Ovası'nın enerjisini botlarına bağladım! Çok daha sık atılacaksın.",
                HubDialogue = "Yıldız Gemisi'nin motorları hâlâ bu adanın altında atıyor.",
                RobeColor = new Color(1.00f, 0.86f, 0.18f)
            },
            new MasterNpcSpec
            {
                MasterIndex = 7, RescueBiomeIndex = 39,
                Name = "Ayla", Title = "Ay & Buz Bilgini",
                BuffType = MasterBuffType.AnomalyResistance, BuffValue = 0.16f, BuffLabel = "+%16 Ay & Anomali Koruması",
                RescueDialogue = "Buz Kristali'nin ay ışığı artık seni koruyor! Biyom tehlikeleri büyük ölçüde azaldı.",
                HubDialogue = "Kozmik sınıra yaklaşıyorsun. Son 10 biyomda gerçeklik tamamen incelir.",
                RobeColor = new Color(0.72f, 0.94f, 1.00f)
            },
            new MasterNpcSpec
            {
                MasterIndex = 8, RescueBiomeIndex = 44,
                Name = "Atlas", Title = "Yıldız Haritacısı",
                BuffType = MasterBuffType.HarvestPower, BuffValue = 0.22f, BuffLabel = "+%22 Yıldız Hasat Gücü",
                RescueDialogue = "Göktaşı Krateri'nin çekim gücünü aletlerine bağladım! Kaynakları anında toplayacaksın.",
                HubDialogue = "Geriye sadece son 5 biyom kaldı. Kozmik Çekirdek seni bekliyor.",
                RobeColor = new Color(1.00f, 0.48f, 0.62f)
            },
            new MasterNpcSpec
            {
                MasterIndex = 9, RescueBiomeIndex = 49,
                Name = "Kronos", Title = "Kozmik Zaman Mimarı",
                BuffType = MasterBuffType.CombatDamage, BuffValue = 30f, BuffLabel = "+30 Kozmik Savaş Gücü",
                RescueDialogue = "Başardın! Kozmik Çekirdek yeniden uyandı. Yıldız Arşivi artık sonsuza dek güvende!",
                HubDialogue = "Tüm dünyaların anıları senin sayende fırtınadan kurtuldu, Kaşif.",
                RobeColor = new Color(1.00f, 0.90f, 0.36f)
            }
        };

        private static readonly string[] ArchiveLogs =
        {
            "Kayıt #01: İlk biyosfer odası uyandı. Yeşil Çayır, eski Dünya'nın son kusursuz kopyası.",
            "Kayıt #02: Meşe Korusu'nun kökleri altında metalik kablolar tespit edildi. Bu ada yapay.",
            "Kayıt #03: Kireç Yaylası'nda çiçekler tersine açıyor; iklim kodu hafifçe kaymış.",
            "Kayıt #04: Kızıl Çam Ormanı mavi ışık yayıyor. Yakındaki soğutma kulesi sızdırıyor olmalı.",
            "Kayıt #05: Granit Sırtı donmuş. Kök Bakıcısı Ozan'ın sinyali ilk kez burada yakalandı.",
            "Kayıt #06: Karanlık Bataklık'ta sporlar hafıza verilerini yutuyor; uzun kalmak tehlikeli.",
            "Kayıt #07: Şeker Diyarı bir hata değil—gemideki çocukların düşlerinden üretilmiş bir anı odası.",
            "Kayıt #08: Kuru Bozkır, kuraklık simülasyonunun açık unutulmasıyla kavrulmuş.",
            "Kayıt #09: Asit Vadisi'nin yeşil buharı zırhları eritiyor; kimyasal filtreler çökmüş.",
            "Kayıt #10: Lav & Kül Ovası, biyosferin ısı çekirdeğine fazla yaklaşmış. İlk Katman tamamlandı!",
            "Kayıt #11: Ladin Ormanı'nda rüzgâr eski bir ninni gibi uğulduyor; kayıtlar hâlâ canlı.",
            "Kayıt #12: Zümrüt Bataklığı'nın mineralleri enerji kulelerini beslemek için depolanmış.",
            "Kayıt #13: Altın Savan'da güneş hiç batmıyor; ışık kubbesi öğlen saatinde takılı kalmış.",
            "Kayıt #14: Gümüş Dağları, gemi gövdesinin onarım madenlerini saklayan dev depo.",
            "Kayıt #15: Fırtına Bazaltı'nda entropi dalgaları ilk kez yoğunlaştı. Fırtına Gözcüsü kurtarıldı.",
            "Kayıt #16: Obsidyen Geçidi, karanlık sektörü mühürlemek için inşa edilmiş güvenlik duvarı.",
            "Kayıt #17: Buzul Kıyısı'nda soğutucu gaz sızıntısı tüm okyanusu dondurmaya çalışıyor.",
            "Kayıt #18: Kuzey Tundra'da eski kaşiflerin terk edilmiş kamp izleri bulundu.",
            "Kayıt #19: Kristal Mağarası, Arşiv'in yedek hafıza kristallerini doğal kaya gibi büyütmüş.",
            "Kayıt #20: Ametist Çölü'nün mor kumları fısıltı gibi eski ses kayıtları çalıyor.",
            "Kayıt #21: Kızıl Kanyon, Mars kolonisinden kopyalanmış son jeolojik anı.",
            "Kayıt #22: Sülfür Krateri'nin zehirli dumanı güvenlik protokollerini bozmuş.",
            "Kayıt #23: Safir Gölü'nün dibinde batık bir gözlem kulesi parlıyor.",
            "Kayıt #24: Karanlık Orman'da ışık kuleleri olmadan yön bulmak neredeyse imkânsız.",
            "Kayıt #25: Titanyum Platosu, Arşiv'in zırhlı omurgası. Muhafızlar burada çok daha acımasız.",
            "Kayıt #26: Yakut Zirvesi'nin kızıl kristalleri fırtına enerjisini emip patlatıyor.",
            "Kayıt #27: Kobalt Koyu'nun mavi taşları eski otomasyon motorlarının yakıtıydı.",
            "Kayıt #28: Mistik Mantarlık, biyolojik ağ ile dijital Arşiv'in birleştiği garip bölge.",
            "Kayıt #29: Lav Kıyısı'nda okyanus suyu kaynıyor; termal denge kritik seviyede.",
            "Kayıt #30: Gölge Vadisi'nde entropi kendi bilincini oluşturmaya başladı.",
            "Kayıt #31: Platin Bozkırı, kadim mühendislerin ilk test alanlarından biri.",
            "Kayıt #32: Kuvars Tepesi, tüm takımadaya sinyal yayan rezonans antenini saklıyor.",
            "Kayıt #33: Bambu Adası, doğu kubbesinin huzurlu bahçesinden geriye kalan parça.",
            "Kayıt #34: Mercan Kayalığı eskiden su altındaydı; çekirdek patlamasıyla yüzeye fırladı.",
            "Kayıt #35: Yıldırım Ovası, Arşiv'in jeneratör odası. Her şimşek sistemi yeniden başlatmaya çalışıyor.",
            "Kayıt #36: Rüzgâr Sarpı'nda atmosfer türbinleri hâlâ ters yönde dönüyor.",
            "Kayıt #37: Ay Taşı Platosu, düşük yerçekimli yörünge istasyonunun anısı.",
            "Kayıt #38: Güneş Çölü, yakındaki yıldızın son parlamasını sonsuz döngüye hapsetmiş.",
            "Kayıt #39: Zehirli Koru, karantina altına alınmış mutasyonlu bitki bölgesi.",
            "Kayıt #40: Buz Kristali, Arşiv'in en derin dondurucu kasası. Son 10 biyoma geçit açıldı.",
            "Kayıt #41: Karanlık Bazalt'ta yerçekimi dalgalanıyor; Kozmik Sınır'a adım attın.",
            "Kayıt #42: Eter Yaylası'nda madde ile enerji arasındaki çizgi tamamen bulanıklaşmış.",
            "Kayıt #43: Kızıl Nebula, geminin geçtiği son yıldız bulutsusunun birebir haritası.",
            "Kayıt #44: Yıldız Taşı'nın her parçası minik bir güneş sıcaklığı taşıyor.",
            "Kayıt #45: Göktaşı Krateri: Büyük Fırtına'yı başlatan çarpışmanın tam merkezi burasıydı!",
            "Kayıt #46: Kuantum Kıyısı'nda aynı ağaç hem kesilmiş hem ayakta görünüyor.",
            "Kayıt #47: Zaman Vadisi'nde fırtına bazen geriye doğru akıyor; dikkatini kaybetme.",
            "Kayıt #48: Hiper Kristal, Kozmik Çekirdek'i besleyen son enerji köprüsü.",
            "Kayıt #49: Hiçlik Sınırı: Buradan ötesi saf entropi. Sadece en güçlü kaşif dayanabilir.",
            "Kayıt #50: KOZMİK ÇEKİRDEK ONARILDI! Büyük Fırtına dindi, Yıldız Arşivi sonsuza dek kurtuldu!"
        };

        public static StoryActSpec GetActForBiome(int biomeIndex)
        {
            int actIdx = Mathf.Clamp(biomeIndex / 10, 0, Acts.Length - 1);
            return Acts[actIdx];
        }

        public static string GetArchiveLog(int biomeIndex)
        {
            int idx = Mathf.Clamp(biomeIndex, 0, ArchiveLogs.Length - 1);
            return ArchiveLogs[idx];
        }

        public static bool TryGetMasterForBiome(int biomeIndex, out MasterNpcSpec master)
        {
            for (int i = 0; i < Masters.Length; i++)
            {
                if (Masters[i].RescueBiomeIndex == biomeIndex)
                {
                    master = Masters[i];
                    return true;
                }
            }
            master = default;
            return false;
        }

        public static MasterNpcSpec GetMaster(int masterIndex)
        {
            return Masters[Mathf.Clamp(masterIndex, 0, Masters.Length - 1)];
        }

        public static BiomeAnomalyType GetAnomalyForBiome(int biomeIndex)
        {
            if (biomeIndex <= 0) return BiomeAnomalyType.None;
            if (biomeIndex == 6) return BiomeAnomalyType.SugarSurge; // Şeker Diyarı
            if (biomeIndex >= 41) return BiomeAnomalyType.VoidTimeRift;

            string name = BiomeCatalog.GetBiome(biomeIndex).BiomeName ?? string.Empty;
            if (name.Contains("Asit") || name.Contains("Zehir") || name.Contains("Sülfür"))
                return BiomeAnomalyType.ToxicCorrosion;
            if (name.Contains("Lav") || name.Contains("Güneş") || name.Contains("Kuru") || name.Contains("Kızıl Kanyon") || name.Contains("Yakut"))
                return BiomeAnomalyType.ThermalScorch;
            if (name.Contains("Buz") || name.Contains("Tundra") || name.Contains("Granit") || name.Contains("Safir"))
                return BiomeAnomalyType.CryoFrost;
            if (name.Contains("Bataklık") || name.Contains("Mantar") || name.Contains("Mercan") || name.Contains("Bambu"))
                return BiomeAnomalyType.SporeMire;
            if (name.Contains("Karanlık") || name.Contains("Gölge") || name.Contains("Obsidyen") || name.Contains("Fırtına") || name.Contains("Yıldırım"))
                return BiomeAnomalyType.ShadowDrain;
            if (name.Contains("Kristal") || name.Contains("Ametist") || name.Contains("Kuvars") || name.Contains("Altın") || name.Contains("Şeker"))
                return BiomeAnomalyType.SugarSurge;

            // Fallback rotation by biome index so every biome > 0 has a distinct feel
            return (biomeIndex % 6) switch
            {
                1 => BiomeAnomalyType.SporeMire,
                2 => BiomeAnomalyType.CryoFrost,
                3 => BiomeAnomalyType.ToxicCorrosion,
                4 => BiomeAnomalyType.ThermalScorch,
                5 => BiomeAnomalyType.ShadowDrain,
                _ => BiomeAnomalyType.SugarSurge
            };
        }

        public static string GetAnomalyDisplayName(BiomeAnomalyType anomaly)
        {
            return anomaly switch
            {
                BiomeAnomalyType.None => "Güvenli Bölge",
                BiomeAnomalyType.SporeMire => "Spor Sisi (Yavaşlatır + Hasar)",
                BiomeAnomalyType.SugarSurge => "Aşırı Enerji (Hızlı + Yıpratıcı)",
                BiomeAnomalyType.ToxicCorrosion => "Asit Aşınması (Yüksek Hasar)",
                BiomeAnomalyType.ThermalScorch => "Termal Kavurma (Yakıcı Hasar)",
                BiomeAnomalyType.CryoFrost => "Kriyo Ayaz (Dondurur + Hasar)",
                BiomeAnomalyType.ShadowDrain => "Gölge Emilimi (Sert Fırtına)",
                BiomeAnomalyType.VoidTimeRift => "Hiçlik Çatlağı (Ağır Hasar)",
                _ => "Bilinmeyen Anomali"
            };
        }

        /// <summary>
        /// Strictly escalating difficulty curve across all 50 biomes (balanced ramp).
        /// </summary>
        public static BiomeDifficultySpec GetDifficulty(int biomeIndex)
        {
            int idx = Mathf.Clamp(biomeIndex, 0, BiomeCatalog.TotalBiomes - 1);
            BiomeAnomalyType anomaly = GetAnomalyForBiome(idx);

            // Gentle escalating anomaly pressure (balanced for 100 MaxHealth so exploring before repairing core feels fair)
            float baseDps = idx == 0 ? 0f : Mathf.Min(2.2f, 0.30f + idx * 0.042f);
            float anomalyDpsMult = anomaly switch
            {
                BiomeAnomalyType.ToxicCorrosion => 1.18f,
                BiomeAnomalyType.ThermalScorch => 1.15f,
                BiomeAnomalyType.VoidTimeRift => 1.25f,
                BiomeAnomalyType.SugarSurge => 0.92f,
                _ => 1.0f
            };

            float speedMult = anomaly switch
            {
                BiomeAnomalyType.CryoFrost => Mathf.Max(0.62f, 0.86f - idx * 0.004f),
                BiomeAnomalyType.SporeMire => Mathf.Max(0.66f, 0.88f - idx * 0.003f),
                BiomeAnomalyType.SugarSurge => 1.18f,
                BiomeAnomalyType.ShadowDrain => 0.90f,
                BiomeAnomalyType.VoidTimeRift => 0.84f,
                _ => 1.0f
            };

            int enemiesPerOuter = idx == 0 ? 0 : (idx < 8 ? 1 : (idx < 25 ? 2 : 3));

            // Balanced proportional scaling across all 50 biomes:
            // Normal enemy = ~3-4 hits to kill, ~8 hits to defeat player; Guardian = ~6-7 hits to kill, ~6 hits to defeat player.
            float enemyHp = 50f + idx * 28f;
            float enemyDmg = 12f + idx * 3.2f;
            float enemySpd = 3.5f + Mathf.Min(idx * 0.06f, 2.5f);

            return new BiomeDifficultySpec
            {
                BiomeIndex = idx,
                HazardDps = baseDps * anomalyDpsMult,
                MoveSpeedMultiplier = speedMult,
                StormDamageMultiplier = 1f + idx * 0.05f,
                EnemyCountPerOuterParcel = enemiesPerOuter,
                EnemyHealth = enemyHp,
                EnemyDamage = enemyDmg,
                EnemySpeed = enemySpd,
                GuardianHealth = enemyHp * 2.0f,
                GuardianDamage = enemyDmg * 1.35f,
                CoreWoodCost = 24 + idx * 12,
                CoreStoneCost = 20 + idx * 10
            };
        }
    }
}
