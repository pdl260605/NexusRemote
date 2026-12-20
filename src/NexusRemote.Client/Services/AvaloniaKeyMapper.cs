using Avalonia.Input;

namespace NexusRemote.Client.Services;

/// <summary>
/// Maps Avalonia Key enum values to Windows Virtual-Key Codes (VK_*).
/// </summary>
public static class AvaloniaKeyMapper
{
    public static int ToWindowsVirtualKey(Key key)
    {
        // Letters A-Z -> 0x41..0x5A
        if (key >= Key.A && key <= Key.Z)
            return 0x41 + (key - Key.A);

        // Top-row digits D0-D9 -> 0x30..0x39
        if (key >= Key.D0 && key <= Key.D9)
            return 0x30 + (key - Key.D0);

        // Numpad 0-9 -> 0x60..0x69
        if (key >= Key.NumPad0 && key <= Key.NumPad9)
            return 0x60 + (key - Key.NumPad0);

        // Function keys F1-F12 -> 0x70..0x7B
        if (key >= Key.F1 && key <= Key.F12)
            return 0x70 + (key - Key.F1);

        return key switch
        {
            Key.Back => 0x08,        // VK_BACK
            Key.Tab => 0x09,         // VK_TAB
            Key.Enter => 0x0D,       // VK_RETURN
            Key.Pause => 0x13,       // VK_PAUSE
            Key.CapsLock => 0x14,    // VK_CAPITAL
            Key.Escape => 0x1B,      // VK_ESCAPE
            Key.Space => 0x20,       // VK_SPACE
            Key.PageUp => 0x21,      // VK_PRIOR
            Key.PageDown => 0x22,    // VK_NEXT
            Key.End => 0x23,         // VK_END
            Key.Home => 0x24,        // VK_HOME
            Key.Left => 0x25,        // VK_LEFT
            Key.Up => 0x26,          // VK_UP
            Key.Right => 0x27,       // VK_RIGHT
            Key.Down => 0x28,        // VK_DOWN
            Key.PrintScreen => 0x2C, // VK_SNAPSHOT
            Key.Insert => 0x2D,      // VK_INSERT
            Key.Delete => 0x2E,      // VK_DELETE
            Key.LWin => 0x5B,        // VK_LWIN
            Key.RWin => 0x5C,        // VK_RWIN
            Key.Apps => 0x5D,        // VK_APPS
            Key.Multiply => 0x6A,    // VK_MULTIPLY
            Key.Add => 0x6B,         // VK_ADD
            Key.Subtract => 0x6D,    // VK_SUBTRACT
            Key.Decimal => 0x6E,     // VK_DECIMAL
            Key.Divide => 0x6F,      // VK_DIVIDE
            Key.NumLock => 0x90,     // VK_NUMLOCK
            Key.Scroll => 0x91,      // VK_SCROLL
            Key.LeftShift => 0xA0,   // VK_LSHIFT
            Key.RightShift => 0xA1,  // VK_RSHIFT
            Key.LeftCtrl => 0xA2,    // VK_LCONTROL
            Key.RightCtrl => 0xA3,   // VK_RCONTROL
            Key.LeftAlt => 0xA4,     // VK_LMENU
            Key.RightAlt => 0xA5,    // VK_RMENU
            Key.OemSemicolon => 0xBA,
            Key.OemPlus => 0xBB,
            Key.OemComma => 0xBC,
            Key.OemMinus => 0xBD,
            Key.OemPeriod => 0xBE,
            Key.OemQuestion => 0xBF,
            Key.OemTilde => 0xC0,
            Key.OemOpenBrackets => 0xDB,
            Key.OemPipe => 0xDC,
            Key.OemCloseBrackets => 0xDD,
            Key.OemQuotes => 0xDE,
            Key.OemBackslash => 0xE2,
            _ => 0
        };
    }
}
