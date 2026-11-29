using System;
using System.Collections.Generic;

namespace MatchKit.Core
{
    [Flags]
    public enum HotkeyModifiers : uint
    {
        None = 0x0000,
        Alt = 0x0001,
        Control = 0x0002,
        Shift = 0x0004,
        Win = 0x0008
    }

    public sealed class HotkeyBinding : IEquatable<HotkeyBinding>
    {
        public HotkeyModifiers Modifiers { get; }
        public int VirtualKey { get; }
        public string KeyName { get; }

        public HotkeyBinding(HotkeyModifiers modifiers, int virtualKey, string keyName)
        {
            Modifiers = modifiers;
            VirtualKey = virtualKey;
            KeyName = keyName ?? throw new ArgumentNullException(nameof(keyName));
        }

        public string ToDisplayString()
        {
            List<string> parts = new List<string>(5);
            if ((Modifiers & HotkeyModifiers.Control) != 0) parts.Add("Ctrl");
            if ((Modifiers & HotkeyModifiers.Alt) != 0) parts.Add("Alt");
            if ((Modifiers & HotkeyModifiers.Shift) != 0) parts.Add("Shift");
            if ((Modifiers & HotkeyModifiers.Win) != 0) parts.Add("Win");
            parts.Add(KeyName);
            return string.Join("+", parts);
        }

        public override string ToString() => ToDisplayString();

        public bool Equals(HotkeyBinding? other)
        {
            if (other is null) return false;
            return Modifiers == other.Modifiers && VirtualKey == other.VirtualKey;
        }

        public override bool Equals(object? obj) => Equals(obj as HotkeyBinding);

        public override int GetHashCode()
        {
            unchecked
            {
                return ((int)Modifiers * 397) ^ VirtualKey;
            }
        }
    }

    /// <summary>
    /// Parses human-readable hotkey strings (e.g. "Ctrl+D", "Win+Shift+F1") into Win32 modifiers and virtual-key codes.
    /// Keeps modifiers separate from virtual-key codes so keys like Win (VK_LWIN = 0x5B) never collide with letter/function keys.
    /// </summary>
    public static class HotkeyParser
    {
        private static readonly Dictionary<string, (int VirtualKey, string CanonicalName)> NamedKeys =
            new Dictionary<string, (int, string)>(StringComparer.OrdinalIgnoreCase)
            {
                ["Space"] = (0x20, "Space"),
                ["Tab"] = (0x09, "Tab"),
                ["Enter"] = (0x0D, "Enter"),
                ["Return"] = (0x0D, "Enter"),
                ["Escape"] = (0x1B, "Escape"),
                ["Esc"] = (0x1B, "Escape"),
                ["Back"] = (0x08, "Backspace"),
                ["Backspace"] = (0x08, "Backspace"),
                ["Delete"] = (0x2E, "Delete"),
                ["Del"] = (0x2E, "Delete"),
                ["Insert"] = (0x2D, "Insert"),
                ["Ins"] = (0x2D, "Insert"),
                ["Home"] = (0x24, "Home"),
                ["End"] = (0x23, "End"),
                ["PageUp"] = (0x21, "PageUp"),
                ["PgUp"] = (0x21, "PageUp"),
                ["PageDown"] = (0x22, "PageDown"),
                ["PgDn"] = (0x22, "PageDown"),
                ["Up"] = (0x26, "Up"),
                ["Down"] = (0x28, "Down"),
                ["Left"] = (0x25, "Left"),
                ["Right"] = (0x27, "Right"),
                ["Pause"] = (0x13, "Pause"),
                ["PrintScreen"] = (0x2C, "PrintScreen"),
                ["Oemtilde"] = (0xC0, "`"),
                ["`"] = (0xC0, "`"),
                ["OemMinus"] = (0xBD, "-"),
                ["-"] = (0xBD, "-"),
                ["Oemplus"] = (0xBB, "="),
                ["="] = (0xBB, "="),
                ["OemOpenBrackets"] = (0xDB, "["),
                ["["] = (0xDB, "["),
                ["OemCloseBrackets"] = (0xDD, "]"),
                ["]"] = (0xDD, "]"),
                ["OemPipe"] = (0xDC, "\\"),
                ["\\"] = (0xDC, "\\"),
                ["OemSemicolon"] = (0xBA, ";"),
                [";"] = (0xBA, ";"),
                ["OemQuotes"] = (0xDE, "'"),
                ["'"] = (0xDE, "'"),
                ["Oemcomma"] = (0xBC, ","),
                [","] = (0xBC, ","),
                ["OemPeriod"] = (0xBE, "."),
                ["."] = (0xBE, "."),
                ["OemQuestion"] = (0xBF, "/"),
                ["/"] = (0xBF, "/")
            };

