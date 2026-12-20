using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NexusRemote.Core.Agent.Capture;
using NexusRemote.Core.Agent.Config;
using NexusRemote.Core.Agent.Input;
using NexusRemote.Core.Models;
using NexusRemote.Core.Network;

namespace NexusRemote.Core.Agent.Services;

public class AgentService : BackgroundService
{
    private readonly ILogger<AgentService>? _logger;
    private readonly AgentConfig _config;
    private readonly IScreenCapturer _screenCapturer;
    private readonly IInputSimulator _inputSimulator;
    private LanDiscoveryService? _discoveryService;
    private TcpListener? _tcpListener;

    private readonly ConcurrentDictionary<string, ClientSessionHandler> _activeSessions = new();

    public AgentConfig Config => _config;
    public bool IsRunning => _tcpListener != null;

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

    private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

    public AgentService(ILogger<AgentService>? logger = null, AgentConfig? config = null)
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            try { SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2); } catch { }
        }
        _logger = logger;
        _config = config ?? AgentConfig.LoadOrCreate();
        _screenCapturer = ScreenCapturerFactory.Create();
        _inputSimulator = InputSimulatorFactory.Create();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger?.LogInformation("==================================================");
        _logger?.LogInformation("   NexusRemote Unattended Agent Service Started   ");
        _logger?.LogInformation("   Device ID:  {DeviceId}", _config.DeviceId);
        _logger?.LogInformation("   Password:   {Password}", _config.Password);
        _logger?.LogInformation("   Listen Port:{Port}", _config.ListenPort);
        _logger?.LogInformation("   Running silently in background as unattended service");
        _logger?.LogInformation("==================================================");

        // 1. Start LAN discovery responder
        if (_config.EnableLanDiscovery)
        {
            try
            {
                var localDevice = new RemoteDevice
                {
                    Id = _config.DeviceId,
                    Name = _config.DeviceName,
                    Hostname = Environment.MachineName,
                    OperatingSystem = Environment.OSVersion.ToString(),
                    Port = _config.ListenPort
                };

                _discoveryService = new LanDiscoveryService();
                _discoveryService.StartAgentResponder(localDevice);
                _logger?.LogInformation("LAN Discovery Responder active on UDP port {Port}", LanDiscoveryService.DiscoveryPort);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning("Failed to initialize LAN discovery: {Error}", ex.Message);
            }
        }

        // 2. Start Dual-Stack TCP Listener (accepts BOTH IPv4 0.0.0.0 and IPv6 [::] including Tailscale IPv4 & IPv6!)
        try
        {
            _tcpListener = TcpListener.Create(_config.ListenPort);
            _tcpListener.Start();
            _logger?.LogInformation("Listening for client connections on dual-stack [::]:{Port} (IPv4 + IPv6)", _config.ListenPort);
        }
        catch
        {
            // Fallback to IPv4-only if IPv6 is disabled on the host OS
            try
            {
                _tcpListener = new TcpListener(IPAddress.Any, _config.ListenPort);
                _tcpListener.Start();
                _logger?.LogInformation("Listening for client connections on 0.0.0.0:{Port}", _config.ListenPort);
            }
            catch (Exception ex)
            {
                _logger?.LogCritical("Could not start TCP listener on port {Port}: {Error}", _config.ListenPort, ex.Message);
                return;
            }
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var tcpClient = await _tcpListener.AcceptTcpClientAsync(stoppingToken).ConfigureAwait(false);
                var remoteEp = tcpClient.Client.RemoteEndPoint?.ToString() ?? "Unknown";
                _logger?.LogInformation("Accepted incoming connection from {RemoteEndPoint}", remoteEp);

                var session = new ClientSessionHandler(tcpClient, _config, _screenCapturer, _inputSimulator);
                _activeSessions[session.SessionId] = session;

                _ = Task.Run(async () =>
                {
                    try
                    {
                        await session.HandleAsync().ConfigureAwait(false);
                    }
                    finally
                    {
                        _activeSessions.TryRemove(session.SessionId, out _);
                        _logger?.LogInformation("Session {SessionId} closed. Remaining active sessions: {Count}", session.SessionId, _activeSessions.Count);
                    }
                }, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger?.LogError("Error accepting TCP client: {Error}", ex.Message);
            }
        }
    }

    public override void Dispose()
    {
        _tcpListener?.Stop();
        _tcpListener = null;
        _discoveryService?.Dispose();
        _screenCapturer.Dispose();
        foreach (var session in _activeSessions.Values)
        {
            session.Dispose();
        }
        _activeSessions.Clear();
        base.Dispose();
    }
}
