using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using NexusRemote.Core.Models;

namespace NexusRemote.Core.Protocol;

public enum PacketType : ushort
{
    // Auth & Handshake (1-9)
    AuthRequest = 1,
    AuthResponse = 2,
    HeartbeatPing = 3,
    HeartbeatPong = 4,

    // Screen Video / Frames (10-19)
    ScreenFrame = 10,
    ScreenResolution = 11,
    QualityChangeRequest = 12,

    // User Input (20-29)
    InputEvent = 20,

    // Remote Terminal (30-39)
    TerminalInit = 30,
    TerminalInput = 31,
    TerminalOutput = 32,
    TerminalResize = 33,
    TerminalExit = 34,

    // Session control (90-99)
    Disconnect = 99
}

public class AuthRequestPacket
{
    public string DeviceId { get; set; } = string.Empty;
    public string TokenHash { get; set; } = string.Empty;
    public SessionType RequestedSession { get; set; } = SessionType.Desktop;
    public string ClientName { get; set; } = Environment.MachineName;
    public string ClientVersion { get; set; } = "1.0.0";
}

public class AuthResponsePacket
{
    public bool Success { get; set; }
    public string SessionId { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public int ScreenWidth { get; set; } = 1920;
    public int ScreenHeight { get; set; } = 1080;
}

public class HeartbeatPacket
{
    public long Timestamp { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public bool IsEcho { get; set; }
}

public enum FrameFormat : byte
{
    Jpeg = 1,
    Png = 2,
    RawRgba = 3,
    WebP = 4
}

public class ScreenFramePacket
{
    public long FrameIndex { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public FrameFormat Format { get; set; } = FrameFormat.Jpeg;
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

public class ScreenResolutionPacket
{
    public int Width { get; set; }
    public int Height { get; set; }
}

public class QualityChangePacket
{
    public int Quality { get; set; } = 75;
    public int Fps { get; set; } = 25;
}

public enum InputEventType : byte
{
    MouseMove = 1,
    MouseDown = 2,
    MouseUp = 3,
    MouseWheel = 4,
    KeyDown = 5,
    KeyUp = 6
}

public enum MouseButton : byte
{
    None = 0,
    Left = 1,
    Right = 2,
    Middle = 3
}

public class InputEventPacket
{
    public InputEventType Type { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public MouseButton Button { get; set; }
    public int WheelDelta { get; set; }
    public int KeyCode { get; set; }
    public bool Shift { get; set; }
    public bool Ctrl { get; set; }
    public bool Alt { get; set; }
    public string? KeyChar { get; set; }
}

public class TerminalInitPacket
{
    public string SessionId { get; set; } = "default";
    public string Shell { get; set; } = "powershell"; // "powershell", "cmd", "bash", "sh"
    public int Columns { get; set; } = 120;
    public int Rows { get; set; } = 30;
}

public class TerminalDataPacket
{
    public string SessionId { get; set; } = "default";
    public string Data { get; set; } = string.Empty;
}

public class TerminalResizePacket
{
    public string SessionId { get; set; } = "default";
    public int Columns { get; set; } = 120;
    public int Rows { get; set; } = 30;
}

public class DisconnectPacket
{
    public string Reason { get; set; } = "Normal disconnect";
}
