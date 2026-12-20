using System;
using System.Runtime.InteropServices;
using NexusRemote.Core.Protocol;

namespace NexusRemote.Core.Agent.Input;

public interface IInputSimulator
{
    void HandleInput(InputEventPacket packet, int screenWidth, int screenHeight);
}

public static class InputSimulatorFactory
{
    public static IInputSimulator Create()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return new WindowsInputSimulator();
        }
        return new DummyInputSimulator();
    }
}

public class WindowsInputSimulator : IInputSimulator
{
    private const uint INPUT_MOUSE = 0;
    private const uint INPUT_KEYBOARD = 1;

    private const uint MOUSEEVENTF_MOVE = 0x0001;
    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;
    private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;

    private const uint MAPVK_VK_TO_VSC = 0;

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;

    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT
    {
        public uint type;
        public INPUTUNION U;
    }

    [StructLayout(LayoutKind.Explicit)]
    public struct INPUTUNION
    {
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, [In] INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKey(uint uCode, uint uMapType);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    private static (int NormX, int NormY, int PixelX, int PixelY) MapToScreen(int x, int y, int capturedWidth, int capturedHeight)
    {
        int sysW = GetSystemMetrics(SM_CXSCREEN);
        int sysH = GetSystemMetrics(SM_CYSCREEN);
        int w = sysW > 0 ? sysW : (capturedWidth > 0 ? capturedWidth : 1920);
        int h = sysH > 0 ? sysH : (capturedHeight > 0 ? capturedHeight : 1080);

        // Scale from captured frame coords to current primary screen coords
        int srcW = capturedWidth > 0 ? capturedWidth : w;
        int srcH = capturedHeight > 0 ? capturedHeight : h;

        int px = (int)Math.Clamp(Math.Round((double)x * w / srcW), 0, w - 1);
        int py = (int)Math.Clamp(Math.Round((double)y * h / srcH), 0, h - 1);

        // Normalize to 0..65535 for MOUSEEVENTF_ABSOLUTE
        int normX = w > 1 ? (int)Math.Round(px * 65535.0 / (w - 1)) : 0;
        int normY = h > 1 ? (int)Math.Round(py * 65535.0 / (h - 1)) : 0;

        return (Math.Clamp(normX, 0, 65535), Math.Clamp(normY, 0, 65535), px, py);
    }

