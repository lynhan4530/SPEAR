#nullable disable
using System;
using DynamicEwMod.Config;
using DynamicEwMod.Physics;
using DynamicEwMod.State;
using SeaPower;
using SeapowerUI.ViewModels;
using UnityEngine;
using UnityEngine.Audio;

namespace DynamicEwMod.UI
{
    /// <summary>
    /// Procedural selected-unit RWR/MAWS audio tone generator.
    /// Zero external .wav assets; synthesizes short mono PCM AudioClips once at startup,
    /// routes through Sea Power's SFX AudioMixerGroup (fallback: OptionsIni MasterVolume * SfxVolume),
    /// and stays silent when paused, muted, disabled, or at excessive time scale (&gt; 4x).
    /// </summary>
    internal sealed class EwWarningAudio : MonoBehaviour
    {
        private const int SampleRate = 22050;
        private const float MaxTimeScaleForAudio = 4.0f;

        private const float LockCadenceSeconds = 4.0f;
        private const float LaunchCadenceSeconds = 1.8f;
        private const float PitbullCadenceSeconds = 0.9f;
        private const float MawsCadenceSeconds = 1.2f;

        private static EwWarningAudio _instance;

        private AudioSource _source;
        private bool _usingMixerGroup;
        private AudioClip _lockClip;
        private AudioClip _launchClip;
        private AudioClip _pitbullClip;
        private AudioClip _mawsClip;

        private double _nextToneTime;
        private WarningThreatState _lastState = WarningThreatState.None;

        internal static void ResetMission()
        {
            if (_instance == null)
                return;
            _instance._lastState = WarningThreatState.None;
            _instance._nextToneTime = 0.0;
            if (_instance._source != null && _instance._source.isPlaying)
                _instance._source.Stop();
        }

        private void Awake()
        {
            _instance = this;

            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = false;
            _source.spatialBlend = 0f;
            _source.ignoreListenerPause = false;

            TryBindMixerGroup();

            _lockClip = BuildPulseClip("SPEAR_RWR_Lock", 0.11f, 740f, 0.45f);
            _launchClip = BuildWarbleClip("SPEAR_RWR_Launch", 0.28f, 880f, 1180f, 0.55f);
            _pitbullClip = BuildDoubleChirpClip("SPEAR_RWR_Pitbull", 0.18f, 1650f, 1950f, 0.58f);
            _mawsClip = BuildTwoToneClip("SPEAR_RWR_Maws", 0.26f, 1040f, 1420f, 0.58f);
        }

        private void OnDestroy()
        {
            if (_instance == this)
                _instance = null;
            DestroyClip(ref _lockClip);
            DestroyClip(ref _launchClip);
            DestroyClip(ref _pitbullClip);
            DestroyClip(ref _mawsClip);
        }

        private static void DestroyClip(ref AudioClip clip)
        {
            if (clip != null)
            {
                UnityEngine.Object.Destroy(clip);
                clip = null;
            }
        }

        private void TryBindMixerGroup()
        {
            try
            {
                AudioMixer mixer = Resources.Load<AudioMixer>("audio/Master");
                if (mixer != null)
                {
                    AudioMixerGroup[] groups = mixer.FindMatchingGroups("SFX");
                    if (groups != null && groups.Length > 0 && groups[0] != null)
                    {
                        _source.outputAudioMixerGroup = groups[0];
                        _usingMixerGroup = true;
                        return;
                    }
                }
            }
            catch
            {
            }
            _usingMixerGroup = false;
        }

        private void Update()
        {
            if (_source == null || !EwConfig.EnableMod || !EwConfig.EnableRwrAudioTones)
            {
                _lastState = WarningThreatState.None;
                return;
            }

            float userVol = EwConfig.RwrAudioVolume;
            if (userVol <= 0.001f)
            {
                _lastState = WarningThreatState.None;
                return;
            }

            if (ShouldSilenceForGameState())
            {
                if (_source.isPlaying)
                    _source.Stop();
                return;
            }

            MainGameViewModel mgvm = Globals._mainGameViewModel;
            if (mgvm == null || Singleton<ObjectsManager>.Instance == null)
            {
                _lastState = WarningThreatState.None;
                return;
            }

            ObjectBase selected = ResolveSelectedPlayerUnit(mgvm);
            WarningThreatState state = EwWarningManager.GetHighestSelectedUnitState(selected);
            if (!WarningPhysicsMath.IsActionableAlert(state))
            {
                _lastState = WarningThreatState.None;
                return;
            }

            double now = Time.unscaledTimeAsDouble;
            if (WarningPhysicsMath.DisplayPriority(state) > WarningPhysicsMath.DisplayPriority(_lastState))
            {
                // Play immediately when threat escalates on the selected unit.
                _nextToneTime = now;
            }
            _lastState = state;

            if (now < _nextToneTime)
                return;

            AudioClip clip;
            float cadence;
            switch (state)
            {
                case WarningThreatState.Pitbull:
                    clip = _pitbullClip;
                    cadence = PitbullCadenceSeconds;
                    break;
                case WarningThreatState.MawsPlume:
                    clip = _mawsClip;
                    cadence = MawsCadenceSeconds;
                    break;
                case WarningThreatState.Launch:
                    clip = _launchClip;
                    cadence = LaunchCadenceSeconds;
                    break;
                case WarningThreatState.Lock:
                    clip = _lockClip;
                    cadence = LockCadenceSeconds;
                    break;
                default:
                    return;
            }

            if (clip == null)
                return;

            if (!_usingMixerGroup)
                TryBindMixerGroup();

            float volume = userVol * ComputeFallbackVolumeScale();
            if (volume <= 0.001f)
                return;

            _source.PlayOneShot(clip, Mathf.Clamp01(volume));
            _nextToneTime = now + cadence;
        }

