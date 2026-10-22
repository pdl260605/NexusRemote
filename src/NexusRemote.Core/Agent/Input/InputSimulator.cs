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
    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, int dx, int dy, uint dwData, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
    private const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
    private const uint MOUSEEVENTF_WHEEL = 0x0800;

    private const uint KEYEVENTF_KEYUP = 0x0002;

    public void HandleInput(InputEventPacket packet, int screenWidth, int screenHeight)
    {
        try
        {
            switch (packet.Type)
            {
                case InputEventType.MouseMove:
                    SetCursorPos(packet.X, packet.Y);
                    break;

                case InputEventType.MouseDown:
                    SetCursorPos(packet.X, packet.Y);
                    uint downFlag = packet.Button switch
                    {
                        MouseButton.Left => MOUSEEVENTF_LEFTDOWN,
                        MouseButton.Right => MOUSEEVENTF_RIGHTDOWN,
                        MouseButton.Middle => MOUSEEVENTF_MIDDLEDOWN,
                        _ => 0
                    };
                    if (downFlag != 0) mouse_event(downFlag, 0, 0, 0, UIntPtr.Zero);
                    break;

                case InputEventType.MouseUp:
                    SetCursorPos(packet.X, packet.Y);
                    uint upFlag = packet.Button switch
                    {
                        MouseButton.Left => MOUSEEVENTF_LEFTUP,
                        MouseButton.Right => MOUSEEVENTF_RIGHTUP,
                        MouseButton.Middle => MOUSEEVENTF_MIDDLEUP,
                        _ => 0
                    };
                    if (upFlag != 0) mouse_event(upFlag, 0, 0, 0, UIntPtr.Zero);
                    break;

                case InputEventType.MouseWheel:
                    mouse_event(MOUSEEVENTF_WHEEL, 0, 0, (uint)packet.WheelDelta, UIntPtr.Zero);
                    break;

                case InputEventType.KeyDown:
                    if (packet.KeyCode > 0 && packet.KeyCode <= 255)
                    {
                        keybd_event((byte)packet.KeyCode, 0, 0, UIntPtr.Zero);
                    }
                    break;

                case InputEventType.KeyUp:
                    if (packet.KeyCode > 0 && packet.KeyCode <= 255)
                    {
                        keybd_event((byte)packet.KeyCode, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
                    }
                    break;
            }
        }
        catch
        {
            // Ignore input injection errors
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
