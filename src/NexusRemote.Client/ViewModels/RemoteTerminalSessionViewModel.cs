using System;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexusRemote.Client.Services;
using NexusRemote.Core.Models;
using NexusRemote.Core.Protocol;

namespace NexusRemote.Client.ViewModels;

public partial class RemoteTerminalSessionViewModel : SessionTabViewModel
{
    [ObservableProperty]
    private ObservableCollection<TerminalSubTabViewModel> _shellTabs = new();

    [ObservableProperty]
    private TerminalSubTabViewModel? _selectedShellTab;

    private int _tabCounter = 1;
    private int _lastCols = 120;
    private int _lastRows = 30;

    public event Action? FocusRequested;

    public RemoteTerminalSessionViewModel(RemoteDevice device, AgentConnectionClient client)
        : base(device, SessionType.Terminal, client)
    {
        IsConnected = true;
        StatusText = "ConPTY Shell Connected";

        var defaultTab = new TerminalSubTabViewModel("default", "PowerShell #1", "powershell", client)
        {
            IsSelected = true
        };
        defaultTab.RequestClose += OnSubTabClose;
        ShellTabs.Add(defaultTab);
        SelectedShellTab = defaultTab;

        client.TerminalDataReceived += OnDataReceived;
        client.TerminalOutputReceived += OnLegacyOutputReceived;
    }

    partial void OnSelectedShellTabChanged(TerminalSubTabViewModel? value)
    {
        foreach (var tab in ShellTabs)
        {
            tab.IsSelected = ReferenceEquals(tab, value);
        }
        value?.Resize(_lastCols, _lastRows);
        FocusRequested?.Invoke();
    }

    public void UpdateTerminalSize(int cols, int rows)
    {
        _lastCols = Math.Max(20, cols);
        _lastRows = Math.Max(5, rows);
        SelectedShellTab?.Resize(_lastCols, _lastRows);
    }

    private void OnDataReceived(TerminalDataPacket packet)
    {
        string sId = string.IsNullOrEmpty(packet.SessionId) ? "default" : packet.SessionId;
        var tab = ShellTabs.FirstOrDefault(t => t.SessionId == sId) ?? ShellTabs.FirstOrDefault();
        tab?.OnOutputData(packet.Data);
    }

    private void OnLegacyOutputReceived(string text)
    {
        // Handled in OnDataReceived when TerminalDataReceived fires
    }

    [RelayCommand]
    public void SelectShellTab(TerminalSubTabViewModel? tab)
    {
        if (tab == null) return;
        SelectedShellTab = tab;
    }

    [RelayCommand]
    public void AddNewShellTab(string? shellType = "powershell")
    {
        string shell = string.IsNullOrWhiteSpace(shellType) ? "powershell" : shellType.ToLowerInvariant();
        _tabCounter++;
        string newId = $"term-{_tabCounter}";
        string label = shell switch
        {
            "cmd" => $"CMD #{_tabCounter}",
            "wsl" => $"WSL #{_tabCounter}",
            _ => $"PowerShell #{_tabCounter}"
        };

        var tab = new TerminalSubTabViewModel(newId, label, shell, Client);
        tab.RequestClose += OnSubTabClose;
        ShellTabs.Add(tab);
        SelectedShellTab = tab;

        _ = Client.SendTerminalInitAsync(newId, shell, _lastCols, _lastRows);
        FocusRequested?.Invoke();
    }

    [RelayCommand]
    public void SendCtrlC()
    {
        SelectedShellTab?.SendCtrlC();
        FocusRequested?.Invoke();
    }

    [RelayCommand]
    public void ClearActiveShell()
    {
        SelectedShellTab?.Clear();
        FocusRequested?.Invoke();
    }

    private void OnSubTabClose(TerminalSubTabViewModel tab)
    {
        Dispatcher.UIThread.Post(() =>
        {
            ShellTabs.Remove(tab);
            if (SelectedShellTab == tab)
            {
                SelectedShellTab = ShellTabs.LastOrDefault();
            }

            if (ShellTabs.Count == 0)
            {
                Close();
            }
            else
            {
                FocusRequested?.Invoke();
            }
        });
    }

    public override void Dispose()
    {
        Client.TerminalDataReceived -= OnDataReceived;
        Client.TerminalOutputReceived -= OnLegacyOutputReceived;
        base.Dispose();
    }
}
