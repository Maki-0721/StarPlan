using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace StarPlan
{
    // Read only for the opt-in command. A run never opens or changes the player's saved preferences.
    internal sealed class SelfTestConfig
    {
        const string Flag = "--selftest";
        static readonly string[] Arguments = Environment.GetCommandLineArgs();
        internal static readonly bool Requested = Application.platform == RuntimePlatform.WindowsPlayer &&
            Array.IndexOf(Arguments, Flag) >= 0;
        internal static SelfTestConfig Current { get; } = Requested ? new SelfTestConfig() : null;

        internal string RunDirectory { get; }
        internal string StateDirectory { get; }
        internal string LocalPacks { get; }
        internal bool MotionAudit => Array.IndexOf(Arguments, "--selftest-motion") >= 0;
        internal bool SkinAudit => Array.IndexOf(Arguments, "--selftest-skins") >= 0;

        SelfTestConfig()
        {
            string besideProgram = DesktopDiagnostics.ApplicationDirectory;
            string root = FindWorkspace(besideProgram);
            string versionDirectory = Path.Combine(Option("--selftest-output") ?? Path.Combine(root, "work", "selftest"),
                Application.version);
            string date = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
            RunDirectory = Path.GetFullPath(Path.Combine(versionDirectory, date));
            StateDirectory = Path.Combine(RunDirectory, ".session");
            LocalPacks = Path.GetFullPath(Option("--selftest-local") ?? Path.Combine(root, "packs-local"));
        }

        static string FindWorkspace(string start)
        {
            for (var folder = new DirectoryInfo(start); folder != null; folder = folder.Parent)
                if (Directory.Exists(Path.Combine(folder.FullName, "engine", "ProjectSettings")) ||
                    Directory.Exists(Path.Combine(folder.FullName, "packs-local"))) return folder.FullName;
            return start;
        }

        static string Option(string name)
        {
            int i = Array.IndexOf(Arguments, name);
            return i >= 0 && i + 1 < Arguments.Length && !Arguments[i + 1].StartsWith("--", StringComparison.Ordinal)
                ? Arguments[i + 1] : null;
        }
    }
}
