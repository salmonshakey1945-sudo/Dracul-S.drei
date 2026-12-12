using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Dracul.Player;
using Dracul.UI;

namespace Dracul.Vehicle
{
    /// <summary>
    /// 装甲車（M3A1 Scout Car）の耐久値（HP）、搭乗時HPバー表示、大破時の爆発・部品散乱を管理するクラス。
    /// 大破しても車体本体は消滅せずその場に残り、大破状態でプレイヤーが搭乗し続けている場合は
    /// 車両への攻撃ダメージがプレイヤーにも通るようになります。
    /// </summary>
    public class VehicleHealth : MonoBehaviour
    {
        [Header("Health Settings")]
        [Tooltip("装甲車の最大HP")]
        [SerializeField] private float maxHealth = 200f;
        [Tooltip("大破時の爆発で搭乗中プレイヤーに与える追加ダメージ（0なら爆発自体ではダメージなし）")]
        [SerializeField] private float explosionDamageToOccupant = 20f;

        [Header("Destruction VFX & Parts")]
        [Tooltip("大破時に生成する爆発エフェクトプレハブ")]
        [SerializeField] private GameObject explosionPrefab;
        [Tooltip("爆発エフェクトの生存時間（秒）")]
        [SerializeField] private float explosionLifeTime = 4.0f;
        [Tooltip("大破時に吹き飛ぶ部品のキーワード（部分一致）")]
        [SerializeField] private string[] detachablePartKeywords =
        {
            "wheel00", "wheel01", "wheel02", "wheel03",
            "doorleft", "doorright"
        };
        [Tooltip("部品を吹き飛ばす爆発力")]
        [SerializeField] private float partExplosionForce = 250f;
        [Tooltip("部品吹き飛ばしの爆発半径")]
        [SerializeField] private float partExplosionRadius = 5.0f;
        [Tooltip("部品を上方向に持ち上げる補正")]
        [SerializeField] private float partUpwardsModifier = 1.5f;
        [Tooltip("吹き飛んだ部品が消えるまでの時間（0以下なら消えない）")]
        [SerializeField] private float detachedPartLifetime = 0f;

        [Header("UI Settings (未設定なら搭乗時に自動生成)")]
        [Tooltip("搭乗時に表示するHPバーのルートオブジェクト")]
        [SerializeField] private GameObject hpBarRoot;
        [Tooltip("HPバー用のSlider")]
        [SerializeField] private Slider hpSlider;
        [Tooltip("HP数値表示用のテキスト")]
        [SerializeField] private TMP_Text hpText;
        [Tooltip("HPバーのFill画像")]
        [SerializeField] private Image hpFillImage;

        private float currentHealth;
        private bool isDestroyed = false;
        private PlayerStats occupiedPlayerStats;
        private ScoutCarController carController;
        private bool hasCreatedRuntimeUI = false;

        public float CurrentHealth => currentHealth;
        public float MaxHealth => maxHealth;
        public bool IsDestroyed => isDestroyed;
        public PlayerStats OccupiedPlayerStats => occupiedPlayerStats;

        private void Awake()
        {
            currentHealth = maxHealth;
            carController = GetComponent<ScoutCarController>();

            if (hpBarRoot != null)
            {
                hpBarRoot.SetActive(false);
            }
        }

        /// <summary>
        /// 搭乗・降車時に VehicleInteraction から呼ばれ、搭乗中のみ HP バーを表示します。
        /// </summary>
        public void SetOccupant(PlayerStats playerStats)
        {
            occupiedPlayerStats = playerStats;
            bool isOccupied = occupiedPlayerStats != null;

            if (isOccupied)
            {
                EnsureHudExists();
                if (hpBarRoot != null)
                {
                    hpBarRoot.SetActive(true);
                }
                UpdateHud();
            }
            else
            {
                if (hpBarRoot != null)
                {
                    hpBarRoot.SetActive(false);
                }
            }
        }

        /// <summary>
        /// 車両にダメージを与えます。
        /// 既に大破している場合でプレイヤーが搭乗中なら、プレイヤーにダメージを与えます。
        /// </summary>
        public void TakeDamage(float amount)
        {
            if (amount <= 0f) return;

            if (isDestroyed)
            {
                // 大破状態でまだプレイヤーが乗っている場合、装甲の保護がなくなりプレイヤーにダメージが入る
                if (occupiedPlayerStats != null)
                {
                    occupiedPlayerStats.TakeDamage(amount);
                }
                return;
            }

            currentHealth = Mathf.Max(0f, currentHealth - amount);
            UpdateHud();

            if (currentHealth <= 0f)
            {
                TriggerDestruction();
            }
        }

