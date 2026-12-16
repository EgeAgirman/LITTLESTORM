using UnityEngine;

namespace LittleStorm.Combat
{
    /// <summary>
    /// Full articulated skeletal animator for enemies (Roamer Warrior, Arcane Caster, Horned Guardian Boss).
    /// Drives smooth Idle breathing, natural bipedal Run/Walk stride (hips, thighs, knees, arms, torso twist),
    /// Telegraph anticipation wind-up, snappy Strike follow-through, Hit recoil, and Death collapse.
    /// </summary>
    public class EnemyProceduralAnimator : MonoBehaviour
    {
        public Transform Hips;
        public Transform Torso;
        public Transform Head;
        public Transform ArmL;
        public Transform ForearmL;
        public Transform ArmR;
        public Transform ForearmR;
        public Transform LegL;
        public Transform ShinL;
        public Transform LegR;
        public Transform ShinR;
        public Transform FloatingAccent; // Caster staff orb / halo or Boss core

        private bool isCaster;
        private bool isGuardian;
        private Vector3 hipsBasePos;
        private float walkPhase;
        private float idlePhase;
        private float speedSmoothed;

        private bool isWindingUp;
        private float windupNorm;
        private float strikeTimer;
        private float hitRecoilTimer;
        private bool isDying;
        private float deathTimer;

        public void Configure(bool caster, bool guardian)
        {
            isCaster = caster;
            isGuardian = guardian;
            if (Hips != null) hipsBasePos = Hips.localPosition;
            idlePhase = Random.Range(0f, Mathf.PI * 2f);
        }

        public void SetMoveSpeed(float normalizedSpeed)
        {
            speedSmoothed = Mathf.Lerp(speedSmoothed, Mathf.Clamp01(normalizedSpeed), Time.deltaTime * 10f);
        }

        public void SetTelegraphWindup(bool active, float normalizedProgress)
        {
            isWindingUp = active;
            windupNorm = Mathf.Clamp01(normalizedProgress);
        }

        public void TriggerStrike()
        {
            isWindingUp = false;
            strikeTimer = 0.28f;
        }

        public void TriggerHitRecoil()
        {
            hitRecoilTimer = 0.18f;
        }

        public void TriggerDeath()
        {
            isDying = true;
            deathTimer = 0f;
            isWindingUp = false;
        }

