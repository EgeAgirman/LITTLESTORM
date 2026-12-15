using UnityEngine;

namespace LittleStorm.Core
{
    /// <summary>
    /// Zero-dependency procedural SFX manager synthesizing warm, tactile sounds
    /// for wood chopping, stone mining, island unlocking, tool upgrades, and resource feeding.
    /// Automatically initializes itself on first sound call.
    /// </summary>
    public class GameAudioManager : MonoBehaviour
    {
        private const int SampleRate = 44100;
        private const string PrefSfxEnabled = "LS_SfxEnabled";
        private const string PrefSfxVolume = "LS_SfxVolume";
        private const string PrefMusicEnabled = "LS_MusicEnabled";
        private const string PrefMusicVolume = "LS_MusicVolume";

        private static GameAudioManager instance;

        public static bool SfxEnabled { get; private set; } = true;
        public static float SfxVolume { get; private set; } = 0.85f;
        public static bool MusicEnabled { get; private set; } = true;
        public static float MusicVolume { get; private set; } = 0.65f;

        private AudioSource sfxSource;
        private AudioSource musicSource;
        private AudioClip ambientMusicClip;
        private AudioClip woodChopClip;
        private AudioClip stoneMineClip;
        private AudioClip islandUnlockClip;
        private AudioClip toolUpgradeClip;
        private AudioClip resourceTickClip;
        private AudioClip combatHitClip;
        private AudioClip enemyDefeatClip;
        private AudioClip playerHurtClip;
        private float lastTickTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            instance = null;
            LoadPrefs();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoStartAudio()
        {
            EnsureInstance();
        }

