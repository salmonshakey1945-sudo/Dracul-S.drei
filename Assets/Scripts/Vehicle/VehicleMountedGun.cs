using UnityEngine;
using UnityEngine.InputSystem;
using Dracul.Audio;

namespace Dracul.Vehicle
{
    /// <summary>
    /// 車両の Installation points に設置された機関銃（machinegun_prefab）の照準と連射射撃を制御するクラス。
    /// プレイヤーが F2 キーで銃座に立っている間のみ操作・射撃可能になります。
    /// </summary>
    public class VehicleMountedGun : MonoBehaviour
    {
        [Header("Mount & Projectile")]
        [Tooltip("回転・仰角を制御する銃架オブジェクト（未設定時はこのコンポーネントのTransform）")]
        [SerializeField] private Transform gunPivot;
        [Tooltip("弾丸を発射する銃口Transform（未設定時は銃架の前方から発射）")]
        [SerializeField] private Transform muzzlePoint;
        [Tooltip("発射する弾丸プレハブ（Bulletコンポーネント付き）")]
        [SerializeField] private GameObject bulletPrefab;
        [Tooltip("発射時の効果音（SoundCue 推奨。ランダムピッチ・クールダウン対応）")]
        [SerializeField] private SoundCue shootCue;
        [Tooltip("発射時の効果音（単発AudioClip用フォールバック）")]
        [SerializeField] private AudioClip shootSound;

        [Header("Firing Settings")]
        [Tooltip("連射間隔（秒）")]
        [SerializeField] private float fireInterval = 0.1f;
        [Tooltip("1発あたりのダメージ")]
        [SerializeField] private int damage = 2;
        [Tooltip("弾速（m/s）")]
        [SerializeField] private float bulletSpeed = 40f;
        [Tooltip("銃架の追従旋回速度（度/秒）")]
        [SerializeField] private float aimTurnSpeed = 720f;
        [Tooltip("仰角の最小角度（負の値＝上向き制限）")]
        [SerializeField] private float minPitch = -40f;
        [Tooltip("仰角の最大角度（正の値＝下向き制限）")]
        [SerializeField] private float maxPitch = 35f;

        private bool isGunnerActive = false;
        private float fireTimer = 0f;
        private Transform aimReference;
        private Vector3 externalAimDir;
        private bool hasExternalAimDir = false;
        private GameObject vehicleRoot;
        private GameObject occupantPlayer;
        private VehicleHealth vehicleHealth;
        private AudioSource audioSource;

        public bool IsGunnerActive => isGunnerActive;
        public Transform GunPivot => gunPivot;

        private void Awake()
        {
            if (gunPivot == null)
            {
                gunPivot = transform;
            }

            vehicleHealth = GetComponentInParent<VehicleHealth>();
            vehicleRoot = vehicleHealth != null ? vehicleHealth.gameObject : transform.root.gameObject;

            audioSource = GetComponent<AudioSource>();
            if (audioSource == null)
            {
                audioSource = gameObject.AddComponent<AudioSource>();
                audioSource.spatialBlend = 1.0f;
                audioSource.playOnAwake = false;
            }
        }

        /// <summary>
        /// 銃座の有効・無効と照準参照（CameraTarget 等）を設定します。
        /// </summary>
        public void SetActiveGunner(bool active, Transform cameraTargetRef = null, GameObject playerObj = null)
        {
            isGunnerActive = active;
            aimReference = cameraTargetRef;
            occupantPlayer = playerObj;

            if (active && bulletPrefab == null)
            {
                ResolveBulletPrefabFallback();
            }

            if (!active)
            {
                fireTimer = 0f;
                hasExternalAimDir = false;
            }
        }

        /// <summary>
        /// 外部（VehicleInteraction等）からワールド空間の照準方向を直接指定します。
        /// </summary>
        public void SetAimDirection(Vector3 worldDirection, bool immediate = false)
        {
            if (worldDirection.sqrMagnitude > 0.0001f)
            {
                externalAimDir = worldDirection.normalized;
                hasExternalAimDir = true;

                if (immediate && isGunnerActive && (vehicleHealth == null || !vehicleHealth.IsDestroyed))
                {
                    UpdateGunAim(true);
                }
            }
        }

        private void ResolveBulletPrefabFallback()
        {
            if (occupantPlayer != null)
            {
                var playerAttack = occupantPlayer.GetComponent<PlayerAttack>();
                if (playerAttack == null) playerAttack = occupantPlayer.GetComponentInChildren<PlayerAttack>();
                if (playerAttack != null && playerAttack.projectilePrefab != null)
                {
                    bulletPrefab = playerAttack.projectilePrefab;
                    return;
                }
            }

            var anyAttack = FindFirstObjectByType<PlayerAttack>();
            if (anyAttack != null && anyAttack.projectilePrefab != null)
            {
                bulletPrefab = anyAttack.projectilePrefab;
            }
        }

