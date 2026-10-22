using System;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NexusRemote.Core.Models;
using NexusRemote.Core.Protocol;
using NexusRemote.Core.Security;

namespace NexusRemote.Client.Services;

public class AgentConnectionClient : IDisposable
{
    private TcpClient? _tcpClient;
    private NetworkStream? _stream;
    private CancellationTokenSource? _cts;
    private bool _isDisposed;

    public RemoteDevice TargetDevice { get; }
    public SessionType SessionType { get; }
    public bool IsConnected => _tcpClient != null && _tcpClient.Connected;

    public event Action<ScreenFramePacket>? FrameReceived;
    public event Action<string>? TerminalOutputReceived;
    public event Action<TerminalDataPacket>? TerminalDataReceived;
    public event Action<int>? LatencyUpdated;
    public event Action<string>? Disconnected;

    public AgentConnectionClient(RemoteDevice targetDevice, SessionType sessionType)
    {
        TargetDevice = targetDevice;
        SessionType = sessionType;
    }

    public async Task<bool> ConnectAsync(string password, CancellationToken cancellationToken = default)
    {
        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _tcpClient = new TcpClient();

        try
        {
            await _tcpClient.ConnectAsync(TargetDevice.IpAddress, TargetDevice.Port, _cts.Token).ConfigureAwait(false);
            _stream = _tcpClient.GetStream();

            // Send Auth Request
            var authReq = new AuthRequestPacket
            {
                DeviceId = TargetDevice.Id,
                TokenHash = CryptoService.HashToken(password),
                RequestedSession = SessionType,
                ClientName = Environment.MachineName
            };

            await PacketCodec.WritePacketAsync(_stream, PacketType.AuthRequest, authReq, _cts.Token).ConfigureAwait(false);

            // Await Auth Response
            var (type, packet) = await PacketCodec.ReadPacketAsync(_stream, _cts.Token).ConfigureAwait(false);
            if (type != PacketType.AuthResponse || packet is not AuthResponsePacket authResp || !authResp.Success)
            {
                string error = (packet as AuthResponsePacket)?.ErrorMessage ?? "Authentication rejected";
                throw new UnauthorizedAccessException(error);
            }

            TargetDevice.ScreenWidth = authResp.ScreenWidth;
            TargetDevice.ScreenHeight = authResp.ScreenHeight;
            TargetDevice.Hostname = authResp.Hostname;
            TargetDevice.OperatingSystem = authResp.OperatingSystem;

            // Start background receiver and heartbeat
            _ = ReceiveLoopAsync(_cts.Token);
            _ = HeartbeatLoopAsync(_cts.Token);

            return true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public async Task SendInputAsync(InputEventPacket input)
    {
        if (_stream == null || !IsConnected) return;
        try
        {
            await PacketCodec.WritePacketAsync(_stream, PacketType.InputEvent, input, _cts?.Token ?? default).ConfigureAwait(false);
        }
        catch { }
    }

    public async Task SendTerminalInputAsync(string text)
    {
        await SendTerminalInputAsync("default", text);
    }

    public async Task SendTerminalInputAsync(string sessionId, string text)
    {
        if (_stream == null || !IsConnected) return;
        try
        {
            var packet = new TerminalDataPacket { SessionId = sessionId, Data = text };
            await PacketCodec.WritePacketAsync(_stream, PacketType.TerminalInput, packet, _cts?.Token ?? default).ConfigureAwait(false);
        }
        catch { }
    }

    public async Task SendTerminalInitAsync(string sessionId, string shell, int cols, int rows)
    {
        if (_stream == null || !IsConnected) return;
        try
        {
            var packet = new TerminalInitPacket { SessionId = sessionId, Shell = shell, Columns = cols, Rows = rows };
            await PacketCodec.WritePacketAsync(_stream, PacketType.TerminalInit, packet, _cts?.Token ?? default).ConfigureAwait(false);
        }
        catch { }
    }

    public async Task SendTerminalResizeAsync(string sessionId, int cols, int rows)
    {
        if (_stream == null || !IsConnected) return;
        try
        {
            var packet = new TerminalResizePacket { SessionId = sessionId, Columns = cols, Rows = rows };
            await PacketCodec.WritePacketAsync(_stream, PacketType.TerminalResize, packet, _cts?.Token ?? default).ConfigureAwait(false);
        }
        catch { }
    }

    public async Task SendTerminalExitAsync(string sessionId)
    {
        if (_stream == null || !IsConnected) return;
        try
        {
            var packet = new TerminalDataPacket { SessionId = sessionId };
            await PacketCodec.WritePacketAsync(_stream, PacketType.TerminalExit, packet, _cts?.Token ?? default).ConfigureAwait(false);
        }
        catch { }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && IsConnected && _stream != null)
            {
                var (type, packet) = await PacketCodec.ReadPacketAsync(_stream, ct).ConfigureAwait(false);

                switch (type)
                {
                    case PacketType.ScreenFrame when packet is ScreenFramePacket frame:
                        FrameReceived?.Invoke(frame);
                        break;

                    case PacketType.TerminalOutput when packet is TerminalDataPacket term:
                        TerminalOutputReceived?.Invoke(term.Data);
                        TerminalDataReceived?.Invoke(term);
                        break;

                    case PacketType.HeartbeatPong when packet is HeartbeatPacket pong:
                        long latency = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - pong.Timestamp;
                        LatencyUpdated?.Invoke((int)Math.Max(0, latency));
                        break;

                    case PacketType.Disconnect:
                        Disconnected?.Invoke("Server disconnected cleanly");
                        return;
                }
            }
        }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested)
            {
                Disconnected?.Invoke(ex.Message);
            }
        }
    }

    private async Task HeartbeatLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && IsConnected && _stream != null)
            {
                await Task.Delay(3000, ct).ConfigureAwait(false);
                var ping = new HeartbeatPacket
                {
                    Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    IsEcho = false
                };
                await PacketCodec.WritePacketAsync(_stream, PacketType.HeartbeatPing, ping, ct).ConfigureAwait(false);
            }
        }
        catch { }
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _cts?.Cancel();
        _stream?.Dispose();
        _tcpClient?.Dispose();
        _cts?.Dispose();
    }
}