        private static void LoadPrefs()
        {
            SfxEnabled = PlayerPrefs.GetInt(PrefSfxEnabled, 1) == 1;
            SfxVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefSfxVolume, 0.85f));
            MusicEnabled = PlayerPrefs.GetInt(PrefMusicEnabled, 1) == 1;
            MusicVolume = Mathf.Clamp01(PlayerPrefs.GetFloat(PrefMusicVolume, 0.65f));
        }

        public static void SetSfxEnabled(bool enabled)
        {
            SfxEnabled = enabled;
            PlayerPrefs.SetInt(PrefSfxEnabled, enabled ? 1 : 0);
            PlayerPrefs.Save();
            ApplyVolumes();
        }

        public static void SetSfxVolume(float volume)
        {
            SfxVolume = Mathf.Clamp01(volume);
            PlayerPrefs.SetFloat(PrefSfxVolume, SfxVolume);
            PlayerPrefs.Save();
            ApplyVolumes();
        }

        public static void SetMusicEnabled(bool enabled)
        {
            MusicEnabled = enabled;
            PlayerPrefs.SetInt(PrefMusicEnabled, enabled ? 1 : 0);
            PlayerPrefs.Save();
            ApplyVolumes();
        }

        public static void SetMusicVolume(float volume)
        {
            MusicVolume = Mathf.Clamp01(volume);
            PlayerPrefs.SetFloat(PrefMusicVolume, MusicVolume);
            PlayerPrefs.Save();
            ApplyVolumes();
        }

        private static void ApplyVolumes()
        {
            if (instance == null) return;
            if (instance.sfxSource != null)
                instance.sfxSource.volume = SfxEnabled ? SfxVolume : 0f;
            if (instance.musicSource != null)
                instance.musicSource.volume = MusicEnabled ? MusicVolume * 0.22f : 0f;
        }

        private static GameAudioManager EnsureInstance()
        {
            if (instance != null) return instance;

            LoadPrefs();
            var go = new GameObject("_GameAudioManager");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<GameAudioManager>();
            instance.Initialize();
            return instance;
        }

        private void Initialize()
        {
            sfxSource = gameObject.AddComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.spatialBlend = 0f;

            musicSource = gameObject.AddComponent<AudioSource>();
            musicSource.playOnAwake = false;
            musicSource.loop = true;
            musicSource.spatialBlend = 0f;
            ambientMusicClip = BuildAmbientMusicClip();
            musicSource.clip = ambientMusicClip;
            ApplyVolumes();
            musicSource.Play();

            woodChopClip = BuildWoodChopClip();
            stoneMineClip = BuildStoneMineClip();
            islandUnlockClip = BuildIslandUnlockClip();
            toolUpgradeClip = BuildToolUpgradeClip();
            resourceTickClip = BuildResourceTickClip();
            combatHitClip = BuildCombatHitClip();
            enemyDefeatClip = BuildEnemyDefeatClip();
            playerHurtClip = BuildPlayerHurtClip();
        }

        private static AudioClip BuildAmbientMusicClip()
        {
            float duration = 8.0f;
            int count = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[count];
            float[] freqs = { 130.81f, 196.00f, 246.94f, 329.63f }; // Warm Cmaj7 ambient pad
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float env = 0.72f + 0.28f * Mathf.Sin(2f * Mathf.PI * t / duration);
                float sample = 0f;
                for (int f = 0; f < freqs.Length; f++)
                {
                    sample += Mathf.Sin(2f * Mathf.PI * freqs[f] * t) * (0.28f / (f + 1));
                }
                data[i] = sample * env * 0.55f;
            }
            var clip = AudioClip.Create("AmbientIslandPad", count, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public static void PlayWoodChop()
        {
            var mgr = EnsureInstance();
            mgr.PlayOneShotPitched(mgr.woodChopClip, 0.72f, 0.92f, 1.08f);
        }

        public static void PlayStoneMine()
        {
            var mgr = EnsureInstance();
            mgr.PlayOneShotPitched(mgr.stoneMineClip, 0.68f, 0.93f, 1.09f);
        }

        public static void PlayIslandUnlock()
        {
            var mgr = EnsureInstance();
            mgr.sfxSource.pitch = 1f;
            mgr.sfxSource.PlayOneShot(mgr.islandUnlockClip, 0.85f);
        }

        public static void PlayToolUpgrade()
        {
            var mgr = EnsureInstance();
            mgr.sfxSource.pitch = 1f;
            mgr.sfxSource.PlayOneShot(mgr.toolUpgradeClip, 0.82f);
        }

        public static void PlayResourceTick()
        {
            var mgr = EnsureInstance();
            if (Time.unscaledTime - mgr.lastTickTime < 0.055f) return;
            mgr.lastTickTime = Time.unscaledTime;
            mgr.PlayOneShotPitched(mgr.resourceTickClip, 0.24f, 0.95f, 1.18f);
        }

        public static void PlayCombatHit()
        {
            var mgr = EnsureInstance();
            mgr.PlayOneShotPitched(mgr.combatHitClip, 0.78f, 0.90f, 1.14f);
        }

        public static void PlayEnemyDefeat()
        {
            var mgr = EnsureInstance();
            mgr.PlayOneShotPitched(mgr.enemyDefeatClip, 0.80f, 0.95f, 1.08f);
        }

        public static void PlayPlayerHurt()
        {
            var mgr = EnsureInstance();
            mgr.PlayOneShotPitched(mgr.playerHurtClip, 0.76f, 0.92f, 1.05f);
        }

        private void PlayOneShotPitched(AudioClip clip, float volume, float minPitch, float maxPitch)
        {
            if (clip == null || sfxSource == null) return;
            sfxSource.pitch = Random.Range(minPitch, maxPitch);
            sfxSource.PlayOneShot(clip, volume);
        }

        private static AudioClip BuildWoodChopClip()
        {
            float duration = 0.19f;
            int count = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[count];
            var rng = new System.Random(101);
            float lp1 = 0f;
            float lp2 = 0f;
            float phaseBody = 0f;

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float attack = Mathf.Clamp01(t / 0.0025f);

                // Warm hollow oak trunk thump (215 Hz -> 88 Hz) with phase-continuous sweep
                float bodyFreq = 88f + 127f * Mathf.Exp(-t * 32f);
                phaseBody += 2f * Mathf.PI * bodyFreq / SampleRate;
                float body = Mathf.Sin(phaseBody) * Mathf.Exp(-t * 24f);

                // Natural woody formants (crisp wooden "tock")
                float woodFormant = (Mathf.Sin(2f * Mathf.PI * 325f * t) * 0.42f +
                                     Mathf.Sin(2f * Mathf.PI * 520f * t) * 0.24f +
                                     Mathf.Sin(2f * Mathf.PI * 810f * t) * 0.10f) * Mathf.Exp(-t * 38f);

                // Band-passed wood-fiber split snap (warm, never harsh)
                float rawNoise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp1 = Mathf.Lerp(lp1, rawNoise, 0.28f);
                lp2 = Mathf.Lerp(lp2, lp1, 0.08f);
                float bpNoise = lp1 - lp2;
                float chopSnap = bpNoise * Mathf.Exp(-t * 58f) * 0.85f;

                float mixed = (body * 0.88f + woodFormant * 0.72f + chopSnap) * attack;
                data[i] = (float)System.Math.Tanh(mixed * 1.15f) * 0.88f;
            }

            return CreateClip("SFX_WoodChop", data);
        }

        private static AudioClip BuildStoneMineClip()
        {
            float duration = 0.22f;
            int count = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[count];
            var rng = new System.Random(202);
            float lp1 = 0f;
            float lp2 = 0f;
            float phaseThud = 0f;

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float attack = Mathf.Clamp01(t / 0.002f);

                // Heavy, deep, solid rock impact ("tok" low-end punch: 138 Hz -> 50 Hz)
                float thudFreq = 50f + 88f * Mathf.Exp(-t * 34f);
                phaseThud += 2f * Mathf.PI * thudFreq / SampleRate;
                float heavyThud = Mathf.Sin(phaseThud) * Mathf.Exp(-t * 19f);

                // Dense granite mid-low knock
                float stoneBody = (Mathf.Sin(2f * Mathf.PI * 245f * t) * 0.46f +
                                   Mathf.Sin(2f * Mathf.PI * 395f * t) * 0.22f) * Mathf.Exp(-t * 32f);

                // Subtle, short pickaxe-tip tap (no shrill high ringing)
                float mutedTap = Mathf.Sin(2f * Mathf.PI * 910f * t) * Mathf.Exp(-t * 68f) * 0.18f;

                // Low-mid gravelly rock crunch
                float rawNoise = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp1 = Mathf.Lerp(lp1, rawNoise, 0.22f);
                lp2 = Mathf.Lerp(lp2, lp1, 0.05f);
                float rockCrunch = (lp1 - lp2) * Mathf.Exp(-t * 36f) * 0.75f;

                float mixed = (heavyThud * 1.05f + stoneBody * 0.72f + mutedTap + rockCrunch) * attack;
                data[i] = (float)System.Math.Tanh(mixed * 1.25f) * 0.90f;
            }

            return CreateClip("SFX_StoneMine", data);
        }

        private static AudioClip BuildIslandUnlockClip()
        {
            float duration = 0.95f;
            int count = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[count];

            // Warm rising major-9th chime arpeggio (C5, E5, G5, B5, C6)
            float[] freqs = { 523.25f, 659.25f, 783.99f, 987.77f, 1046.50f };
            float[] starts = { 0.00f, 0.07f, 0.14f, 0.22f, 0.30f };

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float sample = 0f;

                // Soft deep island-rise swell underneath
                float swellEnv = Mathf.Sin(Mathf.Clamp01(t / 0.45f) * Mathf.PI) * 0.28f;
                float swellFreq = Mathf.Lerp(92f, 130.81f, Mathf.Clamp01(t / 0.5f));
                sample += Mathf.Sin(2f * Mathf.PI * swellFreq * t) * swellEnv;

                for (int n = 0; n < freqs.Length; n++)
                {
                    float nt = t - starts[n];
                    if (nt < 0f) continue;

                    float attack = Mathf.Clamp01(nt / 0.012f);
                    float decay = Mathf.Exp(-nt * 4.2f);
                    float env = attack * decay;

                    float tone = Mathf.Sin(2f * Mathf.PI * freqs[n] * nt) * 0.72f +
                                 Mathf.Sin(2f * Mathf.PI * freqs[n] * 2f * nt) * 0.20f +
                                 Mathf.Sin(2f * Mathf.PI * freqs[n] * 3f * nt) * 0.08f;
                    sample += tone * env * 0.34f;
                }

                data[i] = Mathf.Clamp(sample, -1f, 1f);
            }

            return CreateClip("SFX_IslandUnlock", data);
        }

        private static AudioClip BuildToolUpgradeClip()
        {
            float duration = 0.72f;
            int count = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[count];

            // Rising forge power-up notes (G5 -> B5 -> D6)
            float[] freqs = { 783.99f, 987.77f, 1174.66f };
            float[] starts = { 0.09f, 0.17f, 0.26f };

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float sample = 0f;

                // Bright blacksmith anvil strike at t = 0
                float anvil = (Mathf.Sin(2f * Mathf.PI * 980f * t) * 0.45f +
                               Mathf.Sin(2f * Mathf.PI * 1610f * t) * 0.32f +
                               Mathf.Sin(2f * Mathf.PI * 2590f * t) * 0.20f) * Mathf.Exp(-t * 14f);
                sample += anvil * 0.55f;

                // Shimmering upgrade chime
                for (int n = 0; n < freqs.Length; n++)
                {
                    float nt = t - starts[n];
                    if (nt < 0f) continue;

                    float attack = Mathf.Clamp01(nt / 0.01f);
                    float decay = Mathf.Exp(-nt * 5.8f);
                    float tone = Mathf.Sin(2f * Mathf.PI * freqs[n] * nt) * 0.75f +
                                 Mathf.Sin(2f * Mathf.PI * freqs[n] * 2f * nt) * 0.25f;
                    sample += tone * attack * decay * 0.40f;
                }

                data[i] = Mathf.Clamp(sample, -1f, 1f);
            }

            return CreateClip("SFX_ToolUpgrade", data);
        }

        private static AudioClip BuildResourceTickClip()
        {
            float duration = 0.055f;
            int count = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[count];

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float freq = Mathf.Lerp(480f, 760f, t / duration);
                float env = Mathf.Clamp01(t / 0.005f) * Mathf.Exp(-t * 48f);
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * 0.8f;
            }

            return CreateClip("SFX_ResourceTick", data);
        }

        private static AudioClip BuildCombatHitClip()
        {
            float duration = 0.16f;
            int count = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[count];
            var rng = new System.Random(505);
            float phase = 0f;
            float lp = 0f;

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float env = Mathf.Clamp01(t / 0.003f) * Mathf.Exp(-t * 28f);
                float freq = 95f + 160f * Mathf.Exp(-t * 36f);
                phase += 2f * Mathf.PI * freq / SampleRate;
                float punch = Mathf.Sin(phase) * env;

                float raw = (float)(rng.NextDouble() * 2.0 - 1.0);
                lp = Mathf.Lerp(lp, raw, 0.35f);
                float slap = lp * Mathf.Exp(-t * 52f) * 0.65f;

                data[i] = (float)System.Math.Tanh((punch * 0.9f + slap) * 1.2f) * 0.85f;
            }
            return CreateClip("SFX_CombatHit", data);
        }

        private static AudioClip BuildEnemyDefeatClip()
        {
            float duration = 0.34f;
            int count = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[count];
            float[] notes = { 392.0f, 523.25f, 659.25f };

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float s = 0f;
                for (int n = 0; n < notes.Length; n++)
                {
                    float start = n * 0.06f;
                    if (t < start) continue;
                    float nt = t - start;
                    float env = Mathf.Clamp01(nt / 0.008f) * Mathf.Exp(-nt * 12f);
                    s += Mathf.Sin(2f * Mathf.PI * notes[n] * nt) * env * 0.42f;
                }
                data[i] = (float)System.Math.Tanh(s * 1.1f) * 0.82f;
            }
            return CreateClip("SFX_EnemyDefeat", data);
        }

        private static AudioClip BuildPlayerHurtClip()
        {
            float duration = 0.22f;
            int count = Mathf.CeilToInt(SampleRate * duration);
            float[] data = new float[count];
            float phase = 0f;

            for (int i = 0; i < count; i++)
            {
                float t = i / (float)SampleRate;
                float freq = Mathf.Lerp(175f, 72f, t / duration);
                phase += 2f * Mathf.PI * freq / SampleRate;
                float env = Mathf.Clamp01(t / 0.004f) * Mathf.Exp(-t * 16f);
                float sample = (Mathf.Sin(phase) * 0.72f + Mathf.Sin(phase * 2.02f) * 0.28f) * env;
                data[i] = (float)System.Math.Tanh(sample * 1.25f) * 0.82f;
            }
            return CreateClip("SFX_PlayerHurt", data);
        }

        private static AudioClip CreateClip(string name, float[] samples)
        {
            var clip = AudioClip.Create(name, samples.Length, 1, SampleRate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
