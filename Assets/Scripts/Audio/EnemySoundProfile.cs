using UnityEngine;

namespace Dracul.Audio
{
    /// <summary>
    /// 敵種別（Noon / Night / 大型Mech など）ごとの効果音セットを定義する ScriptableObject。
    /// </summary>
    [CreateAssetMenu(fileName = "NewEnemySoundProfile", menuName = "Dracul/Audio/Enemy Sound Profile")]
    public class EnemySoundProfile : ScriptableObject
    {
        [Header("Movement")]
        [Tooltip("移動・足音用の SoundCue")]
        public SoundCue moveCue;
        [Tooltip("移動音の再生間隔（秒）")]
        public float moveStepInterval = 0.45f;

        [Header("Combat")]
        [Tooltip("通常攻撃・射撃音")]
        public SoundCue attackCue;
        [Tooltip("大型敵の第2攻撃音（大口径キャノン等・任意）")]
        public SoundCue secondaryAttackCue;
        [Tooltip("弾が命中した時の被弾音")]
        public SoundCue hitCue;
        [Tooltip("死亡時の効果音")]
        public SoundCue deathCue;
    }
}
