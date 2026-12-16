using UnityEngine;

namespace LittleStorm.Combat
{
    /// <summary>
    /// Smooth hovering, wing-flapping, telegraph-charging, projectile-launch, and tumble-death animator
    /// for Biome 14's Clockwork Brass Owl enemies.
    /// </summary>
    public class ClockworkOwlAnimator : MonoBehaviour
    {
        public Transform BodyPivot;
        public Transform Head;
        public Transform WingL;
        public Transform WingR;
        public Transform Tail;

        private Vector3 baseBodyPos;
        private float flapPhase;
        private float speedSmoothed;
        private bool isWindingUp;
        private float windupNorm;
        private float strikeTimer;
        private float hitRecoilTimer;
        private bool isDying;
        private float deathTimer;

        public void Configure()
        {
            if (BodyPivot != null) baseBodyPos = BodyPivot.localPosition;
            flapPhase = Random.Range(0f, Mathf.PI * 2f);
        }

        public void SetMoveSpeed(float normSpeed)
        {
            speedSmoothed = Mathf.Lerp(speedSmoothed, Mathf.Clamp01(normSpeed), Time.deltaTime * 8f);
        }

        public void SetTelegraphWindup(bool active, float norm)
        {
            isWindingUp = active;
            windupNorm = Mathf.Clamp01(norm);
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
            if (BodyPivot == null) return;
            float dt = Time.deltaTime;

            if (isDying)
            {
                deathTimer += dt;
                float u = Mathf.Clamp01(deathTimer / 0.44f);
                float ease = u * u;
                BodyPivot.localPosition = baseBodyPos + new Vector3(0f, -1.55f * ease, 0f);
                BodyPivot.localRotation = Quaternion.Euler(75f * ease, 220f * ease, 55f * ease);
                if (WingL != null) WingL.localRotation = Quaternion.Euler(0f, 0f, -55f * ease);
                if (WingR != null) WingR.localRotation = Quaternion.Euler(0f, 0f, 55f * ease);
                return;
            }

            if (strikeTimer > 0f) strikeTimer = Mathf.Max(0f, strikeTimer - dt);
            if (hitRecoilTimer > 0f) hitRecoilTimer = Mathf.Max(0f, hitRecoilTimer - dt);

            float flapRate = isWindingUp ? 13.5f : Mathf.Lerp(6.2f, 10.5f, speedSmoothed);
            flapPhase += dt * flapRate;
            float flapSin = Mathf.Sin(flapPhase);

            // Hovering vertical bob + rise slightly while charging attack
            float hoverY = Mathf.Sin(flapPhase * 0.5f) * 0.16f + (isWindingUp ? 0.36f * windupNorm : 0f);
            BodyPivot.localPosition = baseBodyPos + new Vector3(0f, hoverY, 0f);

            float pitch = speedSmoothed * 18f;
            if (isWindingUp) pitch = Mathf.Lerp(10f, -16f, windupNorm);
            else if (strikeTimer > 0f) pitch = Mathf.Sin((strikeTimer / 0.28f) * Mathf.PI) * 32f;
            if (hitRecoilTimer > 0f) pitch -= Mathf.Sin((hitRecoilTimer / 0.18f) * Mathf.PI) * 26f;

            BodyPivot.localRotation = Quaternion.Euler(pitch, 0f, flapSin * 4f * speedSmoothed);

            if (Head != null)
            {
                Head.localRotation = Quaternion.Euler(-pitch * 0.65f, Mathf.Sin(flapPhase * 0.22f) * 14f * (1f - speedSmoothed), 0f);
            }

            // Expressive mechanical wing flap!
            float wingRoll = flapSin * (isWindingUp ? 22f : Mathf.Lerp(26f, 44f, speedSmoothed));
            float wingSweep = 0f;
            if (isWindingUp)
            {
                wingRoll += Mathf.Lerp(0f, 34f, windupNorm);
                wingSweep = Mathf.Lerp(0f, -24f, windupNorm);
            }
            else if (strikeTimer > 0f)
            {
                float clap = Mathf.Sin((strikeTimer / 0.28f) * Mathf.PI);
                wingRoll -= clap * 42f;
                wingSweep = clap * 38f;
            }

            if (WingL != null) WingL.localRotation = Quaternion.Euler(0f, -wingSweep, -wingRoll);
            if (WingR != null) WingR.localRotation = Quaternion.Euler(0f, wingSweep, wingRoll);
            if (Tail != null) Tail.localRotation = Quaternion.Euler(-16f + flapSin * 8f, 0f, 0f);
        }
    }
}
