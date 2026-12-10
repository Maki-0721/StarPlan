using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace StarPlan
{
    internal enum GameplayBinding
    {
        SkillQ, SkillW, SkillE, SkillR, Summoner1, Summoner2,
        Item1, Item2, Item3, Item4, Item5, Item6,
        Shop, Stats, CameraLock, CameraFollow, Menu, Recall, Ward
    }

    internal static class GameplayBindings
    {
        static readonly KeyCode[] DefaultKeys =
        {
            KeyCode.Q, KeyCode.W, KeyCode.E, KeyCode.R, KeyCode.D, KeyCode.F,
            KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4, KeyCode.Alpha5, KeyCode.Alpha6,
            KeyCode.P, KeyCode.C, KeyCode.Y, KeyCode.Space, KeyCode.Escape, KeyCode.B, KeyCode.T
        };

        static readonly string[] ActionNames =
        {
            "技能 Q", "技能 W", "技能 E", "技能 R", "召唤师技能 1", "召唤师技能 2",
            "装备 1", "装备 2", "装备 3", "装备 4", "装备 5", "装备 6",
            "商店", "属性页", "镜头锁定", "镜头回到自身", "对局菜单", "回城", "侦查眼"
        };

        static readonly Dictionary<KeyCode, string> FixedActions = new Dictionary<KeyCode, string>
        {
            { KeyCode.UpArrow, "移动" }, { KeyCode.DownArrow, "移动" },
            { KeyCode.LeftArrow, "移动" }, { KeyCode.RightArrow, "移动" },
            { KeyCode.Tab, "计分板" }, { KeyCode.F5, "重读人物包" }, { KeyCode.F8, "恢复大厅布局" }
        };

        static readonly KeyCode[] KeyboardKeys = ((KeyCode[])Enum.GetValues(typeof(KeyCode)))
            .Where(IsKeyboardKey).Distinct().ToArray();

        internal static int Count => DefaultKeys.Length;
        internal static string ActionName(int action) => ActionNames[action];
        internal static KeyCode[] Defaults() => (KeyCode[])DefaultKeys.Clone();
        internal static GameplayBinding Skill(int index) => GameplayBinding.SkillQ + index;
        internal static GameplayBinding Item(int index) => GameplayBinding.Item1 + index;

        internal static KeyCode[] Normalize(KeyCode[] keys, out bool migrated)
        {
            migrated = false;
            int recall = (int)GameplayBinding.Recall;
            if (keys == null || keys.Length < recall || keys.Length > Count) return Defaults();
            var used = new HashSet<KeyCode>();
            foreach (var key in keys)
                if (!IsKeyboardKey(key) || FixedActions.ContainsKey(key) || !used.Add(key)) return Defaults();
            if (keys.Length == Count) return keys;

            var updated = new KeyCode[Count];
            keys.CopyTo(updated, 0);
            if (keys.Length == recall)
            {
                int shop = (int)GameplayBinding.Shop;
                if (updated[shop] == KeyCode.B)
                {
                    updated[shop] = TakeUnused(used, KeyCode.P, KeyCode.O);
                    used.Remove(KeyCode.B);
                }
                updated[recall] = TakeUnused(used, KeyCode.B, KeyCode.H);
            }
            updated[(int)GameplayBinding.Ward] = TakeUnused(used, KeyCode.T, KeyCode.U);
            migrated = true;
            return updated;
        }

        static KeyCode TakeUnused(HashSet<KeyCode> used, KeyCode preferred, KeyCode alternate)
        {
            if (used.Add(preferred)) return preferred;
            if (used.Add(alternate)) return alternate;
            return KeyboardKeys.First(key => key >= KeyCode.A && key <= KeyCode.Z && used.Add(key));
        }

        internal static bool TryChange(KeyCode[] keys, int action, KeyCode next, out string error)
        {
            error = null;
            if (!IsKeyboardKey(next)) return false;
            if (FixedActions.TryGetValue(next, out string fixedAction))
                error = "键位冲突·" + KeyName(next) + " 已用于" + fixedAction;
            else
            {
                int existing = Array.IndexOf(keys, next);
                if (existing >= 0 && existing != action)
                    error = "键位冲突·" + KeyName(next) + " 已用于" + ActionName(existing);
            }
            if (error != null) return false;
            keys[action] = next;
            return true;
        }

        internal static KeyCode ReadPressedKey()
        {
            if (Input.anyKeyDown)
                foreach (var key in KeyboardKeys)
                    if (Input.GetKeyDown(key)) return key;
            return KeyCode.None;
        }

        internal static bool Pressed(KeyCode[] keys, GameplayBinding action)
        {
            int index = (int)action;
            if (Input.GetKeyDown(keys[index])) return true;
            if (action < GameplayBinding.Item1 || action > GameplayBinding.Item6 || keys[index] != DefaultKeys[index])
                return false;
            var keypad = KeyCode.Keypad1 + (index - (int)GameplayBinding.Item1);
            return Array.IndexOf(keys, keypad) < 0 && Input.GetKeyDown(keypad);
        }

        static bool IsKeyboardKey(KeyCode key) => key > KeyCode.None && key < KeyCode.Mouse0;

        internal static string KeyName(KeyCode key)
        {
            if (key >= KeyCode.Alpha0 && key <= KeyCode.Alpha9)
                return ((int)(key - KeyCode.Alpha0)).ToString();
            if (key >= KeyCode.Keypad0 && key <= KeyCode.Keypad9)
                return "Num " + (int)(key - KeyCode.Keypad0);
            switch (key)
            {
                case KeyCode.Escape: return "Esc";
                case KeyCode.Space: return "空格";
                case KeyCode.Return: return "Enter";
                case KeyCode.KeypadEnter: return "Num Enter";
                case KeyCode.LeftShift: return "左 Shift";
                case KeyCode.RightShift: return "右 Shift";
                case KeyCode.LeftControl: return "左 Ctrl";
                case KeyCode.RightControl: return "右 Ctrl";
                case KeyCode.LeftAlt: return "左 Alt";
                case KeyCode.RightAlt: return "右 Alt";
                case KeyCode.BackQuote: return "`";
                case KeyCode.Minus: return "-";
                case KeyCode.Equals: return "=";
                case KeyCode.LeftBracket: return "[";
                case KeyCode.RightBracket: return "]";
                case KeyCode.Semicolon: return ";";
                case KeyCode.Quote: return "'";
                case KeyCode.Backslash: return "\\";
                case KeyCode.Comma: return ",";
                case KeyCode.Period: return ".";
                case KeyCode.Slash: return "/";
                default: return key.ToString();
            }
        }
    }
}
