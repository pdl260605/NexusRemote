using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NexusRemote.Core.Agent.Capture;
using NexusRemote.Core.Agent.Config;
using NexusRemote.Core.Agent.Input;
using NexusRemote.Core.Agent.Terminal;
using NexusRemote.Core.Models;
using NexusRemote.Core.Protocol;
using NexusRemote.Core.Security;

namespace NexusRemote.Core.Agent.Services;

public class ClientSessionHandler : IDisposable
{
    private readonly TcpClient _tcpClient;
    private readonly AgentConfig _config;
    private readonly IScreenCapturer _screenCapturer;
    private readonly IInputSimulator _inputSimulator;
    private readonly NetworkStream _stream;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _streamLock = new(1, 1);
    private readonly ConcurrentDictionary<string, TerminalSession> _terminalSessions = new();
    private bool _isDisposed;

    private int _currentQuality;
    private int _currentFps;

    public string SessionId { get; } = Guid.NewGuid().ToString("N")[..8];
    public SessionType SessionType { get; private set; } = SessionType.Desktop;

    public ClientSessionHandler(
        TcpClient tcpClient,
        AgentConfig config,
        IScreenCapturer screenCapturer,
        IInputSimulator inputSimulator)
    {
        _tcpClient = tcpClient;
        try { _tcpClient.NoDelay = true; } catch { }
        _config = config;
        _screenCapturer = screenCapturer;
        _inputSimulator = inputSimulator;
        _stream = _tcpClient.GetStream();
        _currentQuality = config.JpegQuality;
        _currentFps = config.FpsLimit;
    }

    public async Task HandleAsync()
    {
        try
        {
            // 1. Handshake & Authentication
            var (type, packet) = await PacketCodec.ReadPacketAsync(_stream, _cts.Token).ConfigureAwait(false);
            if (type != PacketType.AuthRequest || packet is not AuthRequestPacket authReq)
            {
                await PacketCodec.WritePacketAsync(_stream, PacketType.AuthResponse, new AuthResponsePacket
                {
                    Success = false,
                    ErrorMessage = "Expected AuthRequest"
                }, _cts.Token).ConfigureAwait(false);
                return;
            }

            string expectedHash = CryptoService.HashToken(_config.Password);
            if (!CryptoService.VerifyToken(_config.Password, authReq.TokenHash))
            {
                await PacketCodec.WritePacketAsync(_stream, PacketType.AuthResponse, new AuthResponsePacket
                {
                    Success = false,
                    ErrorMessage = "Authentication failed: invalid token/password"
                }, _cts.Token).ConfigureAwait(false);
                return;
            }

            SessionType = authReq.RequestedSession;

            // Auth succeeded
            await PacketCodec.WritePacketAsync(_stream, PacketType.AuthResponse, new AuthResponsePacket
            {
                Success = true,
                SessionId = SessionId,
                Hostname = Environment.MachineName,
                OperatingSystem = Environment.OSVersion.ToString(),
                ScreenWidth = _screenCapturer.ScreenWidth,
                ScreenHeight = _screenCapturer.ScreenHeight
            }, _cts.Token).ConfigureAwait(false);

            // 2. Dispatch to session mode
            if (SessionType == SessionType.Desktop)
            {
                var sendLoop = RunScreenStreamLoopAsync(_cts.Token);
                var receiveLoop = RunDesktopInputLoopAsync(_cts.Token);
                await Task.WhenAny(sendLoop, receiveLoop).ConfigureAwait(false);
            }
            else if (SessionType == SessionType.Terminal)
            {
                await RunTerminalLoopAsync(_cts.Token).ConfigureAwait(false);
            }
        }
        catch (Exception)
        {
            // Client disconnected or error occurred
        }
        finally
        {
            Dispose();
        }
    }

