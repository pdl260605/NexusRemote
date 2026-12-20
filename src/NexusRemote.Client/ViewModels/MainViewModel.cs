using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexusRemote.Client.Services;
using NexusRemote.Core.Models;
using NexusRemote.Core.Network;
using NexusRemote.Core.Storage;

namespace NexusRemote.Client.ViewModels;

public partial class MainViewModel : ViewModelBase, IDisposable
{
    private readonly DeviceStore _deviceStore;
    private readonly LanDiscoveryService _lanDiscovery;
    private readonly LocalAgentManager _localAgent;
    private readonly MeshVpnService _meshVpn = new();
    private readonly CancellationTokenSource _monitorCts = new();
    private bool _isDisposed;

    [ObservableProperty]
    private ObservableCollection<RemoteDevice> _savedDevices = new();

    [ObservableProperty]
    private ObservableCollection<RemoteDevice> _filteredDevices = new();

    [ObservableProperty]
    private ObservableCollection<SessionTabViewModel> _activeSessions = new();

    [ObservableProperty]
    private SessionTabViewModel? _selectedSession;

    [ObservableProperty]
    private bool _hasActiveSessions;

    [ObservableProperty]
    private bool _hasNoFilteredDevices;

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

    // Quick Connect bar
    [ObservableProperty]
    private string _quickConnectHost = "127.0.0.1";

    [ObservableProperty]
    private int _quickConnectPort = 52100;

    [ObservableProperty]
    private string _quickConnectPassword = string.Empty;

    [ObservableProperty]
    private bool _isConnecting;

    // Status bar
    [ObservableProperty]
    private string _statusMessage = "Ready";

    [ObservableProperty]
    private string _statusDotColor = "#38BDF8";

    [ObservableProperty]
    private string _searchFilter = string.Empty;

    [ObservableProperty]
    private bool _isScanning;

    // Add / Edit Device Modal properties
    [ObservableProperty]
    private bool _isAddModalOpen;

    [ObservableProperty]
    private bool _isEditingDevice;

    [ObservableProperty]
    private string _addModalTitle = "Add Remote Device";

    [ObservableProperty]
    private string _addModalSaveButtonText = "Save Host";

    private RemoteDevice? _editingDeviceRef;

    [ObservableProperty]
    private string _newDevName = string.Empty;

    [ObservableProperty]
    private string _newDevHost = "127.0.0.1";

    [ObservableProperty]
    private int _newDevPort = 52100;

    [ObservableProperty]
    private string _newDevPassword = string.Empty;

    [ObservableProperty]
    private string _newDevGroup = "LAN";

    // Password Prompt Modal properties (for Address Book connections without saved password or auth retry)
    [ObservableProperty]
    private bool _isPasswordPromptOpen;

    [ObservableProperty]
    private string _passwordPromptTitle = "Authentication Required";

    [ObservableProperty]
    private string _passwordPromptSubtitle = string.Empty;

    [ObservableProperty]
    private string _passwordPromptInput = string.Empty;

    [ObservableProperty]
    private bool _passwordPromptRemember = true;

    [ObservableProperty]
    private string _passwordPromptError = string.Empty;

    private RemoteDevice? _pendingAuthDevice;
    private SessionType _pendingAuthSessionType;

    // Mesh VPN P2P (Tailscale / ZeroTier) properties
    [ObservableProperty]
    private bool _isMeshModalOpen;

    [ObservableProperty]
    private bool _isMeshBusy;

    [ObservableProperty]
    private bool _isMeshVpnConnected;

    [ObservableProperty]
    private string _meshVpnProvider = string.Empty;

    [ObservableProperty]
    private string _meshVpnIp = "Not configured";

    [ObservableProperty]
    private string _meshStatusNote = "Install Tailscale or ZeroTier to connect from anywhere over the Internet (P2P encrypted).";

    [ObservableProperty]
    private bool _isTailscaleInstalled;

    [ObservableProperty]
    private bool _isTailscaleConnected;

    [ObservableProperty]
    private string _tailscaleIpDisplay = "—";

    [ObservableProperty]
    private string _tailscaleStateText = "Not Installed";

    [ObservableProperty]
    private string _tailscaleAuthKeyInput = string.Empty;

    [ObservableProperty]
    private bool _isZeroTierInstalled;

    [ObservableProperty]
    private bool _isZeroTierConnected;

    [ObservableProperty]
    private string _zeroTierIpDisplay = "—";

    [ObservableProperty]
    private string _zeroTierStateText = "Not Installed";

    [ObservableProperty]
    private string _zeroTierNetworkIdInput = string.Empty;

    [ObservableProperty]
    private ObservableCollection<MeshPeerInfo> _meshPeers = new();

    [ObservableProperty]
    private bool _hasMeshPeers;

    [ObservableProperty]
    private bool _showNoTailnetPeersHint;

    [ObservableProperty]
    private bool _isFirewallWarningVisible;

    [ObservableProperty]
    private string _firewallWarningText = string.Empty;

    [ObservableProperty]
    private string _meshTestTargetIp = string.Empty;

    public string MeshHeaderLabel => IsMeshVpnConnected
        ? $"INTERNET IP ({MeshVpnProvider.ToUpperInvariant()})"
        : "INTERNET / MESH VPN";

    public string MeshIpColor => IsMeshVpnConnected ? "#A78BFA" : "#64748B";
    public string MeshTopDotColor => IsMeshVpnConnected ? "#34D399" : "#64748B";
    public string TailscaleBadgeColor => IsTailscaleConnected ? "#10B981" : (IsTailscaleInstalled ? "#F59E0B" : "#64748B");
    public string ZeroTierBadgeColor => IsZeroTierConnected ? "#10B981" : (IsZeroTierInstalled ? "#F59E0B" : "#64748B");

