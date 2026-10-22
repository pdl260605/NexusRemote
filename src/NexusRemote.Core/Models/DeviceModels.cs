using System;
using System.Text.Json.Serialization;

namespace NexusRemote.Core.Models;

public enum DeviceStatus
{
    Offline,
    Online,
    Busy,
    Connecting
}

public enum SessionType
{
    Desktop,
    Terminal,
    FileTransfer
}

public enum ConnectionMode
{
    Localhost,
    DirectLAN,
    P2PInternet,
    RelayServer
}

public class RemoteDevice
{
    public string Id { get; set; } = string.Empty; // e.g., "938-412-880"
    public string Name { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public string IpAddress { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 52100;
    public string AuthToken { get; set; } = string.Empty;
    public DeviceStatus Status { get; set; } = DeviceStatus.Offline;
    public ConnectionMode Mode { get; set; } = ConnectionMode.Localhost;
    public DateTime LastSeen { get; set; } = DateTime.MinValue;
    public int LatencyMs { get; set; } = -1;
    public string Group { get; set; } = "Default";
    public string Notes { get; set; } = string.Empty;
    public int ScreenWidth { get; set; } = 1920;
    public int ScreenHeight { get; set; } = 1080;

    [JsonIgnore]
    public bool IsOnline => Status == DeviceStatus.Online || Status == DeviceStatus.Busy;

    [JsonIgnore]
    public string StatusBadgeText => Status switch
    {
        DeviceStatus.Online => "ONLINE",
        DeviceStatus.Busy => "IN USE",
        DeviceStatus.Connecting => "CONNECTING",
        _ => "OFFLINE"
    };

    [JsonIgnore]
    public string StatusColor => Status switch
    {
        DeviceStatus.Online => "#10B981",    // Green
        DeviceStatus.Busy => "#F59E0B",      // Amber
        DeviceStatus.Connecting => "#3B82F6",// Blue
        _ => "#6B7280"                       // Gray
    };

    [JsonIgnore]
    public string PlatformIcon => (OperatingSystem ?? "").ToLowerInvariant() switch
    {
        var s when s.Contains("win") => "🪟",
        var s when s.Contains("linux") || s.Contains("ubuntu") || s.Contains("debian") || s.Contains("arch") => "🐧",
        var s when s.Contains("mac") || s.Contains("darwin") || s.Contains("apple") => "🍎",
        _ => "💻"
    };

    [JsonIgnore]
    public string DisplayEndpoint => $"{IpAddress}:{Port}";
}
