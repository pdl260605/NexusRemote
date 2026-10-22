using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using NexusRemote.Core.Models;

namespace NexusRemote.Core.Network;

public class LanDiscoveryService : IDisposable
{
    public const int DiscoveryPort = 52101;
    private const string DiscoveryMagic = "NXR_DISCOVER";
    private readonly UdpClient _udpClient;
    private CancellationTokenSource? _cts;
    private bool _isDisposed;

    public event Action<RemoteDevice>? DeviceDiscovered;

    public LanDiscoveryService()
    {
        _udpClient = new UdpClient();
        try
        {
            _udpClient.ExclusiveAddressUse = false;
            _udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        }
        catch
        {
            // Ignore socket option failures on platforms that do not support them
        }
    }

    /// <summary>
    /// Starts listening for discovery broadcasts (used by Agent) and automatically answers with its device identity.
    /// </summary>
    public void StartAgentResponder(RemoteDevice localDevice)
    {
        _cts = new CancellationTokenSource();
        try
        {
            _udpClient.ExclusiveAddressUse = false;
            _udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
        }
        catch (Exception ex)
        {
            // If port is already bound by another agent instance or service
            Console.WriteLine($"[LanDiscovery] Agent responder bind error: {ex.Message}");
            return;
        }

        Task.Run(async () =>
        {
            var token = _cts.Token;
            while (!token.IsCancellationRequested && !_isDisposed)
            {
                try
                {
                    var result = await _udpClient.ReceiveAsync(token).ConfigureAwait(false);
                    string message = Encoding.UTF8.GetString(result.Buffer);

                    if (message.Trim() == DiscoveryMagic)
                    {
                        var responsePayload = new
                        {
                            id = localDevice.Id,
                            name = string.IsNullOrEmpty(localDevice.Name) ? Environment.MachineName : localDevice.Name,
                            hostname = Environment.MachineName,
                            os = Environment.OSVersion.ToString(),
                            port = localDevice.Port,
                            ip = NetworkHelper.GetPrimaryLanIpAddress().ToString(),
                            mode = "DirectLAN"
                        };

                        byte[] responseBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(responsePayload));
                        await _udpClient.SendAsync(responseBytes, responseBytes.Length, result.RemoteEndPoint).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Ignore transient network errors
                }
            }
        });
    }

    /// <summary>
    /// Starts listening for agent responses (used by Client) when searching LAN.
    /// </summary>
    public void StartClientListener()
    {
        _cts = new CancellationTokenSource();
        try
        {
            _udpClient.ExclusiveAddressUse = false;
            _udpClient.EnableBroadcast = true;
            _udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            _udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, 0)); // dynamic ephemeral port
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[LanDiscovery] Client listener bind error: {ex.Message}");
            return;
        }

        Task.Run(async () =>
        {
            var token = _cts.Token;
            while (!token.IsCancellationRequested && !_isDisposed)
            {
                try
                {
                    var result = await _udpClient.ReceiveAsync(token).ConfigureAwait(false);
                    string json = Encoding.UTF8.GetString(result.Buffer);

                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("id", out var idProp))
                    {
                        string senderIp = result.RemoteEndPoint.Address.ToString();
                        string advertisedIp = root.TryGetProperty("ip", out var ipProp) ? ipProp.GetString() ?? "" : "";
                        string finalIp = (!string.IsNullOrEmpty(senderIp) && senderIp != "127.0.0.1" && senderIp != "::1")
                            ? senderIp
                            : (!string.IsNullOrEmpty(advertisedIp) ? advertisedIp : senderIp);

                        var device = new RemoteDevice
                        {
                            Id = idProp.GetString() ?? string.Empty,
                            Name = root.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                            Hostname = root.TryGetProperty("hostname", out var h) ? h.GetString() ?? "" : "",
                            OperatingSystem = root.TryGetProperty("os", out var o) ? o.GetString() ?? "" : "",
                            IpAddress = finalIp,
                            Port = root.TryGetProperty("port", out var p) ? p.GetInt32() : 52100,
                            Status = DeviceStatus.Online,
                            Mode = ConnectionMode.DirectLAN,
                            LastSeen = DateTime.UtcNow
                        };

                        DeviceDiscovered?.Invoke(device);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Ignore non-json or unexpected packets
                }
            }
        });
    }

    /// <summary>
    /// Broadcasts discovery probes across all active network adapters (including Wi-Fi, Ethernet, and 255.255.255.255).
    /// </summary>
    public async Task SendBroadcastProbeAsync()
    {
        try
        {
            byte[] probe = Encoding.UTF8.GetBytes(DiscoveryMagic);
            var targets = NetworkHelper.GetSubnetBroadcastAddresses();

            foreach (var target in targets)
            {
                try
                {
                    var endpoint = new IPEndPoint(target, DiscoveryPort);
                    await _udpClient.SendAsync(probe, probe.Length, endpoint).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore failures on individual interfaces
                }
            }
        }
        catch
        {
            // Ignore if broadcast is disabled or network unavailable
        }
    }

    /// <summary>
    /// Actively probes LAN for a device matching the given ID or name and waits for a response.
    /// </summary>
    public async Task<RemoteDevice?> DiscoverDeviceByIdAsync(string deviceId, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<RemoteDevice?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cts = new CancellationTokenSource(timeout);
        cts.Token.Register(() => tcs.TrySetResult(null));

        Action<RemoteDevice> handler = dev =>
        {
            if (dev.Id.Equals(deviceId, StringComparison.OrdinalIgnoreCase) ||
                dev.Name.Equals(deviceId, StringComparison.OrdinalIgnoreCase) ||
                dev.Hostname.Equals(deviceId, StringComparison.OrdinalIgnoreCase))
            {
                tcs.TrySetResult(dev);
            }
        };

        DeviceDiscovered += handler;
        try
        {
            await SendBroadcastProbeAsync().ConfigureAwait(false);
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            DeviceDiscovered -= handler;
        }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _cts?.Cancel();
        _udpClient?.Dispose();
        _cts?.Dispose();
    }
}
