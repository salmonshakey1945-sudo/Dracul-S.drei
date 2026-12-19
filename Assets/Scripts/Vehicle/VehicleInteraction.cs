using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Cinemachine;
using Dracul.Player;
using Dracul.UI;

namespace Dracul.Vehicle
{
    /// <summary>
    /// 車両の近くで G キーを 2 秒長押しして乗車・降車を行うスクリプト
    /// </summary>
    [RequireComponent(typeof(ScoutCarController))]
    public class VehicleInteraction : MonoBehaviour
    {
        [Header("Interaction Settings")]
        [Tooltip("乗車可能と判定する車体からの距離（m）")]
        [SerializeField] private float interactDistance = 2.5f;
        [Tooltip("乗車・降車に必要な G キー長押し時間（秒）")]
        [SerializeField] private float holdDuration = 2.0f;
        [Tooltip("搭乗時にプレイヤーが座る位置（未設定の場合は子オブジェクト 'Cockpit' を自動検索）")]
        [SerializeField] private Transform cockpitSeat;
        [Tooltip("F2キーで後方の機関銃を撃つ際の立ち位置（未設定の場合は 'GunnerStandPoint' を自動検索）")]
        [SerializeField] private Transform gunnerStandPoint;
        [Tooltip("車両に設置された機関銃スクリプト（未設定時は自動取得）")]
        [SerializeField] private VehicleMountedGun mountedGun;
        [Tooltip("銃座で機関銃の後ろに立つ距離（m）")]
        [SerializeField] private float gunnerDistanceFromGun = 0.65f;
        [Tooltip("降車時にプレイヤーを配置する位置")]
        [SerializeField] private Transform exitPoint;
        [Tooltip("逆側にも障害物がある場合の予備降車位置")]
        [SerializeField] private Transform altExitPoint;

        [Header("Player Reference")]
        [Tooltip("プレイヤーオブジェクト（未設定の場合は Player タグから自動取得）")]
        [SerializeField] private GameObject playerObject;

        [Header("Camera Settings")]
        [Tooltip("乗車中にカメラが追従するターゲット（未設定の場合はこの車両自身）")]
        [SerializeField] private Transform cameraTarget;
        [Tooltip("CinemachineThirdPersonFollow 使用時の車両カメラ距離")]
        [SerializeField] private float vehicleCameraDistance = 7.0f;
        [Tooltip("銃座（F2）時のプレイヤー視点カメラ距離（近すぎると車体にめり込むため調整用）")]
        [SerializeField] private float gunnerCameraDistance = 3.0f;
        [Tooltip("銃座（F2）時のカメラ位置オフセット（銃の右上後方から見やすくする）")]
        [SerializeField] private Vector3 gunnerShoulderOffset = new Vector3(0.8f, 0.75f, 0f);
        [Tooltip("マウス視点回転の感度")]
        [SerializeField] private float cameraLookSensitivity = 0.15f;
        [Tooltip("Cinemachine が無いシーン用のフォールバックカメラ")]
        [SerializeField] private Camera fallbackCarCamera;

        [Header("UI")]
        [Tooltip("画面下部に長押しプログレスの簡易表示を行うか")]
        [SerializeField] private bool showSimplePrompt = true;

        private enum VehicleSeat { Driver, Gunner }

        private ScoutCarController carController;
        private VehicleHealth vehicleHealth;
        private Collider[] vehicleColliders;

        private bool isOccupied = false;
        private VehicleSeat currentSeat = VehicleSeat.Driver;
        private bool isPlayerInRange = false;
        private bool waitForKeyRelease = false;
        private bool hasLoggedHoldStart = false;
        private float holdTimer = 0f;

        // Cinemachine 復元用
        private CinemachineCamera activeCinemachineCam;
        private CinemachineThirdPersonFollow thirdPersonFollow;
        private Transform originalTrackingTarget;
        private float originalCameraDistance;
        private Vector3 originalShoulderOffset;
        private bool originalAvoidObstaclesEnabled;
        private LayerMask originalCollisionFilter;
        private Camera originalMainCamera;
        private Vector3 originalFallbackCamLocalPos;
        private Quaternion originalFallbackCamLocalRot;

        // 車両カメラターゲット回転用
        private float camYaw;
        private float camPitch = 15f;
        private Vector3 originalCameraTargetLocalPos;

