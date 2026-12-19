using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using Dracul.Audio;
using Dracul.Item;

public class EnemyHealth : MonoBehaviour
{
    [Tooltip("敵の最大HP")]
    public int maxHealth = 3;

    [Header("Effects")]
    public GameObject explosionPrefab;
    [Tooltip("1回目の爆発エフェクトが消滅するまでの時間（秒）")]
    public float explosionLifeTime = 1.0f;

    public GameObject finalExplosionPrefab;
    [Tooltip("2回目の爆発エフェクトが消滅するまでの時間（秒）")]
    public float finalExplosionLifeTime = 1.5f;

    [Header("Death Settings")]
    [Tooltip("倒れるモーションにかかる時間（秒）")]
    public float fallDownDuration = 2.0f;
    [Tooltip("倒れる際のY軸の高さ調整（足元ピボットの敵が地面に沈む場合は 0.5 などに設定）")]
    public float fallDownYOffset = 0f;
    [Tooltip("倒れ終えてから完全に消滅するまでの待機時間（秒）")]
    public float deadStayTime = 90.0f;
    [Tooltip("2回目の爆発エフェクトの後に地面に沈む演出を入れるか")]
    public bool sinkAfterDeath = false;

    [Header("Absorption Settings")]
    [Tooltip("吸血された際に回復するBlood量")]
    public float bloodGiveAmount = 30f;
    [Tooltip("この敵を吸血できるか（生物系=true, 機械系=false）")]
    public bool canBeAbsorbed = true;
    [HideInInspector]
    public bool isAbsorbable = false;

    [Header("Investigation Settings")]
    [Tooltip("この敵の死体を調べられるか")]
    public bool canBeInvestigated = false;
    [Range(0f, 1f)]
    [Tooltip("アイテムがドロップされる確率 (0〜1)")]
    public float itemDropProbability = 0.5f;
    [Tooltip("ドロップするアイテムのPickupプレハブ（ItemPickupコンポーネントを持つもの）")]
    public GameObject itemDropPrefab;
    [HideInInspector]
    public bool isInvestigable = false;

    [Header("Audio")]
    [Tooltip("この敵種別（Noon / Night / 大型Mech）の効果音プロファイル")]
    [SerializeField] private EnemySoundProfile soundProfile;

    private int currentHealth;
    private bool isDead = false;
    private readonly List<Collider> generatedHitboxes = new List<Collider>();
    public bool IsDead => isDead;
    public EnemySoundProfile SoundProfile => soundProfile;

    void Start()
    {
        currentHealth = maxHealth;
        EnsureFullBodyHitboxes();
    }

    /// <summary>
    /// 敵のどの部位（頭・腕・脚・胴体など）に弾が当たってもダメージが入るよう、
    /// コライダーが無い描画パーツにトリガー用ヒットボックスを自動付与します。
    /// </summary>
    private void EnsureFullBodyHitboxes()
    {
        // 1. 通常の MeshRenderer パーツに BoxCollider (Trigger) を付与
        foreach (MeshRenderer mr in GetComponentsInChildren<MeshRenderer>(true))
        {
            if (mr == null || mr.GetComponent<Collider>() != null) continue;

            MeshFilter mf = mr.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) continue;

            BoxCollider bc = mr.gameObject.AddComponent<BoxCollider>();
            bc.isTrigger = true;
            bc.center = mf.sharedMesh.bounds.center;
            bc.size = mf.sharedMesh.bounds.size;
            generatedHitboxes.Add(bc);
        }

