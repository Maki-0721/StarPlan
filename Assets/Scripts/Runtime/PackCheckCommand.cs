using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using UnityEngine;

namespace StarPlan
{
    internal static class PackCheckCommand
    {
        const string Flag = "--check-pack";
        static readonly string[] Arguments = Environment.GetCommandLineArgs();
        static readonly int Index = Array.IndexOf(Arguments, Flag);
        internal static bool Requested => Index >= 0;

        internal static bool RunIfRequested()
        {
            if (!Requested) return false;
            HidePlayerWindow();
            int exitCode;
            string output;
            try
            {
                if (Index + 1 >= Arguments.Length || string.IsNullOrWhiteSpace(Arguments[Index + 1]))
                {
                    output = "用法：StarPlan.exe --check-pack <包路径>";
                    exitCode = 2;
                }
                else
                {
                    string cache = Path.Combine(DesktopDiagnostics.ApplicationDirectory, ".starplan-data", "checks");
                    PackCheckResult result = new PackChecker(cache).Check(Arguments[Index + 1]);
                    output = result.AsText();
                    exitCode = result.Errors == 0 ? 0 : 1;
                }
            }
            catch (Exception error)
            {
                output = "检查失败：" + error.Message;
                exitCode = 2;
            }

            try { WriteOutput(output); }
            catch (IOException error)
            {
                UnityEngine.Debug.LogError("无法写入检查结果：" + error.Message);
                exitCode = 2;
            }
            Application.Quit(exitCode);
            return true;
        }

        static void HidePlayerWindow()
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            using var process = Process.GetCurrentProcess();
            IntPtr window = process.MainWindowHandle;
            if (window != IntPtr.Zero) ShowWindow(window, 0);
#endif
        }

        static void WriteOutput(string message)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            const int standardOutput = -11;
            const int parentProcess = -1;
            IntPtr output = GetStdHandle(standardOutput);
            if (output == IntPtr.Zero || output == new IntPtr(-1))
            {
                AttachConsole(parentProcess);
                output = GetStdHandle(standardOutput);
            }
            if (output != IntPtr.Zero && output != new IntPtr(-1))
            {
                if (GetConsoleMode(output, out _))
                {
                    foreach (string line in message.Split('\n'))
                    {
                        string text = line.TrimEnd('\r') + "\r\n";
                        if (!WriteConsoleW(output, text, text.Length, out int written, IntPtr.Zero) || written != text.Length)
                            throw new IOException("控制台输出中断。");
                    }
                }
                else
                {
                    using var stream = new FileStream(new SafeFileHandle(output, false), FileAccess.Write);
                    using var writer = new StreamWriter(stream, new UTF8Encoding(false));
                    writer.WriteLine(message);
                }
                return;
            }
#endif
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.WriteLine(message);
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int processId);
        [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int kind);
        [DllImport("kernel32.dll")] static extern bool GetConsoleMode(IntPtr handle, out uint mode);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern bool WriteConsoleW(IntPtr handle, string text, int length, out int written, IntPtr reserved);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr window, int command);
#endif
    }
}
