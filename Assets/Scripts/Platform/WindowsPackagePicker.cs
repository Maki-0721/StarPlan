using System;
using System.Threading.Tasks;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
#endif

namespace StarPlan
{
    public static class WindowsPackagePicker
    {
        public static Task<string> ChooseFolderAsync()
        {
#if UNITY_EDITOR_WIN
            return Task.FromResult(UnityEditor.EditorUtility.OpenFolderPanel("选择包根目录", "", ""));
#elif UNITY_STANDALONE_WIN
            return ShowAsync(ChooseFolder);
#else
            return Task.FromResult("");
#endif
        }

        public static Task<string> ChooseZipAsync()
        {
#if UNITY_EDITOR_WIN
            return Task.FromResult(UnityEditor.EditorUtility.OpenFilePanel("选择 ZIP 包", "", "zip"));
#elif UNITY_STANDALONE_WIN
            return ShowAsync(ChooseZip);
#else
            return Task.FromResult("");
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private static Task<string> ShowAsync(Func<IntPtr, string> show)
        {
            IntPtr owner = GetActiveWindow();
            if (owner == IntPtr.Zero)
            {
                using (Process process = Process.GetCurrentProcess())
                    owner = process.MainWindowHandle;
            }

            var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                int initialized = OleInitialize(IntPtr.Zero);
                try
                {
                    Marshal.ThrowExceptionForHR(initialized);
                    completion.SetResult(show(owner));
                }
                catch (Exception error)
                {
                    completion.SetException(error);
                }
                finally
                {
                    if (initialized >= 0)
                        OleUninitialize();
                }
            });
            thread.IsBackground = true;
            thread.Start();
            return completion.Task;
        }

        private static string ChooseFolder(IntPtr owner)
        {
            const uint returnFolders = 0x0001;
            const uint editBox = 0x0010;
            const uint newDialogStyle = 0x0040;
            const uint hideNewFolder = 0x0200;
            const int nameCapacity = 260;
            IntPtr nameBuffer = Marshal.AllocHGlobal(nameCapacity * sizeof(char));
            try
            {
                var browse = new BrowseInfo
                {
                    Owner = owner,
                    DisplayName = nameBuffer,
                    Title = "选择包根目录（内含 chars、Equipment、ui 或 map）",
                    Flags = returnFolders | editBox | newDialogStyle | hideNewFolder
                };
                IntPtr item = SHBrowseForFolderW(ref browse);
                if (item == IntPtr.Zero)
                    return "";

                try
                {
                    var path = new StringBuilder(32768);
                    if (!SHGetPathFromIDListEx(item, path, (uint)path.Capacity, 0))
                        throw new InvalidOperationException("所选位置没有可读取的文件系统路径。");
                    return path.ToString();
                }
                finally
                {
                    Marshal.FreeCoTaskMem(item);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(nameBuffer);
            }
        }

        private static string ChooseZip(IntPtr owner)
        {
            const uint noChangeDirectory = 0x0008;
            const uint pathMustExist = 0x0800;
            const uint fileMustExist = 0x1000;
            const uint explorerStyle = 0x00080000;
            const int pathCapacity = 32768;
            IntPtr filter = Marshal.StringToHGlobalUni("ZIP 包 (*.zip)\0*.zip\0\0");
            IntPtr path = IntPtr.Zero;
            try
            {
                path = Marshal.AllocHGlobal(pathCapacity * sizeof(char));
                Marshal.WriteInt16(path, 0);
                var open = new OpenFileName
                {
                    Size = (uint)Marshal.SizeOf<OpenFileName>(),
                    Owner = owner,
                    Filter = filter,
                    FilterIndex = 1,
                    File = path,
                    MaxFile = pathCapacity,
                    Title = "选择 ZIP 包",
                    Flags = explorerStyle | fileMustExist | pathMustExist | noChangeDirectory
                };
                if (GetOpenFileNameW(ref open))
                    return Marshal.PtrToStringUni(path) ?? "";

                int error = CommDlgExtendedError();
                if (error != 0)
                    throw new InvalidOperationException($"无法打开 ZIP 选择器（0x{error:X}）。");
                return "";
            }
            finally
            {
                Marshal.FreeHGlobal(path);
                Marshal.FreeHGlobal(filter);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct BrowseInfo
        {
            public IntPtr Owner;
            public IntPtr Root;
            public IntPtr DisplayName;
            public string Title;
            public uint Flags;
            public IntPtr Callback;
            public IntPtr Parameter;
            public int Image;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OpenFileName
        {
            public uint Size;
            public IntPtr Owner;
            public IntPtr Instance;
            public IntPtr Filter;
            public IntPtr CustomFilter;
            public uint MaxCustomFilter;
            public uint FilterIndex;
            public IntPtr File;
            public uint MaxFile;
            public IntPtr FileTitle;
            public uint MaxFileTitle;
            public IntPtr InitialDirectory;
            public string Title;
            public uint Flags;
            public ushort FileOffset;
            public ushort FileExtension;
            public IntPtr DefaultExtension;
            public IntPtr CustomData;
            public IntPtr Hook;
            public IntPtr TemplateName;
            public IntPtr Reserved;
            public uint ReservedFlags;
            public uint ExtendedFlags;
        }

        [DllImport("user32.dll", ExactSpelling = true)]
        private static extern IntPtr GetActiveWindow();

        [DllImport("ole32.dll", ExactSpelling = true)]
        private static extern int OleInitialize(IntPtr reserved);

        [DllImport("ole32.dll", ExactSpelling = true)]
        private static extern void OleUninitialize();

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern IntPtr SHBrowseForFolderW(ref BrowseInfo browse);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool SHGetPathFromIDListEx(IntPtr item, StringBuilder path, uint capacity, uint flags);

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern bool GetOpenFileNameW(ref OpenFileName open);

        [DllImport("comdlg32.dll", ExactSpelling = true)]
        private static extern int CommDlgExtendedError();
#endif
    }
}
