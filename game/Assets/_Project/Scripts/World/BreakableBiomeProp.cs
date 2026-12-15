using System.Collections;
using LittleStorm.Core;
using LittleStorm.Resources;
using UnityEngine;

namespace LittleStorm.World
{
    /// <summary>
    /// Single-hit breakable biome prop (pumpkin, glowing mushroom, crystal shard, candy, pot, ember).
    /// Awards bonus biome wood & stone with particle burst, magnetic flying orbs, and smooth respawn.
    /// </summary>
    public class BreakableBiomeProp : MonoBehaviour
    {
        private string woodId;
        private string woodName;
        private string stoneId;
        private string stoneName;
        private Color accentColor = Color.yellow;
        private int bonusAmount = 2;
        private float respawnSeconds = 50f;
        private bool enableBobbing;

        private Transform visualRoot;
        private Collider triggerCollider;
        private Vector3 visualBaseLocalPos;
        private Vector3 visualBaseScale = Vector3.one;
        private float bobPhase;
        private bool isAvailable = true;

        public bool IsAvailable => isAvailable;

        public void Configure(
            Transform visual,
            BiomeSpec biome,
            Color propAccent,
            bool bobAndPulse,
            float respawnDuration = 50f)
        {
            visualRoot = visual;
            woodId = biome.WoodId;
            woodName = biome.WoodName;
            stoneId = biome.StoneId;
            stoneName = biome.StoneName;
            accentColor = propAccent;
            bonusAmount = Mathf.Clamp(2 + biome.Index / 4, 2, 12);
            respawnSeconds = respawnDuration;
            enableBobbing = bobAndPulse;
            bobPhase = (transform.position.x * 0.73f + transform.position.z * 0.41f) % (Mathf.PI * 2f);

            if (visualRoot != null)
            {
                visualBaseLocalPos = visualRoot.localPosition;
                visualBaseScale = visualRoot.localScale;
            }

            triggerCollider = GetComponent<Collider>();
            if (triggerCollider == null)
            {
                var sphere = gameObject.AddComponent<SphereCollider>();
                sphere.isTrigger = true;
                sphere.radius = 0.65f;
                sphere.center = new Vector3(0f, 0.35f, 0f);
                triggerCollider = sphere;
            }
        }

        private void Update()
        {
            if (!isAvailable || !enableBobbing || visualRoot == null) return;

            float t = Time.time * 2.2f + bobPhase;
            visualRoot.localPosition = visualBaseLocalPos + new Vector3(0f, Mathf.Sin(t) * 0.055f + 0.04f, 0f);
            visualRoot.Rotate(Vector3.up, 26f * Time.deltaTime, Space.Self);
        }

        public bool TryBreak(CarryInventory inventory, Transform playerTransform)
        {
            if (!isAvailable) return false;
            isAvailable = false;

            if (triggerCollider != null) triggerCollider.enabled = false;
            if (visualRoot != null) visualRoot.gameObject.SetActive(false);

            Vector3 burstPos = transform.position + Vector3.up * 0.35f;
            HarvestParticlePool.PlayStoneHit(burstPos, accentColor, isBreak: true);
            GameAudioManager.PlayStoneMine();

            if (inventory != null)
            {
                inventory.TryAddById(woodId, bonusAmount, accentColor);
                inventory.TryAddById(stoneId, bonusAmount, accentColor);
            }

            GameplayHUD.ShowNotice($"+{bonusAmount} {woodName} & +{bonusAmount} {stoneName}!");

            if (playerTransform != null)
            {
                StartCoroutine(FlyBonusOrbs(burstPos, playerTransform));
            }

            StartCoroutine(RespawnRoutine());
            return true;
        }

        private IEnumerator FlyBonusOrbs(Vector3 startPos, Transform target)
        {
            const int orbCount = 3;
            var orbs = new GameObject[orbCount];
            var offsets = new Vector3[orbCount];

            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = new Material(sh);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", accentColor);
            else if (mat.HasProperty("_Color")) mat.SetColor("_Color", accentColor);

            for (int i = 0; i < orbCount; i++)
            {
                var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                Destroy(orb.GetComponent<Collider>());
                orb.transform.position = startPos;
                orb.transform.localScale = Vector3.one * 0.16f;
                var mr = orb.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.sharedMaterial = mat;
                    mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                orbs[i] = orb;
                float ang = i * 2.1f + Random.Range(0f, 1.2f);
                offsets[i] = new Vector3(Mathf.Cos(ang) * 0.85f, 1.15f + i * 0.25f, Mathf.Sin(ang) * 0.85f);
            }

            float elapsed = 0f;
            const float dur = 0.42f;
            while (elapsed < dur)
            {
                elapsed += Time.deltaTime;
                float u = Mathf.Clamp01(elapsed / dur);
                float ease = u * u * (3f - 2f * u);
                Vector3 dst = target != null ? target.position + Vector3.up * 1.0f : startPos + Vector3.up;

                for (int i = 0; i < orbCount; i++)
                {
                    if (orbs[i] == null) continue;
                    Vector3 mid = startPos + offsets[i];
                    Vector3 p1 = Vector3.Lerp(startPos, mid, ease);
                    Vector3 p2 = Vector3.Lerp(mid, dst, ease);
                    orbs[i].transform.position = Vector3.Lerp(p1, p2, ease);
                    orbs[i].transform.localScale = Vector3.one * Mathf.Lerp(0.18f, 0.04f, u);
                }
                yield return null;
            }

            for (int i = 0; i < orbCount; i++)
            {
                if (orbs[i] != null) Destroy(orbs[i]);
            }
            Destroy(mat);
        }

        private IEnumerator RespawnRoutine()
        {
            yield return new WaitForSeconds(respawnSeconds);
            if (visualRoot != null)
            {
                visualRoot.gameObject.SetActive(true);
                visualRoot.localPosition = visualBaseLocalPos;
                float t = 0f;
                const float popDur = 0.28f;
                while (t < popDur)
                {
                    t += Time.deltaTime;
                    float u = Mathf.Clamp01(t / popDur);
                    float overshoot = 1f + Mathf.Sin(u * Mathf.PI) * 0.18f;
                    visualRoot.localScale = visualBaseScale * (u * overshoot);
                    yield return null;
                }
                visualRoot.localScale = visualBaseScale;
            }
            if (triggerCollider != null) triggerCollider.enabled = true;
            isAvailable = true;
        }
    }
}
