using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace StarPlan
{
    // Native input reaches the same legacy Unity Input and EventSystem paths used during play.
    // Check the foreground window before moving the pointer or initiating an input.
    internal sealed class SelfTestInput : IDisposable
    {
        const uint MouseInput = 0, KeyboardInput = 1;
        const uint LeftDown = 0x0002, RightDown = 0x0008, KeyUp = 0x0002;
        static readonly uint ProcessId = GetCurrentProcessId();
        readonly HashSet<ushort> pressed = new HashSet<ushort>();
        readonly Point initialCursor;
        bool left, right;

        internal SelfTestInput() => GetCursorPos(out initialCursor);

        internal bool Focused => OwnForeground() != IntPtr.Zero && Application.isFocused;

        internal void Move(Vector2 position)
        {
            var window = Foreground();
            if (!GetClientRect(window, out var rect) || Screen.width <= 0 || Screen.height <= 0)
                throw new InvalidOperationException("无法测量游戏窗口。");
            int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
            if (width <= 0 || height <= 0 || position.x < 0 || position.y < 0 ||
                position.x >= Screen.width || position.y >= Screen.height)
                throw new InvalidOperationException($"输入坐标在游戏窗口外：{position}");
            var point = new Point
            {
                X = Mathf.Clamp(Mathf.FloorToInt(position.x * width / Screen.width), 0, width - 1),
                Y = Mathf.Clamp(height - 1 - Mathf.FloorToInt(position.y * height / Screen.height), 0, height - 1)
            };
            if (!ClientToScreen(window, ref point) || OwnForeground() != window || !SetCursorPos(point.X, point.Y))
                throw new InvalidOperationException("无法移动游戏鼠标。");
        }

        internal void Button(bool secondary, bool down)
        {
            Foreground();
            SendButton(secondary, down);
            if (secondary) right = down;
            else left = down;
        }

        internal void Key(KeyCode key, bool down)
        {
            Foreground();
            ushort vk = VirtualKey(key);
            SendKey(vk, down);
            if (down) pressed.Add(vk);
            else pressed.Remove(vk);
        }

        internal void Release()
        {
            if (left) TryRelease(() => SendButton(false, false));
            if (right) TryRelease(() => SendButton(true, false));
            foreach (ushort vk in pressed) TryRelease(() => SendKey(vk, false));
            left = right = false;
            pressed.Clear();
        }

        public void Dispose()
        {
            Release();
            if (Focused) SetCursorPos(initialCursor.X, initialCursor.Y);
        }

        static IntPtr OwnForeground()
        {
            var window = GetForegroundWindow();
            return window != IntPtr.Zero && GetWindowThreadProcessId(window, out uint owner) != 0 &&
                owner == ProcessId ? window : IntPtr.Zero;
        }

        static IntPtr Foreground()
        {
            var window = OwnForeground();
            if (window == IntPtr.Zero || !Application.isFocused)
                throw new InvalidOperationException("游戏窗口失去前台焦点。");
            return window;
        }

        static void SendButton(bool secondary, bool down)
        {
            uint press = secondary ? RightDown : LeftDown;
            Send(new NativeInput
            {
                Type = MouseInput,
                Data = new NativeData { Mouse = new MousePacket { Flags = down ? press : press << 1 } }
            });
        }

        static void SendKey(ushort key, bool down) => Send(new NativeInput
        {
            Type = KeyboardInput,
            Data = new NativeData
            {
                Keyboard = new KeyboardPacket { Key = key, Flags = down ? 0u : KeyUp }
            }
        });

        static void Send(NativeInput input)
        {
            if (SendInput(1, ref input, Marshal.SizeOf<NativeInput>()) != 1)
                throw new InvalidOperationException("Windows 拒绝了自检键鼠事件。");
        }

        static void TryRelease(Action release)
        {
            try { release(); }
            catch (InvalidOperationException) { }
        }

        static ushort VirtualKey(KeyCode key)
        {
            if (key >= KeyCode.A && key <= KeyCode.Z) return (ushort)(0x41 + (int)key - (int)KeyCode.A);
            if (key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9) return (ushort)(0x30 + (int)key - (int)KeyCode.Alpha0);
            switch (key)
            {
                case KeyCode.Space: return 0x20;
                case KeyCode.Escape: return 0x1B;
                case KeyCode.Tab: return 0x09;
                case KeyCode.Return: return 0x0D;
                case KeyCode.UpArrow: return 0x26;
                case KeyCode.DownArrow: return 0x28;
                case KeyCode.LeftArrow: return 0x25;
                case KeyCode.RightArrow: return 0x27;
                default: throw new ArgumentException("未定义的自检按键：" + key);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Point { internal int X, Y; }
        [StructLayout(LayoutKind.Sequential)]
        struct ClientRect { internal int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct NativeInput { internal uint Type; internal NativeData Data; }
        [StructLayout(LayoutKind.Explicit)]
        struct NativeData
        {
            [FieldOffset(0)] internal MousePacket Mouse;
            [FieldOffset(0)] internal KeyboardPacket Keyboard;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct MousePacket { internal int X, Y; internal uint Data, Flags, Time; internal UIntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)]
        struct KeyboardPacket { internal ushort Key, Scan; internal uint Flags, Time; internal UIntPtr Extra; }

        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr window, ref Point point);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out ClientRect rect);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, ref NativeInput input, int size);
    }
}
