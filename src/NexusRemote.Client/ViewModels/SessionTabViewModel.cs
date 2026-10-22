using System;
using System.Threading.Tasks;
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
        < 0 => "#6B7280",
        < 40 => "#10B981",
        < 100 => "#F59E0B",
        _ => "#EF4444"
    };

    public event Action<SessionTabViewModel>? RequestClose;

    protected SessionTabViewModel(RemoteDevice device, SessionType sessionType, AgentConnectionClient client)
    {
        Device = device;
        SessionType = sessionType;
        Client = client;

        string devLabel = string.IsNullOrEmpty(device.Name) ? device.Id : device.Name;
        Title = $"{sessionType}: {devLabel}";

        Client.LatencyUpdated += latency =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                LatencyMs = latency;
                OnPropertyChanged(nameof(PingColor));
            });
        };

        Client.Disconnected += reason =>
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                IsConnected = false;
                StatusText = $"Disconnected: {reason}";
            });
        };
    }

    [RelayCommand]
    public void Close()
    {
        Dispose();
        RequestClose?.Invoke(this);
    }

    public virtual void Dispose()
    {
        Client.Dispose();
    }
}
