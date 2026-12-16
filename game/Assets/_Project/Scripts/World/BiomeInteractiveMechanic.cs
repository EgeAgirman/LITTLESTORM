using System.Collections;
using System.Collections.Generic;
using LittleStorm.Combat;
using LittleStorm.Core;
using LittleStorm.Player;
using UnityEngine;

namespace LittleStorm.World
{
    public enum BiomeMechanicType
    {
        BouncePad = 0,
        SpeedPad = 1,
        WarpCrystal = 2,
        Geyser = 3
    }

    /// <summary>
    /// Interactive biome-specific world mechanics:
    /// - BouncePad: springy giant mushroom that launches the player in a smooth parabolic leap
    /// - SpeedPad: frost/wind/gear pad granting a 4s turbo speed boost
    /// - WarpCrystal: paired crystal teleporters linking two distant parcels within the same biome
    /// - Geyser: rhythmic erupting lava/acid/heat vent that heavily damages enemies (tactical hazard)
    /// </summary>
    public class BiomeInteractiveMechanic : MonoBehaviour
    {
        private static readonly Dictionary<int, List<BiomeInteractiveMechanic>> WarpPairsByBiome = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => WarpPairsByBiome.Clear();

        private BiomeMechanicType mechanicType;
        private int biomeIndex;
        private float triggerRadius = 1.65f;
        private Transform animatedPart;
        private Vector3 animBaseScale = Vector3.one;
        private Vector3 animBasePos;
        private Material glowMat;
        private Color baseColor = Color.cyan;
        private GameObject geyserPlume;

        private Transform playerTr;
        private PlayerController playerCtrl;
        private PlayerHealth playerHealth;
        private float cooldownTimer;
        private float geyserTimer;
        private bool isGeyserErupting;
        private float geyserDamageTick;
        private float squashTimer;

        private static float globalWarpCooldownUntil;
        private static float speedBoostUntil;
        private static PlayerController speedBoostedPlayer;

        public void Configure(
            BiomeMechanicType type,
            int biomeIdx,
            Transform visualPart,
            Material accentMat,
            Color accentColor,
            GameObject plumeObj = null)
        {
            mechanicType = type;
            biomeIndex = biomeIdx;
            animatedPart = visualPart;
            if (animatedPart != null)
            {
                animBaseScale = animatedPart.localScale;
                animBasePos = animatedPart.localPosition;
            }
            glowMat = accentMat;
            baseColor = accentColor;
            geyserPlume = plumeObj;
            if (geyserPlume != null) geyserPlume.SetActive(false);

            geyserTimer = Random.Range(0f, 3.2f);

            if (mechanicType == BiomeMechanicType.WarpCrystal)
            {
                if (!WarpPairsByBiome.TryGetValue(biomeIndex, out var list))
                {
                    list = new List<BiomeInteractiveMechanic>();
                    WarpPairsByBiome[biomeIndex] = list;
                }
                if (!list.Contains(this)) list.Add(this);
            }
        }

