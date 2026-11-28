using System;
using UnityEngine;

namespace StarPlan
{
    [RequireComponent(typeof(AudioListener))]
    internal sealed class StarMasterOutput : MonoBehaviour
    {
        const float MakeupGain = 7f;
        const float Ceiling = .595662f; // -4.5 dBFS
        const float ReleaseSeconds = .04f;

        static volatile float volume = 1f;
        volatile float releaseStep;
        float limiterGain = 1f, appliedVolume;

        internal static bool IsMuted => volume <= 0;
        internal static void SetVolume(float value) => volume = value;

        void OnEnable()
        {
            AudioSettings.OnAudioConfigurationChanged += RefreshRate;
            RefreshRate(false);
        }

        void OnDisable() => AudioSettings.OnAudioConfigurationChanged -= RefreshRate;

        void RefreshRate(bool deviceChanged)
        {
            int rate = Math.Max(1, AudioSettings.outputSampleRate);
            releaseStep = 1f - (float)Math.Exp(-1f / (rate * ReleaseSeconds));
        }

        void OnAudioFilterRead(float[] data, int channels)
        {
            int frames = data.Length / channels;
            if (frames == 0) return;
            float master = volume;
            if (master == 0 && appliedVolume == 0)
            {
                Array.Clear(data, 0, data.Length);
                limiterGain = 1;
                return;
            }

            float gain = limiterGain;
            float blend = releaseStep;
            float level = appliedVolume;
            float volumeStep = (master - level) / frames;
            for (int frame = 0; frame < frames; frame++)
            {
                int offset = frame * channels;
                float peak = 0f;
                for (int channel = 0; channel < channels; channel++)
                    peak = Math.Max(peak, Math.Abs(data[offset + channel]));
                // Link the channels so a loud sound does not shift the stereo image.
                float limit = peak > Ceiling / MakeupGain ? Ceiling / (peak * MakeupGain) : 1f;
                gain = Math.Min(limit, gain + (1f - gain) * blend);
                level += volumeStep;
                float outputGain = MakeupGain * gain * level;
                for (int channel = 0; channel < channels; channel++)
                    data[offset + channel] *= outputGain;
            }

            limiterGain = gain;
            appliedVolume = master;
        }
    }
}
