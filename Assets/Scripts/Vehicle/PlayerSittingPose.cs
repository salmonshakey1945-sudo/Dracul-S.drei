using UnityEngine;

namespace Dracul.Vehicle
{
    /// <summary>
    /// 車両搭乗中にプレイヤーの Humanoid ボーンを座りポーズ（運転姿勢）に制御するコンポーネント。
    /// Animator 更新後の LateUpdate でボーンを曲げるため、既存の AnimatorController を変更せずに動作します。
    /// </summary>
    public class PlayerSittingPose : MonoBehaviour
    {
        [Header("Sitting Pose Settings")]
        [Tooltip("着座状態かどうか")]
        [SerializeField] private bool isSitting = false;

        [Tooltip("腰(Hips)の高さ調整オフセット（m）")]
        [SerializeField] private float hipHeightOffset = -0.35f;

        [Tooltip("腰(Hips)の前後調整オフセット（m）")]
        [SerializeField] private float hipForwardOffset = -0.05f;

        [Tooltip("上半身(Spine)の傾き角度（度：正で前傾、負で後傾）")]
        [SerializeField] private float spineTiltAngle = -5f;

        [Header("Leg Settings")]
        [Tooltip("太ももを前に上げる角度（度：負の値で前方）")]
        [SerializeField] private float thighRaiseAngle = -82f;

        [Tooltip("膝を下に曲げる角度（度：正の値で下方）")]
        [SerializeField] private float kneeBendAngle = 82f;

        [Tooltip("両足を少し外に開く角度（度）")]
        [SerializeField] private float legSpreadAngle = 8f;

        [Header("Arm Settings (Steering Pose)")]
        [Tooltip("上腕をハンドル方向へ前に出す角度（度：負の値で前方）")]
        [SerializeField] private float upperArmForwardAngle = -50f;

        [Tooltip("腕を内側に寄せる角度（度）")]
        [SerializeField] private float armInwardAngle = 15f;

        [Tooltip("肘を曲げる角度（度：負の値で前方上向き）")]
        [SerializeField] private float elbowBendAngle = -35f;

        private Animator animator;
        private Transform hips;
        private Transform spine;
        private Transform leftUpperLeg;
        private Transform rightUpperLeg;
        private Transform leftLowerLeg;
        private Transform rightLowerLeg;
        private Transform leftUpperArm;
        private Transform rightUpperArm;
        private Transform leftLowerArm;
        private Transform rightLowerArm;

        private void Awake()
        {
            CacheBones();
        }

        private void CacheBones()
        {
            animator = GetComponentInChildren<Animator>();
            if (animator == null || !animator.isHuman) return;

            hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            leftUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            rightUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            leftLowerLeg = animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            rightLowerLeg = animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            leftUpperArm = animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            rightUpperArm = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            leftLowerArm = animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            rightLowerArm = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
        }

        /// <summary>
        /// 座りポーズの有効・無効を切り替えます。
        /// </summary>
        public void SetSitting(bool sitting)
        {
            isSitting = sitting;
            if (isSitting && animator == null)
            {
                CacheBones();
            }
        }

        private void LateUpdate()
        {
            if (!isSitting || animator == null || !animator.enabled || !animator.isHuman) return;

            Vector3 rightAxis = transform.right;
            Vector3 upAxis = transform.up;

            // 腰の位置調整
            if (hips != null)
            {
                hips.position += transform.up * hipHeightOffset + transform.forward * hipForwardOffset;
            }

            // 上半身の傾き
            if (spine != null)
            {
                spine.rotation = Quaternion.AngleAxis(spineTiltAngle, rightAxis) * spine.rotation;
            }

            // 太もも（前方に上げて少し外に開く）
            if (leftUpperLeg != null)
            {
                leftUpperLeg.rotation = Quaternion.AngleAxis(thighRaiseAngle, rightAxis)
                                      * Quaternion.AngleAxis(-legSpreadAngle, upAxis)
                                      * leftUpperLeg.rotation;
            }
            if (rightUpperLeg != null)
            {
                rightUpperLeg.rotation = Quaternion.AngleAxis(thighRaiseAngle, rightAxis)
                                       * Quaternion.AngleAxis(legSpreadAngle, upAxis)
                                       * rightUpperLeg.rotation;
            }

            // 膝（下方向に曲げる）
            if (leftLowerLeg != null)
            {
                leftLowerLeg.rotation = Quaternion.AngleAxis(kneeBendAngle, rightAxis) * leftLowerLeg.rotation;
            }
            if (rightLowerLeg != null)
            {
                rightLowerLeg.rotation = Quaternion.AngleAxis(kneeBendAngle, rightAxis) * rightLowerLeg.rotation;
            }

            // 上腕（ハンドルへ向けて前に出し、少し内側へ）
            if (leftUpperArm != null)
            {
                leftUpperArm.rotation = Quaternion.AngleAxis(upperArmForwardAngle, rightAxis)
                                      * Quaternion.AngleAxis(armInwardAngle, upAxis)
                                      * leftUpperArm.rotation;
            }
            if (rightUpperArm != null)
            {
                rightUpperArm.rotation = Quaternion.AngleAxis(upperArmForwardAngle, rightAxis)
                                       * Quaternion.AngleAxis(-armInwardAngle, upAxis)
                                       * rightUpperArm.rotation;
            }

            // 前腕（肘を軽く曲げる）
            if (leftLowerArm != null)
            {
                leftLowerArm.rotation = Quaternion.AngleAxis(elbowBendAngle, rightAxis) * leftLowerArm.rotation;
            }
            if (rightLowerArm != null)
            {
                rightLowerArm.rotation = Quaternion.AngleAxis(elbowBendAngle, rightAxis) * rightLowerArm.rotation;
            }
        }
    }
}