        // 搭乗中のプレイヤー状態復元用
        private Transform originalPlayerParent;
        private readonly List<Behaviour> disabledPlayerBehaviours = new List<Behaviour>();
        private readonly List<Collider> disabledPlayerColliders = new List<Collider>();
        private readonly List<Collider> ignoredPlayerColliders = new List<Collider>();
        private CapsuleCollider occupiedPlayerHitbox;
        private Rigidbody playerRigidbody;
        private bool originalPlayerKinematic;
        private PlayerSittingPose playerSittingPose;
        private PlayerStats cachedPlayerStats;

        private void Awake()
        {
            carController = GetComponent<ScoutCarController>();
            vehicleHealth = GetComponent<VehicleHealth>();
            vehicleColliders = GetComponentsInChildren<Collider>();

            if (cockpitSeat == null)
            {
                cockpitSeat = FindChildRecursive(transform, "Cockpit");
            }

            if (gunnerStandPoint == null)
            {
                gunnerStandPoint = FindChildRecursive(transform, "GunnerStandPoint");
            }

            if (mountedGun == null)
            {
                mountedGun = GetComponentInChildren<VehicleMountedGun>();
            }
            if (mountedGun == null)
            {
                Transform installPoint = FindChildRecursive(transform, "Installation points");
                if (installPoint != null)
                {
                    mountedGun = installPoint.gameObject.AddComponent<VehicleMountedGun>();
                }
            }

            if (cameraTarget == null)
            {
                cameraTarget = transform;
            }
            else if (cameraTarget != transform)
            {
                originalCameraTargetLocalPos = cameraTarget.localPosition;
            }

            if (fallbackCarCamera != null)
            {
                fallbackCarCamera.enabled = false;
                originalFallbackCamLocalPos = fallbackCarCamera.transform.localPosition;
                originalFallbackCamLocalRot = fallbackCarCamera.transform.localRotation;
            }
        }

        private Transform FindChildRecursive(Transform parent, string targetName)
        {
            foreach (Transform child in parent)
            {
                if (child.name == targetName) return child;
                Transform found = FindChildRecursive(child, targetName);
                if (found != null) return found;
            }
            return null;
        }

        private void Start()
        {
            FindPlayerIfNeeded();
        }

        private void Update()
        {
            if (Keyboard.current == null) return;

            FindPlayerIfNeeded();

            // 搭乗中にプレイヤーが死亡した場合、車両の運転を停止して降車させ（操作系は復元しない）カメラを戻す
            if (isOccupied && IsPlayerDead())
            {
                HandlePlayerDeathInVehicle();
                return;
            }

            if (IsPlayerDead())
            {
                isPlayerInRange = false;
                ResetHold();
                return;
            }

            if (!isOccupied)
            {
                isPlayerInRange = CheckPlayerInRange();
            }
            else
            {
                isPlayerInRange = true;
                HandleSeatSwitchInput();
            }

            HandleHoldInput();
        }

        private void LateUpdate()
        {
            if (!isOccupied || IsPlayerDead()) return;

            UpdateVehicleCameraRotation();

            if (currentSeat == VehicleSeat.Gunner)
            {
                if (playerObject != null)
                {
                    UpdateGunnerOrbitPosition();
                }

                UpdateGunnerCameraTargetPosition();

                if (mountedGun != null)
                {
                    Vector3 aimDir = Quaternion.Euler(camPitch, camYaw, 0f) * Vector3.forward;
                    mountedGun.SetAimDirection(aimDir, true);
                }
            }
        }

        private bool IsPlayerDead()
        {
            if (playerObject == null) return false;
            if (cachedPlayerStats == null)
            {
                cachedPlayerStats = playerObject.GetComponent<PlayerStats>();
                if (cachedPlayerStats == null) cachedPlayerStats = playerObject.GetComponentInChildren<PlayerStats>();
                if (cachedPlayerStats == null) cachedPlayerStats = playerObject.GetComponentInParent<PlayerStats>();
            }
            return cachedPlayerStats != null && cachedPlayerStats.IsDead;
        }