        private void LateUpdate()
        {
            if (Hips == null) return;
            float dt = Time.deltaTime;
            idlePhase += dt * (isGuardian ? 2.1f : 2.8f);

            if (isDying)
            {
                deathTimer += dt;
                float t = Mathf.Clamp01(deathTimer / 0.42f);
                float ease = t * t;
                Hips.localPosition = hipsBasePos + new Vector3(0f, -0.78f * ease, -0.35f * ease);
                Hips.localRotation = Quaternion.Euler(84f * ease, 0f, 14f * ease);
                if (ArmL != null) ArmL.localRotation = Quaternion.Euler(-35f * ease, 0f, 45f * ease);
                if (ArmR != null) ArmR.localRotation = Quaternion.Euler(-45f * ease, 0f, -40f * ease);
                return;
            }

            if (strikeTimer > 0f) strikeTimer = Mathf.Max(0f, strikeTimer - dt);
            if (hitRecoilTimer > 0f) hitRecoilTimer = Mathf.Max(0f, hitRecoilTimer - dt);

            float strideFreq = isGuardian ? 6.8f : (isCaster ? 7.8f : 9.4f);
            walkPhase += dt * strideFreq * (0.15f + speedSmoothed * 0.85f);

            float moveWeight = isWindingUp ? 0.1f : speedSmoothed;
            float sinW = Mathf.Sin(walkPhase);
            float cosW = Mathf.Cos(walkPhase);
            float breath = Mathf.Sin(idlePhase);

            // 1. Hips bob + crouch on wind-up
            float bobY = Mathf.Abs(sinW) * 0.10f * moveWeight + breath * 0.025f;
            float crouchY = isWindingUp ? -0.14f * windupNorm : 0f;
            float floatY = isCaster ? (0.06f + Mathf.Sin(idlePhase * 1.3f) * 0.05f) : 0f;
            Hips.localPosition = hipsBasePos + new Vector3(0f, bobY + crouchY + floatY, 0f);
            Hips.localRotation = Quaternion.Euler(0f, sinW * 7f * moveWeight, -sinW * 3.5f * moveWeight);

            // 2. Torso posture: forward combat lean + wind-up twist + strike slam + hit recoil
            float torsoPitch = (isGuardian ? 10f : 7f) + moveWeight * 12f + breath * 2.2f;
            float torsoYaw = -sinW * 10f * moveWeight;

            if (isWindingUp)
            {
                if (isCaster)
                {
                    torsoPitch = Mathf.Lerp(4f, -14f, windupNorm);
                    torsoYaw = 0f;
                }
                else
                {
                    torsoPitch = Mathf.Lerp(10f, -18f, windupNorm);
                    torsoYaw = Mathf.Lerp(0f, 38f, windupNorm);
                }
            }
            else if (strikeTimer > 0f)
            {
                float sNorm = strikeTimer / 0.28f;
                float slam = Mathf.Sin(sNorm * Mathf.PI);
                torsoPitch += slam * (isCaster ? 18f : 34f);
                torsoYaw -= slam * (isCaster ? 0f : 42f);
            }

            if (hitRecoilTimer > 0f)
            {
                float rNorm = hitRecoilTimer / 0.18f;
                torsoPitch -= Mathf.Sin(rNorm * Mathf.PI) * 24f;
            }

            if (Torso != null)
                Torso.localRotation = Quaternion.Euler(torsoPitch, torsoYaw, 0f);

            // 3. Head counter-balance & menacing scan
            if (Head != null)
            {
                float headYaw = isWindingUp ? -torsoYaw * 0.65f : Mathf.Sin(idlePhase * 0.6f) * 7f * (1f - moveWeight);
                float headPitch = -torsoPitch * 0.45f;
                Head.localRotation = Quaternion.Euler(headPitch, headYaw, 0f);
            }

            // 4. Bipedal legs (thighs + natural knee bend on back-swing)
            float legAmp = isGuardian ? 32f : 40f;
            float legLAngle = sinW * legAmp * moveWeight;
            float legRAngle = -sinW * legAmp * moveWeight;
            float kneeLBend = Mathf.Max(0f, -cosW) * 44f * moveWeight + (isWindingUp ? 18f * windupNorm : 6f);
            float kneeRBend = Mathf.Max(0f, cosW) * 44f * moveWeight + (isWindingUp ? 18f * windupNorm : 6f);

            if (LegL != null) LegL.localRotation = Quaternion.Euler(legLAngle, 0f, 0f);
            if (ShinL != null) ShinL.localRotation = Quaternion.Euler(kneeLBend, 0f, 0f);
            if (LegR != null) LegR.localRotation = Quaternion.Euler(legRAngle, 0f, 0f);
            if (ShinR != null) ShinR.localRotation = Quaternion.Euler(kneeRBend, 0f, 0f);

            // 5. Arms (swing during run, raise high on wind-up, whip down on strike)
            float armLPitch = -sinW * 34f * moveWeight - 10f;
            float armRPitch = sinW * 34f * moveWeight - 16f;
            float armLRoll = 12f + breath * 3f;
            float armRRoll = -12f - breath * 3f;
            float elbowLBend = -26f - Mathf.Max(0f, sinW) * 18f * moveWeight;
            float elbowRBend = -32f - Mathf.Max(0f, -sinW) * 18f * moveWeight;

            if (isWindingUp)
            {
                if (isCaster)
                {
                    armLPitch = Mathf.Lerp(-18f, -135f, windupNorm);
                    armRPitch = Mathf.Lerp(-22f, -142f, windupNorm);
                    armLRoll = Mathf.Lerp(12f, 28f, windupNorm);
                    armRRoll = Mathf.Lerp(-12f, -28f, windupNorm);
                    elbowLBend = -22f;
                    elbowRBend = -22f;
                }
                else
                {
                    // Weapon arm (R) raises high overhead; off-hand (L) braces forward
                    armRPitch = Mathf.Lerp(-18f, -148f, windupNorm);
                    armRRoll = Mathf.Lerp(-12f, -24f, windupNorm);
                    elbowRBend = Mathf.Lerp(-30f, -52f, windupNorm);
                    armLPitch = Mathf.Lerp(-10f, -45f, windupNorm);
                    armLRoll = 22f;
                }
            }
            else if (strikeTimer > 0f)
            {
                float sNorm = strikeTimer / 0.28f;
                float swing = Mathf.Sin(sNorm * Mathf.PI);
                if (isCaster)
                {
                    armLPitch = Mathf.Lerp(-18f, -85f, swing);
                    armRPitch = Mathf.Lerp(-22f, -92f, swing);
                }
                else
                {
                    // Snappy overhead cleave down through target
                    armRPitch = Mathf.Lerp(-16f, 62f, swing);
                    elbowRBend = Mathf.Lerp(-32f, -8f, swing);
                    armLPitch = Mathf.Lerp(-10f, 22f, swing);
                }
            }

            if (ArmL != null) ArmL.localRotation = Quaternion.Euler(armLPitch, 0f, armLRoll);
            if (ForearmL != null) ForearmL.localRotation = Quaternion.Euler(elbowLBend, 0f, 0f);
            if (ArmR != null) ArmR.localRotation = Quaternion.Euler(armRPitch, 0f, armRRoll);
            if (ForearmR != null) ForearmR.localRotation = Quaternion.Euler(elbowRBend, 0f, 0f);

            // 6. Floating mystic orb / boss core spin
            if (FloatingAccent != null)
            {
                float spinSpeed = isWindingUp ? 280f : 72f;
                FloatingAccent.Rotate(Vector3.up, spinSpeed * dt, Space.Self);
            }
        }
    }
}
