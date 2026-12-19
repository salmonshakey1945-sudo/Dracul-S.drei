using UnityEngine;
using UnityEngine.InputSystem;

namespace Dracul.Vehicle
{
    /// <summary>
    /// WheelCollider を使用して M3A1 Scout Car を操縦するコントローラー
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(VehicleImpactDamage))]
    public class ScoutCarController : MonoBehaviour
    {
        [Header("Wheel Colliders")]
        [SerializeField] private WheelCollider frontLeftWheel;
        [SerializeField] private WheelCollider frontRightWheel;
        [SerializeField] private WheelCollider rearLeftWheel;
        [SerializeField] private WheelCollider rearRightWheel;

        [Header("Wheel Meshes")]
        [SerializeField] private Transform frontLeftMesh;
        [SerializeField] private Transform frontRightMesh;
        [SerializeField] private Transform rearLeftMesh;
        [SerializeField] private Transform rearRightMesh;

        [Header("Vehicle Settings")]
        [Tooltip("重心の位置（未設定の場合は自動調整）")]
        [SerializeField] private Transform centerOfMass;
        [Tooltip("最大駆動トルク")]
        [SerializeField] private float maxMotorTorque = 4500f;
        [Tooltip("馬力（駆動トルク）の倍率。スライダーで簡単にパワーを調整できます")]
        [Range(0.5f, 5f)]
        [SerializeField] private float powerMultiplier = 1f;
        [Tooltip("前進の最高速度 (km/h) ※M3A1実車は約80〜89km/h")]
        [SerializeField] private float maxSpeedKmh = 80f;
        [Tooltip("後退の最高速度 (km/h)")]
        [SerializeField] private float maxReverseSpeedKmh = 25f;
        [Tooltip("低速時の最大ステアリング角度（度）")]
        [SerializeField] private float maxSteeringAngle = 28f;
        [Tooltip("高速時の最大ステアリング角度（度）")]
        [SerializeField] private float highSpeedSteeringAngle = 12f;
        [Tooltip("ステアリングの切り返し速度（小さいほど重いハンドル感）")]
        [SerializeField] private float steeringResponseSpeed = 4.5f;
        [Tooltip("ブレーキ時の制動トルク")]
        [SerializeField] private float brakeTorque = 8000f;
        [Tooltip("アクセルを離したときのエンジンブレーキトルク")]
        [SerializeField] private float engineBrakeTorque = 400f;
        [Tooltip("非運転時・停車時の保持ブレーキトルク")]
        [SerializeField] private float idleBrakeTorque = 2500f;
        [Tooltip("走行時の車体安定用ダウンフォース係数")]
        [SerializeField] private float downforce = 150f;

        [Header("Drive Type")]
        [Tooltip("4WDにする場合はtrue（falseの場合は後輪駆動）")]
        [SerializeField] private bool isFourWheelDrive = true;

        private Rigidbody rb;
        private bool isDriving = false;
        private bool isDestroyed = false;
        private float currentSteerAngle = 0f;

        // 元のタイヤメッシュがX軸-90度回転している場合などのオフセット補正用
        private Quaternion flRotationOffset = Quaternion.identity;
        private Quaternion frRotationOffset = Quaternion.identity;
        private Quaternion rlRotationOffset = Quaternion.identity;
        private Quaternion rrRotationOffset = Quaternion.identity;

        public bool IsDriving => isDriving;
        public bool IsDestroyed => isDestroyed;
        public bool IsBraking { get; private set; }
        public float CurrentSpeedKmh => rb != null ? rb.linearVelocity.magnitude * 3.6f : 0f;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();

            if (centerOfMass != null)
            {
                rb.centerOfMass = transform.InverseTransformPoint(centerOfMass.position);
            }
            else
            {
                // 重心を下げて横転しにくくする
                rb.centerOfMass = new Vector3(0f, 0.3f, 0f);
            }

            // メッシュの初期ローカル回転オフセットを記録
            Quaternion invRootRot = Quaternion.Inverse(transform.rotation);
            if (frontLeftMesh != null) flRotationOffset = invRootRot * frontLeftMesh.rotation;
            if (frontRightMesh != null) frRotationOffset = invRootRot * frontRightMesh.rotation;
            if (rearLeftMesh != null) rlRotationOffset = invRootRot * rearLeftMesh.rotation;
            if (rearRightMesh != null) rrRotationOffset = invRootRot * rearRightMesh.rotation;
        }

        /// <summary>
        /// 運転状態の切り替え
        /// </summary>
        public void SetDriving(bool driving)
        {
            if (isDestroyed && driving) return;

            isDriving = driving;
            if (!isDriving)
            {
                // 降車時はステアリングを戻し、ブレーキを掛ける
                ApplySteer(0f);
                ApplyMotor(0f);
                ApplyBrake(idleBrakeTorque);
            }
        }

        /// <summary>
        /// 車両大破時の制御停止
        /// </summary>
        public void SetDestroyed(bool destroyed)
        {
            isDestroyed = destroyed;
            if (isDestroyed)
            {
                isDriving = false;
                currentSteerAngle = 0f;
                ApplySteer(0f);
                ApplyMotor(0f);
                ApplyBrake(idleBrakeTorque);
            }
        }

        private void FixedUpdate()
        {
            if (!isDriving)
            {
                IsBraking = false;
                currentSteerAngle = 0f;
                ApplySteer(0f);
                ApplyMotor(0f);
                ApplyBrake(idleBrakeTorque);
                return;
            }

            ReadInput(out float throttle, out float steer, out bool isBraking);

            // 現在の車速 (km/h) と進行方向速度
            float forwardSpeed = Vector3.Dot(rb.linearVelocity, transform.forward);
            float speedKmh = rb.linearVelocity.magnitude * 3.6f;

            // 速度に応じたステアリング舵角制限 + 重厚な切り返し補間
            float speedRatio = Mathf.Clamp01(speedKmh / Mathf.Max(1f, maxSpeedKmh));
            float allowedSteerAngle = Mathf.Lerp(maxSteeringAngle, highSpeedSteeringAngle, speedRatio);
            float targetSteerAngle = steer * allowedSteerAngle;
            currentSteerAngle = Mathf.MoveTowards(currentSteerAngle, targetSteerAngle, steeringResponseSpeed * maxSteeringAngle * Time.fixedDeltaTime);
            ApplySteer(currentSteerAngle);

            // 走行安定性のためのダウンフォース
            if (speedKmh > 5f)
            {
                rb.AddForce(-transform.up * (downforce * rb.linearVelocity.magnitude), ForceMode.Force);
            }

            if (isBraking)
            {
                IsBraking = true;
                ApplyMotor(0f);
                ApplyBrake(brakeTorque);
                return;
            }

            // アクセル入力と進行方向が逆（減速・切り返し）の場合はブレーキを優先して重く止まる
            bool isReversingDirection = (throttle > 0.1f && forwardSpeed < -1.0f) || (throttle < -0.1f && forwardSpeed > 1.0f);
            if (isReversingDirection)
            {
                IsBraking = true;
                ApplyMotor(0f);
                ApplyBrake(brakeTorque * 0.8f);
                return;
            }

            IsBraking = false;

            if (Mathf.Abs(throttle) < 0.05f)
            {
                // アクセルオフ時はエンジンブレーキ
                ApplyMotor(0f);
                ApplyBrake(engineBrakeTorque);
                return;
            }

            ApplyBrake(0f);

            // 最高速度リミッター（上限に近づくと滑らかにトルクを絞る）
            float torqueLimitFactor = 1f;
            if (throttle > 0f)
            {
                float forwardKmh = Mathf.Max(0f, forwardSpeed * 3.6f);
                if (forwardKmh >= maxSpeedKmh)
                    torqueLimitFactor = 0f;
                else if (forwardKmh > maxSpeedKmh * 0.85f)
                    torqueLimitFactor = Mathf.InverseLerp(maxSpeedKmh, maxSpeedKmh * 0.85f, forwardKmh);
            }
            else if (throttle < 0f)
            {
                float reverseKmh = Mathf.Max(0f, -forwardSpeed * 3.6f);
                if (reverseKmh >= maxReverseSpeedKmh)
                    torqueLimitFactor = 0f;
                else if (reverseKmh > maxReverseSpeedKmh * 0.8f)
                    torqueLimitFactor = Mathf.InverseLerp(maxReverseSpeedKmh, maxReverseSpeedKmh * 0.8f, reverseKmh);
            }

            ApplyMotor(throttle * maxMotorTorque * powerMultiplier * torqueLimitFactor);
        }

        private void Update()
        {
            if (isDestroyed) return;

            // タイヤの見た目を WheelCollider の物理位置・回転に同期
            UpdateWheelVisual(frontLeftWheel, frontLeftMesh, flRotationOffset);
            UpdateWheelVisual(frontRightWheel, frontRightMesh, frRotationOffset);
            UpdateWheelVisual(rearLeftWheel, rearLeftMesh, rlRotationOffset);
            UpdateWheelVisual(rearRightWheel, rearRightMesh, rrRotationOffset);
        }

        private void ReadInput(out float throttle, out float steer, out bool isBraking)
        {
            throttle = 0f;
            steer = 0f;
            isBraking = false;

            if (Keyboard.current == null) return;

            if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed)
                throttle += 1f;
            if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed)
                throttle -= 1f;

            if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed)
                steer += 1f;
            if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed)
                steer -= 1f;

            isBraking = Keyboard.current.spaceKey.isPressed;
        }

        private void ApplySteer(float angle)
        {
            if (frontLeftWheel != null) frontLeftWheel.steerAngle = angle;
            if (frontRightWheel != null) frontRightWheel.steerAngle = angle;
        }

        private void ApplyMotor(float torque)
        {
            if (rearLeftWheel != null) rearLeftWheel.motorTorque = torque;
            if (rearRightWheel != null) rearRightWheel.motorTorque = torque;

            if (isFourWheelDrive)
            {
                if (frontLeftWheel != null) frontLeftWheel.motorTorque = torque;
                if (frontRightWheel != null) frontRightWheel.motorTorque = torque;
            }
        }

        private void ApplyBrake(float torque)
        {
            if (frontLeftWheel != null) frontLeftWheel.brakeTorque = torque;
            if (frontRightWheel != null) frontRightWheel.brakeTorque = torque;
            if (rearLeftWheel != null) rearLeftWheel.brakeTorque = torque;
            if (rearRightWheel != null) rearRightWheel.brakeTorque = torque;
        }

        private void UpdateWheelVisual(WheelCollider collider, Transform mesh, Quaternion rotationOffset)
        {
            if (collider == null || mesh == null) return;

            collider.GetWorldPose(out Vector3 pos, out Quaternion rot);
            mesh.position = pos;
            mesh.rotation = rot * rotationOffset;
        }
    }
}