        private void Update()
        {
            if (!isGunnerActive) return;
            if (vehicleHealth != null && vehicleHealth.IsDestroyed) return;

            if (!hasExternalAimDir)
            {
                UpdateGunAim(false);
            }

            fireTimer -= Time.deltaTime;
            if (Mouse.current != null && Mouse.current.leftButton.isPressed && fireTimer <= 0f)
            {
                Fire();
                fireTimer = fireInterval;
            }
        }

        private void UpdateGunAim(bool immediate)
        {
            if (gunPivot == null) return;

            Vector3 aimDir;
            if (hasExternalAimDir)
            {
                aimDir = externalAimDir;
            }
            else
            {
                Camera cam = Camera.main;
                aimDir = cam != null
                    ? cam.transform.forward
                    : (aimReference != null ? aimReference.forward : transform.forward);
            }

            if (aimDir.sqrMagnitude < 0.0001f) return;

            // 車両ローカル空間で Yaw / Pitch を計算し、仰角を制限する
            Transform parentTransform = gunPivot.parent != null ? gunPivot.parent : vehicleRoot.transform;
            Vector3 localDir = parentTransform.InverseTransformDirection(aimDir.normalized);

            float yaw = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
            float horizontalMag = Mathf.Sqrt(localDir.x * localDir.x + localDir.z * localDir.z);
            float pitch = -Mathf.Atan2(localDir.y, horizontalMag) * Mathf.Rad2Deg;
            pitch = Mathf.Clamp(pitch, minPitch, maxPitch);

            Quaternion targetLocalRot = Quaternion.Euler(pitch, yaw, 0f);
            gunPivot.localRotation = immediate
                ? targetLocalRot
                : Quaternion.RotateTowards(
                    gunPivot.localRotation,
                    targetLocalRot,
                    aimTurnSpeed * Time.deltaTime
                );
        }

        private void Fire()
        {
            if (bulletPrefab == null)
            {
                ResolveBulletPrefabFallback();
                if (bulletPrefab == null) return;
            }

            Vector3 spawnPos = muzzlePoint != null
                ? muzzlePoint.position
                : gunPivot.position + gunPivot.forward * 0.8f + gunPivot.up * 0.1f;

            // カメラ中央の視線先を狙う
            Vector3 shootDir = gunPivot.forward;
            Camera cam = Camera.main;
            if (cam != null)
            {
                Ray ray = new Ray(cam.transform.position, cam.transform.forward);
                Vector3 targetPoint = ray.GetPoint(120f);
                if (Physics.Raycast(ray, out RaycastHit hit, 120f, ~0, QueryTriggerInteraction.Ignore))
                {
                    if (!IsSelfOrVehicle(hit.collider.gameObject))
                    {
                        targetPoint = hit.point;
                    }
                }
                Vector3 dirToTarget = (targetPoint - spawnPos).normalized;
                if (dirToTarget.sqrMagnitude > 0.001f)
                {
                    shootDir = dirToTarget;
                }
            }

            Quaternion spawnRot = Quaternion.LookRotation(shootDir);
            GameObject bulletObj = Instantiate(bulletPrefab, spawnPos, spawnRot);

            Bullet bullet = bulletObj.GetComponent<Bullet>();
            if (bullet == null) bullet = bulletObj.GetComponentInChildren<Bullet>();
            if (bullet == null) bullet = bulletObj.GetComponentInParent<Bullet>();

            if (bullet != null)
            {
                bullet.targetTag = "Enemy";
                bullet.damage = damage;
                bullet.speed = bulletSpeed;
                bullet.SetShooter(vehicleRoot);
            }

            // 搭乗中プレイヤーのコライダーにも誤射しないよう無視設定
            if (occupantPlayer != null)
            {
                Collider bulletCol = bulletObj.GetComponent<Collider>();
                if (bulletCol != null)
                {
                    foreach (Collider pCol in occupantPlayer.GetComponentsInChildren<Collider>())
                    {
                        if (pCol != null) Physics.IgnoreCollision(bulletCol, pCol, true);
                    }
                }
            }

            if (shootCue != null && shootCue.HasClips)
            {
                SoundManager.Instance.Play3D(shootCue, spawnPos);
            }
            else if (audioSource != null && shootSound != null)
            {
                audioSource.PlayOneShot(shootSound, 0.7f);
            }
        }

        private bool IsSelfOrVehicle(GameObject obj)
        {
            if (obj == null) return false;
            if (vehicleRoot != null && (obj == vehicleRoot || obj.transform.IsChildOf(vehicleRoot.transform))) return true;
            if (occupantPlayer != null && (obj == occupantPlayer || obj.transform.IsChildOf(occupantPlayer.transform))) return true;
            return false;
        }
    }
}
