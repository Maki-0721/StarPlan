using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace StarPlan
{
    internal sealed class StarAudio : MonoBehaviour
    {
        const int WorldVoiceCount = 16;
        const int UiVoiceCount = 4;
        const int VoicesPerClip = 3;
        const float WorldHeadroom = .59f;
        const float UiHeadroom = .12f;
        const float MusicHeadroom = .25f;
        const float FadeSeconds = 1.25f;

        sealed class Voice
        {
            internal AudioSource Source;
            internal AudioClip Clip;
            internal float Gain, AppliedGain;
            internal bool Starting;
            internal double Until;
        }

        readonly struct Request
        {
            internal readonly AudioClip Clip;
            internal readonly Vector3 Position;
            internal readonly float Gain, Pitch;
            internal readonly bool Ui, Spatial;

            internal Request(AudioClip clip, Vector3 position, float gain, float pitch, bool ui, bool spatial)
            {
                Clip = clip;
                Position = position;
                Gain = gain;
                Pitch = pitch;
                Ui = ui;
                Spatial = spatial;
            }
        }

        static StarAudio active;
        readonly Dictionary<string, AudioClip> defaults = new Dictionary<string, AudioClip>(PackFiles.NameComparer);
        readonly Dictionary<string, Task<AudioClip>> files = new Dictionary<string, Task<AudioClip>>(PackFiles.NameComparer);
        readonly Dictionary<(string root, string key), string> resolvedPaths = new Dictionary<(string root, string key), string>();
        readonly Dictionary<AudioClip, Request> pending = new Dictionary<AudioClip, Request>();
        readonly List<Task<AudioClip>> retired = new List<Task<AudioClip>>();
        readonly Voice[] world = new Voice[WorldVoiceCount], ui = new Voice[UiVoiceCount];
        readonly AudioSource[] music = new AudioSource[2];
        readonly float[] mix = new float[2], fadeFrom = new float[2], musicGain = new float[2];
        int incoming = -1, trackVersion;
        string requestedTrack;
        float fadeElapsed;
        bool stopping;

        internal static StarAudio Create(Transform parent)
        {
            var root = new GameObject("Star Plan audio");
            root.transform.SetParent(parent, false);
            var audio = root.AddComponent<StarAudio>();
            foreach (var clip in Resources.LoadAll<AudioClip>("Audio/Sfx"))
                audio.defaults.Add(clip.name, clip);
            audio.MakeVoices(audio.world, false);
            audio.MakeVoices(audio.ui, true);
            for (int i = 0; i < audio.music.Length; i++)
            {
                audio.music[i] = audio.MakeSource("Music channel " + (i + 1), false);
                audio.music[i].loop = true;
                audio.music[i].priority = 32;
            }
            active = audio;
            return audio;
        }

        AudioSource MakeSource(string name, bool spatial)
        {
            var node = new GameObject(name);
            node.transform.SetParent(transform, false);
            var source = node.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.volume = 0;
            source.dopplerLevel = 0;
            source.spatialBlend = spatial ? 1 : 0;
            if (spatial)
            {
                source.maxDistance = 600;
                source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, AnimationCurve.Linear(0, 1, 1, 1));
                source.rolloffMode = AudioRolloffMode.Custom;
            }
            return source;
        }

        void MakeVoices(Voice[] destination, bool isUi)
        {
            for (int i = 0; i < destination.Length; i++)
            {
                var source = MakeSource((isUi ? "UI " : "World sound ") + (i + 1), !isUi);
                destination[i] = new Voice { Source = source };
            }
        }

        internal static void PlayUi(string key)
        {
            if (!active || DesktopOptions.UiVolume <= 0 || StarMasterOutput.IsMuted) return;
            active.Enqueue(active.Default(key), default, .29f, 1, true, false);
        }

        internal static void PlayEffect(string key)
        {
            if (!active || DesktopOptions.EffectVolume <= 0 || StarMasterOutput.IsMuted) return;
            active.Enqueue(active.Default(key), default, .38f, 1, false, false);
        }

        internal void PlayWorld(string key, string fallback, string root, string alias, Vector3 at, Vector3 focus,
            Camera camera, float volume = 1, float pitch = 1)
        {
            if (volume <= 0 || DesktopOptions.EffectVolume <= 0 || StarMasterOutput.IsMuted) return;
            float gain = .56f * Gain(volume);
            if (gain < .005f) return;
            gain *= Attenuation(at, focus, camera, .005f / gain);
            if (gain < .005f) return;
            var clip = Ready(alias);
            if (!clip) clip = Default(key);
            if (!clip) clip = Ready(Relative(root, key));
            if (!clip) clip = Default(fallback);
            if (clip) Enqueue(clip, at, gain, pitch, false, true);
        }

        internal static float Attenuation(Vector3 position, Vector3 focus, Camera camera, float minGain = 0)
        {
            float weight = 1f / (1f + (position - focus).sqrMagnitude * .013f);
            if (weight < minGain) return 0;
            return InView(position, camera) ? weight : weight * .32f;
        }

        static bool InView(Vector3 position, Camera camera)
        {
            if (!camera) return true;
            Vector3 where = camera.WorldToViewportPoint(position);
            return where.z > 0 && where.x >= 0 && where.x <= 1 && where.y >= 0 && where.y <= 1;
        }

        void Enqueue(AudioClip clip, Vector3 position, float gain, float pitch, bool isUi, bool spatial)
        {
            if (!clip || gain < .005f) return;
            if (pending.TryGetValue(clip, out var previous) && previous.Gain >= gain) return;
            pending[clip] = new Request(clip, position, gain, pitch, isUi, spatial);
        }

        AudioClip Default(string key) => key != null && defaults.TryGetValue(key, out var clip) ? clip : null;

        string Relative(string root, string key)
        {
            if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(key) || Default(key)) return null;
            var scope = (root, key);
            if (resolvedPaths.TryGetValue(scope, out string existing)) return existing;
            string file = null;
            try
            {
                if (Format(key) != AudioType.UNKNOWN) file = PackFiles.Find(root, key);
            }
            catch (Exception error) when (PackFiles.IsReadError(error))
            {
                Debug.LogWarning("[StarPlan] 包内音效路径无效：" + PackFiles.DescribeError(error));
            }
            resolvedPaths[scope] = file;
            return file;
        }

        internal Task<AudioClip> Warm(string root, string key, string alias = null)
        {
            return Load(alias ?? Relative(root, key));
        }

        internal void InvalidatePaths()
        {
            resolvedPaths.Clear();
            retired.AddRange(files.Values);
            files.Clear();
            requestedTrack = null;
        }

        AudioClip Ready(string path)
        {
            if (path == null) return null;
            var task = Load(path);
            return task.IsCompletedSuccessfully ? task.Result : null;
        }

        Task<AudioClip> Load(string path)
        {
            if (path == null || stopping) return Task.FromResult<AudioClip>(null);
            if (!files.TryGetValue(path, out var task))
            {
                task = LoadFile(path);
                files.Add(path, task);
            }
            return task;
        }

        async Task<AudioClip> LoadFile(string path)
        {
            try
            {
                var format = Format(path);
                if (format == AudioType.UNKNOWN || !File.Exists(path)) return null;
                using (var request = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, format))
                {
                    var operation = request.SendWebRequest();
                    while (!operation.isDone && !stopping) await Task.Yield();
                    if (stopping) return null;
                    if (request.result == UnityWebRequest.Result.Success)
                    {
                        var clip = DownloadHandlerAudioClip.GetContent(request);
                        if (clip && clip.samples > 0 && clip.loadState != AudioDataLoadState.Failed) return clip;
                        if (clip) Destroy(clip);
                    }
                    Debug.LogWarning("[StarPlan] 无法解码声音：" + Path.GetFileName(path));
                }
            }
            catch (Exception error) when (PackFiles.IsReadError(error) || error is InvalidOperationException)
            {
                Debug.LogWarning("[StarPlan] 无法载入声音：" + Path.GetFileName(path));
            }
            return null;
        }

        static AudioType Format(string path) => Path.GetExtension(path)?.ToLowerInvariant() switch
        {
            ".wav" => AudioType.WAV,
            ".ogg" => AudioType.OGGVORBIS,
            ".mp3" => AudioType.MPEG,
            _ => AudioType.UNKNOWN
        };

        internal async Task SetMusic(bool inMatch, string customPath = null)
        {
            string resource = "Audio/Music/" + (inMatch ? "match" : "menu");
            string key = customPath ?? resource;
            if (requestedTrack == key) return;
            requestedTrack = key;
            int revision = ++trackVersion;
            AudioClip clip = customPath == null ? null : await Load(customPath);
            if (stopping || revision != trackVersion) return;
            if (!clip) clip = Resources.Load<AudioClip>(resource);
            if (!clip) return;
            for (int i = 0; i < music.Length; i++)
            {
                if (music[i].clip != clip || !music[i].isPlaying) continue;
                BeginFade(i);
                return;
            }
            int former = mix[1] > mix[0] ? 1 : 0;
            int next = 1 - former;
            mix[next] = 0;
            music[next].Stop();
            music[next].clip = clip;
            music[next].volume = musicGain[next] = 0;
            music[next].Play();
            BeginFade(next);
        }

        void BeginFade(int next)
        {
            incoming = next;
            fadeElapsed = 0;
            Array.Copy(mix, fadeFrom, mix.Length);
        }

        void LateUpdate()
        {
            double now = AudioSettings.dspTime;
            foreach (var request in pending.Values) StartVoice(request, now);
            pending.Clear();
            Mix(world, WorldHeadroom * DesktopOptions.EffectVolume, now);
            Mix(ui, UiHeadroom * DesktopOptions.UiVolume, now);
            fadeElapsed = Mathf.Min(FadeSeconds, fadeElapsed + Time.unscaledDeltaTime);
            for (int i = 0; i < music.Length; i++)
            {
                mix[i] = Mathf.Lerp(fadeFrom[i], i == incoming ? 1 : 0, fadeElapsed / FadeSeconds);
                float gain = mix[i] * MusicHeadroom * DesktopOptions.MusicVolume;
                if (musicGain[i] != gain)
                    music[i].volume = musicGain[i] = gain;
                if (i != incoming && fadeElapsed >= FadeSeconds && music[i].clip)
                {
                    music[i].Stop();
                    music[i].clip = null;
                }
            }
            if (retired.Count != 0) ClearRetired(now);
        }

        void ClearRetired(double now)
        {
            for (int i = retired.Count - 1; i >= 0; i--)
            {
                var task = retired[i];
                if (!task.IsCompleted) continue;
                if (task.IsCompletedSuccessfully && task.Result)
                {
                    var clip = task.Result;
                    if (Array.Exists(music, deck => deck.clip == clip) ||
                        Array.Exists(world, voice => voice.Clip == clip && voice.Until > now)) continue;
                    Destroy(clip);
                }
                retired.RemoveAt(i);
            }
        }

        void StartVoice(Request cue, double now)
        {
            Voice[] group = cue.Ui ? ui : world;
            Voice available = null;
            int copies = 0;
            foreach (var voice in group)
            {
                if (voice.Until <= now)
                {
                    available ??= voice;
                    continue;
                }
                if (voice.Clip == cue.Clip) copies++;
            }
            if (available == null || copies >= VoicesPerClip) return;
            AudioSource source = available.Source;
            source.transform.position = cue.Position;
            source.spatialBlend = cue.Spatial ? 1 : 0;
            source.pitch = Pitch(cue.Pitch) * UnityEngine.Random.Range(.96f, 1.04f);
            source.clip = available.Clip = cue.Clip;
            available.Gain = cue.Gain;
            available.Until = now + cue.Clip.length / source.pitch;
            available.Starting = true;
        }

        static void Mix(Voice[] group, float headroom, double now)
        {
            float gain = 0;
            foreach (var voice in group)
                if (voice.Until > now) gain += voice.Gain;
            float scale = gain > 0 ? Mathf.Min(1, headroom / gain) : 0;
            foreach (var voice in group)
            {
                if (voice.Until <= now) continue;
                float volume = voice.Gain * scale;
                if (voice.AppliedGain != volume)
                    voice.Source.volume = voice.AppliedGain = volume;
                if (!voice.Starting) continue;
                voice.Starting = false;
                voice.Source.Play();
            }
        }

        static float Gain(float value) => float.IsNaN(value) ? 1 : Mathf.Clamp01(value);
        static float Pitch(float value) => float.IsNaN(value) ? 1 : Mathf.Clamp(value, .25f, 2f);

        void OnDestroy()
        {
            stopping = true;
            if (active == this) active = null;
            foreach (var task in retired)
                if (task.IsCompletedSuccessfully && task.Result) Destroy(task.Result);
            foreach (var task in files.Values)
                if (task.IsCompletedSuccessfully && task.Result) Destroy(task.Result);
        }
    }
}
