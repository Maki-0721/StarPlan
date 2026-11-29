using UnityEngine;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
using System;
using System.Runtime.InteropServices;
#endif

namespace StarPlan
{
    internal static class ClientPointer
    {
        internal static bool TryRead(out Vector2 position, out Vector2 size)
        {
            position = default;
            size = default;
            if (!Application.isFocused) return false;
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            // GetActiveWindow is local to the calling thread. Use the real foreground game client.
            IntPtr window = GetForegroundWindow();
            if (window != IntPtr.Zero && GetWindowThreadProcessId(window, out var process) != 0 &&
                process == ProcessId && GetClientRect(window, out var client) &&
                GetCursorPos(out var cursor) && ScreenToClient(window, ref cursor))
            {
                size = new Vector2(client.Right - client.Left, client.Bottom - client.Top);
                position = new Vector2(cursor.X - client.Left, client.Bottom - 1 - cursor.Y);
                return Inside(position, size);
            }
#endif
            position = Input.mousePosition;
            size = new Vector2(Screen.width, Screen.height);
            return Inside(position, size);
        }

        static bool Inside(Vector2 point, Vector2 size) =>
            point.x >= 0 && point.y >= 0 && point.x < size.x && point.y < size.y;

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        static readonly uint ProcessId = GetCurrentProcessId();
        [StructLayout(LayoutKind.Sequential)]
        struct Pixel { internal int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct ClientRect { internal int Left, Top, Right, Bottom; }

        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Pixel pixel);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window, ref Pixel pixel);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out ClientRect client);
#endif
    }
}