        private void HandlePlayerDeathInVehicle()
        {
            isOccupied = false;
            isPlayerInRange = false;
            ResetHold();

            carController.SetDriving(false);

            if (mountedGun != null)
            {
                mountedGun.SetActiveGunner(false);
            }

            if (vehicleHealth != null)
            {
                vehicleHealth.SetOccupant(null);
            }

            if (occupiedPlayerHitbox != null)
            {
                occupiedPlayerHitbox.enabled = false;
            }

            if (playerSittingPose != null)
            {
                playerSittingPose.SetSitting(false);
            }

            RestorePlayerCamera();

            // 死亡済みプレイヤーを車両の親子から外すが、操作スクリプト・メインコライダーは再有効化しない
            if (playerObject != null)
            {
                playerObject.transform.SetParent(originalPlayerParent, true);
            }
        }

        private void FindPlayerIfNeeded()
        {
            if (playerObject != null) return;

            GameObject tagged = GameObject.FindGameObjectWithTag("Player");
            if (tagged != null)
            {
                playerObject = tagged;
                return;
            }

            var tpc = FindFirstObjectByType<StarterAssets.ThirdPersonController>();
            if (tpc != null)
            {
                playerObject = tpc.gameObject;
            }
        }

        private bool CheckPlayerInRange()
        {
            if (vehicleHealth != null && vehicleHealth.IsDestroyed) return false;
            if (playerObject == null || !playerObject.activeInHierarchy) return false;

            Vector3 playerPos = playerObject.transform.position;

            // 車体コライダー表面からの最短距離で判定（WheelColliderや非Convex MeshColliderはClosestPoint非対応のため除外）
            float minDist = float.MaxValue;
            foreach (var col in vehicleColliders)
            {
                if (col == null || !col.enabled || col.isTrigger) continue;
                if (col is WheelCollider) continue;
                if (col is MeshCollider mc && !mc.convex) continue;

                Vector3 closest = col.ClosestPoint(playerPos);
                float dist = Vector3.Distance(playerPos, closest);
                if (dist < minDist) minDist = dist;
            }

            if (minDist == float.MaxValue)
            {
                minDist = Vector3.Distance(playerPos, transform.position);
            }

            return minDist <= interactDistance;
        }

        private void HandleHoldInput()
        {
            bool gPressed = Keyboard.current.gKey.isPressed;

            // 乗車・降車直後は一度キーを離すまで次の長押しを開始しない
            if (waitForKeyRelease)
            {
                if (!gPressed)
                {
                    waitForKeyRelease = false;
                }
                return;
            }

            if (!isOccupied && !isPlayerInRange)
            {
                ResetHold();
                return;
            }

            if (gPressed)
            {
                if (!hasLoggedHoldStart)
                {
                    hasLoggedHoldStart = true;
                    MessageLogUI.AddLog(isOccupied
                        ? "降車準備中...（Gキーを2秒長押し）"
                        : "乗車準備中...（Gキーを2秒長押し）");
                }

                holdTimer += Time.deltaTime;
                if (holdTimer >= holdDuration)
                {
                    waitForKeyRelease = true;
                    ResetHold();

                    if (isOccupied)
                    {
                        ExitVehicle();
                    }
                    else
                    {
                        EnterVehicle();
                    }
                }
            }
            else
            {
                ResetHold();
            }
        }

        private void ResetHold()
        {
            holdTimer = 0f;
            hasLoggedHoldStart = false;
        }

        private void EnterVehicle()
        {
            if (playerObject == null) return;
            if (vehicleHealth != null && vehicleHealth.IsDestroyed) return;

            isOccupied = true;

            // プレイヤーの操作系・物理干渉を一時無効化し、Cockpit 位置に座らせる
            DisablePlayerControlAndPhysics();

            originalPlayerParent = playerObject.transform.parent;
            if (cockpitSeat != null)
            {
                playerObject.transform.SetParent(cockpitSeat, false);
                playerObject.transform.localPosition = Vector3.zero;
                playerObject.transform.localRotation = Quaternion.identity;
            }
            else
            {
                playerObject.transform.SetParent(transform, true);
                Debug.LogWarning("[VehicleInteraction] Cockpit が見つからないため、車両ルートに配置しました。");
            }

            // 座りポーズコンポーネントを取得
            playerSittingPose = playerObject.GetComponent<PlayerSittingPose>();
            if (playerSittingPose == null)
            {
                playerSittingPose = playerObject.AddComponent<PlayerSittingPose>();
            }

            // カメラを車両追従へ切り替え
            SwitchToVehicleCamera();

            // 最初は操縦席から開始
            SwitchToSeat(VehicleSeat.Driver);

            // 車両HPバー表示のため搭乗者を通知
            if (vehicleHealth != null)
            {
                PlayerStats stats = playerObject.GetComponent<PlayerStats>();
                if (stats == null) stats = playerObject.GetComponentInChildren<PlayerStats>();
                if (stats == null) stats = playerObject.GetComponentInParent<PlayerStats>();
                vehicleHealth.SetOccupant(stats);
            }

            MessageLogUI.AddLog("M3A1 Scout Car に乗車しました（WASD: 運転 / F1: 操縦席 / F2: 後方機銃 / G長押し: 降車）");
        }

