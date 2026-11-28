using System;
using System.IO;
using UnityEngine;

namespace StarPlan
{
    [Serializable]
    internal sealed class DesktopSettings
    {
        public int width, height;
        public bool fullscreen;
        public int quality = 2;
        public int frameLimit = 60;
        public float master = 1, effects = 1, music = 1, ui = 1;
        public bool damageNumbers = true;
        public bool edgePan = true;
        public float cameraSpeed = 1;

        internal DesktopSettings Copy() => (DesktopSettings)MemberwiseClone();

        internal void Normalize()
        {
            if (width <= 0 || height <= 0) { width = 0; height = 0; }
            quality = Mathf.Clamp(quality, 0, 2);
            if (frameLimit != 60 && frameLimit != 120 && frameLimit != -1) frameLimit = 60;
            master = Gain(master);
            effects = Gain(effects);
            music = Gain(music);
            ui = Gain(ui);
            cameraSpeed = float.IsNaN(cameraSpeed) ? 1 : Mathf.Clamp(cameraSpeed, .4f, 2);
        }

        static float Gain(float value) => float.IsNaN(value) ? 1 : Mathf.Clamp01(value);
    }

    internal static class DesktopOptions
    {
        static readonly string[] QualityNames = { "Low", "Medium", "High" };
        static string file;
        static DesktopSettings current = new DesktopSettings();

        internal static DesktopSettings Copy() => current.Copy();
        internal static float EffectVolume => current.effects;
        internal static float MusicVolume => current.music;
        internal static float UiVolume => current.ui;
        internal static bool EdgePanEnabled => current.edgePan;
        internal static float CameraMoveSpeed => current.cameraSpeed;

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
            Apply(value);
        }

        internal static bool Save(DesktopSettings settings)
        {
            Apply(settings.Copy());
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

        static void Apply(DesktopSettings settings)
        {
            settings.Normalize();
            current = settings;
            int quality = Array.IndexOf(QualitySettings.names, QualityNames[settings.quality]);
            if (quality >= 0 && quality != QualitySettings.GetQualityLevel())
                QualitySettings.SetQualityLevel(quality, true);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = settings.frameLimit;
            StarMasterOutput.SetVolume(settings.master);
            BattleReadouts.DamageNumbersEnabled = settings.damageNumbers;
            if (settings.width > 0)
            {
                var mode = settings.fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
                if (Screen.width != settings.width || Screen.height != settings.height || Screen.fullScreenMode != mode)
                    Screen.SetResolution(settings.width, settings.height, mode);
            }
        }
    }
}