        private void TriggerDestruction()
        {
            if (isDestroyed) return;
            isDestroyed = true;

            // 1. 爆発エフェクト生成
            if (explosionPrefab != null)
            {
                GameObject explosion = Instantiate(explosionPrefab, transform.position + Vector3.up * 0.8f, Quaternion.identity);
                Destroy(explosion, explosionLifeTime);
            }

            // 2. 走行制御・WheelColliderを停止し、車体を地面に落とす
            if (carController != null)
            {
                carController.SetDestroyed(true);
            }

            foreach (WheelCollider wc in GetComponentsInChildren<WheelCollider>())
            {
                if (wc != null)
                {
                    wc.enabled = false;
                }
            }

            // 3. 部品を散乱させる（車体本体はそのまま残す）
            ScatterDetachableParts();

            // 4. 搭乗中プレイヤーへの通知・必要なら爆発ダメージ
            if (occupiedPlayerStats != null && explosionDamageToOccupant > 0f)
            {
                occupiedPlayerStats.TakeDamage(explosionDamageToOccupant);
            }

            UpdateHud();
            MessageLogUI.AddLog("M3A1 Scout Car が大破しました！（G長押しで降車できます）");
        }

        private void ScatterDetachableParts()
        {
            List<Transform> targets = new List<Transform>();
            foreach (Transform t in GetComponentsInChildren<Transform>(true))
            {
                if (t == null || t == transform) continue;
                string lower = t.name.ToLowerInvariant();

                foreach (string keyword in detachablePartKeywords)
                {
                    if (lower.Contains(keyword.ToLowerInvariant()))
                    {
                        targets.Add(t);
                        break;
                    }
                }
            }

            Vector3 explosionOrigin = transform.position + Vector3.up * 0.5f;

            foreach (Transform part in targets)
            {
                if (part == null) continue;

                // 車両から切り離す
                part.SetParent(null, true);

                // コライダーがなければ MeshCollider (Convex) を追加して地面や車体と衝突させる
                if (part.GetComponent<Collider>() == null)
                {
                    MeshFilter mf = part.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                    {
                        MeshCollider mc = part.gameObject.AddComponent<MeshCollider>();
                        mc.convex = true;
                    }
                    else
                    {
                        part.gameObject.AddComponent<BoxCollider>();
                    }
                }

                // 物理挙動で吹き飛ばす
                Rigidbody partRb = part.GetComponent<Rigidbody>();
                if (partRb == null)
                {
                    partRb = part.gameObject.AddComponent<Rigidbody>();
                }
                partRb.mass = 25f;
                partRb.isKinematic = false;
                partRb.useGravity = true;

                Vector3 randomOffset = Random.insideUnitSphere * 0.4f;
                partRb.AddExplosionForce(
                    partExplosionForce,
                    explosionOrigin + randomOffset,
                    partExplosionRadius,
                    partUpwardsModifier,
                    ForceMode.Impulse
                );
                partRb.AddTorque(Random.insideUnitSphere * 8f, ForceMode.Impulse);

                if (detachedPartLifetime > 0f)
                {
                    Destroy(part.gameObject, detachedPartLifetime);
                }
            }
        }

