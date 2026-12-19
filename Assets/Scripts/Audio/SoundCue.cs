using UnityEngine;
using UnityEngine.Audio;

namespace Dracul.Audio
{
    /// <summary>
    /// 効果音1種類分のクリップ群・音量/ピッチ揺らぎ・クールダウン・3D減衰設定を保持する ScriptableObject。
    /// </summary>
    [CreateAssetMenu(fileName = "NewSoundCue", menuName = "Dracul/Audio/Sound Cue")]
    public class SoundCue : ScriptableObject
    {
        [Header("Clips")]
        [Tooltip("再生候補のオーディオクリップ（複数登録すると毎回ランダムに選ばれます）")]
        public AudioClip[] clips;

        [Header("Volume & Pitch")]
        [Range(0f, 1f)]
        public float volumeMin = 0.85f;
        [Range(0f, 1f)]
        public float volumeMax = 1.0f;

        [Range(0.1f, 3f)]
        public float pitchMin = 0.95f;
        [Range(0.1f, 3f)]
        public float pitchMax = 1.05f;

        [Header("3D Spatial Settings")]
        [Range(0f, 1f)]
        [Tooltip("0 = 2D, 1 = 3D")]
        public float spatialBlend = 1.0f;
        public float minDistance = 3.0f;
        public float maxDistance = 50.0f;

        [Header("Playback Control")]
        [Tooltip("連続再生による音割れを防ぐ最小再生間隔（秒）")]
        public float cooldown = 0.05f;
        [Tooltip("出力先の AudioMixerGroup（任意）")]
        public AudioMixerGroup mixerGroup;

        public bool HasClips => clips != null && clips.Length > 0;

        public AudioClip GetRandomClip()
        {
            if (!HasClips) return null;
            return clips[Random.Range(0, clips.Length)];
        }

        public float GetRandomVolume()
        {
            float min = Mathf.Min(volumeMin, volumeMax);
            float max = Mathf.Max(volumeMin, volumeMax);
            return Random.Range(min, max);
        }

        public float GetRandomPitch()
        {
            float min = Mathf.Min(pitchMin, pitchMax);
            float max = Mathf.Max(pitchMin, pitchMax);
            return Random.Range(min, max);
        }
    }
}
