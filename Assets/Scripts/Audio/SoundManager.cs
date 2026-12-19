using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;

namespace Dracul.Audio
{
    /// <summary>
    /// 3D/2D 効果音を AudioSource プールで再生し、クールダウン制御を行うシングルトンマネージャー。
    /// </summary>
    public class SoundManager : MonoBehaviour
    {
        private static SoundManager instance;
        public static SoundManager Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = FindFirstObjectByType<SoundManager>();
                    if (instance == null)
                    {
                        GameObject go = new GameObject("SoundManager");
                        instance = go.AddComponent<SoundManager>();
                    }
                }
                return instance;
            }
        }

        [Header("Pool Settings")]
        [SerializeField] private int initialPoolSize = 24;
        [SerializeField] private int maxPoolSize = 48;

        private readonly List<AudioSource> pool = new List<AudioSource>();
        private readonly Dictionary<SoundCue, float> lastPlayTimes = new Dictionary<SoundCue, float>();

        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }

            instance = this;
            DontDestroyOnLoad(gameObject);

            for (int i = 0; i < initialPoolSize; i++)
            {
                pool.Add(CreatePooledSource(i));
            }
        }

        private AudioSource CreatePooledSource(int index)
        {
            GameObject child = new GameObject($"PooledAudio_{index}");
            child.transform.SetParent(transform, false);
            AudioSource source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.rolloffMode = AudioRolloffMode.Linear;
            return source;
        }

        private AudioSource AcquireSource()
        {
            for (int i = 0; i < pool.Count; i++)
            {
                if (pool[i] != null && !pool[i].isPlaying)
                {
                    return pool[i];
                }
            }

            if (pool.Count < maxPoolSize)
            {
                AudioSource created = CreatePooledSource(pool.Count);
                pool.Add(created);
                return created;
            }

            // プール上限時は最も古い先頭を再利用
            return pool[0];
        }

        /// <summary>
        /// 指定したワールド座標で SoundCue を再生します。
        /// </summary>
        public void Play3D(SoundCue cue, Vector3 position, float volumeScale = 1f)
        {
            if (cue == null || !cue.HasClips) return;

            if (cue.cooldown > 0f && lastPlayTimes.TryGetValue(cue, out float lastTime))
            {
                if (Time.time - lastTime < cue.cooldown) return;
            }

            AudioClip clip = cue.GetRandomClip();
            if (clip == null) return;

            AudioSource source = AcquireSource();
            if (source == null) return;

            lastPlayTimes[cue] = Time.time;
            PlayClipOnSource(
                source,
                clip,
                position,
                cue.GetRandomVolume() * volumeScale,
                cue.GetRandomPitch(),
                cue.spatialBlend,
                cue.minDistance,
                cue.maxDistance,
                cue.mixerGroup
            );
        }

        /// <summary>
        /// 2D（UI 等）として SoundCue を再生します。
        /// </summary>
        public void Play2D(SoundCue cue, float volumeScale = 1f)
        {
            if (cue == null || !cue.HasClips) return;

            if (cue.cooldown > 0f && lastPlayTimes.TryGetValue(cue, out float lastTime))
            {
                if (Time.time - lastTime < cue.cooldown) return;
            }

            AudioClip clip = cue.GetRandomClip();
            if (clip == null) return;

            AudioSource source = AcquireSource();
            if (source == null) return;

            lastPlayTimes[cue] = Time.time;
            PlayClipOnSource(
                source,
                clip,
                Vector3.zero,
                cue.GetRandomVolume() * volumeScale,
                cue.GetRandomPitch(),
                0f,
                1f,
                500f,
                cue.mixerGroup
            );
        }

        /// <summary>
        /// 既存の AudioClip フィールドをそのままプール経由の 3D 再生に流すためのヘルパー。
        /// </summary>
        public void PlayClip3D(AudioClip clip, Vector3 position, float volume = 1f, float pitch = 1f, float minDist = 3f, float maxDist = 50f)
        {
            if (clip == null) return;

            AudioSource source = AcquireSource();
            if (source == null) return;

            PlayClipOnSource(source, clip, position, volume, pitch, 1.0f, minDist, maxDist, null);
        }

        private void PlayClipOnSource(
            AudioSource source,
            AudioClip clip,
            Vector3 position,
            float volume,
            float pitch,
            float spatialBlend,
            float minDistance,
            float maxDistance,
            AudioMixerGroup mixerGroup)
        {
            source.Stop();
            source.transform.position = position;
            source.clip = clip;
            source.volume = Mathf.Clamp01(volume);
            source.pitch = pitch;
            source.spatialBlend = spatialBlend;
            source.minDistance = Mathf.Max(0.1f, minDistance);
            source.maxDistance = Mathf.Max(source.minDistance + 0.1f, maxDistance);
            source.outputAudioMixerGroup = mixerGroup;
            source.Play();
        }
    }
}
