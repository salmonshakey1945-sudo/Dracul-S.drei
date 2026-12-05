using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Dracul.PhysicsEffects;

namespace Dracul.Vehicle
{
    /// <summary>
    /// 一定速度以上で走行中の車両が敵に衝突した際、敵を吹っ飛ばして倒す（大型ロボにはダメージのみ与える）スクリプト。
    /// 衝突でダメージを与えた際、部品の物理散乱や火花エフェクトも発生させます。
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class VehicleImpactDamage : MonoBehaviour
    {
        [Header("Speed & Cooldown Settings")]
        [Tooltip("衝突ダメージ・吹っ飛ばしが発生する最低車速 (m/s) ※1.5 m/s = 時速約5.4km")]
        [SerializeField] private float minImpactSpeed = 1.5f;

        [Tooltip("同じ敵への連続ヒットを防ぐクールダウン時間 (秒)")]
        [SerializeField] private float hitCooldown = 0.8f;

        [Header("Normal Enemy Settings (通常敵)")]
        [Tooltip("通常敵に与えるダメージ（倒せるよう大きめに設定）")]
        [SerializeField] private int normalEnemyDamage = 9999;

        [Tooltip("通常敵を吹っ飛ばす基本の力")]
        [SerializeField] private float knockbackForce = 25f;

        [Tooltip("速度に応じた吹っ飛ばし力の追加倍率")]
        [SerializeField] private float speedForceMultiplier = 1.5f;

        [Tooltip("吹っ飛ばし時の上方向への持ち上げ補正")]
        [SerializeField] private float upwardsModifier = 1.2f;

        [Tooltip("吹っ飛んでから死亡処理(コライダー無効化等)を呼ぶまでの遅延時間 (秒)")]
        [SerializeField] private float deathDelayAfterKnockback = 0.4f;

        [Header("Large Mech Settings (大型ロボ: EnemyMech)")]
        [Tooltip("大型ロボ (EnemyMech) に与えるダメージ")]
        [SerializeField] private int mechDamage = 20;

        [Header("Part Scattering Settings (部品散乱)")]
        [Tooltip("衝突でダメージを与えた際、敵の部品(Head, Leg等)に物理を付けて散らばらせるか")]
        [SerializeField] private bool scatterPartsOnImpact = true;

        [Tooltip("散らばった部品を飛ばす力")]
        [SerializeField] private float partScatterForce = 12f;

        [Tooltip("散らばった部品が消滅するまでの時間 (秒)")]
        [SerializeField] private float partLifetime = 8.0f;

        [Header("Spark VFX Settings (Enemy_Mech / Enemy_noon 衝突時火花)")]
        [Tooltip("火花エフェクトのプレハブ（未設定の場合はスクリプトで自動生成）")]
        [SerializeField] private GameObject sparkEffectPrefab;

        [Tooltip("火花エフェクトの生存時間 (秒)")]
        [SerializeField] private float sparkLifetime = 1.5f;

        private Rigidbody rb;
        private readonly Dictionary<int, float> lastHitTimeByEnemy = new Dictionary<int, float>();
        private static Material cachedSparkMaterial;

        private static readonly string[] PartBoneKeywords =
        {
            "Head", "Leg_FLU", "Leg_FRU", "Leg_BLU", "Leg_BRU",
            "Leg_FLD", "Leg_FRD", "Leg_BLD", "Leg_BRD", "Box", "Belt"
        };

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
        }

        private void OnCollisionEnter(Collision collision)
        {
            Vector3 contactPoint = collision.contactCount > 0
                ? collision.GetContact(0).point
                : collision.collider.bounds.center;
            HandleImpact(collision.collider, contactPoint);
        }

