using UnityEngine;
using UnityEditor;
using System.IO;

namespace Dracul.Vehicle.Editor
{
    public static class ScoutCarSetupTool
    {
        private const string SOURCE_PREFAB_PATH = "Assets/M3A1 Scout Car/Prefab/WW2_M3A1_Scout_Car_NoRoof.prefab";
        private const string TARGET_PREFAB_PATH = "Assets/M3A1 Scout Car/Prefab/WW2_M3A1_Scout_Car_NoRoof_Drivable.prefab";

        [MenuItem("Tools/Vehicle/Setup M3A1 Scout Car Drivable (コピー＆セットアップ)")]
        public static void SetupWithDialog()
        {
            if (SetupInternal())
            {
                EditorUtility.DisplayDialog(
                    "Scout Car Setup",
                    $"操縦可能な M3A1 Scout Car プレハブを作成しました！\n\n{TARGET_PREFAB_PATH}\n\nヒエラルキーに配置してそのままプレイできます。",
                    "OK");
            }
        }

        public static void SetupBatch()
        {
            if (!SetupInternal())
            {
                EditorApplication.Exit(1);
            }
        }

        private static bool SetupInternal()
        {
            GameObject sourcePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(SOURCE_PREFAB_PATH);
            if (sourcePrefab == null)
            {
                Debug.LogError($"[ScoutCarSetupTool] 元プレハブが見つかりません: {SOURCE_PREFAB_PATH}");
                return false;
            }

            // シーン上で一時的に組み立てる
            GameObject root = new GameObject("WW2_M3A1_Scout_Car_NoRoof_Drivable");
            root.transform.position = Vector3.zero;
            root.transform.rotation = Quaternion.identity;

            // 元プレハブを子として配置し、モデルの正面(-Z)をルート正面(+Z)に向けるため Y軸180度回転
            GameObject modelInstance = (GameObject)PrefabUtility.InstantiatePrefab(sourcePrefab);
            modelInstance.name = "Model";
            modelInstance.transform.SetParent(root.transform, false);
            modelInstance.transform.localPosition = Vector3.zero;
            modelInstance.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            modelInstance.transform.localScale = Vector3.one;

            // Rigidbody 設定（M3A1E3 装甲偵察車の実車重量相当）
            Rigidbody rb = root.AddComponent<Rigidbody>();
            rb.mass = 4500f;
            rb.linearDamping = 0.08f;
            rb.angularDamping = 0.35f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            // ボディ用コライダー（m3a1_noroof_body のバウンズから計算）
            Transform bodyTransform = FindChildRecursive(modelInstance.transform, "m3a1_noroof_body");
            GameObject bodyColliderObj = new GameObject("BodyCollider");
            bodyColliderObj.transform.SetParent(root.transform, false);
            BoxCollider bodyCol = bodyColliderObj.AddComponent<BoxCollider>();
            if (bodyTransform != null && bodyTransform.TryGetComponent<Renderer>(out Renderer bodyRenderer))
            {
                Bounds b = bodyRenderer.bounds;
                Vector3 localCenter = root.transform.InverseTransformPoint(b.center);
                // タイヤが接地できるよう下端を少し浮かせる
                float lift = 0.15f;
                bodyCol.center = new Vector3(localCenter.x, localCenter.y + lift * 0.5f, localCenter.z);
                bodyCol.size = new Vector3(b.size.x * 0.9f, Mathf.Max(0.5f, b.size.y - lift), b.size.z * 0.95f);
            }
            else
            {
                bodyCol.center = new Vector3(0f, 1.3f, 0f);
                bodyCol.size = new Vector3(2.0f, 1.4f, 5.0f);
            }

            // 重心調整用オブジェクト
            GameObject centerOfMassObj = new GameObject("CenterOfMass");
            centerOfMassObj.transform.SetParent(root.transform, false);
            centerOfMassObj.transform.localPosition = new Vector3(0f, 0.35f, 0f);

            // タイヤメッシュを検索して座標ベースで FL / FR / RL / RR に分類
            Transform[] wheels = new Transform[4];
            wheels[0] = FindChildRecursive(modelInstance.transform, "m3a1_noroof_wheel00");
            wheels[1] = FindChildRecursive(modelInstance.transform, "m3a1_noroof_wheel01");
            wheels[2] = FindChildRecursive(modelInstance.transform, "m3a1_noroof_wheel02");
            wheels[3] = FindChildRecursive(modelInstance.transform, "m3a1_noroof_wheel03");

            Transform flMesh = null, frMesh = null, rlMesh = null, rrMesh = null;
            foreach (Transform w in wheels)
            {
                if (w == null) continue;
                Vector3 localPos = root.transform.InverseTransformPoint(w.position);
                bool isFront = localPos.z >= 0f;
                bool isRight = localPos.x >= 0f;

                if (isFront && !isRight) flMesh = w;
                else if (isFront && isRight) frMesh = w;
                else if (!isFront && !isRight) rlMesh = w;
                else rrMesh = w;
            }

            // WheelColliders 親オブジェクト作成
            GameObject wheelCollidersParent = new GameObject("WheelColliders");
            wheelCollidersParent.transform.SetParent(root.transform, false);

            WheelCollider flCol = CreateWheelCollider(wheelCollidersParent.transform, "WheelCollider_FL", flMesh, root.transform);
            WheelCollider frCol = CreateWheelCollider(wheelCollidersParent.transform, "WheelCollider_FR", frMesh, root.transform);
            WheelCollider rlCol = CreateWheelCollider(wheelCollidersParent.transform, "WheelCollider_RL", rlMesh, root.transform);
            WheelCollider rrCol = CreateWheelCollider(wheelCollidersParent.transform, "WheelCollider_RR", rrMesh, root.transform);

            // 搭乗シート (Cockpit) - 既存の Cockpit があれば使用、無ければ運転席位置に作成
            Transform cockpitTransform = FindChildRecursive(modelInstance.transform, "Cockpit");
            if (cockpitTransform == null)
            {
                GameObject cockpitObj = new GameObject("Cockpit");
                cockpitObj.transform.SetParent(root.transform, false);
                cockpitObj.transform.localPosition = new Vector3(-0.45f, 1.15f, 0.45f);
                cockpitTransform = cockpitObj.transform;
            }

            // 降車ポイント
            GameObject exitPointObj = new GameObject("ExitPoint");
            exitPointObj.transform.SetParent(root.transform, false);
            exitPointObj.transform.localPosition = new Vector3(-2.1f, 0.2f, 0.5f);

            GameObject altExitPointObj = new GameObject("AltExitPoint");
            altExitPointObj.transform.SetParent(root.transform, false);
            altExitPointObj.transform.localPosition = new Vector3(2.1f, 0.2f, 0.5f);

            // カメラターゲット & フォールバックカメラ
            GameObject cameraTargetObj = new GameObject("CameraTarget");
            cameraTargetObj.transform.SetParent(root.transform, false);
            cameraTargetObj.transform.localPosition = new Vector3(0f, 1.8f, 0f);

            GameObject fallbackCamObj = new GameObject("FallbackCarCamera");
            fallbackCamObj.transform.SetParent(cameraTargetObj.transform, false);
            fallbackCamObj.transform.localPosition = new Vector3(0f, 1.6f, -6.5f);
            fallbackCamObj.transform.localRotation = Quaternion.Euler(12f, 0f, 0f);
            Camera fallbackCam = fallbackCamObj.AddComponent<Camera>();
            fallbackCam.enabled = false;

            // スクリプト追加と参照設定
            root.AddComponent<VehicleImpactDamage>();
            root.AddComponent<VehicleHealth>();
            ScoutCarController carController = root.AddComponent<ScoutCarController>();
            SerializedObject carSO = new SerializedObject(carController);
            carSO.FindProperty("frontLeftWheel").objectReferenceValue = flCol;
            carSO.FindProperty("frontRightWheel").objectReferenceValue = frCol;
            carSO.FindProperty("rearLeftWheel").objectReferenceValue = rlCol;
            carSO.FindProperty("rearRightWheel").objectReferenceValue = rrCol;
            carSO.FindProperty("frontLeftMesh").objectReferenceValue = flMesh;
            carSO.FindProperty("frontRightMesh").objectReferenceValue = frMesh;
            carSO.FindProperty("rearLeftMesh").objectReferenceValue = rlMesh;
            carSO.FindProperty("rearRightMesh").objectReferenceValue = rrMesh;
            carSO.FindProperty("centerOfMass").objectReferenceValue = centerOfMassObj.transform;
            carSO.ApplyModifiedPropertiesWithoutUndo();

            VehicleInteraction interaction = root.AddComponent<VehicleInteraction>();
            SerializedObject interactSO = new SerializedObject(interaction);
            interactSO.FindProperty("cockpitSeat").objectReferenceValue = cockpitTransform;
            interactSO.FindProperty("exitPoint").objectReferenceValue = exitPointObj.transform;
            interactSO.FindProperty("altExitPoint").objectReferenceValue = altExitPointObj.transform;
            interactSO.FindProperty("cameraTarget").objectReferenceValue = cameraTargetObj.transform;
            interactSO.FindProperty("fallbackCarCamera").objectReferenceValue = fallbackCam;
            interactSO.ApplyModifiedPropertiesWithoutUndo();

            // プレハブとして保存
            string dir = Path.GetDirectoryName(TARGET_PREFAB_PATH);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);