        static HotkeyParser()
        {
            // F1..F24 (0x70..0x87)
            for (int i = 1; i <= 24; i++)
            {
                string name = "F" + i;
                NamedKeys[name] = (0x6F + i, name);
            }

            // NumPad0..NumPad9 (0x60..0x69)
            for (int i = 0; i <= 9; i++)
            {
                string name = "NumPad" + i;
                NamedKeys[name] = (0x60 + i, name);
            }
        }

        public static HotkeyBinding Parse(string hotkeyString)
        {
            if (string.IsNullOrWhiteSpace(hotkeyString))
            {
                throw new ArgumentException("Hotkey string cannot be empty.", nameof(hotkeyString));
            }

            HotkeyModifiers modifiers = HotkeyModifiers.None;
            int? virtualKey = null;
            string? keyName = null;

            string[] parts = hotkeyString.Split('+');
            foreach (string rawPart in parts)
            {
                string trimmed = rawPart.Trim();
                if (string.IsNullOrEmpty(trimmed))
                {
                    throw new ArgumentException($"Invalid hotkey format: '{hotkeyString}'.", nameof(hotkeyString));
                }

                if (string.Equals(trimmed, "Ctrl", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmed, "Control", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= HotkeyModifiers.Control;
                }
                else if (string.Equals(trimmed, "Alt", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= HotkeyModifiers.Alt;
                }
                else if (string.Equals(trimmed, "Shift", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= HotkeyModifiers.Shift;
                }
                else if (string.Equals(trimmed, "Win", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(trimmed, "Windows", StringComparison.OrdinalIgnoreCase))
                {
                    modifiers |= HotkeyModifiers.Win;
                }
                else
                {
                    if (virtualKey.HasValue)
                    {
                        throw new ArgumentException($"Hotkey may only specify one non-modifier key: '{hotkeyString}'.", nameof(hotkeyString));
                    }

                    if (!TryParseKey(trimmed, out int parsedVk, out string parsedName))
                    {
                        throw new ArgumentException($"Invalid key: '{trimmed}'.", nameof(hotkeyString));
                    }

                    virtualKey = parsedVk;
                    keyName = parsedName;
                }
            }

            if (!virtualKey.HasValue || keyName == null)
            {
                throw new ArgumentException("Hotkey must include at least one non-modifier key.", nameof(hotkeyString));
            }

            return new HotkeyBinding(modifiers, virtualKey.Value, keyName);
        }

        public static bool TryParse(string hotkeyString, out HotkeyBinding? binding, out string? error)
        {
            try
            {
                binding = Parse(hotkeyString);
                error = null;
                return true;
            }
            catch (ArgumentException ex)
            {
                binding = null;
                error = ex.Message;
                return false;
            }
        }

        private static bool TryParseKey(string token, out int virtualKey, out string canonicalName)
        {
            if (token.Length == 1)
            {
                char ch = char.ToUpperInvariant(token[0]);
                if (ch >= 'A' && ch <= 'Z')
                {
                    virtualKey = ch; // VK_A..VK_Z = 0x41..0x5A
                    canonicalName = ch.ToString();
                    return true;
                }

                if (ch >= '0' && ch <= '9')
                {
                    virtualKey = ch; // VK_0..VK_9 = 0x30..0x39
                    canonicalName = ch.ToString();
                    return true;
                }
            }

            if (token.Length == 2 && (token[0] == 'D' || token[0] == 'd') && token[1] >= '0' && token[1] <= '9')
            {
                virtualKey = token[1];
                canonicalName = token[1].ToString();
                return true;
            }

            if (NamedKeys.TryGetValue(token, out var named))
            {
                virtualKey = named.VirtualKey;
                canonicalName = named.CanonicalName;
                return true;
            }

            virtualKey = 0;
            canonicalName = string.Empty;
            return false;
        }
    }
}