        private void EnsureHudExists()
        {
            if (hpBarRoot != null || hasCreatedRuntimeUI) return;
            hasCreatedRuntimeUI = true;

            GameObject canvasObj = new GameObject("VehicleHealthCanvas");
            Canvas canvas = canvasObj.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 50;
            CanvasScaler scaler = canvasObj.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            canvasObj.AddComponent<GraphicRaycaster>();

            // 下部中央のパネル
            GameObject panelObj = new GameObject("VehicleHPPanel");
            panelObj.transform.SetParent(canvasObj.transform, false);
            RectTransform panelRect = panelObj.AddComponent<RectTransform>();
            panelRect.anchorMin = new Vector2(0.5f, 0f);
            panelRect.anchorMax = new Vector2(0.5f, 0f);
            panelRect.pivot = new Vector2(0.5f, 0f);
            panelRect.anchoredPosition = new Vector2(0f, 105f);
            panelRect.sizeDelta = new Vector2(420f, 52f);

            Image panelBg = panelObj.AddComponent<Image>();
            panelBg.color = new Color(0.08f, 0.09f, 0.1f, 0.8f);

            // Slider
            GameObject sliderObj = new GameObject("VehicleHPSlider");
            sliderObj.transform.SetParent(panelObj.transform, false);
            RectTransform sliderRect = sliderObj.AddComponent<RectTransform>();
            sliderRect.anchorMin = new Vector2(0f, 0f);
            sliderRect.anchorMax = new Vector2(1f, 0f);
            sliderRect.pivot = new Vector2(0.5f, 0f);
            sliderRect.anchoredPosition = new Vector2(0f, 8f);
            sliderRect.sizeDelta = new Vector2(-24f, 16f);

            // Slider Background
            GameObject bgObj = new GameObject("Background");
            bgObj.transform.SetParent(sliderObj.transform, false);
            RectTransform bgRect = bgObj.AddComponent<RectTransform>();
            bgRect.anchorMin = Vector2.zero;
            bgRect.anchorMax = Vector2.one;
            bgRect.sizeDelta = Vector2.zero;
            Image bgImg = bgObj.AddComponent<Image>();
            bgImg.color = new Color(0.22f, 0.22f, 0.22f, 1f);

            // Fill Area
            GameObject fillAreaObj = new GameObject("Fill Area");
            fillAreaObj.transform.SetParent(sliderObj.transform, false);
            RectTransform fillAreaRect = fillAreaObj.AddComponent<RectTransform>();
            fillAreaRect.anchorMin = Vector2.zero;
            fillAreaRect.anchorMax = Vector2.one;
            fillAreaRect.sizeDelta = Vector2.zero;

            GameObject fillObj = new GameObject("Fill");
            fillObj.transform.SetParent(fillAreaObj.transform, false);
            RectTransform fillRect = fillObj.AddComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.sizeDelta = Vector2.zero;
            hpFillImage = fillObj.AddComponent<Image>();
            hpFillImage.color = new Color(0.28f, 0.72f, 0.36f, 1f);

            hpSlider = sliderObj.AddComponent<Slider>();
            hpSlider.interactable = false;
            hpSlider.transition = Selectable.Transition.None;
            hpSlider.fillRect = fillRect;
            hpSlider.minValue = 0f;
            hpSlider.maxValue = maxHealth;
            hpSlider.value = currentHealth;

            // Label Text
            GameObject textObj = new GameObject("VehicleHPText");
            textObj.transform.SetParent(panelObj.transform, false);
            RectTransform textRect = textObj.AddComponent<RectTransform>();
            textRect.anchorMin = new Vector2(0f, 1f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.pivot = new Vector2(0.5f, 1f);
            textRect.anchoredPosition = new Vector2(0f, -4f);
            textRect.sizeDelta = new Vector2(-24f, 22f);

            hpText = textObj.AddComponent<TextMeshProUGUI>();
            hpText.fontSize = 16f;
            hpText.fontStyle = FontStyles.Bold;
            hpText.color = Color.white;
            hpText.alignment = TextAlignmentOptions.Center;

            hpBarRoot = canvasObj;
            hpBarRoot.SetActive(false);
        }

        private void UpdateHud()
        {
            if (hpSlider != null)
            {
                hpSlider.maxValue = maxHealth;
                hpSlider.value = currentHealth;
            }

            if (hpFillImage != null)
            {
                float ratio = maxHealth > 0f ? currentHealth / maxHealth : 0f;
                if (isDestroyed)
                {
                    hpFillImage.color = new Color(0.75f, 0.15f, 0.15f, 1f);
                }
                else if (ratio <= 0.3f)
                {
                    hpFillImage.color = new Color(0.9f, 0.35f, 0.15f, 1f);
                }
                else if (ratio <= 0.6f)
                {
                    hpFillImage.color = new Color(0.92f, 0.75f, 0.2f, 1f);
                }
                else
                {
                    hpFillImage.color = new Color(0.28f, 0.72f, 0.36f, 1f);
                }
            }

            if (hpText != null)
            {
                if (isDestroyed)
                {
                    hpText.text = $"M3A1 ARMOR: DESTROYED (0 / {Mathf.CeilToInt(maxHealth)})";
                    hpText.color = new Color(1f, 0.35f, 0.35f, 1f);
                }
                else
                {
                    hpText.text = $"M3A1 ARMOR: {Mathf.CeilToInt(currentHealth)} / {Mathf.CeilToInt(maxHealth)}";
                    hpText.color = Color.white;
                }
            }
        }
    }
}
