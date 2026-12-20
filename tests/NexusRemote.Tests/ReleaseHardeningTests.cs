using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Input;
using NexusRemote.Client.Controls;
using NexusRemote.Client.Services;
using NexusRemote.Core.Agent.Capture;
using NexusRemote.Core.Agent.Config;
using NexusRemote.Core.Agent.Input;
using NexusRemote.Core.Agent.Services;
using NexusRemote.Core.Models;
using NexusRemote.Core.Protocol;
using Xunit;

namespace NexusRemote.Tests;

public class ReleaseHardeningTests
{
    private sealed class CapturingInputSimulator : IInputSimulator
    {
        public ConcurrentBag<InputEventPacket> Received { get; } = new();
        public void HandleInput(InputEventPacket packet, int screenWidth, int screenHeight)
        {
            Received.Add(packet);
        }
    }

    private sealed class StubScreenCapturer : IScreenCapturer
    {
        public int ScreenWidth => 1920;
        public int ScreenHeight => 1080;
        public byte[]? CaptureFrame(int quality = 75) => new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        public void Dispose() { }
    }

    [Fact]
    public void WindowsInputSimulator_InputStructSize_MatchesWin32Abi()
    {
        int size = Marshal.SizeOf<WindowsInputSimulator.INPUT>();
        int expected = IntPtr.Size == 8 ? 40 : 28;
        Assert.Equal(expected, size);
    }

    [Theory]
    [InlineData(Key.Space, 0x20)]
    [InlineData(Key.Enter, 0x0D)]
    [InlineData(Key.Back, 0x08)]
    [InlineData(Key.Tab, 0x09)]
    [InlineData(Key.Escape, 0x1B)]
    [InlineData(Key.A, 0x41)]
    [InlineData(Key.Z, 0x5A)]
    [InlineData(Key.D0, 0x30)]
    [InlineData(Key.D9, 0x39)]
    [InlineData(Key.F1, 0x70)]
    [InlineData(Key.F12, 0x7B)]
    [InlineData(Key.Left, 0x25)]
    [InlineData(Key.Up, 0x26)]
    [InlineData(Key.Right, 0x27)]
    [InlineData(Key.Down, 0x28)]
    [InlineData(Key.Delete, 0x2E)]
    [InlineData(Key.LeftCtrl, 0xA2)]
    [InlineData(Key.LeftShift, 0xA0)]
    [InlineData(Key.LeftAlt, 0xA4)]
    public void AvaloniaKeyMapper_MapsKeysToCorrectWin32VirtualKeyCodes(Key key, int expectedVk)
    {
        Assert.Equal(expectedVk, AvaloniaKeyMapper.ToWindowsVirtualKey(key));
    }