        private void HandleSeatSwitchInput()
        {
            if (Keyboard.current == null) return;

            if (Keyboard.current.f1Key.wasPressedThisFrame && currentSeat != VehicleSeat.Driver)
            {
                SwitchToSeat(VehicleSeat.Driver);
            }
            else if (Keyboard.current.f2Key.wasPressedThisFrame && currentSeat != VehicleSeat.Gunner)
            {
                SwitchToSeat(VehicleSeat.Gunner);
            }
        }

        private void SwitchToSeat(VehicleSeat targetSeat)
        {
            if (playerObject == null) return;
            currentSeat = targetSeat;

            if (targetSeat == VehicleSeat.Driver)
            {
                if (cockpitSeat != null)
                {
                    playerObject.transform.SetParent(cockpitSeat, false);
                    playerObject.transform.localPosition = Vector3.zero;
                    playerObject.transform.localRotation = Quaternion.identity;
                }
                else
                {
                    playerObject.transform.SetParent(transform, true);
                }

                if (playerSittingPose != null)
                {
                    playerSittingPose.SetSitting(true);
                }

                if (mountedGun != null)
                {
                    mountedGun.SetActiveGunner(false);
                }

                // 操縦席にいる間だけ運転可能（大破時は ScoutCarController 側で無視される）
                carController.SetDriving(true);
                SetCameraMode(false);
                MessageLogUI.AddLog("操縦席に移動しました（WASD: 運転 / F2: 機銃へ）");
            }
            else // Gunner
            {
                // 操縦席にいない場合は車を操作できない
                carController.SetDriving(false);
                SetCameraMode(true);

                // 車両ローカル空間で位置を更新するため車両ルートの子にする
                playerObject.transform.SetParent(transform, false);
                UpdateGunnerOrbitPosition();

                // 銃座では立つポーズに戻す
                if (playerSittingPose != null)
                {
                    playerSittingPose.SetSitting(false);
                }

                if (mountedGun != null)
                {
                    mountedGun.SetActiveGunner(true, cameraTarget, playerObject);
                }

                MessageLogUI.AddLog("後方機銃（銃座）に立ちました（左クリック: 射撃 / F1: 操縦席へ）");
            }
        }

        /// <summary>
        /// カメラの水平向き(camYaw)に合わせて、プレイヤーを機関銃の反対側へ円軌道で移動・回転させます。
        /// </summary>
        private void UpdateGunnerOrbitPosition()
        {
            if (playerObject == null) return;

            Vector3 fallbackLocalPos = gunnerStandPoint != null
                ? transform.InverseTransformPoint(gunnerStandPoint.position)
                : new Vector3(-0.071f, 1.0f, -2.0f);

            if (mountedGun == null)
            {
                mountedGun = GetComponentInChildren<VehicleMountedGun>();
            }

            // camYaw から水平方向を直接計算し、gunPivot との循環参照を防ぐ
            Vector3 aimHorizWorld = Quaternion.Euler(0f, camYaw, 0f) * Vector3.forward;
            Vector3 horizLocal = transform.InverseTransformDirection(aimHorizWorld);
            horizLocal.y = 0f;
            if (horizLocal.sqrMagnitude < 0.0001f)
            {
                horizLocal = Vector3.forward;
            }
            else
            {
                horizLocal.Normalize();
            }

            if (mountedGun != null && mountedGun.GunPivot != null)
            {
                Vector3 pivotLocalPos = transform.InverseTransformPoint(mountedGun.GunPivot.position);
                Vector3 targetLocalPos = new Vector3(pivotLocalPos.x, fallbackLocalPos.y, pivotLocalPos.z) - horizLocal * gunnerDistanceFromGun;
                playerObject.transform.localPosition = targetLocalPos;
                playerObject.transform.localRotation = Quaternion.LookRotation(horizLocal, Vector3.up);
            }
            else
            {
                playerObject.transform.localPosition = fallbackLocalPos;
                playerObject.transform.localRotation = Quaternion.LookRotation(horizLocal, Vector3.up);
            }
        }

