using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexusRemote.Client.Services;
using NexusRemote.Core.Models;
using NexusRemote.Core.Network;
using NexusRemote.Core.Storage;

namespace NexusRemote.Client.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private readonly DeviceStore _deviceStore;
    private readonly LanDiscoveryService _lanDiscovery;
    private readonly LocalAgentManager _localAgent;

    [ObservableProperty]
    private ObservableCollection<RemoteDevice> _savedDevices = new();

    [ObservableProperty]
    private ObservableCollection<SessionTabViewModel> _activeSessions = new();

    [ObservableProperty]
    private SessionTabViewModel? _selectedSession;

    [ObservableProperty]
    private bool _hasActiveSessions;

    // This PC / Local Agent properties
    [ObservableProperty]
    private string _localDeviceId = string.Empty;

    [ObservableProperty]
    private string _localPassword = string.Empty;

    [ObservableProperty]
    private string _localIpAddress = "127.0.0.1";

    [ObservableProperty]
    private string _localIpListTooltip = "Active LAN IP addresses";

    [ObservableProperty]
    private bool _isLocalAgentRunning;

    [ObservableProperty]
    private bool _isPasswordMasked = true;

    [ObservableProperty]
    private string _localAgentStatusText = "Ready for incoming connections";

    [ObservableProperty]
    private string _quickConnectHost = "127.0.0.1";

    [ObservableProperty]
    private int _quickConnectPort = 52100;

    [ObservableProperty]
    private string _quickConnectPassword = string.Empty;

    [ObservableProperty]
    private string _statusMessage = "Ready";

    [ObservableProperty]
    private string _searchFilter = string.Empty;

    [ObservableProperty]
    private bool _isScanning;

    // Add Device Modal properties
    [ObservableProperty]
    private bool _isAddModalOpen;

    [ObservableProperty]
    private string _newDevName = string.Empty;

    [ObservableProperty]
    private string _newDevHost = "127.0.0.1";

    [ObservableProperty]
    private int _newDevPort = 52100;

    [ObservableProperty]
    private string _newDevPassword = string.Empty;

    public string TotalDevicesText => $"{SavedDevices.Count} devices";

    public string DisplayedPassword => IsPasswordMasked ? "••••••••" : LocalPassword;

    public ObservableCollection<RemoteDevice> FilteredDevices
    {
        get
        {
            if (string.IsNullOrWhiteSpace(SearchFilter))
                return SavedDevices;
            var q = SearchFilter.Trim().ToLowerInvariant();
            var matches = SavedDevices.Where(d =>
                (d.Name?.ToLowerInvariant().Contains(q) ?? false) ||
                (d.IpAddress?.ToLowerInvariant().Contains(q) ?? false) ||
                (d.Id?.ToLowerInvariant().Contains(q) ?? false) ||
                (d.Hostname?.ToLowerInvariant().Contains(q) ?? false));
            return new ObservableCollection<RemoteDevice>(matches);
        }
    }

    partial void OnSearchFilterChanged(string value)
    {
        OnPropertyChanged(nameof(FilteredDevices));
    }

    public MainViewModel()
    {
        _deviceStore = new DeviceStore();
        _lanDiscovery = new LanDiscoveryService();
        _localAgent = LocalAgentManager.Instance;

        _localAgent.StateChanged += OnLocalAgentStateChanged;
        RefreshLocalAgentInfo();

        _lanDiscovery.DeviceDiscovered += OnLanDeviceDiscovered;
        _lanDiscovery.StartClientListener();

        // Automatically start the background local agent listener
        _localAgent.Start();

        // Load devices and start background status monitor
        _ = InitializeAsync();
        StartBackgroundStatusMonitor();
    }

    private void RefreshLocalAgentInfo()
    {
        LocalDeviceId = _localAgent.DeviceId;
        LocalPassword = _localAgent.Password;
        LocalIpAddress = _localAgent.LocalIpAddress;
        LocalIpListTooltip = "Active IPs: " + string.Join(", ", _localAgent.AllIpAddresses);
        IsLocalAgentRunning = _localAgent.IsRunning;
        LocalAgentStatusText = IsLocalAgentRunning ? "Ready for incoming connections" : "Agent Stopped";
        OnPropertyChanged(nameof(DisplayedPassword));
    }

    private void OnLocalAgentStateChanged()
    {
        Dispatcher.UIThread.Post(RefreshLocalAgentInfo);
    }

    [RelayCommand]
    public void ToggleLocalAgent()
    {
        if (_localAgent.IsRunning)
        {
            _localAgent.Stop();
            StatusMessage = "Local Agent stopped. Remote machines cannot connect to this PC.";
        }
        else
        {
            _localAgent.Start();
            StatusMessage = "Local Agent started and listening on port 52100.";
        }
        RefreshLocalAgentInfo();
    }

    [RelayCommand]
    public void RegeneratePassword()
    {
        _localAgent.RegeneratePassword();
        RefreshLocalAgentInfo();
        StatusMessage = "New local password generated.";
    }

    [RelayCommand]
    public void TogglePasswordMask()
    {
        IsPasswordMasked = !IsPasswordMasked;
        OnPropertyChanged(nameof(DisplayedPassword));
    }

    [RelayCommand]
    public void CopyDeviceId()
    {
        WindowsClipboard.SetText(LocalDeviceId);
        StatusMessage = $"Copied Device ID: {LocalDeviceId} to clipboard.";
    }

    [RelayCommand]
    public void CopyIpAddress()
    {
        WindowsClipboard.SetText(LocalIpAddress);
        StatusMessage = $"Copied LAN IP: {LocalIpAddress} to clipboard.";
    }

    [RelayCommand]
    public void CopyPassword()
    {
        WindowsClipboard.SetText(LocalPassword);
        StatusMessage = "Copied password to clipboard.";
    }

    [RelayCommand]
    public void ConfigureFirewall()
    {
        StatusMessage = "Configuring Windows Defender Firewall rules...";
        bool success = LocalAgentManager.ConfigureWindowsFirewall();
        StatusMessage = success
            ? "Firewall rules for TCP 52100 & UDP 52101 configured successfully!"
            : "Could not configure Firewall automatically. Please run as Administrator or run allow-firewall.bat.";
    }

    [RelayCommand]
    public void InstallAsWindowsService()
    {
        bool success = LocalAgentManager.InstallWindowsService();
        StatusMessage = success
            ? "NexusRemote Windows Service installed and firewall rules configured!"
            : "Could not install service (ensure run as Administrator).";
    }

    private async Task InitializeAsync()
    {
        var devices = await _deviceStore.LoadDevicesAsync();
        if (devices.Count == 0)
        {
            // Seed with Localhost Agent default entry
            var localDev = new RemoteDevice
            {
                Id = LocalDeviceId,
                Name = "Localhost (This PC)",
                Hostname = Environment.MachineName,
                OperatingSystem = Environment.OSVersion.ToString(),
                IpAddress = "127.0.0.1",
                Port = 52100,
                AuthToken = LocalPassword,
                Status = DeviceStatus.Online,
                Mode = ConnectionMode.Localhost,
                Group = "Local"
            };
            devices.Add(localDev);
            await _deviceStore.SaveDevicesAsync(devices);
        }

        foreach (var dev in devices)
        {
            SavedDevices.Add(dev);
        }
        OnPropertyChanged(nameof(TotalDevicesText));
        OnPropertyChanged(nameof(FilteredDevices));

        await CheckAllDevicesStatusAsync();
    }

    private void OnLanDeviceDiscovered(RemoteDevice discovered)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            var existing = SavedDevices.FirstOrDefault(d => d.Id.Equals(discovered.Id, StringComparison.OrdinalIgnoreCase) ||
                                                           (d.IpAddress == discovered.IpAddress && d.Port == discovered.Port));
            if (existing != null)
            {
                existing.Status = DeviceStatus.Online;
                existing.LastSeen = DateTime.UtcNow;
                existing.OperatingSystem = string.IsNullOrEmpty(discovered.OperatingSystem) ? existing.OperatingSystem : discovered.OperatingSystem;
                existing.IpAddress = discovered.IpAddress;
            }
            else
            {
                discovered.Status = DeviceStatus.Online;
                SavedDevices.Add(discovered);
                OnPropertyChanged(nameof(TotalDevicesText));
                OnPropertyChanged(nameof(FilteredDevices));
                await _deviceStore.SaveDevicesAsync(SavedDevices);
            }

            StatusMessage = $"Discovered agent: {discovered.Name} ({discovered.IpAddress})";
        });
    }

    [RelayCommand]
    public async Task ScanLan()
    {
        IsScanning = true;
        StatusMessage = "Scanning local network for active NexusRemote agents across all adapters...";
        await _lanDiscovery.SendBroadcastProbeAsync();
        await CheckAllDevicesStatusAsync();
        await Task.Delay(1500);
        IsScanning = false;
        StatusMessage = $"Scan completed. {SavedDevices.Count(d => d.IsOnline)} agents online.";
    }

    [RelayCommand]
    public async Task ConnectDeviceDesktop(RemoteDevice device)
    {
        string pwd = !string.IsNullOrEmpty(device.AuthToken) ? device.AuthToken : QuickConnectPassword;
        await ConnectAsync(device, SessionType.Desktop, pwd);
    }

    [RelayCommand]
    public async Task ConnectDeviceTerminal(RemoteDevice device)
    {
        string pwd = !string.IsNullOrEmpty(device.AuthToken) ? device.AuthToken : QuickConnectPassword;
        await ConnectAsync(device, SessionType.Terminal, pwd);
    }

    private async Task<RemoteDevice?> ResolveTargetDeviceAsync(string rawHost, int defaultPort, string password)
    {
        if (string.IsNullOrWhiteSpace(rawHost))
        {
            StatusMessage = "Please enter an IP address or Device ID.";
            return null;
        }

        string host = rawHost.Trim();
        int port = defaultPort;

        // 1. Handle IP:Port format (e.g., 192.168.1.50:52100)
        if (host.Contains(':'))
        {
            var parts = host.Split(':');
            host = parts[0].Trim();
            if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out int parsedPort))
            {
                port = parsedPort;
            }
        }

        // 2. If it is already a valid IP address or "localhost", connect directly
        if (IPAddress.TryParse(host, out _) || host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return new RemoteDevice
            {
                Id = host,
                Name = $"Remote: {host}",
                IpAddress = host,
                Port = port,
                AuthToken = password
            };
        }

        // 3. Otherwise, check if this is a Device ID or Name in SavedDevices
        var matched = SavedDevices.FirstOrDefault(d =>
            d.Id.Equals(host, StringComparison.OrdinalIgnoreCase) ||
            d.Name.Equals(host, StringComparison.OrdinalIgnoreCase) ||
            d.Hostname.Equals(host, StringComparison.OrdinalIgnoreCase));

        if (matched != null)
        {
            return new RemoteDevice
            {
                Id = matched.Id,
                Name = matched.Name,
                IpAddress = matched.IpAddress,
                Port = matched.Port,
                AuthToken = !string.IsNullOrEmpty(password) ? password : matched.AuthToken
            };
        }

        // 4. Try active LAN discovery probe for this specific Device ID
        StatusMessage = $"Searching LAN for device '{host}'...";
        var discovered = await _lanDiscovery.DiscoverDeviceByIdAsync(host, TimeSpan.FromSeconds(2));
        if (discovered != null)
        {
            discovered.AuthToken = password;
            return discovered;
        }

        // 5. If it looks like a hostname without dots (e.g. "DESKTOP-ABC"), we can also try it as a hostname
        if (!host.StartsWith("NXR-", StringComparison.OrdinalIgnoreCase))
        {
            return new RemoteDevice
            {
                Id = host,
                Name = $"Remote: {host}",
                IpAddress = host,
                Port = port,
                AuthToken = password
            };
        }

        StatusMessage = $"Device '{host}' not found on local network. Please enter the LAN IP address (e.g., 192.168.1.x) or scan LAN.";
        return null;
    }

    [RelayCommand]
    public async Task QuickConnectDesktop()
    {
        var target = await ResolveTargetDeviceAsync(QuickConnectHost, QuickConnectPort, QuickConnectPassword);
        if (target != null)
        {
            await ConnectAsync(target, SessionType.Desktop, QuickConnectPassword);
        }
    }

    [RelayCommand]
    public async Task QuickConnectTerminal()
    {
        var target = await ResolveTargetDeviceAsync(QuickConnectHost, QuickConnectPort, QuickConnectPassword);
        if (target != null)
        {
            await ConnectAsync(target, SessionType.Terminal, QuickConnectPassword);
        }
    }

    private async Task ConnectAsync(RemoteDevice device, SessionType sessionType, string password)
    {
        StatusMessage = $"Connecting {sessionType} session to {device.Name} ({device.IpAddress}:{device.Port})...";

        var client = new AgentConnectionClient(device, sessionType);

        try
        {
            bool ok = await client.ConnectAsync(password);
            if (ok)
            {
                SessionTabViewModel sessionVm = sessionType == SessionType.Desktop
                    ? new RemoteDesktopSessionViewModel(device, client)
                    : new RemoteTerminalSessionViewModel(device, client);

                sessionVm.RequestClose += (s) => CloseSession(s);
                ActiveSessions.Add(sessionVm);
                HasActiveSessions = true;
                SelectedSession = sessionVm;

                // Save or update successful connection in address book
                device.Status = DeviceStatus.Online;
                device.LastSeen = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(password))
                {
                    device.AuthToken = password;
                }
                await _deviceStore.AddOrUpdateDeviceAsync(device);

                StatusMessage = $"Connected to {device.Name} [{sessionType}]";
            }
        }
        catch (SocketException ex)
        {
            StatusMessage = $"Connection failed ({ex.SocketErrorCode}). Check that Agent is running on {device.IpAddress}:{device.Port} and Windows Firewall allows port 52100.";
        }
        catch (UnauthorizedAccessException ex)
        {
            StatusMessage = $"Authentication failed: {ex.Message}. Please check password.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Connection failed: {ex.Message}";
        }
    }

    [RelayCommand]
    public void CloseSession(SessionTabViewModel? session)
    {
        if (session == null) return;
        session.Dispose();
        ActiveSessions.Remove(session);
        HasActiveSessions = ActiveSessions.Count > 0;
        if (SelectedSession == session)
        {
            SelectedSession = ActiveSessions.LastOrDefault();
        }
        StatusMessage = $"Session '{session.Title}' closed.";
    }

    [RelayCommand]
    public async Task DeleteDevice(RemoteDevice? device)
    {
        if (device == null) return;
        SavedDevices.Remove(device);
        OnPropertyChanged(nameof(TotalDevicesText));
        OnPropertyChanged(nameof(FilteredDevices));
        await _deviceStore.RemoveDeviceAsync(device.Id);
        StatusMessage = $"Removed {device.Name} from saved list.";
    }

    [RelayCommand]
    public void OpenAddModal()
    {
        NewDevName = string.Empty;
        NewDevHost = "127.0.0.1";
        NewDevPort = 52100;
        NewDevPassword = string.Empty;
        IsAddModalOpen = true;
    }

    [RelayCommand]
    public void CancelAddModal()
    {
        IsAddModalOpen = false;
    }

    [RelayCommand]
    public async Task ConfirmAddModal()
    {
        if (string.IsNullOrWhiteSpace(NewDevHost)) return;

        var dev = new RemoteDevice
        {
            Id = $"NXR-{Random.Shared.Next(100, 999)}-{Random.Shared.Next(100, 999)}",
            Name = string.IsNullOrWhiteSpace(NewDevName) ? NewDevHost : NewDevName,
            IpAddress = NewDevHost.Trim(),
            Port = NewDevPort,
            AuthToken = NewDevPassword,
            Status = DeviceStatus.Offline,
            LastSeen = DateTime.UtcNow
        };

        SavedDevices.Add(dev);
        OnPropertyChanged(nameof(TotalDevicesText));
        OnPropertyChanged(nameof(FilteredDevices));
        await _deviceStore.AddOrUpdateDeviceAsync(dev);
        IsAddModalOpen = false;
        StatusMessage = $"Added {dev.Name} to address book.";

        _ = CheckDeviceOnlineStatusAsync(dev);
    }

    private void StartBackgroundStatusMonitor()
    {
        Task.Run(async () =>
        {
            while (true)
            {
                await Task.Delay(5000);
                await CheckAllDevicesStatusAsync();
            }
        });
    }

    public async Task CheckAllDevicesStatusAsync()
    {
        var tasks = SavedDevices.Select(CheckDeviceOnlineStatusAsync).ToList();
        await Task.WhenAll(tasks);
    }

    private async Task CheckDeviceOnlineStatusAsync(RemoteDevice device)
    {
        try
        {
            using var tcp = new TcpClient();
            using var cts = new System.Threading.CancellationTokenSource(800);
            await tcp.ConnectAsync(device.IpAddress, device.Port, cts.Token);
            Dispatcher.UIThread.Post(() =>
            {
                device.Status = DeviceStatus.Online;
            });
        }
        catch
        {
            Dispatcher.UIThread.Post(() =>
            {
                device.Status = DeviceStatus.Offline;
            });
        }
    }
}