        private void HandleImpact(Collider hitCollider, Vector3 contactPoint)
        {
            if (rb == null) return;

            float currentSpeed = rb.linearVelocity.magnitude;
            if (currentSpeed < minImpactSpeed) return;

            EnemyHealth enemyHealth = hitCollider.GetComponentInParent<EnemyHealth>();
            if (enemyHealth == null || enemyHealth.IsDead) return;

            int enemyId = enemyHealth.GetInstanceID();
            if (lastHitTimeByEnemy.TryGetValue(enemyId, out float lastTime) && Time.time - lastTime < hitCooldown)
            {
                return;
            }
            lastHitTimeByEnemy[enemyId] = Time.time;

            // 大型ロボ (EnemyMech) または Enemy_noon の判定
            EnemyMech mech = enemyHealth.GetComponent<EnemyMech>();
            bool isMech = mech != null || enemyHealth.gameObject.name.Contains("Enemy_Mech");
            bool isNoon = enemyHealth.GetComponent<EnemyNoon>() != null || enemyHealth.gameObject.name.Contains("Enemy_noon");

            // ダメージを与えた際に Enemy_Mech と Enemy_noon なら火花を散らす
            if (isMech || isNoon)
            {
                SpawnSparkEffect(contactPoint);
            }

            if (isMech)
            {
                // 大型ロボは吹っ飛ばさずダメージのみ与える
                enemyHealth.TakeDamage(mechDamage);
                return;
            }

            // 通常敵：衝突時に部品を物理で散らばらせる
            if (scatterPartsOnImpact)
            {
                ScatterEnemyParts(enemyHealth.gameObject, contactPoint, currentSpeed);
            }

            // 通常敵は吹っ飛ばしてから倒す
            float totalForce = knockbackForce + currentSpeed * speedForceMultiplier;
            Vector3 knockOrigin = contactPoint - rb.linearVelocity.normalized * 1.0f;

            IKnockbackable knockbackable = enemyHealth.GetComponent<IKnockbackable>();
            if (knockbackable != null)
            {
                knockbackable.ApplyKnockback(totalForce, knockOrigin, 10f, upwardsModifier);
            }
            else
            {
                ApplyFallbackKnockback(enemyHealth.gameObject, totalForce, knockOrigin);
            }

            StartCoroutine(DelayedDamageRoutine(enemyHealth, normalEnemyDamage, deathDelayAfterKnockback));
        }

        /// <summary>
        /// 敵の部品（Head, Leg 等）に物理を付けて四方八方に散らばらせます。
        /// </summary>
        private void ScatterEnemyParts(GameObject enemyObj, Vector3 impactPoint, float impactSpeed)
        {
            float force = partScatterForce + impactSpeed * 0.8f;

            // 1. 子オブジェクトに独立した MeshRenderer パーツがある場合はそれらを切り離して物理を付ける
            MeshRenderer[] childMeshes = enemyObj.GetComponentsInChildren<MeshRenderer>(false);
            if (childMeshes.Length > 1)
            {
                foreach (MeshRenderer mr in childMeshes)
                {
                    if (mr == null || mr.gameObject == enemyObj) continue;
                    DetachAndLaunchPart(mr.gameObject, impactPoint, force);
                }
                return;
            }

            // 2. SkinnedMeshRenderer（Enemy_night 等）の場合は Head / Leg 等のボーン位置から物理パーツを生成して散らす
            SkinnedMeshRenderer[] skinnedMeshes = enemyObj.GetComponentsInChildren<SkinnedMeshRenderer>(false);
            if (skinnedMeshes.Length > 0)
            {
                Material partMat = skinnedMeshes[0].sharedMaterial;
                List<Transform> partBones = FindPartBones(enemyObj.transform);

                if (partBones.Count > 0)
                {
                    foreach (Transform bone in partBones)
                    {
                        Vector3 size = bone.name.Contains("Head")
                            ? new Vector3(0.32f, 0.32f, 0.32f)
                            : bone.name.Contains("Box")
                                ? new Vector3(0.45f, 0.35f, 0.45f)
                                : new Vector3(0.16f, 0.38f, 0.16f);

                        SpawnDebrisPart(bone.name + "_Debris", bone.position, bone.rotation, size, partMat, impactPoint, force);
                    }

                    // 元のスキンメッシュを非表示にしてバラバラになった見た目にする
                    foreach (SkinnedMeshRenderer smr in skinnedMeshes)
                    {
                        smr.enabled = false;
                    }
                    return;
                }
            }

            // 3. 単体 MeshRenderer（Enemy_noon 等）の場合は複数破片を生成して散らす
            MeshRenderer singleMr = enemyObj.GetComponentInChildren<MeshRenderer>();
            if (singleMr != null)
            {
                Material partMat = singleMr.sharedMaterial;
                Vector3 center = singleMr.bounds.center;
                for (int i = 0; i < 6; i++)
                {
                    Vector3 offset = Random.insideUnitSphere * 0.25f;
                    Vector3 size = new Vector3(
                        Random.Range(0.18f, 0.32f),
                        Random.Range(0.18f, 0.32f),
                        Random.Range(0.18f, 0.32f));
                    SpawnDebrisPart($"EnemyPart_{i}", center + offset, Random.rotation, size, partMat, impactPoint, force);
                }
                singleMr.enabled = false;
            }
        }

