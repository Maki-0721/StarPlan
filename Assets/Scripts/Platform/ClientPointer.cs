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
            IntPtr window = GetActiveWindow();
            if (window == IntPtr.Zero || !GetClientRect(window, out var client) ||
                !GetCursorPos(out var cursor) || !ScreenToClient(window, ref cursor)) return false;
            size = new Vector2(client.Right - client.Left, client.Bottom - client.Top);
            position = new Vector2(cursor.X - client.Left, client.Bottom - 1 - cursor.Y);
#else
            position = Input.mousePosition;
            size = new Vector2(Screen.width, Screen.height);
#endif
            return position.x >= 0 && position.y >= 0 && position.x < size.x && position.y < size.y;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        [StructLayout(LayoutKind.Sequential)]
        struct Pixel { internal int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        struct ClientRect { internal int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Pixel pixel);
        [DllImport("user32.dll")] static extern bool ScreenToClient(IntPtr window, ref Pixel pixel);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out ClientRect client);
#endif
    }
}
