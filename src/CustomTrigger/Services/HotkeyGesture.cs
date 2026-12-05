namespace CustomTrigger.Services;

[Flags]
public enum HotkeyModifiers : uint
{
    Alt = 0x0001,
    Control = 0x0002,
    Shift = 0x0004,
    Windows = 0x0008,
    NoRepeat = 0x4000
}

public sealed record HotkeyGesture(HotkeyModifiers Modifiers, uint VirtualKey, string Canonical)
{
    public static bool TryParse(string? value, out HotkeyGesture? gesture, out string error)
    {
        gesture = null;
        error = "";
        if (string.IsNullOrWhiteSpace(value))
        {
            error = "請選擇全域快捷鍵。";
            return false;
        }

        string[] parts = value.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 3)
        {
            error = "快捷鍵至少需要兩個修飾鍵與一個按鍵，例如 Ctrl+Alt+T。";
            return false;
        }

        HotkeyModifiers modifiers = 0;
        string keyText = "";
        foreach (string part in parts)
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl":
                case "control":
                    modifiers |= HotkeyModifiers.Control;
                    break;
                case "alt":
                    modifiers |= HotkeyModifiers.Alt;
                    break;
                case "shift":
                    modifiers |= HotkeyModifiers.Shift;
                    break;
                case "win":
                case "windows":
                    modifiers |= HotkeyModifiers.Windows;
                    break;
                default:
                    if (keyText.Length > 0)
                    {
                        error = "快捷鍵只能指定一個主按鍵。";
                        return false;
                    }
                    keyText = part;
                    break;
            }
        }

        int modifierCount = new[]
        {
            HotkeyModifiers.Control, HotkeyModifiers.Alt, HotkeyModifiers.Shift, HotkeyModifiers.Windows
        }.Count(modifier => modifiers.HasFlag(modifier));
        if (modifierCount < 2 || string.IsNullOrWhiteSpace(keyText))
        {
            error = "快捷鍵至少需要兩個修飾鍵與一個按鍵，例如 Ctrl+Alt+T。";
            return false;
        }

        if (!TryParseVirtualKey(keyText, out uint virtualKey))
        {
            error = $"無法辨識快捷鍵主按鍵：{keyText}";
            return false;
        }

        List<string> modifierNames = [];
        if (modifiers.HasFlag(HotkeyModifiers.Control)) modifierNames.Add("Ctrl");
        if (modifiers.HasFlag(HotkeyModifiers.Alt)) modifierNames.Add("Alt");
        if (modifiers.HasFlag(HotkeyModifiers.Shift)) modifierNames.Add("Shift");
        if (modifiers.HasFlag(HotkeyModifiers.Windows)) modifierNames.Add("Win");
        string canonical = string.Join("+", modifierNames.Append(keyText.ToUpperInvariant()));
        gesture = new HotkeyGesture(modifiers | HotkeyModifiers.NoRepeat, virtualKey, canonical);
        return true;
    }

    private static bool TryParseVirtualKey(string text, out uint virtualKey)
    {
        virtualKey = 0;
        if (text.Length == 1)
        {
            char character = char.ToUpperInvariant(text[0]);
            if (character is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
            {
                virtualKey = character;
                return true;
            }
        }

        if (text.StartsWith('F') && int.TryParse(text[1..], out int functionKey) &&
            functionKey is >= 1 and <= 24)
        {
            virtualKey = (uint)(0x70 + functionKey - 1);
            return true;
        }

        Dictionary<string, uint> named = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Space"] = 0x20,
            ["Tab"] = 0x09,
            ["Enter"] = 0x0D,
            ["Escape"] = 0x1B,
            ["Home"] = 0x24,
            ["End"] = 0x23,
            ["PageUp"] = 0x21,
            ["PageDown"] = 0x22,
            ["Left"] = 0x25,
            ["Up"] = 0x26,
            ["Right"] = 0x27,
            ["Down"] = 0x28,
            ["Insert"] = 0x2D,
            ["Delete"] = 0x2E
        };
        return named.TryGetValue(text, out virtualKey);
    }
}