        private void ExitVehicle()
        {
            if (playerObject == null) return;

            isOccupied = false;

            // 車両操作と機銃操作を無効化
            carController.SetDriving(false);
            if (mountedGun != null)
            {
                mountedGun.SetActiveGunner(false);
            }
            currentSeat = VehicleSeat.Driver;

            // 車両HPバーを非表示にし、搭乗者情報を解除
            if (vehicleHealth != null)
            {
                vehicleHealth.SetOccupant(null);
            }

            // 座りポーズを解除
            if (playerSittingPose != null)
            {
                playerSittingPose.SetSitting(false);
            }

            // カメラをプレイヤーへ戻す
            RestorePlayerCamera();

            // 親子付けを解除して降車位置へ移動
            playerObject.transform.SetParent(originalPlayerParent, true);
            playerObject.transform.position = GetSafeExitPosition();
            playerObject.transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);

            // プレイヤーの操作系・物理を復元
            RestorePlayerControlAndPhysics();

            MessageLogUI.AddLog("M3A1 Scout Car から降車しました");
        }

        private void DisablePlayerControlAndPhysics()
        {
            disabledPlayerBehaviours.Clear();
            disabledPlayerColliders.Clear();

            // 移動・入力・インタラクト系スクリプトを一時停止
            TryDisableBehaviour(playerObject.GetComponent<StarterAssets.ThirdPersonController>());
            TryDisableBehaviour(playerObject.GetComponent<PlayerController>());
            TryDisableBehaviour(playerObject.GetComponent<Dracul.Player.PlayerInteract>());
            TryDisableBehaviour(playerObject.GetComponent<Dracul.Player.GunIKController>());
            TryDisableBehaviour(playerObject.GetComponent<PlayerInput>());
            TryDisableBehaviour(playerObject.GetComponent("PlayerAttack") as Behaviour);
            TryDisableBehaviour(playerObject.GetComponent("StarterAssetsInputs") as Behaviour);

            // 車両コライダーとの衝突だけを無視し、敵の弾がプレイヤーに直接当たる判定は維持する
            // （CharacterController は物理移動と干渉するため無効化）
            ignoredPlayerColliders.Clear();
            bool hasActiveCollider = false;
            foreach (Collider col in playerObject.GetComponentsInChildren<Collider>())
            {
                if (col == null || !col.enabled) continue;

                if (col is CharacterController)
                {
                    col.enabled = false;
                    disabledPlayerColliders.Add(col);
                }
                else
                {
                    foreach (Collider vCol in vehicleColliders)
                    {
                        if (vCol != null)
                        {
                            Physics.IgnoreCollision(col, vCol, true);
                        }
                    }
                    ignoredPlayerColliders.Add(col);
                    hasActiveCollider = true;
                }
            }

            // CharacterController しか無いプレイヤーの場合、搭乗中も弾が当たるようトリガー用ヒットボックスを有効化
            if (!hasActiveCollider)
            {
                if (occupiedPlayerHitbox == null)
                {
                    occupiedPlayerHitbox = playerObject.AddComponent<CapsuleCollider>();
                    occupiedPlayerHitbox.isTrigger = true;
                    occupiedPlayerHitbox.radius = 0.45f;
                    occupiedPlayerHitbox.height = 1.7f;
                    occupiedPlayerHitbox.center = new Vector3(0f, 0.9f, 0f);
                }
                occupiedPlayerHitbox.enabled = true;
            }

            playerRigidbody = playerObject.GetComponent<Rigidbody>();
            if (playerRigidbody != null)
            {
                originalPlayerKinematic = playerRigidbody.isKinematic;
                playerRigidbody.isKinematic = true;
            }

            // アニメーターがある場合は移動速度を0にリセットして待機状態にする
            Animator anim = playerObject.GetComponentInChildren<Animator>();
            if (anim != null)
            {
                anim.SetFloat("Speed", 0f);
                anim.SetFloat("MotionSpeed", 0f);
            }
        }

