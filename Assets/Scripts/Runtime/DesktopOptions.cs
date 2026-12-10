using System;
using System.IO;
using UnityEngine;

namespace StarPlan
{
    [Serializable]
    internal sealed class DesktopSettings
    {
        public int width, height;
        public bool fullscreen, vSync, showFps;
        public int quality = 2;
        public int frameLimit = 60;
        public float master = 1, effects = 1, music = 1, ui = 1;
        public bool damageNumbers = true;
        public bool edgePan = true;
        public bool confineWindowCursor = true;
        public float cameraSpeed = 1;
        public bool smartCast = true;
        public string summonerFirst = SummonerSpells.Flash, summonerSecond = SummonerSpells.Teleport;
        public KeyCode[] bindings = GameplayBindings.Defaults();

        internal DesktopSettings Copy()
        {
            var copy = (DesktopSettings)MemberwiseClone();
            copy.bindings = (KeyCode[])bindings.Clone();
            return copy;
        }

        internal bool Normalize()
        {
            if (width <= 0 || height <= 0) { width = 0; height = 0; }
            quality = Mathf.Clamp(quality, 0, 2);
            if (Array.IndexOf(DesktopOptions.FrameLimits, frameLimit) < 0) frameLimit = 60;
            bindings = GameplayBindings.Normalize(bindings, out bool migratedBindings);
            SummonerSpells.Normalize(ref summonerFirst, ref summonerSecond);
            master = Gain(master);
            effects = Gain(effects);
            music = Gain(music);
            ui = Gain(ui);
            cameraSpeed = float.IsNaN(cameraSpeed) ? 1 : Mathf.Clamp(cameraSpeed, .4f, 2);
            return migratedBindings;
        }

        static float Gain(float value) => float.IsNaN(value) ? 1 : Mathf.Clamp01(value);
    }

    internal static class DesktopOptions
    {
        internal const int DisplayRefresh = -2;
        internal static readonly int[] FrameLimits = { 30, 60, 120, 144, 165, 240, -1, DisplayRefresh };
        static readonly string[] QualityNames = { "Low", "Medium", "High" };
        static string file;
        static DesktopSettings current = new DesktopSettings();
        static string[] bindingLabels = Array.ConvertAll(current.bindings, GameplayBindings.KeyName);
        static float nextRefreshCheck;

        internal static DesktopSettings Copy() => current.Copy();
        internal static float EffectVolume => current.effects;
        internal static float MusicVolume => current.music;
        internal static float UiVolume => current.ui;
        internal static bool EdgePanEnabled => current.edgePan;
        internal static bool ConfineWindowCursor => current.confineWindowCursor;
        internal static float CameraMoveSpeed => current.cameraSpeed;
        internal static bool SmartCast => current.smartCast;
        internal static bool ShowFps => current.showFps;
        internal static string SummonerAt(int index) => index == 0 ? current.summonerFirst : current.summonerSecond;

        internal static void ChooseSummoner(int index, string id)
        {
            string first = index == 0 ? id : current.summonerFirst == id ? current.summonerSecond : current.summonerFirst;
            string second = index == 1 ? id : current.summonerSecond == id ? current.summonerFirst : current.summonerSecond;
            current.summonerFirst = first;
            current.summonerSecond = second;
            WriteCurrentSettings();
        }
        internal static bool Pressed(GameplayBinding action) => GameplayBindings.Pressed(current.bindings, action);
        internal static string Label(GameplayBinding action) => bindingLabels[(int)action];
        internal static int DisplayHz => Mathf.Max(1, Mathf.RoundToInt((float)Screen.currentResolution.refreshRateRatio.value));

        internal static void UpdateDisplayLimit()
        {
            if (current.frameLimit != DisplayRefresh || Time.unscaledTime < nextRefreshCheck) return;
            nextRefreshCheck = Time.unscaledTime + 1;
            int rate = DisplayHz;
            if (Application.targetFrameRate != rate) Application.targetFrameRate = rate;
        }

        internal static void Load(string path)
        {
            file = path;
            var value = new DesktopSettings();
            try
            {
                if (File.Exists(file)) JsonUtility.FromJsonOverwrite(File.ReadAllText(file), value);
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException || error is ArgumentException)
            {
                value = new DesktopSettings();
                Debug.LogWarning("[StarPlan] 无法读取本机设置：" + error.Message);
            }
            if (Apply(value)) WriteCurrentSettings();
        }

        internal static bool Save(DesktopSettings settings)
        {
            Apply(settings.Copy());
            return WriteCurrentSettings();
        }

        static bool WriteCurrentSettings()
        {
            string folder = Path.GetDirectoryName(file);
            string temporary = Path.Combine(folder, ".settings-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(folder);
                File.WriteAllText(temporary, JsonUtility.ToJson(current, true));
                if (File.Exists(file)) File.Replace(temporary, file, null);
                else File.Move(temporary, file);
                return true;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                Debug.LogWarning("[StarPlan] 无法保存本机设置：" + error.Message);
                return false;
            }
            finally
            {
                if (File.Exists(temporary))
                {
                    try { File.Delete(temporary); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        static bool Apply(DesktopSettings settings)
        {
            bool migratedBindings = settings.Normalize();
            current = settings;
            bindingLabels = Array.ConvertAll(current.bindings, GameplayBindings.KeyName);
            int quality = Array.IndexOf(QualitySettings.names, QualityNames[settings.quality]);
            if (quality >= 0 && quality != QualitySettings.GetQualityLevel())
                QualitySettings.SetQualityLevel(quality, true);
            QualitySettings.vSyncCount = settings.vSync ? 1 : 0;
            Application.targetFrameRate = settings.frameLimit == DisplayRefresh ? DisplayHz : settings.frameLimit;
            StarMasterOutput.SetVolume(settings.master);
            BattleReadouts.DamageNumbersEnabled = settings.damageNumbers;
            if (settings.width > 0)
            {
                var mode = settings.fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
                if (Screen.width != settings.width || Screen.height != settings.height || Screen.fullScreenMode != mode)
                    Screen.SetResolution(settings.width, settings.height, mode);
            }
            return migratedBindings;
        }
    }
}