            GameObject savedPrefab = PrefabUtility.SaveAsPrefabAsset(root, TARGET_PREFAB_PATH, out bool success);
            Object.DestroyImmediate(root);

            if (!success || savedPrefab == null)
            {
                Debug.LogError($"[ScoutCarSetupTool] プレハブの保存に失敗しました: {TARGET_PREFAB_PATH}");
                return false;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[ScoutCarSetupTool] プレハブの作成に成功しました: {TARGET_PREFAB_PATH}");
            return true;
        }

        private static WheelCollider CreateWheelCollider(Transform parent, string name, Transform wheelMesh, Transform rootTransform)
        {
            GameObject obj = new GameObject(name);
            obj.transform.SetParent(parent, false);

            WheelCollider wc = obj.AddComponent<WheelCollider>();
            wc.mass = 45f;
            wc.wheelDampingRate = 0.6f;
            wc.suspensionDistance = 0.2f;
            wc.forceAppPointDistance = 0f;

            JointSpring spring = wc.suspensionSpring;
            spring.spring = 95000f;
            spring.damper = 11000f;
            spring.targetPosition = 0.5f;
            wc.suspensionSpring = spring;

            WheelFrictionCurve fwd = wc.forwardFriction;
            fwd.stiffness = 1.5f;
            wc.forwardFriction = fwd;

            WheelFrictionCurve side = wc.sidewaysFriction;
            side.stiffness = 1.5f;
            wc.sidewaysFriction = side;

            if (wheelMesh != null)
            {
                Vector3 localPos = rootTransform.InverseTransformPoint(wheelMesh.position);
                float radius = 0.5f;
                if (wheelMesh.TryGetComponent<Renderer>(out Renderer r))
                {
                    radius = r.bounds.extents.y;
                }
                wc.radius = radius;
                // サスペンションの伸びしろ分だけ中心を少し上げる
                obj.transform.localPosition = new Vector3(localPos.x, localPos.y + wc.suspensionDistance * 0.5f, localPos.z);
            }
            else
            {
                wc.radius = 0.5f;
            }

            return wc;
        }

        private static Transform FindChildRecursive(Transform parent, string targetName)
        {
            foreach (Transform child in parent)
            {
                if (child.name == targetName) return child;
                Transform found = FindChildRecursive(child, targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}