        private void RestorePlayerControlAndPhysics()
        {
            if (occupiedPlayerHitbox != null)
            {
                occupiedPlayerHitbox.enabled = false;
            }

            if (playerRigidbody != null)
            {
                playerRigidbody.isKinematic = originalPlayerKinematic;
                playerRigidbody = null;
            }

            foreach (Collider col in ignoredPlayerColliders)
            {
                if (col == null) continue;
                foreach (Collider vCol in vehicleColliders)
                {
                    if (vCol != null)
                    {
                        Physics.IgnoreCollision(col, vCol, false);
                    }
                }
            }
            ignoredPlayerColliders.Clear();

            foreach (Collider col in disabledPlayerColliders)
            {
                if (col != null) col.enabled = true;
            }
            disabledPlayerColliders.Clear();

            foreach (Behaviour behaviour in disabledPlayerBehaviours)
            {
                if (behaviour != null) behaviour.enabled = true;
            }
            disabledPlayerBehaviours.Clear();
        }

        private void TryDisableBehaviour(Behaviour behaviour)
        {
            if (behaviour != null && behaviour.enabled)
            {
                behaviour.enabled = false;
                disabledPlayerBehaviours.Add(behaviour);
            }
        }

        private Vector3 GetSafeExitPosition()
        {
            Vector3 candidate = exitPoint != null
                ? exitPoint.position
                : transform.position + transform.right * -2.2f + Vector3.up * 0.5f;

            // 地面の少し上からレイキャストして接地させる
            if (Physics.Raycast(candidate + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 5f))
            {
                return hit.point + Vector3.up * 0.1f;
            }

            if (altExitPoint != null)
            {
                return altExitPoint.position;
            }

            return candidate;
        }

        private void SwitchToVehicleCamera()
        {
            camYaw = transform.eulerAngles.y;
            camPitch = 15f;
            if (cameraTarget != transform)
            {
                cameraTarget.rotation = Quaternion.Euler(camPitch, camYaw, 0f);
            }

            activeCinemachineCam = FindFirstObjectByType<CinemachineCamera>();
            if (activeCinemachineCam != null)
            {
                originalTrackingTarget = activeCinemachineCam.Target.TrackingTarget;
                activeCinemachineCam.Target.TrackingTarget = cameraTarget;
                activeCinemachineCam.Follow = cameraTarget;

                thirdPersonFollow = activeCinemachineCam.GetComponentInChildren<CinemachineThirdPersonFollow>(true);
                if (thirdPersonFollow != null)
                {
                    originalCameraDistance = thirdPersonFollow.CameraDistance;
                    originalShoulderOffset = thirdPersonFollow.ShoulderOffset;
                    originalAvoidObstaclesEnabled = thirdPersonFollow.AvoidObstacles.Enabled;
                    originalCollisionFilter = thirdPersonFollow.AvoidObstacles.CollisionFilter;
                    thirdPersonFollow.AvoidObstacles.Enabled = false;
                    thirdPersonFollow.AvoidObstacles.CollisionFilter = 0;
                    thirdPersonFollow.CameraDistance = vehicleCameraDistance;
                }
                return;
            }

            // CinemachineCamera が無い場合のフォールバック
            if (fallbackCarCamera != null)
            {
                originalMainCamera = Camera.main;
                if (originalMainCamera != null) originalMainCamera.enabled = false;
                fallbackCarCamera.enabled = true;
            }
        }

