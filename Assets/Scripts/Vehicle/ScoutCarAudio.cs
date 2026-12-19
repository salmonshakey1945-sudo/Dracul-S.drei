using UnityEngine;
using UnityEngine.Audio;

namespace Dracul.Vehicle
{
    /// <summary>
    /// ScoutCarController の車速・ブレーキ状態に応じて走行音（エンジン/タイヤ）とブレーキ音を制御します。
    /// </summary>
    [RequireComponent(typeof(ScoutCarController))]
    public class ScoutCarAudio : MonoBehaviour
    {
        [Header("Engine / Driving Sound")]
        [Tooltip("走行・エンジン音のループ用 AudioClip")]
        [SerializeField] private AudioClip engineLoopClip;
        [SerializeField] private float referenceMaxSpeedKmh = 80f;
        [SerializeField] private float minEnginePitch = 0.75f;
        [SerializeField] private float maxEnginePitch = 1.65f;
        [Range(0f, 1f)]
        [SerializeField] private float idleEngineVolume = 0.25f;
        [Range(0f, 1f)]
        [SerializeField] private float maxEngineVolume = 0.85f;
        [SerializeField] private float engineSmoothSpeed = 6f;

        [Header("Brake Sound")]
        [Tooltip("ブレーキ時の効果音（ループまたは連続再生用 AudioClip）")]
        [SerializeField] private AudioClip brakeClip;
        [Tooltip("ブレーキ音が鳴り始める最低車速 (km/h)")]
        [SerializeField] private float minBrakeSpeedKmh = 6f;
        [Range(0f, 1f)]
        [SerializeField] private float maxBrakeVolume = 0.7f;
        [SerializeField] private float brakeFadeSpeed = 10f;

        [Header("3D & Mixer Settings")]
        [SerializeField] private float minDistance = 4f;
        [SerializeField] private float maxDistance = 60f;
        [SerializeField] private AudioMixerGroup mixerGroup;

        private ScoutCarController carController;
        private AudioSource engineSource;
        private AudioSource brakeSource;

        private void Awake()
        {
            carController = GetComponent<ScoutCarController>();
            engineSource = CreateLoopSource("EngineAudioSource", engineLoopClip);
            brakeSource = CreateLoopSource("BrakeAudioSource", brakeClip);
        }

        private AudioSource CreateLoopSource(string childName, AudioClip clip)
        {
            GameObject child = new GameObject(childName);
            child.transform.SetParent(transform, false);

            AudioSource source = child.AddComponent<AudioSource>();
            source.clip = clip;
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 1.0f;
            source.minDistance = minDistance;
            source.maxDistance = maxDistance;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.volume = 0f;
            source.outputAudioMixerGroup = mixerGroup;
            return source;
        }

        private void Update()
        {
            if (carController == null) return;

            UpdateEngineAudio();
            UpdateBrakeAudio();
        }

        private void UpdateEngineAudio()
        {
            if (engineSource == null || engineLoopClip == null) return;

            if (engineSource.clip != engineLoopClip)
            {
                engineSource.clip = engineLoopClip;
            }

            bool active = carController.IsDriving && !carController.IsDestroyed;
            float speedRatio = Mathf.Clamp01(carController.CurrentSpeedKmh / Mathf.Max(1f, referenceMaxSpeedKmh));

            float targetVolume = active ? Mathf.Lerp(idleEngineVolume, maxEngineVolume, speedRatio) : 0f;
            float targetPitch = Mathf.Lerp(minEnginePitch, maxEnginePitch, speedRatio);

            engineSource.volume = Mathf.MoveTowards(engineSource.volume, targetVolume, engineSmoothSpeed * Time.deltaTime);
            engineSource.pitch = Mathf.Lerp(engineSource.pitch, targetPitch, engineSmoothSpeed * Time.deltaTime);

            if (engineSource.volume > 0.01f && !engineSource.isPlaying)
            {
                engineSource.Play();
            }
            else if (engineSource.volume <= 0.005f && engineSource.isPlaying && !active)
            {
                engineSource.Stop();
            }
        }

        private void UpdateBrakeAudio()
        {
            if (brakeSource == null || brakeClip == null) return;

            if (brakeSource.clip != brakeClip)
            {
                brakeSource.clip = brakeClip;
            }

            bool brakingNow = carController.IsDriving
                && !carController.IsDestroyed
                && carController.IsBraking
                && carController.CurrentSpeedKmh >= minBrakeSpeedKmh;

            float targetVolume = brakingNow ? maxBrakeVolume : 0f;
            brakeSource.volume = Mathf.MoveTowards(brakeSource.volume, targetVolume, brakeFadeSpeed * Time.deltaTime);

            if (brakingNow && !brakeSource.isPlaying)
            {
                brakeSource.Play();
            }
            else if (brakeSource.volume <= 0.005f && brakeSource.isPlaying && !brakingNow)
            {
                brakeSource.Stop();
            }
        }
    }
}