        private static bool ShouldSilenceForGameState()
        {
            if (Time.timeScale == 0f || GameTime.IsPaused())
                return true;
            if (Time.timeScale > MaxTimeScaleForAudio)
                return true;
            OptionsManager opts = Singleton<OptionsManager>.Instance;
            if (opts != null && opts.MuteSoundInPause && GameTime.IsPaused())
                return true;
            return false;
        }

        private float ComputeFallbackVolumeScale()
        {
            if (_usingMixerGroup)
                return 1.0f;

            OptionsManager opts = Singleton<OptionsManager>.Instance;
            IniHandler ini = opts?.OptionsIni;
            if (ini == null)
                return 0.5f;

            float master = Mathf.Clamp01(ini.readValue("Audio", "MasterVolume", 1f));
            float sfx = Mathf.Clamp01(ini.readValue("Audio", "SfxVolume", 1f));
            return master * sfx;
        }

        private static ObjectBase ResolveSelectedPlayerUnit(MainGameViewModel mgvm)
        {
            var sel = mgvm?.SelectedObject?.Value;
            ObjectBase obj = (sel as ObjectBase) ?? (sel as Vehicle)?.Object;
            if (obj == null || obj.IsDestroyed || !obj.IsPlayerObject)
                return null;
            return obj;
        }

        private static AudioClip BuildPulseClip(string name, float duration, float freqHz, float peak)
        {
            int samples = Mathf.Max(1, Mathf.RoundToInt(duration * SampleRate));
            float[] data = new float[samples];
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / SampleRate;
                float env = SmoothEnvelope(i, samples, 0.012f);
                float sig = Mathf.Sin(2f * Mathf.PI * freqHz * t) + 0.15f * Mathf.Sin(4f * Mathf.PI * freqHz * t);
                data[i] = sig * env * peak;
            }
            return CreateClip(name, data);
        }

        private static AudioClip BuildWarbleClip(string name, float duration, float lowHz, float highHz, float peak)
        {
            int samples = Mathf.Max(1, Mathf.RoundToInt(duration * SampleRate));
            float[] data = new float[samples];
            float phase = 0f;
            for (int i = 0; i < samples; i++)
            {
                float t = (float)i / SampleRate;
                float freq = ((int)(t * 14f) & 1) == 0 ? lowHz : highHz;
                phase += 2f * Mathf.PI * freq / SampleRate;
                float env = SmoothEnvelope(i, samples, 0.01f);
                data[i] = Mathf.Sin(phase) * env * peak;
            }
            return CreateClip(name, data);
        }

        private static AudioClip BuildDoubleChirpClip(string name, float duration, float freqA, float freqB, float peak)
        {
            int samples = Mathf.Max(1, Mathf.RoundToInt(duration * SampleRate));
            float[] data = new float[samples];
            int half = samples / 2;
            int gap = Mathf.RoundToInt(0.025f * SampleRate);
            int chirpLen = Mathf.Max(1, half - gap);

            for (int i = 0; i < samples; i++)
            {
                bool second = i >= half;
                int local = second ? i - half : i;
                if (local >= chirpLen)
                    continue;
                float frac = (float)local / chirpLen;
                float freq = Mathf.Lerp(freqA, freqB, frac);
                float t = (float)local / SampleRate;
                float env = SmoothEnvelope(local, chirpLen, 0.006f);
                data[i] = Mathf.Sin(2f * Mathf.PI * freq * t) * env * peak;
            }
            return CreateClip(name, data);
        }

        private static AudioClip BuildTwoToneClip(string name, float duration, float freqA, float freqB, float peak)
        {
            int samples = Mathf.Max(1, Mathf.RoundToInt(duration * SampleRate));
            float[] data = new float[samples];
            int half = samples / 2;
            int gap = Mathf.RoundToInt(0.02f * SampleRate);
            int toneLen = Mathf.Max(1, half - gap);

            for (int i = 0; i < samples; i++)
            {
                bool second = i >= half;
                int local = second ? i - half : i;
                if (local >= toneLen)
                    continue;
                float freq = second ? freqB : freqA;
                float t = (float)local / SampleRate;
                float env = SmoothEnvelope(local, toneLen, 0.008f);
                data[i] = (Mathf.Sin(2f * Mathf.PI * freq * t) + 0.1f * Mathf.Sin(6f * Mathf.PI * freq * t)) * env * peak;
            }
            return CreateClip(name, data);
        }

        private static float SmoothEnvelope(int index, int total, float fadeSeconds)
        {
            int fade = Mathf.Max(1, Mathf.Min(total / 2, Mathf.RoundToInt(fadeSeconds * SampleRate)));
            if (index < fade)
                return (float)index / fade;
            if (index >= total - fade)
                return (float)(total - 1 - index) / fade;
            return 1f;
        }

        private static AudioClip CreateClip(string name, float[] data)
        {
            AudioClip clip = AudioClip.Create(name, data.Length, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
