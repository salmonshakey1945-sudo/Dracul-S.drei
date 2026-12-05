using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Cinemachine;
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
        [Tooltip("マウス視点回転の感度")]
        [SerializeField] private float cameraLookSensitivity = 0.15f;
        [Tooltip("Cinemachine が無いシーン用のフォールバックカメラ")]
        [SerializeField] private Camera fallbackCarCamera;

        [Header("UI")]
        [Tooltip("画面下部に長押しプログレスの簡易表示を行うか")]
        [SerializeField] private bool showSimplePrompt = true;

        private ScoutCarController carController;
        private Collider[] vehicleColliders;

        private bool isOccupied = false;
        private bool isPlayerInRange = false;
        private bool waitForKeyRelease = false;
        private bool hasLoggedHoldStart = false;
        private float holdTimer = 0f;

        // Cinemachine 復元用
        private CinemachineCamera activeCinemachineCam;
        private CinemachineThirdPersonFollow thirdPersonFollow;
        private Transform originalTrackingTarget;
        private float originalCameraDistance;
        private Camera originalMainCamera;

        // 車両カメラターゲット回転用
        private float camYaw;
        private float camPitch = 15f;

        // 搭乗中のプレイヤー状態復元用
        private Transform originalPlayerParent;
        private readonly List<Behaviour> disabledPlayerBehaviours = new List<Behaviour>();
        private readonly List<Collider> disabledPlayerColliders = new List<Collider>();
        private Rigidbody playerRigidbody;
        private bool originalPlayerKinematic;
        private PlayerSittingPose playerSittingPose;

        private void Awake()
        {
            carController = GetComponent<ScoutCarController>();
            vehicleColliders = GetComponentsInChildren<Collider>();

            if (cockpitSeat == null)
            {
                cockpitSeat = FindChildRecursive(transform, "Cockpit");
            }

            if (cameraTarget == null)
            {
                cameraTarget = transform;
            }

            if (fallbackCarCamera != null)
            {
                fallbackCarCamera.enabled = false;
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

            if (!isOccupied)
            {
                isPlayerInRange = CheckPlayerInRange();
            }
            else
            {
                isPlayerInRange = true;
                UpdateVehicleCameraRotation();
            }

            HandleHoldInput();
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
            if (playerObject == null || !playerObject.activeInHierarchy) return false;

            Vector3 playerPos = playerObject.transform.position;

            // 車体コライダー表面からの最短距離で判定（大きい車両でも周囲どこからでも乗りやすい）
            float minDist = float.MaxValue;
            foreach (var col in vehicleColliders)
            {
                if (col == null || !col.enabled || col.isTrigger) continue;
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

            // 座りポーズを有効化
            playerSittingPose = playerObject.GetComponent<PlayerSittingPose>();
            if (playerSittingPose == null)
            {
                playerSittingPose = playerObject.AddComponent<PlayerSittingPose>();
            }
            playerSittingPose.SetSitting(true);

            // カメラを車両追従へ切り替え
            SwitchToVehicleCamera();

            // 車両操作を有効化
            carController.SetDriving(true);

            MessageLogUI.AddLog("M3A1 Scout Car に乗車しました（WASD: 運転 / Space: ブレーキ / G長押し: 降車）");
        }

        private void ExitVehicle()
        {
            if (playerObject == null) return;

            isOccupied = false;

            // 車両操作を無効化
            carController.SetDriving(false);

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

            // 車両コライダーとの衝突を防ぐためプレイヤー側のコライダーを一時無効化
            foreach (Collider col in playerObject.GetComponentsInChildren<Collider>())
            {
                if (col != null && col.enabled)
                {
                    col.enabled = false;
                    disabledPlayerColliders.Add(col);
                }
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
            if (playerRigidbody != null)
            {
                playerRigidbody.isKinematic = originalPlayerKinematic;
                playerRigidbody = null;
            }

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

                thirdPersonFollow = activeCinemachineCam.GetComponent<CinemachineThirdPersonFollow>();
                if (thirdPersonFollow != null)
                {
                    originalCameraDistance = thirdPersonFollow.CameraDistance;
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

        private void RestorePlayerCamera()
        {
            if (activeCinemachineCam != null)
            {
                if (originalTrackingTarget != null)
                {
                    activeCinemachineCam.Target.TrackingTarget = originalTrackingTarget;
                }
                if (thirdPersonFollow != null)
                {
                    thirdPersonFollow.CameraDistance = originalCameraDistance;
                }
                activeCinemachineCam = null;
                thirdPersonFollow = null;
                return;
            }

            if (fallbackCarCamera != null)
            {
                fallbackCarCamera.enabled = false;
                if (originalMainCamera != null) originalMainCamera.enabled = true;
            }
        }

        private void UpdateVehicleCameraRotation()
        {
            if (cameraTarget == transform || Mouse.current == null) return;

            Vector2 delta = Mouse.current.delta.ReadValue();
            camYaw += delta.x * cameraLookSensitivity;
            camPitch -= delta.y * cameraLookSensitivity;
            camPitch = Mathf.Clamp(camPitch, -10f, 55f);

            cameraTarget.rotation = Quaternion.Euler(camPitch, camYaw, 0f);
        }

        private void OnGUI()
        {
            if (!showSimplePrompt) return;

            if (!isOccupied && !isPlayerInRange) return;

            string label = isOccupied
                ? "Gキー長押しで降車"
                : "Gキー長押しで乗車";

            float width = 260f;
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
