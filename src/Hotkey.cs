using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace SnapDart
{
    /// <summary>A global hotkey parsed from strings like "F8" or "Ctrl+Shift+F8".</summary>
    public sealed class HotkeySpec
    {
        public string Text { get; private set; }
        public uint Modifiers { get; private set; }
        public uint VirtualKey { get; private set; }

        private HotkeySpec(string text, uint modifiers, uint virtualKey)
        {
            Text = text;
            Modifiers = modifiers;
            VirtualKey = virtualKey;
        }

        public static HotkeySpec Parse(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) throw new InvalidOperationException("热键不能为空。");
            string[] parts = raw.Split('+');
            uint modifiers = 0;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string m = parts[i].Trim().ToLowerInvariant();
                if (m == "ctrl" || m == "control") modifiers |= Native.MOD_CONTROL;
                else if (m == "alt") modifiers |= Native.MOD_ALT;
                else if (m == "shift") modifiers |= Native.MOD_SHIFT;
                else if (m == "win" || m == "windows" || m == "meta") modifiers |= Native.MOD_WIN;
                else throw new InvalidOperationException("无法识别热键修饰键 \"" + parts[i].Trim() + "\"，可用 Ctrl / Alt / Shift / Win。");
            }

            string token = parts[parts.Length - 1].Trim();
            if (token.Length == 0) throw new InvalidOperationException("热键缺少主按键，例如 F8。");

            Keys key;
            string lower = token.ToLowerInvariant();
            if (lower == "prtsc" || lower == "prtscn" || lower == "printscreen")
            {
                key = Keys.PrintScreen;
            }
            else if (lower == "esc")
            {
                key = Keys.Escape;
            }
            else if (token.Length == 1 && token[0] >= '0' && token[0] <= '9')
            {
                key = Keys.D0 + (token[0] - '0');
            }
            else if (token.Length == 1 && ((token[0] >= 'a' && token[0] <= 'z') || (token[0] >= 'A' && token[0] <= 'Z')))
            {
                key = (Keys)Enum.Parse(typeof(Keys), token.ToUpperInvariant(), true);
            }
            else
            {
                try
                {
                    key = (Keys)Enum.Parse(typeof(Keys), token, true);
                }
                catch (ArgumentException)
                {
                    throw new InvalidOperationException("无法识别主按键 \"" + token + "\"，可用 F1–F24、字母 A–Z、数字 0–9、PrintScreen 等。");
                }
            }

            int vk = ((int)key) & 0xFF;
            if (vk == 0 || vk > 254 || key == Keys.ShiftKey || key == Keys.ControlKey || key == Keys.Menu ||
                key == Keys.LWin || key == Keys.RWin)
            {
                throw new InvalidOperationException("主按键 \"" + token + "\" 不能用于全局热键。");
            }

            List<string> names = new List<string>();
            if ((modifiers & Native.MOD_CONTROL) != 0) names.Add("Ctrl");
            if ((modifiers & Native.MOD_ALT) != 0) names.Add("Alt");
            if ((modifiers & Native.MOD_SHIFT) != 0) names.Add("Shift");
            if ((modifiers & Native.MOD_WIN) != 0) names.Add("Win");
            names.Add(KeyDisplay(key));
            return new HotkeySpec(string.Join("+", names.ToArray()), modifiers, (uint)vk);
        }

        private static string KeyDisplay(Keys key)
        {
            if (key >= Keys.D0 && key <= Keys.D9) return ((int)(key - Keys.D0)).ToString();
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9) return "NumPad" + ((int)(key - Keys.NumPad0)).ToString();
            if (key >= Keys.A && key <= Keys.Z) return key.ToString();
            switch (key)
            {
                case Keys.PrintScreen: return "PrintScreen";
                case Keys.Scroll: return "ScrollLock";
                case Keys.Escape: return "Esc";
                case Keys.Return: return "Enter";
                case Keys.Back: return "Backspace";
                default: return key.ToString();
            }
        }
    }
}
