using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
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

public class RemoteDevice : INotifyPropertyChanged
{
    private string _id = string.Empty;
    private string _name = string.Empty;
    private string _hostname = string.Empty;
    private string _operatingSystem = string.Empty;
    private string _ipAddress = "127.0.0.1";
    private int _port = 52100;
    private string _authToken = string.Empty;
    private DeviceStatus _status = DeviceStatus.Offline;
    private ConnectionMode _mode = ConnectionMode.Localhost;
    private DateTime _lastSeen = DateTime.MinValue;
    private int _latencyMs = -1;
    private string _group = "Default";
    private string _notes = string.Empty;
    private int _screenWidth = 1920;
    private int _screenHeight = 1080;

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public string Id
    {
        get => _id;
        set => SetField(ref _id, value);
    }

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value);
    }

    public string Hostname
    {
        get => _hostname;
        set => SetField(ref _hostname, value);
    }

    public string OperatingSystem
    {
        get => _operatingSystem;
        set
        {
            if (SetField(ref _operatingSystem, value))
            {
                OnPropertyChanged(nameof(PlatformIcon));
            }
        }
    }

    public string IpAddress
    {
        get => _ipAddress;
        set
        {
            if (SetField(ref _ipAddress, value))
            {
                OnPropertyChanged(nameof(DisplayEndpoint));
            }
        }
    }

    public int Port
    {
        get => _port;
        set
        {
            if (SetField(ref _port, value))
            {
                OnPropertyChanged(nameof(DisplayEndpoint));
            }
        }
    }

    public string AuthToken
    {
        get => _authToken;
        set
        {
            if (SetField(ref _authToken, value))
            {
                OnPropertyChanged(nameof(HasSavedPassword));
            }
        }
    }

    public DeviceStatus Status
    {
        get => _status;
        set
        {
            if (SetField(ref _status, value))
            {
                OnPropertyChanged(nameof(IsOnline));
                OnPropertyChanged(nameof(StatusBadgeText));
                OnPropertyChanged(nameof(StatusColor));
            }
        }
    }

    public ConnectionMode Mode
    {
        get => _mode;
        set => SetField(ref _mode, value);
    }

    public DateTime LastSeen
    {
        get => _lastSeen;
        set => SetField(ref _lastSeen, value);
    }

    public int LatencyMs
    {
        get => _latencyMs;
        set => SetField(ref _latencyMs, value);
    }

    public string Group
    {
        get => _group;
        set => SetField(ref _group, value);
    }

    public string Notes
    {
        get => _notes;
        set => SetField(ref _notes, value);
    }

    public int ScreenWidth
    {
        get => _screenWidth;
        set => SetField(ref _screenWidth, value);
    }

    public int ScreenHeight
    {
        get => _screenHeight;
        set => SetField(ref _screenHeight, value);
    }

    [JsonIgnore]
    public bool HasSavedPassword => !string.IsNullOrEmpty(AuthToken);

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
        _ => "#64748B"                       // Slate Gray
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