        private List<Transform> FindPartBones(Transform root)
        {
            List<Transform> results = new List<Transform>();
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name.EndsWith("_end")) continue;

                foreach (string keyword in PartBoneKeywords)
                {
                    if (t.name.Equals(keyword, System.StringComparison.OrdinalIgnoreCase) ||
                        t.name.StartsWith(keyword, System.StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add(t);
                        break;
                    }
                }
            }
            return results;
        }

        private void DetachAndLaunchPart(GameObject partObj, Vector3 impactPoint, float force)
        {
            partObj.transform.SetParent(null, true);

            if (partObj.GetComponent<Collider>() == null)
            {
                partObj.AddComponent<BoxCollider>();
            }

            Rigidbody partRb = partObj.GetComponent<Rigidbody>();
            if (partRb == null)
            {
                partRb = partObj.AddComponent<Rigidbody>();
            }
            partRb.isKinematic = false;
            partRb.mass = 5f;
            partRb.AddExplosionForce(force, impactPoint, 6f, 1.0f, ForceMode.Impulse);
            partRb.AddTorque(Random.insideUnitSphere * force, ForceMode.Impulse);

            Destroy(partObj, partLifetime);
        }

        private void SpawnDebrisPart(string partName, Vector3 pos, Quaternion rot, Vector3 size, Material mat, Vector3 impactPoint, float force)
        {
            GameObject debris = GameObject.CreatePrimitive(PrimitiveType.Cube);
            debris.name = partName;
            debris.transform.position = pos;
            debris.transform.rotation = rot;
            debris.transform.localScale = size;

            if (mat != null && debris.TryGetComponent<Renderer>(out Renderer r))
            {
                r.sharedMaterial = mat;
            }

            Rigidbody debrisRb = debris.AddComponent<Rigidbody>();
            debrisRb.mass = 5f;
            debrisRb.AddExplosionForce(force, impactPoint, 6f, 1.2f, ForceMode.Impulse);
            debrisRb.AddTorque(Random.insideUnitSphere * force, ForceMode.Impulse);

            Destroy(debris, partLifetime);
        }

        /// <summary>
        /// 衝突地点に火花エフェクトを生成します。
        /// </summary>
        private void SpawnSparkEffect(Vector3 position)
        {
            if (sparkEffectPrefab != null)
            {
                GameObject spark = Instantiate(sparkEffectPrefab, position, Quaternion.identity);
                Destroy(spark, sparkLifetime);
                return;
            }

            GameObject sparkObj = new GameObject("ImpactSparks");
            sparkObj.transform.position = position;

            ParticleSystem ps = sparkObj.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.duration = 0.4f;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(5f, 14f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.14f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.85f, 0.3f, 1f), new Color(1f, 0.45f, 0.05f, 1f));
            main.gravityModifier = 1.5f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.enabled = true;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 35) });
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.2f;

            var collision = ps.collision;
            collision.enabled = true;
            collision.type = ParticleSystemCollisionType.World;
            collision.bounce = 0.4f;

            var renderer = sparkObj.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.08f;
            renderer.lengthScale = 2.0f;
            renderer.sharedMaterial = GetSparkMaterial();

            ps.Play();
            Destroy(sparkObj, sparkLifetime);
        }

        private static Material GetSparkMaterial()
        {
            if (cachedSparkMaterial != null) return cachedSparkMaterial;

            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                         ?? Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Particles/Standard Unlit");

            if (shader != null)
            {
                cachedSparkMaterial = new Material(shader);
                cachedSparkMaterial.SetColor("_BaseColor", new Color(1f, 0.75f, 0.2f, 1f));
            }
            return cachedSparkMaterial;
        }

        private void ApplyFallbackKnockback(GameObject enemyObj, float force, Vector3 origin)
        {
            var agent = enemyObj.GetComponent<UnityEngine.AI.NavMeshAgent>();
            if (agent != null && agent.enabled)
            {
                agent.enabled = false;
            }

            Rigidbody enemyRb = enemyObj.GetComponent<Rigidbody>();
            if (enemyRb != null)
            {
                enemyRb.isKinematic = false;
                enemyObj.transform.position += Vector3.up * 0.1f;
                enemyRb.AddExplosionForce(force, origin, 10f, upwardsModifier, ForceMode.Impulse);
            }
        }

        private IEnumerator DelayedDamageRoutine(EnemyHealth enemyHealth, int damage, float delay)
        {
            if (delay > 0f)
            {
                yield return new WaitForSeconds(delay);
            }

            if (enemyHealth != null)
            {
                enemyHealth.TakeDamage(damage);
            }
        }
    }
}
