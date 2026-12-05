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
        [SerializeField] private float maxMotorTorque = 1500f;
        [Tooltip("最大ステアリング角度（度）")]
        [SerializeField] private float maxSteeringAngle = 30f;
        [Tooltip("ブレーキ時の制動トルク")]
        [SerializeField] private float brakeTorque = 3000f;
        [Tooltip("非運転時・停車時の保持ブレーキトルク")]
        [SerializeField] private float idleBrakeTorque = 1000f;

        [Header("Drive Type")]
        [Tooltip("4WDにする場合はtrue（falseの場合は後輪駆動）")]
        [SerializeField] private bool isFourWheelDrive = true;

        private Rigidbody rb;
        private bool isDriving = false;

        // 元のタイヤメッシュがX軸-90度回転している場合などのオフセット補正用
        private Quaternion flRotationOffset = Quaternion.identity;
        private Quaternion frRotationOffset = Quaternion.identity;
        private Quaternion rlRotationOffset = Quaternion.identity;
        private Quaternion rrRotationOffset = Quaternion.identity;

        public bool IsDriving => isDriving;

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
            isDriving = driving;
            if (!isDriving)
            {
                // 降車時はステアリングを戻し、ブレーキを掛ける
                ApplySteer(0f);
                ApplyMotor(0f);
                ApplyBrake(idleBrakeTorque);
            }
        }

        private void FixedUpdate()
        {
            if (!isDriving)
            {
                ApplyMotor(0f);
                ApplyBrake(idleBrakeTorque);
                return;
            }

            ReadInput(out float throttle, out float steer, out bool isBraking);

            ApplySteer(steer * maxSteeringAngle);

            if (isBraking)
            {
                ApplyMotor(0f);
                ApplyBrake(brakeTorque);
            }
            else
            {
                ApplyBrake(0f);
                ApplyMotor(throttle * maxMotorTorque);
            }
        }

        private void Update()
        {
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