    private static void SendMouseInput(int normX, int normY, uint flags, uint mouseData = 0)
    {
        var inputs = new[]
        {
            new INPUT
            {
                type = INPUT_MOUSE,
                U = new INPUTUNION
                {
                    mi = new MOUSEINPUT
                    {
                        dx = normX,
                        dy = normY,
                        mouseData = mouseData,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            }
        };
        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    private static bool IsExtendedKey(int vk)
    {
        return vk switch
        {
            0x21 or // VK_PRIOR (PageUp)
            0x22 or // VK_NEXT (PageDown)
            0x23 or // VK_END
            0x24 or // VK_HOME
            0x25 or // VK_LEFT
            0x26 or // VK_UP
            0x27 or // VK_RIGHT
            0x28 or // VK_DOWN
            0x2C or // VK_SNAPSHOT (PrintScreen)
            0x2D or // VK_INSERT
            0x2E or // VK_DELETE
            0x5B or // VK_LWIN
            0x5C or // VK_RWIN
            0x5D or // VK_APPS
            0x6F or // VK_DIVIDE
            0x90 or // VK_NUMLOCK
            0xA3 or // VK_RCONTROL
            0xA5    // VK_RMENU (Right Alt)
                => true,
            _ => false
        };
    }

    private static void SendKeyInput(ushort vk, bool isKeyUp)
    {
        uint flags = isKeyUp ? KEYEVENTF_KEYUP : 0;
        if (IsExtendedKey(vk))
        {
            flags |= KEYEVENTF_EXTENDEDKEY;
        }

        ushort scanCode = (ushort)MapVirtualKey(vk, MAPVK_VK_TO_VSC);

        var inputs = new[]
        {
            new INPUT
            {
                type = INPUT_KEYBOARD,
                U = new INPUTUNION
                {
                    ki = new KEYBDINPUT
                    {
                        wVk = vk,
                        wScan = scanCode,
                        dwFlags = flags,
                        time = 0,
                        dwExtraInfo = IntPtr.Zero
                    }
                }
            }
        };

        SendInput(1, inputs, Marshal.SizeOf<INPUT>());
    }

    private static void SendUnicodeString(string text)
    {
        foreach (char ch in text)
        {
            var inputs = new[]
            {
                new INPUT
                {
                    type = INPUT_KEYBOARD,
                    U = new INPUTUNION
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = ch,
                            dwFlags = KEYEVENTF_UNICODE,
                            time = 0,
                            dwExtraInfo = IntPtr.Zero
                        }
                    }
                },
                new INPUT
                {
                    type = INPUT_KEYBOARD,
                    U = new INPUTUNION
                    {
                        ki = new KEYBDINPUT
                        {
                            wVk = 0,
                            wScan = ch,
                            dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP,
                            time = 0,
                            dwExtraInfo = IntPtr.Zero
                        }
                    }
                }
            };
            SendInput(2, inputs, Marshal.SizeOf<INPUT>());
        }
    }

    public void HandleInput(InputEventPacket packet, int screenWidth, int screenHeight)
    {
        try
        {
            switch (packet.Type)
            {
                case InputEventType.MouseMove:
                {
                    var (normX, normY, px, py) = MapToScreen(packet.X, packet.Y, screenWidth, screenHeight);
                    SendMouseInput(normX, normY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE);
                    SetCursorPos(px, py);
                    break;
                }

                case InputEventType.MouseDown:
                {
                    var (normX, normY, px, py) = MapToScreen(packet.X, packet.Y, screenWidth, screenHeight);
                    SetCursorPos(px, py);
                    uint downFlag = packet.Button switch
                    {
                        MouseButton.Left => MOUSEEVENTF_LEFTDOWN,
                        MouseButton.Right => MOUSEEVENTF_RIGHTDOWN,
                        MouseButton.Middle => MOUSEEVENTF_MIDDLEDOWN,
                        _ => 0
                    };
                    if (downFlag != 0)
                    {
                        SendMouseInput(normX, normY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | downFlag);
                    }
                    break;
                }

                case InputEventType.MouseUp:
                {
                    var (normX, normY, px, py) = MapToScreen(packet.X, packet.Y, screenWidth, screenHeight);
                    SetCursorPos(px, py);
                    uint upFlag = packet.Button switch
                    {
                        MouseButton.Left => MOUSEEVENTF_LEFTUP,
                        MouseButton.Right => MOUSEEVENTF_RIGHTUP,
                        MouseButton.Middle => MOUSEEVENTF_MIDDLEUP,
                        _ => 0
                    };
                    if (upFlag != 0)
                    {
                        SendMouseInput(normX, normY, MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | upFlag);
                    }
                    break;
                }

                case InputEventType.MouseWheel:
                {
                    var (normX, normY, px, py) = MapToScreen(packet.X, packet.Y, screenWidth, screenHeight);
                    SetCursorPos(px, py);
                    SendMouseInput(normX, normY, MOUSEEVENTF_WHEEL, unchecked((uint)packet.WheelDelta));
                    break;
                }

                case InputEventType.KeyDown:
                {
                    if (packet.KeyCode > 0 && packet.KeyCode <= 255)
                    {
                        SendKeyInput((ushort)packet.KeyCode, isKeyUp: false);
                    }
                    else if (!string.IsNullOrEmpty(packet.KeyChar))
                    {
                        SendUnicodeString(packet.KeyChar);
                    }
                    break;
                }

                case InputEventType.KeyUp:
                {
                    if (packet.KeyCode > 0 && packet.KeyCode <= 255)
                    {
                        SendKeyInput((ushort)packet.KeyCode, isKeyUp: true);
                    }
                    break;
                }
            }
        }
        catch
        {
            // Ignore input injection errors (e.g., UIPI protected windows)
        }
    }
}

public class DummyInputSimulator : IInputSimulator
{
    public void HandleInput(InputEventPacket packet, int screenWidth, int screenHeight)
    {
        // No-op on platforms without graphical user sessions
    }
}
