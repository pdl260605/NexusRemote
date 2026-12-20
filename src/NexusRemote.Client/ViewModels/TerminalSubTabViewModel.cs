using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexusRemote.Client.Controls;
using NexusRemote.Client.Services;

namespace NexusRemote.Client.ViewModels;

public partial class TerminalSubTabViewModel : ObservableObject
{
    private readonly AgentConnectionClient _client;

    public string SessionId { get; }

    [ObservableProperty]
    private string _title = "Shell";

    [ObservableProperty]
    private string _shellType = "powershell";

    [ObservableProperty]
    private bool _isSelected;

    public string TabBackground => IsSelected ? "#1D4ED8" : "#131C2E";
    public string TabBorder => IsSelected ? "#3B82F6" : "#1E293B";

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(TabBackground));
        OnPropertyChanged(nameof(TabBorder));
    }

    public AnsiTerminalBuffer Buffer { get; } = new();

    public event Action<TerminalSubTabViewModel>? RequestClose;

    public TerminalSubTabViewModel(string sessionId, string title, string shellType, AgentConnectionClient client)
    {
        SessionId = sessionId;
        Title = title;
        ShellType = shellType;
        _client = client;
    }

    public void OnOutputData(string text)
    {
        Buffer.AppendText(text);
    }

    public void SendInput(string text)
    {
        _ = _client.SendTerminalInputAsync(SessionId, text);
    }

    public void Resize(int cols, int rows)
    {
        Buffer.Resize(cols, rows);
        _ = _client.SendTerminalResizeAsync(SessionId, cols, rows);
    }

    [RelayCommand]
    public void Close()
    {
        _ = _client.SendTerminalExitAsync(SessionId);
        RequestClose?.Invoke(this);
    }

    [RelayCommand]
    public void SendCtrlC()
    {
        SendInput("\x03");
    }

    [RelayCommand]
    public void Clear()
    {
        Buffer.Clear();
    }
}