        private void SetCameraMode(bool usePlayerView)
        {
            if (activeCinemachineCam != null)
            {
                activeCinemachineCam.Target.TrackingTarget = cameraTarget;
                activeCinemachineCam.Follow = cameraTarget;

                if (usePlayerView)
                {
                    UpdateGunnerCameraTargetPosition();
                    if (thirdPersonFollow != null)
                    {
                        thirdPersonFollow.CameraDistance = gunnerCameraDistance;
                        thirdPersonFollow.ShoulderOffset = gunnerShoulderOffset;
                    }
                }
                else
                {
                    if (cameraTarget != null && cameraTarget != transform)
                    {
                        cameraTarget.localPosition = originalCameraTargetLocalPos;
                    }
                    if (thirdPersonFollow != null)
                    {
                        thirdPersonFollow.CameraDistance = vehicleCameraDistance;
                        thirdPersonFollow.ShoulderOffset = originalShoulderOffset;
                    }
                }
                return;
            }

            if (fallbackCarCamera != null)
            {
                if (originalMainCamera != null)
                {
                    originalMainCamera.enabled = false;
                }
                fallbackCarCamera.enabled = true;

                if (usePlayerView)
                {
                    UpdateGunnerCameraTargetPosition();
                    fallbackCarCamera.transform.localPosition = new Vector3(
                        gunnerShoulderOffset.x,
                        gunnerShoulderOffset.y,
                        -gunnerCameraDistance
                    );
                    fallbackCarCamera.transform.localRotation = Quaternion.identity;
                }
                else
                {
                    if (cameraTarget != null && cameraTarget != transform)
                    {
                        cameraTarget.localPosition = originalCameraTargetLocalPos;
                    }
                    fallbackCarCamera.transform.localPosition = originalFallbackCamLocalPos;
                    fallbackCarCamera.transform.localRotation = originalFallbackCamLocalRot;
                }
            }
        }

        private void UpdateGunnerCameraTargetPosition()
        {
            if (cameraTarget == null || cameraTarget == transform) return;

            if (mountedGun != null && mountedGun.GunPivot != null)
            {
                cameraTarget.position = mountedGun.GunPivot.position;
            }
            else if (gunnerStandPoint != null)
            {
                cameraTarget.position = gunnerStandPoint.position + Vector3.up * 1.4f;
            }
        }

        private void RestorePlayerCamera()
        {
            if (cameraTarget != null && cameraTarget != transform)
            {
                cameraTarget.localPosition = originalCameraTargetLocalPos;
            }

            if (activeCinemachineCam != null)
            {
                if (originalTrackingTarget != null)
                {
                    activeCinemachineCam.Target.TrackingTarget = originalTrackingTarget;
                }
                if (thirdPersonFollow != null)
                {
                    thirdPersonFollow.CameraDistance = originalCameraDistance;
                    thirdPersonFollow.ShoulderOffset = originalShoulderOffset;
                    thirdPersonFollow.AvoidObstacles.Enabled = originalAvoidObstaclesEnabled;
                    thirdPersonFollow.AvoidObstacles.CollisionFilter = originalCollisionFilter;
                }
                activeCinemachineCam = null;
                thirdPersonFollow = null;
                return;
            }

            if (fallbackCarCamera != null)
            {
                fallbackCarCamera.enabled = false;
                fallbackCarCamera.transform.localPosition = originalFallbackCamLocalPos;
                fallbackCarCamera.transform.localRotation = originalFallbackCamLocalRot;
                if (originalMainCamera != null) originalMainCamera.enabled = true;
            }
        }

        private void UpdateVehicleCameraRotation()
        {
            if (Mouse.current == null) return;

            Vector2 delta = Mouse.current.delta.ReadValue();
            camYaw += delta.x * cameraLookSensitivity;
            camPitch -= delta.y * cameraLookSensitivity;
            camPitch = Mathf.Clamp(camPitch, -40f, 35f);

            if (cameraTarget != null && cameraTarget != transform)
            {
                cameraTarget.rotation = Quaternion.Euler(camPitch, camYaw, 0f);
            }
        }

        private void OnGUI()
        {
            if (!showSimplePrompt) return;
            if (IsPlayerDead()) return;

            if (!isOccupied && !isPlayerInRange) return;

            string label = isOccupied
                ? (currentSeat == VehicleSeat.Driver
                    ? "G長押し: 降車  [F2: 機銃へ]"
                    : "G長押し: 降車  [F1: 操縦席 / 左クリック: 射撃]")
                : "Gキー長押しで乗車";

            float width = isOccupied ? 340f : 260f;
            float height = 44f;
            Rect boxRect = new Rect((Screen.width - width) * 0.5f, Screen.height - 90f, width, height);

            GUI.Box(boxRect, label);

            if (holdTimer > 0f)
            {
                float progress = Mathf.Clamp01(holdTimer / holdDuration);
                Rect barBg = new Rect(boxRect.x + 12f, boxRect.y + 24f, width - 24f, 10f);
                Rect barFill = new Rect(barBg.x, barBg.y, barBg.width * progress, barBg.height);
                GUI.Box(barBg, GUIContent.none);
                GUI.DrawTexture(barFill, Texture2D.whiteTexture);
            }
        }
    }
}
