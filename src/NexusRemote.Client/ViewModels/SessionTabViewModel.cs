using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexusRemote.Client.Services;
using NexusRemote.Core.Models;

namespace NexusRemote.Client.ViewModels;

public abstract partial class SessionTabViewModel : ViewModelBase, IDisposable
{
    [ObservableProperty]
    private string _title = "Session";

    [ObservableProperty]
    private string _statusText = "Connecting...";

    [ObservableProperty]
    private int _latencyMs = -1;

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private bool _isDisconnected;

    public RemoteDevice Device { get; }
    public SessionType SessionType { get; }
    public AgentConnectionClient Client { get; }

    public string SessionIcon => SessionType switch
    {
        SessionType.Desktop => "🖥️",
        SessionType.Terminal => "💻",
        _ => "🔗"
    };

    public string PingColor => LatencyMs switch
    {
        < 0 => "#64748B",
        < 40 => "#10B981",
        < 100 => "#F59E0B",
        _ => "#EF4444"
    };

    public string PingText => LatencyMs >= 0 ? $"{LatencyMs}ms" : "—";

    public event Action<SessionTabViewModel>? RequestClose;
    public event Action<SessionTabViewModel>? RequestReconnect;

    protected SessionTabViewModel(RemoteDevice device, SessionType sessionType, AgentConnectionClient client)
    {
        Device = device;
        SessionType = sessionType;
        Client = client;

        string devLabel = string.IsNullOrEmpty(device.Name) ? device.IpAddress : device.Name;
        Title = $"{sessionType}: {devLabel}";

        Client.LatencyUpdated += latency =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                LatencyMs = latency;
                OnPropertyChanged(nameof(PingColor));
                OnPropertyChanged(nameof(PingText));
            });
        };

        Client.Disconnected += reason =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                IsConnected = false;
                IsDisconnected = true;
                StatusText = $"Disconnected: {reason}";
            });
        };
    }

    [RelayCommand]
    public void Reconnect()
    {
        RequestReconnect?.Invoke(this);
    }

    [RelayCommand]
    public void Close()
    {
        _ = Client.SendDisconnectAsync();
        Dispose();
        RequestClose?.Invoke(this);
    }

    public virtual void Dispose()
    {
        Client.Dispose();
    }
}