    [Fact]
    public void RemoteDevice_NotifiesPropertyChanged_ForAddressBookLiveUpdates()
    {
        var dev = new RemoteDevice { Name = "Initial", IpAddress = "10.0.0.1", Port = 52100 };
        var changed = new List<string>();
        dev.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != null) changed.Add(e.PropertyName);
        };

        dev.Status = DeviceStatus.Online;
        dev.IpAddress = "192.168.1.50";
        dev.AuthToken = "secret123";
        dev.OperatingSystem = "Microsoft Windows NT 10.0";

        Assert.Contains(nameof(RemoteDevice.Status), changed);
        Assert.Contains(nameof(RemoteDevice.IsOnline), changed);
        Assert.Contains(nameof(RemoteDevice.StatusBadgeText), changed);
        Assert.Contains(nameof(RemoteDevice.StatusColor), changed);
        Assert.Contains(nameof(RemoteDevice.DisplayEndpoint), changed);
        Assert.Contains(nameof(RemoteDevice.HasSavedPassword), changed);
        Assert.Contains(nameof(RemoteDevice.PlatformIcon), changed);
    }

    [Fact]
    public async Task PacketCodec_Roundtrips_TerminalExit_And_QualityChangeRequest()
    {
        using var ms = new MemoryStream();

        await PacketCodec.WritePacketAsync(ms, PacketType.TerminalExit, new TerminalDataPacket { SessionId = "term-2" });
        await PacketCodec.WritePacketAsync(ms, PacketType.QualityChangeRequest, new QualityChangePacket { Quality = 85, Fps = 30 });

        ms.Position = 0;

        var (t1, p1) = await PacketCodec.ReadPacketAsync(ms);
        Assert.Equal(PacketType.TerminalExit, t1);
        var exitPkt = Assert.IsType<TerminalDataPacket>(p1);
        Assert.Equal("term-2", exitPkt.SessionId);

        var (t2, p2) = await PacketCodec.ReadPacketAsync(ms);
        Assert.Equal(PacketType.QualityChangeRequest, t2);
        var qualPkt = Assert.IsType<QualityChangePacket>(p2);
        Assert.Equal(85, qualPkt.Quality);
        Assert.Equal(30, qualPkt.Fps);
    }

    [Fact]
    public void AnsiTerminalBuffer_PreservesSpacesBetweenColoredSegments_AndReassemblesSplitEscapes()
    {
        var buf = new AnsiTerminalBuffer();
        // Simulate PSReadLine syntax coloring with spaces + a split ANSI color escape sequence
        buf.AppendText("\x1b[93mecho\x1b[0m \x1b[38;");
        buf.AppendText("5;196mhello world\x1b[0m");

        Assert.Equal("echo hello world", buf.GetLineText(0));
        var lines = buf.GetLines();
        Assert.Single(lines);
        Assert.Contains(lines[0], s => s.Text == " ");
        Assert.Contains(lines[0], s => s.Text == "hello world");
    }

    [Fact]
    public async Task AnsiTerminalBuffer_ThreadSafety_ConcurrentReadsAndWrites()
    {
        var buf = new AnsiTerminalBuffer();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var writer = Task.Run(() =>
        {
            for (int i = 0; i < 500; i++)
            {
                buf.AppendText($"\x1b[32mline {i} with spaces\x1b[0m\r\n");
            }
        });

        var reader = Task.Run(() =>
        {
            while (!writer.IsCompleted && !cts.IsCancellationRequested)
            {
                var lines = buf.GetLines();
                _ = lines.Count;
            }
        });

        await Task.WhenAll(writer, reader);
        Assert.True(buf.TotalRows >= 500);
    }

    [Fact]
    public async Task EndToEnd_ConcurrentDesktopInputs_NeverCorruptTcpStream()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var config = new AgentConfig
        {
            DeviceId = "111-222-333",
            Password = "StressTestPassword",
            ListenPort = port,
            FpsLimit = 10,
            JpegQuality = 60
        };

        var sim = new CapturingInputSimulator();
        var cap = new StubScreenCapturer();

        var acceptTask = Task.Run(async () =>
        {
            var serverTcp = await listener.AcceptTcpClientAsync();
            var handler = new ClientSessionHandler(serverTcp, config, cap, sim);
            await handler.HandleAsync();
        });

        var device = new RemoteDevice
        {
            Id = config.DeviceId,
            Name = "StressHost",
            IpAddress = "127.0.0.1",
            Port = port
        };

        using var client = new AgentConnectionClient(device, SessionType.Desktop);
        bool connected = await client.ConnectAsync(config.Password);
        Assert.True(connected);

        // Fire 100 concurrent mouse + keyboard packets simultaneously (previously caused stream corruption!)
        var sendTasks = new List<Task>();
        for (int i = 0; i < 80; i++)
        {
            int x = i * 10;
            sendTasks.Add(client.SendInputAsync(new InputEventPacket
            {
                Type = InputEventType.MouseMove,
                X = x,
                Y = x
            }));
        }
        for (int i = 0; i < 20; i++)
        {
            sendTasks.Add(client.SendInputAsync(new InputEventPacket
            {
                Type = InputEventType.KeyDown,
                KeyCode = 0x20 // VK_SPACE
            }));
        }

        await Task.WhenAll(sendTasks);

        // Wait up to 3s for all 100 packets to arrive on agent
        var deadline = DateTime.UtcNow.AddSeconds(3);
        while (sim.Received.Count < 100 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(25);
        }

        Assert.Equal(100, sim.Received.Count);
        Assert.True(client.IsConnected);

        await client.SendDisconnectAsync();
        client.Dispose();
        listener.Stop();
        await Task.WhenAny(acceptTask, Task.Delay(1000));
    }

    [Fact]
    public async Task EndToEnd_RemoteTerminal_HandlesSpacebarAndReturnsFullCommandOutput()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        var config = new AgentConfig
        {
            DeviceId = "444-555-666",
            Password = "TerminalSpacePassword",
            ListenPort = port
        };

        var acceptTask = Task.Run(async () =>
        {
            var serverTcp = await listener.AcceptTcpClientAsync();
            var handler = new ClientSessionHandler(serverTcp, config, new StubScreenCapturer(), new DummyInputSimulator());
            await handler.HandleAsync();
        });

        var device = new RemoteDevice
        {
            Id = config.DeviceId,
            Name = "TermHost",
            IpAddress = "127.0.0.1",
            Port = port
        };

        using var client = new AgentConnectionClient(device, SessionType.Terminal);
        var buffer = new AnsiTerminalBuffer();
        client.TerminalDataReceived += pkt => buffer.AppendText(pkt.Data);

        bool connected = await client.ConnectAsync(config.Password);
        Assert.True(connected);

        // Wait for initial prompt
        await Task.Delay(1200);

        // Send command containing multiple spaces character-by-character as user types
        string cmd = "echo NEXUS SPACE OK\r";
        foreach (char ch in cmd)
        {
            await client.SendTerminalInputAsync("default", ch.ToString());
            await Task.Delay(15);
        }

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!buffer.GetAllText().Contains("NEXUS SPACE OK") && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100);
        }

        string allText = buffer.GetAllText();
        Assert.Contains("NEXUS SPACE OK", allText);

        await client.SendDisconnectAsync();
        client.Dispose();
        listener.Stop();
        await Task.WhenAny(acceptTask, Task.Delay(1000));
    }

    [Fact]
    public void AnsiTerminalBuffer_FullScreenScrollback_CursorPositionNeverOverwritesHistory()
    {
        var buf = new AnsiTerminalBuffer(cols: 80, rows: 10);

        // Fill 25 lines so 16 lines scroll into immutable scrollback
        for (int i = 0; i < 25; i++)
        {
            buf.AppendText($"history-line-{i}\r\n");
        }

        // Now ConPTY sends viewport-relative cursor positioning (row 10, col 1) and redraws prompt
        buf.AppendText("\x1b[10;1H\x1b[2KPS C:\\> echo ok");
        buf.AppendText("\x1b[1;1H\x1b[2KVIEWPORT-TOP");

        // Scrollback lines 0..9 must remain 100% untouched (no overlapping!)
        Assert.Equal("history-line-0", buf.GetLineText(0));
        Assert.Equal("history-line-9", buf.GetLineText(9));

        // Active viewport bottom line must contain the clean redrawn prompt
        int lastDisplayRow = buf.TotalRows - 1;
        Assert.Equal("PS C:\\> echo ok", buf.GetLineText(lastDisplayRow));
        Assert.Equal("VIEWPORT-TOP", buf.GetLineText(buf.TotalRows - 10));
    }

    [Fact]
    public void AnsiTerminalBuffer_AlternateScreenBuffer_RestoresMainScreenCleanly()
    {
        var buf = new AnsiTerminalBuffer(cols: 80, rows: 10);
        buf.AppendText("main-prompt> ");

        // Enter alternate screen (like nano/vim/htop)
        buf.AppendText("\x1b[?1049h\x1b[1;1HGNU nano editor");
        Assert.Equal("GNU nano editor", buf.GetLineText(0));

        // Leave alternate screen -> original main screen must be restored
        buf.AppendText("\x1b[?1049l");
        Assert.Equal("main-prompt> ", buf.GetLineText(0));
    }

    [Fact]
    public void WindowsScreenCapturer_ProducesValidJpegFrame()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;

        using var capturer = new WindowsScreenCapturer();
        byte[]? jpeg = capturer.CaptureFrame(60);

        Assert.NotNull(jpeg);
        Assert.True(jpeg!.Length > 100);
        // JPEG SOI marker 0xFF 0xD8
        Assert.Equal(0xFF, jpeg[0]);
        Assert.Equal(0xD8, jpeg[1]);
    }
}