    // Computed UI helper properties (avoiding invalid bool-to-Brush converters)
    public string TotalDevicesText => $"{SavedDevices.Count} {(SavedDevices.Count == 1 ? "device" : "devices")}";
    public string OnlineDevicesSummary => $"{SavedDevices.Count(d => d.IsOnline)} online";
    public string DisplayedPassword => IsPasswordMasked ? "••••••••" : LocalPassword;
    public string LocalAgentBadgeBackground => IsLocalAgentRunning ? "#064E3B" : "#451A1A";
    public string LocalAgentBadgeForeground => IsLocalAgentRunning ? "#34D399" : "#F87171";
    public string LocalAgentBadgeText => IsLocalAgentRunning ? "ONLINE" : "STOPPED";
    public string LocalAgentToggleText => IsLocalAgentRunning ? "⏸ Stop" : "▶ Start";
    public string ScanButtonText => IsScanning ? "Scanning..." : "Scan LAN";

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

        // Load devices, check Mesh VPN + Firewall status, and start background status monitor
        _ = InitializeAsync();
        _ = RefreshMeshVpnStatus();
        _ = RefreshFirewallHealthAsync();
        StartBackgroundStatusMonitor();
    }

    private void SetStatus(string message, string dotColor = "#38BDF8")
    {
        StatusMessage = message;
        StatusDotColor = dotColor;
    }

    partial void OnSearchFilterChanged(string value)
    {
        RefreshFilteredDevices();
    }

    partial void OnIsScanningChanged(bool value)
    {
        OnPropertyChanged(nameof(ScanButtonText));
    }

    private void RefreshFilteredDevices()
    {
        var q = (SearchFilter ?? string.Empty).Trim().ToLowerInvariant();
        var matches = string.IsNullOrEmpty(q)
            ? SavedDevices.ToList()
            : SavedDevices.Where(d =>
                (d.Name?.ToLowerInvariant().Contains(q) ?? false) ||
                (d.IpAddress?.ToLowerInvariant().Contains(q) ?? false) ||
                (d.Id?.ToLowerInvariant().Contains(q) ?? false) ||
                (d.Hostname?.ToLowerInvariant().Contains(q) ?? false) ||
                (d.Group?.ToLowerInvariant().Contains(q) ?? false)).ToList();

        FilteredDevices.Clear();
        foreach (var dev in matches)
        {
            FilteredDevices.Add(dev);
        }

        HasNoFilteredDevices = FilteredDevices.Count == 0;
        OnPropertyChanged(nameof(TotalDevicesText));
        OnPropertyChanged(nameof(OnlineDevicesSummary));
    }

    private void RefreshLocalAgentInfo()
    {
        LocalDeviceId = _localAgent.DeviceId;
        LocalPassword = _localAgent.Password;
        LocalIpAddress = _localAgent.LocalIpAddress;
        LocalIpListTooltip = "Active IPs: " + string.Join(", ", _localAgent.AllIpAddresses);
        IsLocalAgentRunning = _localAgent.IsRunning;
        LocalAgentStatusText = IsLocalAgentRunning
            ? $"Listening on port {_localAgent.Port}"
            : "Agent stopped";

        OnPropertyChanged(nameof(DisplayedPassword));
        OnPropertyChanged(nameof(LocalAgentBadgeBackground));
        OnPropertyChanged(nameof(LocalAgentBadgeForeground));
        OnPropertyChanged(nameof(LocalAgentBadgeText));
        OnPropertyChanged(nameof(LocalAgentToggleText));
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
            SetStatus("Local Agent stopped. Remote machines cannot connect to this PC.", "#F59E0B");
        }
        else
        {
            _localAgent.Start();
            SetStatus($"Local Agent started and listening on port {_localAgent.Port}.", "#10B981");
        }
        RefreshLocalAgentInfo();
    }

    [RelayCommand]
    public async Task RegeneratePassword()
    {
        _localAgent.RegeneratePassword();
        RefreshLocalAgentInfo();

        // Keep saved Localhost entry in sync so 1-click connect continues working!
        var localEntry = SavedDevices.FirstOrDefault(d =>
            d.IpAddress == "127.0.0.1" ||
            d.Id.Equals(LocalDeviceId, StringComparison.OrdinalIgnoreCase));

        if (localEntry != null)
        {
            localEntry.AuthToken = LocalPassword;
            await _deviceStore.AddOrUpdateDeviceAsync(localEntry);
        }

        SetStatus("New local password generated and synced.", "#10B981");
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
        SetStatus($"Copied Device ID: {LocalDeviceId}", "#10B981");
    }

    [RelayCommand]
    public void CopyIpAddress()
    {
        WindowsClipboard.SetText(LocalIpAddress);
        SetStatus($"Copied LAN IP: {LocalIpAddress}", "#10B981");
    }

    [RelayCommand]
    public void CopyPassword()
    {
        WindowsClipboard.SetText(LocalPassword);
        SetStatus("Copied password to clipboard.", "#10B981");
    }

    [RelayCommand]
    public void CopyMeshVpnIp()
    {
        if (!IsMeshVpnConnected || string.IsNullOrWhiteSpace(MeshVpnIp))
        {
            OpenMeshVpnModal();
            return;
        }
        WindowsClipboard.SetText(MeshVpnIp);
        SetStatus($"Copied {MeshVpnProvider} Mesh VPN IP: {MeshVpnIp}", "#10B981");
    }

    [RelayCommand]
    public void OpenMeshVpnModal()
    {
        IsMeshModalOpen = true;
        _ = RefreshMeshVpnStatus();
    }

    [RelayCommand]
    public void CloseMeshVpnModal()
    {
        IsMeshModalOpen = false;
    }

    [RelayCommand]
    public async Task RefreshMeshVpnStatus()
    {
        if (IsMeshBusy) return;
        IsMeshBusy = true;
        try
        {
            var st = await _meshVpn.GetStatusAsync(_monitorCts.Token);

            Dispatcher.UIThread.Post(() =>
            {
                IsTailscaleInstalled = st.IsTailscaleInstalled;
                IsTailscaleConnected = st.IsTailscaleConnected;
                TailscaleIpDisplay = string.IsNullOrEmpty(st.TailscaleIp) ? "—" : st.TailscaleIp;
                TailscaleStateText = st.IsTailscaleConnected
                    ? (string.IsNullOrEmpty(st.TailscaleAccount) ? "Connected" : $"Connected ({st.TailscaleAccount})")
                    : (st.IsTailscaleInstalled ? st.TailscaleBackendState : "Not Installed");

                IsZeroTierInstalled = st.IsZeroTierInstalled;
                IsZeroTierConnected = st.IsZeroTierConnected;
                ZeroTierIpDisplay = string.IsNullOrEmpty(st.ZeroTierIp) ? "—" : st.ZeroTierIp;
                ZeroTierStateText = st.IsZeroTierConnected
                    ? "Connected"
                    : (st.IsZeroTierInstalled ? "Installed (Not joined)" : "Not Installed");

                IsMeshVpnConnected = st.IsAnyConnected;
                MeshVpnProvider = st.PrimaryProvider;
                MeshVpnIp = st.IsAnyConnected ? st.PrimaryMeshIp : "Not configured";

                MeshPeers.Clear();
                foreach (var p in st.Peers)
                {
                    MeshPeers.Add(p);
                }
                HasMeshPeers = MeshPeers.Count > 0;
                ShowNoTailnetPeersHint = st.IsTailscaleConnected && MeshPeers.Count == 0;

                OnPropertyChanged(nameof(MeshHeaderLabel));
                OnPropertyChanged(nameof(MeshIpColor));
                OnPropertyChanged(nameof(MeshTopDotColor));
                OnPropertyChanged(nameof(TailscaleBadgeColor));
                OnPropertyChanged(nameof(ZeroTierBadgeColor));

                if (st.IsAnyConnected)
                {
                    MeshStatusNote = $"Connected via {st.PrimaryProvider} ({st.PrimaryMeshIp}). Share this IP + Password to allow Internet remote control!";
                }
            });
        }
        catch { }
        finally
        {
            IsMeshBusy = false;
        }
    }

    [RelayCommand]
    public async Task InstallTailscale()
    {
        if (IsMeshBusy) return;
        IsMeshBusy = true;
        MeshStatusNote = "Starting Tailscale installation...";
        SetStatus("Installing Tailscale Mesh VPN...", "#38BDF8");

        var progress = new Progress<string>(msg =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                MeshStatusNote = msg;
                SetStatus(msg, "#38BDF8");
            });
        });

        try
        {
            var (ok, msg) = await _meshVpn.InstallTailscaleAsync(progress, _monitorCts.Token);
            MeshStatusNote = msg;
            SetStatus(msg, ok ? "#10B981" : "#EF4444");
        }
        finally
        {
            IsMeshBusy = false;
        }

        await RefreshMeshVpnStatus();
    }

    [RelayCommand]
    public async Task ConnectTailscale()
    {
        if (IsMeshBusy) return;
        IsMeshBusy = true;
        MeshStatusNote = "Connecting Tailscale (browser login may open)...";

        try
        {
            var (ok, msg) = await _meshVpn.ConnectTailscaleAsync(TailscaleAuthKeyInput, _monitorCts.Token);
            MeshStatusNote = msg;
            SetStatus(msg, ok ? "#10B981" : "#EF4444");
        }
        finally
        {
            IsMeshBusy = false;
        }

        await RefreshMeshVpnStatus();
    }

    [RelayCommand]
    public async Task DisconnectTailscale()
    {
        if (IsMeshBusy) return;
        IsMeshBusy = true;
        try
        {
            var (ok, msg) = await _meshVpn.DisconnectTailscaleAsync(_monitorCts.Token);
            MeshStatusNote = msg;
            SetStatus(msg, ok ? "#F59E0B" : "#EF4444");
        }
        finally
        {
            IsMeshBusy = false;
        }

        await RefreshMeshVpnStatus();
    }

    [RelayCommand]
    public async Task InstallZeroTier()
    {
        if (IsMeshBusy) return;
        IsMeshBusy = true;
        MeshStatusNote = "Starting ZeroTier One installation...";
        SetStatus("Installing ZeroTier One Mesh VPN...", "#38BDF8");

        var progress = new Progress<string>(msg =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                MeshStatusNote = msg;
                SetStatus(msg, "#38BDF8");
            });
        });

        try
        {
            var (ok, msg) = await _meshVpn.InstallZeroTierAsync(progress, _monitorCts.Token);
            MeshStatusNote = msg;
            SetStatus(msg, ok ? "#10B981" : "#EF4444");
        }
        finally
        {
            IsMeshBusy = false;
        }

        await RefreshMeshVpnStatus();
    }

    [RelayCommand]
    public async Task JoinZeroTierNetwork()
    {
        if (IsMeshBusy) return;
        IsMeshBusy = true;
        try
        {
            var (ok, msg) = await _meshVpn.JoinZeroTierNetworkAsync(ZeroTierNetworkIdInput, _monitorCts.Token);
            MeshStatusNote = msg;
            SetStatus(msg, ok ? "#10B981" : "#EF4444");
        }
        finally
        {
            IsMeshBusy = false;
        }

        await RefreshMeshVpnStatus();
    }

    [RelayCommand]
    public async Task SyncMeshPeersToAddressBook()
    {
        if (MeshPeers.Count == 0)
        {
            MeshStatusNote = "No Mesh VPN peers found yet. Click Refresh after signing in on your other devices.";
            return;
        }

        int added = 0;
        foreach (var peer in MeshPeers)
        {
            var existing = SavedDevices.FirstOrDefault(d =>
                d.IpAddress.Equals(peer.IpAddress, StringComparison.OrdinalIgnoreCase));

            if (existing == null)
            {
                var dev = new RemoteDevice
                {
                    Id = $"MESH-{peer.IpAddress.Replace('.', '-')}",
                    Name = peer.DisplayName,
                    Hostname = peer.HostName,
                    OperatingSystem = peer.OperatingSystem,
                    IpAddress = peer.IpAddress,
                    Port = 52100,
                    Group = peer.Provider,
                    Mode = ConnectionMode.P2PInternet,
                    Status = peer.IsOnline ? DeviceStatus.Online : DeviceStatus.Offline,
                    LastSeen = DateTime.UtcNow
                };
                SavedDevices.Add(dev);
                added++;
            }
            else
            {
                existing.Mode = ConnectionMode.P2PInternet;
                if (!string.IsNullOrEmpty(peer.OperatingSystem)) existing.OperatingSystem = peer.OperatingSystem;
            }
        }

        RefreshFilteredDevices();
        await _deviceStore.SaveDevicesAsync(SavedDevices);
        MeshStatusNote = $"Synced {MeshPeers.Count} peers ({added} new) to Address Book!";
        SetStatus(MeshStatusNote, "#10B981");
        _ = CheckAllDevicesStatusAsync();
    }

    [RelayCommand]
    public async Task ConnectMeshPeerDesktop(MeshPeerInfo? peer)
    {
        if (peer == null) return;
        IsMeshModalOpen = false;
        var dev = GetOrCreateMeshDevice(peer);
        await ConnectFromAddressBookAsync(dev, SessionType.Desktop);
    }

    [RelayCommand]
    public async Task ConnectMeshPeerTerminal(MeshPeerInfo? peer)
    {
        if (peer == null) return;
        IsMeshModalOpen = false;
        var dev = GetOrCreateMeshDevice(peer);
        await ConnectFromAddressBookAsync(dev, SessionType.Terminal);
    }

    private RemoteDevice GetOrCreateMeshDevice(MeshPeerInfo peer)
    {
        var existing = SavedDevices.FirstOrDefault(d =>
            d.IpAddress.Equals(peer.IpAddress, StringComparison.OrdinalIgnoreCase));
        if (existing != null) return existing;

        return new RemoteDevice
        {
            Id = $"MESH-{peer.IpAddress.Replace('.', '-')}",
            Name = peer.DisplayName,
            Hostname = peer.HostName,
            OperatingSystem = peer.OperatingSystem,
            IpAddress = peer.IpAddress,
            Port = 52100,
            Group = peer.Provider,
            Mode = ConnectionMode.P2PInternet
        };
    }

    private async Task RefreshFirewallHealthAsync()
    {
        var (isAllowed, _, summary) = await LocalAgentManager.CheckWindowsFirewallAsync();
        Dispatcher.UIThread.Post(() =>
        {
            IsFirewallWarningVisible = !isAllowed;
            FirewallWarningText = summary;
        });
    }

    [RelayCommand]
    public async Task ConfigureFirewall()
    {
        SetStatus("Configuring Windows Defender Firewall rules (TCP 52100 & UDP 52101)...", "#38BDF8");
        bool success = await Task.Run(() => LocalAgentManager.ConfigureWindowsFirewall());
        await RefreshFirewallHealthAsync();

        if (success && !IsFirewallWarningVisible)
            SetStatus("Windows Firewall opened! Incoming LAN & Tailscale connections on TCP 52100 are now allowed.", "#10B981");
        else if (success)
            SetStatus("Firewall command executed. Refreshing status...", "#38BDF8");
        else
            SetStatus("Could not configure Firewall automatically. Approve UAC or run allow-firewall.bat as Administrator.", "#EF4444");
    }

    [RelayCommand]
    public async Task TestMeshConnection()
    {
        if (IsMeshBusy) return;
        string target = string.IsNullOrWhiteSpace(MeshTestTargetIp) ? QuickConnectHost : MeshTestTargetIp;
        if (string.IsNullOrWhiteSpace(target))
        {
            MeshStatusNote = "Enter the remote PC's Tailscale IP (e.g. 100.x.y.z) in the test box first.";
            return;
        }

        IsMeshBusy = true;
        MeshStatusNote = $"Testing Tailscale tunnel + TCP port {QuickConnectPort} to {target}...";
        try
        {
            var (ok, diagnosis) = await _meshVpn.DiagnosePeerConnectionAsync(target, QuickConnectPort, _monitorCts.Token);
            MeshStatusNote = diagnosis;
            SetStatus(ok ? $"Mesh peer {target}:{QuickConnectPort} is reachable!" : $"Mesh test failed for {target}:{QuickConnectPort}.", ok ? "#10B981" : "#EF4444");
        }
        finally
        {
            IsMeshBusy = false;
        }
    }

    [RelayCommand]
    public void InstallAsWindowsService()
    {
        bool success = LocalAgentManager.InstallWindowsService();
        if (success)
            SetStatus("NexusRemote Windows Service installed and Firewall rules configured!", "#10B981");
        else
            SetStatus("Could not install service (ensure UAC prompt is accepted as Administrator).", "#EF4444");
    }

    private async Task InitializeAsync()
    {
        var devices = await _deviceStore.LoadDevicesAsync();
        if (devices.Count == 0)
        {
            var localDev = new RemoteDevice
            {
                Id = LocalDeviceId,
                Name = "Localhost (This PC)",
                Hostname = Environment.MachineName,
                OperatingSystem = Environment.OSVersion.ToString(),
                IpAddress = "127.0.0.1",
                Port = _localAgent.Port,
                AuthToken = LocalPassword,
                Status = DeviceStatus.Online,
                Mode = ConnectionMode.Localhost,
                Group = "Local"
            };
            devices.Add(localDev);
            await _deviceStore.SaveDevicesAsync(devices);
        }
        else
        {
            // Keep Localhost saved token synced with current local agent config
            var localDev = devices.FirstOrDefault(d => d.IpAddress == "127.0.0.1" && d.Port == _localAgent.Port);
            if (localDev != null && localDev.AuthToken != LocalPassword)
            {
                localDev.Id = LocalDeviceId;
                localDev.AuthToken = LocalPassword;
                await _deviceStore.SaveDevicesAsync(devices);
            }
        }

        Dispatcher.UIThread.Post(() =>
        {
            SavedDevices.Clear();
            foreach (var dev in devices)
            {
                SavedDevices.Add(dev);
            }
            RefreshFilteredDevices();
        });

        await CheckAllDevicesStatusAsync();
    }

    private void OnLanDeviceDiscovered(RemoteDevice discovered)
    {
        Dispatcher.UIThread.Post(async () =>
        {
            if (_isDisposed) return;

            var existing = SavedDevices.FirstOrDefault(d =>
                (!string.IsNullOrEmpty(discovered.Id) && d.Id.Equals(discovered.Id, StringComparison.OrdinalIgnoreCase)) ||
                (d.IpAddress == discovered.IpAddress && d.Port == discovered.Port));

            if (existing != null)
            {
                existing.Status = DeviceStatus.Online;
                existing.LastSeen = DateTime.UtcNow;
                if (!string.IsNullOrEmpty(discovered.OperatingSystem))
                    existing.OperatingSystem = discovered.OperatingSystem;
                if (!string.IsNullOrEmpty(discovered.Hostname))
                    existing.Hostname = discovered.Hostname;
                if (!string.IsNullOrEmpty(discovered.IpAddress) && existing.IpAddress != "127.0.0.1")
                    existing.IpAddress = discovered.IpAddress;
                OnPropertyChanged(nameof(OnlineDevicesSummary));
            }
            else
            {
                // Skip duplicating self via LAN IP if Localhost already represents this DeviceId
                if (discovered.Id.Equals(LocalDeviceId, StringComparison.OrdinalIgnoreCase))
                    return;

                discovered.Status = DeviceStatus.Online;
                discovered.Group = "LAN";
                SavedDevices.Add(discovered);
                RefreshFilteredDevices();
                await _deviceStore.SaveDevicesAsync(SavedDevices);
            }

            SetStatus($"Discovered agent on LAN: {discovered.Name} ({discovered.IpAddress})", "#10B981");
        });
    }

    [RelayCommand]
    public async Task ScanLan()
    {
        if (IsScanning) return;
        IsScanning = true;
        SetStatus("Scanning local network across all active adapters...", "#38BDF8");

        try
        {
            await _lanDiscovery.SendBroadcastProbeAsync();
            await CheckAllDevicesStatusAsync();
            await Task.Delay(1200);
            int onlineCount = SavedDevices.Count(d => d.IsOnline);
            SetStatus($"LAN scan completed. {onlineCount} of {SavedDevices.Count} devices online.", "#10B981");
        }
        finally
        {
            IsScanning = false;
            OnPropertyChanged(nameof(OnlineDevicesSummary));
        }
    }

    [RelayCommand]
    public void FillQuickConnect(RemoteDevice? device)
    {
        if (device == null) return;
        QuickConnectHost = device.IpAddress;
        QuickConnectPort = device.Port;
        if (!string.IsNullOrEmpty(device.AuthToken))
        {
            QuickConnectPassword = device.AuthToken;
        }
        SetStatus($"Selected '{device.Name}' ({device.DisplayEndpoint}) in Quick Connect.", "#38BDF8");
    }

    [RelayCommand]
    public async Task ConnectDeviceDesktop(RemoteDevice? device)
    {
        if (device == null) return;
        await ConnectFromAddressBookAsync(device, SessionType.Desktop);
    }

    [RelayCommand]
    public async Task ConnectDeviceTerminal(RemoteDevice? device)
    {
        if (device == null) return;
        await ConnectFromAddressBookAsync(device, SessionType.Terminal);
    }

    private async Task ConnectFromAddressBookAsync(RemoteDevice device, SessionType sessionType)
    {
        string pwd = !string.IsNullOrEmpty(device.AuthToken) ? device.AuthToken : QuickConnectPassword;

        // If connecting to self (127.0.0.1 / own Device ID / own LAN IP) with empty password, use local password automatically
        if (string.IsNullOrEmpty(pwd) &&
            (device.IpAddress == "127.0.0.1" ||
             device.IpAddress == LocalIpAddress ||
             device.Id.Equals(LocalDeviceId, StringComparison.OrdinalIgnoreCase)))
        {
            pwd = LocalPassword;
        }

        if (string.IsNullOrEmpty(pwd))
        {
            OpenPasswordPrompt(device, sessionType, string.Empty);
            return;
        }

        await ConnectAsync(device, sessionType, pwd, promptOnAuthFailure: true);
    }

    private void OpenPasswordPrompt(RemoteDevice device, SessionType sessionType, string errorMessage)
    {
        _pendingAuthDevice = device;
        _pendingAuthSessionType = sessionType;
        PasswordPromptTitle = $"Connect {sessionType} • {device.Name}";
        PasswordPromptSubtitle = $"Enter access password for {device.IpAddress}:{device.Port}";
        PasswordPromptInput = string.Empty;
        PasswordPromptRemember = true;
        PasswordPromptError = errorMessage;
        IsPasswordPromptOpen = true;
    }

    [RelayCommand]
    public void CancelPasswordPrompt()
    {
        IsPasswordPromptOpen = false;
        _pendingAuthDevice = null;
        PasswordPromptInput = string.Empty;
        PasswordPromptError = string.Empty;
    }

    [RelayCommand]
    public async Task ConfirmPasswordPrompt()
    {
        if (_pendingAuthDevice == null)
        {
            IsPasswordPromptOpen = false;
            return;
        }

        if (string.IsNullOrWhiteSpace(PasswordPromptInput))
        {
            PasswordPromptError = "Please enter the remote agent's password.";
            return;
        }

        var device = _pendingAuthDevice;
        var sessionType = _pendingAuthSessionType;
        string pwd = PasswordPromptInput.Trim();
        bool remember = PasswordPromptRemember;

        IsPasswordPromptOpen = false;
        PasswordPromptError = string.Empty;

        bool ok = await ConnectAsync(device, sessionType, pwd, promptOnAuthFailure: true, savePassword: remember);
        if (ok && remember)
        {
            device.AuthToken = pwd;
            await _deviceStore.AddOrUpdateDeviceAsync(device);
        }
    }

    private async Task<RemoteDevice?> ResolveTargetDeviceAsync(string rawHost, int defaultPort, string password)
    {
        if (string.IsNullOrWhiteSpace(rawHost))
        {
            SetStatus("Please enter an IP address or Device ID.", "#F59E0B");
            return null;
        }

        string host = rawHost.Trim();
        int port = defaultPort > 0 && defaultPort <= 65535 ? defaultPort : 52100;

        // 1. Handle [IPv6]:Port or IPv4/Host:Port without breaking bare IPv6 addresses (e.g. Tailscale fd7a:...)
        if (host.StartsWith('['))
        {
            int closeBracket = host.IndexOf(']');
            if (closeBracket > 1)
            {
                string inner = host.Substring(1, closeBracket - 1);
                string remainder = host.Substring(closeBracket + 1);
                host = inner;
                if (remainder.StartsWith(':') && int.TryParse(remainder.Substring(1), out int p6) && p6 > 0 && p6 <= 65535)
                {
                    port = p6;
                }
            }
        }
        else if (!IPAddress.TryParse(host, out _) && host.Count(c => c == ':') == 1)
        {
            var parts = host.Split(':');
            host = parts[0].Trim();
            if (parts.Length > 1 && int.TryParse(parts[1].Trim(), out int parsedPort) && parsedPort > 0 && parsedPort <= 65535)
            {
                port = parsedPort;
            }
        }

        // 2. Check existing Address Book match first so we preserve friendly Name & saved password
        var matched = SavedDevices.FirstOrDefault(d =>
            d.Id.Equals(host, StringComparison.OrdinalIgnoreCase) ||
            d.IpAddress.Equals(host, StringComparison.OrdinalIgnoreCase) ||
            d.Name.Equals(host, StringComparison.OrdinalIgnoreCase) ||
            d.Hostname.Equals(host, StringComparison.OrdinalIgnoreCase));

        if (matched != null && matched.Port == port)
        {
            return matched;
        }

        // 3. Valid IP address or localhost
        if (IPAddress.TryParse(host, out _) || host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            string ip = host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ? "127.0.0.1" : host;
            bool isMeshIp = NetworkHelper.IsTailscaleIp(ip);
            return new RemoteDevice
            {
                Id = ip == "127.0.0.1" ? LocalDeviceId : (isMeshIp ? $"MESH-{ip.Replace('.', '-')}" : $"HOST-{ip.Replace('.', '-')}"),
                Name = ip == "127.0.0.1" ? "Localhost (This PC)" : (isMeshIp ? $"Mesh Peer ({ip})" : $"Host ({ip})"),
                IpAddress = ip,
                Port = port,
                AuthToken = password,
                Mode = ip == "127.0.0.1" ? ConnectionMode.Localhost : (isMeshIp ? ConnectionMode.P2PInternet : ConnectionMode.DirectLAN),
                Group = ip == "127.0.0.1" ? "Local" : (isMeshIp ? "Mesh VPN" : "LAN")
            };
        }

        // 4. Active LAN discovery probe for this Device ID or Hostname
        SetStatus($"Searching LAN for device '{host}'...", "#38BDF8");
        var discovered = await _lanDiscovery.DiscoverDeviceByIdAsync(host, TimeSpan.FromSeconds(2));
        if (discovered != null)
        {
            discovered.AuthToken = password;
            return discovered;
        }

        // 5. Fallback as DNS/NetBIOS hostname if not a Device ID pattern
        if (!host.StartsWith("NXR-", StringComparison.OrdinalIgnoreCase) && !System.Text.RegularExpressions.Regex.IsMatch(host, @"^\d{3}-\d{3}-\d{3}$"))
        {
            return new RemoteDevice
            {
                Id = host,
                Name = host,
                IpAddress = host,
                Port = port,
                AuthToken = password,
                Group = "LAN"
            };
        }

        SetStatus($"Device '{host}' not found on LAN. Try entering its LAN IP (e.g. 192.168.1.x) or click Scan LAN.", "#EF4444");
        return null;
    }

    [RelayCommand]
    public async Task QuickConnectDesktop()
    {
        await QuickConnectAsync(SessionType.Desktop);
    }

    [RelayCommand]
    public async Task QuickConnectTerminal()
    {
        await QuickConnectAsync(SessionType.Terminal);
    }

    private async Task QuickConnectAsync(SessionType sessionType)
    {
        var target = await ResolveTargetDeviceAsync(QuickConnectHost, QuickConnectPort, QuickConnectPassword);
        if (target == null) return;

        string pwd = !string.IsNullOrEmpty(QuickConnectPassword) ? QuickConnectPassword : target.AuthToken;
        if (string.IsNullOrEmpty(pwd) &&
            (target.IpAddress == "127.0.0.1" || target.IpAddress == LocalIpAddress || target.Id.Equals(LocalDeviceId, StringComparison.OrdinalIgnoreCase)))
        {
            pwd = LocalPassword;
        }

        if (string.IsNullOrEmpty(pwd))
        {
            OpenPasswordPrompt(target, sessionType, string.Empty);
            return;
        }

        await ConnectAsync(target, sessionType, pwd, promptOnAuthFailure: true);
    }

    private async Task<bool> ConnectAsync(
        RemoteDevice device,
        SessionType sessionType,
        string password,
        bool promptOnAuthFailure = false,
        bool savePassword = true)
    {
        if (IsConnecting) return false;
        IsConnecting = true;
        SetStatus($"Connecting {sessionType} to {device.Name} ({device.IpAddress}:{device.Port})...", "#38BDF8");

        var client = new AgentConnectionClient(device, sessionType);

        try
        {
            bool ok = await client.ConnectAsync(password);
            if (ok)
            {
                SessionTabViewModel sessionVm = sessionType == SessionType.Desktop
                    ? new RemoteDesktopSessionViewModel(device, client)
                    : new RemoteTerminalSessionViewModel(device, client);

                sessionVm.RequestClose += s => CloseSession(s);
                sessionVm.RequestReconnect += async s => await ReconnectSessionAsync(s);

                ActiveSessions.Add(sessionVm);
                HasActiveSessions = true;
                SelectedSession = sessionVm;

                // Update device state & ensure it is in SavedDevices (Address Book) immediately!
                device.Status = DeviceStatus.Online;
                device.LastSeen = DateTime.UtcNow;
                if (savePassword && !string.IsNullOrEmpty(password))
                {
                    device.AuthToken = password;
                }

                var existingInList = SavedDevices.FirstOrDefault(d =>
                    d.Id.Equals(device.Id, StringComparison.OrdinalIgnoreCase) ||
                    (d.IpAddress == device.IpAddress && d.Port == device.Port));

                if (existingInList == null)
                {
                    if (!string.IsNullOrEmpty(device.Hostname) && device.Name.StartsWith("Host ("))
                    {
                        device.Name = device.Hostname;
                    }
                    SavedDevices.Add(device);
                    RefreshFilteredDevices();
                }
                else
                {
                    existingInList.Status = DeviceStatus.Online;
                    existingInList.LastSeen = DateTime.UtcNow;
                    if (!string.IsNullOrEmpty(device.Hostname)) existingInList.Hostname = device.Hostname;
                    if (!string.IsNullOrEmpty(device.OperatingSystem)) existingInList.OperatingSystem = device.OperatingSystem;
                    if (savePassword && !string.IsNullOrEmpty(password)) existingInList.AuthToken = password;
                    OnPropertyChanged(nameof(OnlineDevicesSummary));
                }

                await _deviceStore.AddOrUpdateDeviceAsync(existingInList ?? device);

                SetStatus($"Connected to {device.Name} [{sessionType}]", "#10B981");
                return true;
            }
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            SetStatus($"Authentication failed for {device.Name}: {ex.Message}", "#EF4444");
            if (promptOnAuthFailure)
            {
                OpenPasswordPrompt(device, sessionType, "Invalid password. Please verify the password shown on the remote machine.");
            }
            return false;
        }
        catch (TimeoutException ex)
        {
            SetStatus($"{ex.Message} Ensure Agent is running and Firewall allows TCP {device.Port}.", "#EF4444");
            return false;
        }
        catch (SocketException ex)
        {
            SetStatus($"Network error ({ex.SocketErrorCode}) connecting to {device.IpAddress}:{device.Port}. Check Agent status & Firewall.", "#EF4444");
            return false;
        }
        catch (Exception ex)
        {
            SetStatus($"Connection failed: {ex.Message}", "#EF4444");
            return false;
        }
        finally
        {
            IsConnecting = false;
        }
    }

    private async Task ReconnectSessionAsync(SessionTabViewModel oldSession)
    {
        var device = oldSession.Device;
        var type = oldSession.SessionType;
        CloseSession(oldSession);
        await ConnectFromAddressBookAsync(device, type);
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
        SetStatus($"Closed session '{session.Title}'.", "#94A3B8");
    }

    [RelayCommand]
    public async Task DeleteDevice(RemoteDevice? device)
    {
        if (device == null) return;
        SavedDevices.Remove(device);
        RefreshFilteredDevices();
        await _deviceStore.RemoveDeviceAsync(device.Id);
        SetStatus($"Removed '{device.Name}' from Address Book.", "#F59E0B");
    }

    [RelayCommand]
    public void OpenAddModal()
    {
        _editingDeviceRef = null;
        IsEditingDevice = false;
        AddModalTitle = "Add Remote Device";
        AddModalSaveButtonText = "Save Host";
        NewDevName = string.Empty;
        NewDevHost = string.Empty;
        NewDevPort = 52100;
        NewDevPassword = string.Empty;
        NewDevGroup = "LAN";
        IsAddModalOpen = true;
    }

    [RelayCommand]
    public void OpenEditModal(RemoteDevice? device)
    {
        if (device == null) return;
        _editingDeviceRef = device;
        IsEditingDevice = true;
        AddModalTitle = $"Edit Device • {device.Name}";
        AddModalSaveButtonText = "Update Host";
        NewDevName = device.Name;
        NewDevHost = device.IpAddress;
        NewDevPort = device.Port;
        NewDevPassword = device.AuthToken;
        NewDevGroup = string.IsNullOrEmpty(device.Group) ? "LAN" : device.Group;
        IsAddModalOpen = true;
    }

    [RelayCommand]
    public void CancelAddModal()
    {
        IsAddModalOpen = false;
        _editingDeviceRef = null;
    }

    [RelayCommand]
    public async Task ConfirmAddModal()
    {
        if (string.IsNullOrWhiteSpace(NewDevHost))
        {
            SetStatus("Host / IP address cannot be empty.", "#F59E0B");
            return;
        }

        string host = NewDevHost.Trim();
        int port = NewDevPort > 0 && NewDevPort <= 65535 ? NewDevPort : 52100;
        string name = string.IsNullOrWhiteSpace(NewDevName) ? host : NewDevName.Trim();
        string group = string.IsNullOrWhiteSpace(NewDevGroup) ? "LAN" : NewDevGroup.Trim();

        if (IsEditingDevice && _editingDeviceRef != null)
        {
            _editingDeviceRef.Name = name;
            _editingDeviceRef.IpAddress = host;
            _editingDeviceRef.Port = port;
            _editingDeviceRef.AuthToken = NewDevPassword ?? string.Empty;
            _editingDeviceRef.Group = group;

            await _deviceStore.SaveDevicesAsync(SavedDevices);
            RefreshFilteredDevices();
            IsAddModalOpen = false;
            SetStatus($"Updated '{_editingDeviceRef.Name}' in Address Book.", "#10B981");
            _ = CheckDeviceOnlineStatusAsync(_editingDeviceRef);
            _editingDeviceRef = null;
            return;
        }

        var dev = new RemoteDevice
        {
            Id = $"NXR-{Random.Shared.Next(100, 999)}-{Random.Shared.Next(100, 999)}",
            Name = name,
            IpAddress = host,
            Port = port,
            AuthToken = NewDevPassword ?? string.Empty,
            Group = group,
            Status = DeviceStatus.Offline,
            LastSeen = DateTime.UtcNow
        };

        SavedDevices.Add(dev);
        RefreshFilteredDevices();
        await _deviceStore.AddOrUpdateDeviceAsync(dev);
        IsAddModalOpen = false;
        SetStatus($"Added '{dev.Name}' ({dev.DisplayEndpoint}) to Address Book.", "#10B981");

        _ = CheckDeviceOnlineStatusAsync(dev);
    }

    private void StartBackgroundStatusMonitor()
    {
        var token = _monitorCts.Token;
        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(5000, token).ConfigureAwait(false);
                    await CheckAllDevicesStatusAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch { }
            }
        }, token);
    }

    public async Task CheckAllDevicesStatusAsync()
    {
        if (_isDisposed) return;

        // Safely snapshot collection on UI thread to avoid cross-thread InvalidOperationException
        List<RemoteDevice> snapshot;
        if (Dispatcher.UIThread.CheckAccess())
        {
            snapshot = SavedDevices.ToList();
        }
        else
        {
            snapshot = await Dispatcher.UIThread.InvokeAsync(() => SavedDevices.ToList());
        }

        var tasks = snapshot.Select(CheckDeviceOnlineStatusAsync).ToList();
        await Task.WhenAll(tasks).ConfigureAwait(false);

        Dispatcher.UIThread.Post(() => OnPropertyChanged(nameof(OnlineDevicesSummary)));
    }

    private async Task CheckDeviceOnlineStatusAsync(RemoteDevice device)
    {
        if (_isDisposed || string.IsNullOrWhiteSpace(device.IpAddress)) return;

        try
        {
            using var tcp = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_monitorCts.Token);
            int timeoutMs = (device.Mode == ConnectionMode.P2PInternet || NetworkHelper.IsTailscaleIp(device.IpAddress)) ? 1600 : 800;
            cts.CancelAfter(timeoutMs);
            await tcp.ConnectAsync(device.IpAddress, device.Port, cts.Token).ConfigureAwait(false);
            Dispatcher.UIThread.Post(() =>
            {
                device.Status = DeviceStatus.Online;
                device.LastSeen = DateTime.UtcNow;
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

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;

        try { _monitorCts.Cancel(); } catch { }
        try { _localAgent.StateChanged -= OnLocalAgentStateChanged; } catch { }
        try { _lanDiscovery.DeviceDiscovered -= OnLanDeviceDiscovered; } catch { }

        foreach (var session in ActiveSessions.ToList())
        {
            try { session.Dispose(); } catch { }
        }
        ActiveSessions.Clear();

        try { _lanDiscovery.Dispose(); } catch { }
        try { _localAgent.Stop(); } catch { }
        try { _monitorCts.Dispose(); } catch { }
    }
}