    private async Task RunScreenStreamLoopAsync(CancellationToken ct)
    {
        long frameIndex = 0;
        int adaptiveQuality = _currentQuality;

        while (!ct.IsCancellationRequested && _tcpClient.Connected)
        {
            int targetIntervalMs = Math.Max(16, 1000 / Math.Clamp(_currentFps, 1, 60));
            var frameStart = DateTime.UtcNow;

            int effectiveQuality = Math.Clamp(Math.Min(_currentQuality, adaptiveQuality), 35, 95);
            byte[]? frameData = _screenCapturer.CaptureFrame(effectiveQuality);
            if (frameData != null && frameData.Length > 0)
            {
                var framePacket = new ScreenFramePacket
                {
                    FrameIndex = ++frameIndex,
                    X = 0,
                    Y = 0,
                    Width = _screenCapturer.ScreenWidth,
                    Height = _screenCapturer.ScreenHeight,
                    Format = FrameFormat.Jpeg,
                    Data = frameData
                };

                var sendStart = DateTime.UtcNow;
                await _streamLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await PacketCodec.WritePacketAsync(_stream, PacketType.ScreenFrame, framePacket, ct).ConfigureAwait(false);
                }
                finally
                {
                    _streamLock.Release();
                }

                double sendMs = (DateTime.UtcNow - sendStart).TotalMilliseconds;

                // Adaptive bandwidth control for Internet / Tailscale DERP connections:
                // If writing a frame takes >100ms, lower quality to keep latency crisp & never starve input/heartbeat!
                if (sendMs > 120)
                {
                    adaptiveQuality = Math.Max(40, adaptiveQuality - 10);
                }
                else if (sendMs < 35 && adaptiveQuality < _currentQuality)
                {
                    adaptiveQuality = Math.Min(_currentQuality, adaptiveQuality + 5);
                }
            }

            var elapsed = (DateTime.UtcNow - frameStart).TotalMilliseconds;
            // Always yield at least 15ms so HeartbeatPong & InputEvent never starve on slow Internet links
            int delay = Math.Max(15, (int)(targetIntervalMs - elapsed));
            await Task.Delay(delay, ct).ConfigureAwait(false);
        }
    }

    private async Task RunDesktopInputLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _tcpClient.Connected)
        {
            var (type, packet) = await PacketCodec.ReadPacketAsync(_stream, ct).ConfigureAwait(false);

            if (type == PacketType.InputEvent && packet is InputEventPacket input)
            {
                _inputSimulator.HandleInput(input, _screenCapturer.ScreenWidth, _screenCapturer.ScreenHeight);
            }
            else if (type == PacketType.QualityChangeRequest && packet is QualityChangePacket qualityReq)
            {
                _currentQuality = Math.Clamp(qualityReq.Quality, 15, 100);
                _currentFps = Math.Clamp(qualityReq.Fps, 5, 60);
            }
            else if (type == PacketType.HeartbeatPing && packet is HeartbeatPacket ping)
            {
                ping.IsEcho = true;
                await _streamLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await PacketCodec.WritePacketAsync(_stream, PacketType.HeartbeatPong, ping, ct).ConfigureAwait(false);
                }
                finally
                {
                    _streamLock.Release();
                }
            }
            else if (type == PacketType.Disconnect)
            {
                break;
            }
        }
    }

    private async Task RunTerminalLoopAsync(CancellationToken ct)
    {
        // 1. Start primary default terminal session
        GetOrCreateTerminalSession("default", "powershell", 120, 30);

        while (!ct.IsCancellationRequested && _tcpClient.Connected)
        {
            var (type, packet) = await PacketCodec.ReadPacketAsync(_stream, ct).ConfigureAwait(false);

            if (type == PacketType.TerminalInput && packet is TerminalDataPacket inputPacket)
            {
                string sId = string.IsNullOrEmpty(inputPacket.SessionId) ? "default" : inputPacket.SessionId;
                if (_terminalSessions.TryGetValue(sId, out var session))
                {
                    await session.SendInputAsync(inputPacket.Data).ConfigureAwait(false);
                }
            }
            else if (type == PacketType.TerminalInit && packet is TerminalInitPacket initPacket)
            {
                string sId = string.IsNullOrEmpty(initPacket.SessionId) ? "default" : initPacket.SessionId;
                GetOrCreateTerminalSession(sId, initPacket.Shell, initPacket.Columns, initPacket.Rows);
            }
            else if (type == PacketType.TerminalResize && packet is TerminalResizePacket resizePacket)
            {
                string sId = string.IsNullOrEmpty(resizePacket.SessionId) ? "default" : resizePacket.SessionId;
                if (_terminalSessions.TryGetValue(sId, out var session))
                {
                    session.Resize(resizePacket.Columns, resizePacket.Rows);
                }
            }
            else if (type == PacketType.TerminalExit && packet is TerminalDataPacket exitPacket)
            {
                string sId = string.IsNullOrEmpty(exitPacket.SessionId) ? "default" : exitPacket.SessionId;
                if (_terminalSessions.TryRemove(sId, out var session))
                {
                    session.Dispose();
                }
            }
            else if (type == PacketType.HeartbeatPing && packet is HeartbeatPacket ping)
            {
                ping.IsEcho = true;
                await _streamLock.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    await PacketCodec.WritePacketAsync(_stream, PacketType.HeartbeatPong, ping, ct).ConfigureAwait(false);
                }
                finally
                {
                    _streamLock.Release();
                }
            }
            else if (type == PacketType.Disconnect)
            {
                break;
            }
        }
    }

    private TerminalSession GetOrCreateTerminalSession(string sessionId, string shell, int cols, int rows)
    {
        return _terminalSessions.GetOrAdd(sessionId, id =>
        {
            var session = new TerminalSession { SessionId = id };
            session.OutputReceived += async (text) =>
            {
                if (_cts.IsCancellationRequested || !_tcpClient.Connected) return;
                try
                {
                    await _streamLock.WaitAsync(_cts.Token).ConfigureAwait(false);
                    try
                    {
                        await PacketCodec.WritePacketAsync(_stream, PacketType.TerminalOutput, new TerminalDataPacket
                        {
                            SessionId = id,
                            Data = text
                        }, _cts.Token).ConfigureAwait(false);
                    }
                    finally
                    {
                        _streamLock.Release();
                    }
                }
                catch { }
            };

            session.Start(shell, cols, rows);
            return session;
        });
    }

    public void Dispose()
    {
        if (_isDisposed) return;
        _isDisposed = true;
        _cts.Cancel();

        foreach (var term in _terminalSessions.Values)
        {
            term.Dispose();
        }
        _terminalSessions.Clear();

        _stream.Dispose();
        _tcpClient.Dispose();
        _cts.Dispose();
        _streamLock.Dispose();
    }
}