        private void OnDestroy()
        {
            if (mechanicType == BiomeMechanicType.WarpCrystal && WarpPairsByBiome.TryGetValue(biomeIndex, out var list))
            {
                list.Remove(this);
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (cooldownTimer > 0f) cooldownTimer -= dt;

            // Reset shared speed boost when timer expires
            if (speedBoostedPlayer != null && Time.time >= speedBoostUntil)
            {
                speedBoostedPlayer.SetExternalSpeedMultiplier(1f);
                speedBoostedPlayer = null;
            }

            if (playerTr == null)
            {
                playerCtrl = FindAnyObjectByType<PlayerController>();
                if (playerCtrl != null)
                {
                    playerTr = playerCtrl.transform;
                    playerHealth = playerCtrl.GetComponent<PlayerHealth>();
                }
                if (playerTr == null) return;
            }

            // Distance sleep for far biomes
            Vector3 toPlayer = playerTr.position - transform.position;
            toPlayer.y = 0f;
            float sqrDist = toPlayer.sqrMagnitude;
            if (sqrDist > 36f * 36f) return;

            UpdateVisualAnimation(dt);

            if (mechanicType == BiomeMechanicType.Geyser)
            {
                UpdateGeyserCycle(dt, sqrDist);
                return;
            }

            if (cooldownTimer <= 0f && sqrDist <= triggerRadius * triggerRadius)
            {
                switch (mechanicType)
                {
                    case BiomeMechanicType.BouncePad:
                        TriggerBounce();
                        break;
                    case BiomeMechanicType.SpeedPad:
                        TriggerSpeedBoost();
                        break;
                    case BiomeMechanicType.WarpCrystal:
                        TriggerWarp();
                        break;
                }
            }
        }

        private void UpdateVisualAnimation(float dt)
        {
            if (animatedPart == null) return;

            if (mechanicType == BiomeMechanicType.BouncePad)
            {
                if (squashTimer > 0f)
                {
                    squashTimer = Mathf.Max(0f, squashTimer - dt);
                    float u = 1f - (squashTimer / 0.35f);
                    float bounce = Mathf.Sin(u * Mathf.PI * 2.5f) * (1f - u) * 0.35f;
                    animatedPart.localScale = new Vector3(
                        animBaseScale.x * (1f - bounce * 0.6f),
                        animBaseScale.y * (1f + bounce),
                        animBaseScale.z * (1f - bounce * 0.6f));
                }
                else
                {
                    animatedPart.localScale = animBaseScale;
                }
            }
            else if (mechanicType == BiomeMechanicType.WarpCrystal)
            {
                animatedPart.localPosition = animBasePos + Vector3.up * (Mathf.Sin(Time.time * 2.6f) * 0.16f);
                animatedPart.Rotate(Vector3.up, 56f * dt, Space.World);
            }
            else if (mechanicType == BiomeMechanicType.SpeedPad)
            {
                animatedPart.Rotate(Vector3.up, 42f * dt, Space.Self);
            }
        }

        private void TriggerBounce()
        {
            cooldownTimer = 1.15f;
            squashTimer = 0.35f;
            StartCoroutine(ParabolicBounceRoutine());
        }

        private IEnumerator ParabolicBounceRoutine()
        {
            if (playerTr == null || !playerTr.TryGetComponent<CharacterController>(out var cc) || !cc.enabled)
                yield break;

            Vector3 dir = playerTr.forward;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;
            dir.Normalize();

            const float duration = 0.46f;
            const float horizSpeed = 12.0f;
            const float peakHeight = 2.6f;

            float elapsed = 0f;
            float prevY = 0f;
            while (elapsed < duration && cc != null && cc.enabled)
            {
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / duration);
                float curY = Mathf.Sin(u * Mathf.PI) * peakHeight;
                float dy = curY - prevY;
                prevY = curY;

                cc.Move(dir * (horizSpeed * Time.deltaTime) + Vector3.up * dy);
                yield return null;
            }
        }

        private void TriggerSpeedBoost()
        {
            cooldownTimer = 1.2f;
            if (playerCtrl != null)
            {
                playerCtrl.SetExternalSpeedMultiplier(1.48f);
                speedBoostedPlayer = playerCtrl;
                speedBoostUntil = Time.time + 4.0f;
                GameplayHUD.ShowNotice("💨 Hız Patlaması! (4 sn)", 1.6f);
            }
        }

        private void TriggerWarp()
        {
            if (Time.time < globalWarpCooldownUntil) return;
            if (!WarpPairsByBiome.TryGetValue(biomeIndex, out var list) || list.Count < 2) return;

            BiomeInteractiveMechanic partner = null;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null && list[i] != this)
                {
                    partner = list[i];
                    break;
                }
            }
            if (partner == null || playerCtrl == null) return;

            globalWarpCooldownUntil = Time.time + 2.6f;
            Vector3 dest = partner.transform.position + Vector3.up * 0.25f + partner.transform.forward * 1.4f;
            playerCtrl.TeleportTo(dest);
            GameplayHUD.ShowNotice("🔮 Kristal Işınlanma!", 1.5f);
        }

        private void UpdateGeyserCycle(float dt, float playerSqrDist)
        {
            geyserTimer += dt;
            const float cycleLen = 4.6f;
            float phase = geyserTimer % cycleLen;

            bool warning = phase >= 2.6f && phase < 3.4f;
            bool erupting = phase >= 3.4f;

            if (isGeyserErupting != erupting)
            {
                isGeyserErupting = erupting;
                if (geyserPlume != null) geyserPlume.SetActive(erupting);
            }

            if (glowMat != null && glowMat.HasProperty("_EmissionColor"))
            {
                float mult = erupting ? 2.6f : (warning ? (1.2f + 0.8f * Mathf.Sin(Time.time * 22f)) : 0.35f);
                glowMat.SetColor("_EmissionColor", baseColor * mult);
            }

            if (!erupting) return;

            if (geyserPlume != null)
            {
                float pulse = 0.85f + 0.25f * Mathf.Sin(Time.time * 24f);
                geyserPlume.transform.localScale = new Vector3(1.15f * pulse, 2.6f * pulse, 1.15f * pulse);
            }

            geyserDamageTick -= dt;
            if (geyserDamageTick > 0f) return;
            geyserDamageTick = 0.45f;

            // Damage any enemy caught in the geyser (fun tactical kill mechanic!)
            var hits = Physics.OverlapSphere(transform.position + Vector3.up * 0.8f, 2.1f);
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i] == null) continue;
                var enemy = hits[i].GetComponentInParent<EnemyAI>();
                if (enemy != null && enemy.IsAlive)
                {
                    enemy.TakeDamage(28f, transform.position);
                }
            }

            if (playerSqrDist <= 1.65f * 1.65f && playerHealth != null)
            {
                playerHealth.TakeDamage(9f);
            }
        }
    }
}
