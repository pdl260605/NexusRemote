using System;
using System.Collections.ObjectModel;
using System.Linq;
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

    public RemoteTerminalSessionViewModel(RemoteDevice device, AgentConnectionClient client)
        : base(device, SessionType.Terminal, client)
    {
        IsConnected = true;
        StatusText = "ConPTY Shell Connected";

        // Create default initial shell tab
        var defaultTab = new TerminalSubTabViewModel("default", "PowerShell #1", "powershell", client);
        defaultTab.RequestClose += OnSubTabClose;
        ShellTabs.Add(defaultTab);
        SelectedShellTab = defaultTab;

        client.TerminalDataReceived += OnDataReceived;
        client.TerminalOutputReceived += OnLegacyOutputReceived;
    }

    private void OnDataReceived(TerminalDataPacket packet)
    {
        string sId = string.IsNullOrEmpty(packet.SessionId) ? "default" : packet.SessionId;
        var tab = ShellTabs.FirstOrDefault(t => t.SessionId == sId);
        if (tab != null)
        {
            tab.OnOutputData(packet.Data);
        }
        else if (ShellTabs.Count > 0)
        {
            ShellTabs[0].OnOutputData(packet.Data);
        }
    }

    private void OnLegacyOutputReceived(string text)
    {
        // Handled in OnDataReceived when TerminalDataReceived fires
    }

    [RelayCommand]
    public void AddNewShellTab()
    {
        _tabCounter++;
        string newId = $"term-{_tabCounter}";
        string title = $"PowerShell #{_tabCounter}";

        var tab = new TerminalSubTabViewModel(newId, title, "powershell", Client);
        tab.RequestClose += OnSubTabClose;
        ShellTabs.Add(tab);
        SelectedShellTab = tab;

        _ = Client.SendTerminalInitAsync(newId, "powershell", 120, 30);
    }

    private void OnSubTabClose(TerminalSubTabViewModel tab)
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
    }

    public override void Dispose()
    {
        Client.TerminalDataReceived -= OnDataReceived;
        Client.TerminalOutputReceived -= OnLegacyOutputReceived;
        base.Dispose();
    }
}