        // 2. SkinnedMeshRenderer（ボーンアニメ付きキャラ）の場合、全身を覆うトリガーコライダーを付与
        foreach (SkinnedMeshRenderer smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (smr == null) continue;

            // ルートボーンまたは自身に既に十分大きいトリガーが無ければ追加
            Transform host = smr.rootBone != null ? smr.rootBone : smr.transform;
            Bounds localBounds = smr.localBounds;
            if (localBounds.size.sqrMagnitude < 0.001f) continue;

            GameObject hitboxObj = new GameObject("BodyHitbox");
            hitboxObj.transform.SetParent(host, false);
            BoxCollider bc = hitboxObj.AddComponent<BoxCollider>();
            bc.isTrigger = true;

            // SkinnedMeshRenderer のローカルバウンズを host 空間へ変換して設定
            Vector3 worldCenter = smr.transform.TransformPoint(localBounds.center);
            bc.center = host.InverseTransformPoint(worldCenter);
            Vector3 worldSize = Vector3.Scale(localBounds.size, smr.transform.lossyScale);
            Vector3 hostScale = host.lossyScale;
            bc.size = new Vector3(
                Mathf.Abs(hostScale.x) > 0.001f ? Mathf.Abs(worldSize.x / hostScale.x) : localBounds.size.x,
                Mathf.Abs(hostScale.y) > 0.001f ? Mathf.Abs(worldSize.y / hostScale.y) : localBounds.size.y,
                Mathf.Abs(hostScale.z) > 0.001f ? Mathf.Abs(worldSize.z / hostScale.z) : localBounds.size.z
            );
            generatedHitboxes.Add(bc);
        }
    }

    /// <summary>
    /// ダメージを受ける処理。HP が 0 以下になったら DeathSequence を開始する。
    /// </summary>
    public void TakeDamage(int damage)
    {
        if (isDead) return;

        currentHealth -= damage;

        if (currentHealth <= 0)
        {
            isDead = true;
            if (soundProfile != null && soundProfile.deathCue != null)
            {
                SoundManager.Instance.Play3D(soundProfile.deathCue, transform.position);
            }
            StartCoroutine(DeathSequence());
        }
        else if (soundProfile != null && soundProfile.hitCue != null)
        {
            SoundManager.Instance.Play3D(soundProfile.hitCue, transform.position);
        }
    }

    /// <summary>
    /// 完全に吸血されきったときに呼ばれる。
    /// </summary>
    public void CompleteAbsorption()
    {
        if (!isAbsorbable) return;
        isAbsorbable = false;

        if (finalExplosionPrefab != null)
        {
            Vector3 spawnPos = sinkAfterDeath ? transform.position + Vector3.up * 0.5f : transform.position;
            GameObject explosion2 = Instantiate(finalExplosionPrefab, spawnPos, Quaternion.identity);
            Destroy(explosion2, finalExplosionLifeTime);
        }
        Destroy(gameObject);
    }

    IEnumerator DeathSequence()
    {
        /* --- 1. EnemyBase（および派生クラス）に死亡を通知 --- */
        EnemyBase enemyScript = GetComponent<EnemyBase>();
        if (enemyScript != null)
        {
            enemyScript.OnDeath();
        }

        // NavMeshAgent も停止させる
        var navAgent = GetComponent<UnityEngine.AI.NavMeshAgent>();
        if (navAgent != null && navAgent.isOnNavMesh)
        {
            navAgent.isStopped = true;
        }

        // コライダーを物理衝突なし・トリガーのみに変更
        Collider col = GetComponent<Collider>();
        if (col != null)
        {
            col.isTrigger = true;
        }

        // 自動生成した全身ヒットボックスを無効化（死体で弾を遮らないようにする）
        foreach (Collider hb in generatedHitboxes)
        {
            if (hb != null)
            {
                hb.enabled = false;
            }
        }

        // 状態フラグを設定
        if (canBeAbsorbed) isAbsorbable = true;
        if (canBeInvestigated) isInvestigable = true;

        /* --- 2. アイテムドロップ（確率判定） --- */
        if (canBeInvestigated && itemDropPrefab != null)
        {
            if (Random.value <= itemDropProbability)
            {
                // 死体の少し上にアイテムをスポーン
                Vector3 dropPos = transform.position + Vector3.up * 0.5f;
                GameObject droppedItem = Instantiate(itemDropPrefab, dropPos, Quaternion.identity);
                
                // ドロップ数のランダム設定 (PickupAmount ～ PickupAmount + 2)
                ItemPickup itemPickup = droppedItem.GetComponent<ItemPickup>();
                if (itemPickup != null && itemPickup.itemData != null)
                {
                    int baseAmount = itemPickup.itemData.pickupAmount;
                    itemPickup.overrideAmount = Random.Range(baseAmount, baseAmount + 3);
                }

                Debug.Log($"[EnemyHealth] {gameObject.name} がアイテムをドロップしました。");
            }
        }

        /* --- 3. 1回目の爆発エフェクト --- */
        if (explosionPrefab != null)
        {
            GameObject explosion1 = Instantiate(explosionPrefab, transform.position, Quaternion.identity);
            Destroy(explosion1, explosionLifeTime);
        }

        /* --- 4. ゆっくり倒れるアニメーション（fallDownDuration > 0 の場合のみ） --- */
        if (fallDownDuration > 0f)
        {
            Quaternion startRotation = transform.rotation;
            Quaternion targetRotation = Quaternion.Euler(90, transform.eulerAngles.y, 0);
            Vector3 startPosition = transform.position;
            Vector3 targetPosition = startPosition + Vector3.up * fallDownYOffset;

            float elapsedTime = 0f;
            while (elapsedTime < fallDownDuration)
            {
                float t = elapsedTime / fallDownDuration;
                transform.rotation = Quaternion.Lerp(startRotation, targetRotation, t);
                transform.position = Vector3.Lerp(startPosition, targetPosition, t);
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            transform.rotation = targetRotation;
            transform.position = targetPosition;
        }

        /* --- 5. しばらく待機（吸血・調査の猶予時間） --- */
        yield return new WaitForSeconds(deadStayTime);

        /* --- 6. 2回目の爆発エフェクト --- */
        if (finalExplosionPrefab != null)
        {
            // sinkAfterDeath が true の場合は地面に埋まらないように少し上で再生
            Vector3 spawnPos = sinkAfterDeath ? transform.position + Vector3.up * 0.5f : transform.position;
            GameObject explosion2 = Instantiate(finalExplosionPrefab, spawnPos, Quaternion.identity);
            Destroy(explosion2, finalExplosionLifeTime);
        }

        /* --- 7. 沈む処理（インスペクターで有効にした場合のみ） --- */
        if (sinkAfterDeath)
        {
            float sinkDuration = 2.0f; // 沈むのにかける時間
            float sinkElapsed = 0f;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null) rb.isKinematic = true;

            while (sinkElapsed < sinkDuration)
            {
                transform.position += Vector3.down * (1.0f * Time.deltaTime);
                sinkElapsed += Time.deltaTime;
                yield return null;
            }
        }

        Destroy(gameObject);
    }
}
