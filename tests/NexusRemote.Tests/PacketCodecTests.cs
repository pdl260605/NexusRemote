using System;
using System.IO;
using System.Threading.Tasks;
using NexusRemote.Core.Models;
using NexusRemote.Core.Protocol;
using Xunit;

namespace NexusRemote.Tests;

public class PacketCodecTests
{
    [Fact]
    public async Task AuthRequestPacket_Roundtrip_Succeeds()
    {
        using var stream = new MemoryStream();
        var original = new AuthRequestPacket
        {
            DeviceId = "123-456-789",
            TokenHash = "abc123hash",
            RequestedSession = SessionType.Terminal,
            ClientName = "TestClient"
        };

        await PacketCodec.WritePacketAsync(stream, PacketType.AuthRequest, original);

        stream.Position = 0;
        var (type, packet) = await PacketCodec.ReadPacketAsync(stream);

        Assert.Equal(PacketType.AuthRequest, type);
        Assert.NotNull(packet);
        var decoded = Assert.IsType<AuthRequestPacket>(packet);
        Assert.Equal(original.DeviceId, decoded.DeviceId);
        Assert.Equal(original.TokenHash, decoded.TokenHash);
        Assert.Equal(original.RequestedSession, decoded.RequestedSession);
        Assert.Equal(original.ClientName, decoded.ClientName);
    }

    [Fact]
    public async Task ScreenFramePacket_BinaryRoundtrip_PreservesData()
    {
        using var stream = new MemoryStream();
        byte[] rawImageBytes = new byte[1024];
        Random.Shared.NextBytes(rawImageBytes);

        var original = new ScreenFramePacket
        {
            FrameIndex = 42,
            X = 0,
            Y = 0,
            Width = 1920,
            Height = 1080,
            Format = FrameFormat.Jpeg,
            Data = rawImageBytes
        };

        await PacketCodec.WritePacketAsync(stream, PacketType.ScreenFrame, original);

        stream.Position = 0;
        var (type, packet) = await PacketCodec.ReadPacketAsync(stream);

        Assert.Equal(PacketType.ScreenFrame, type);
        Assert.NotNull(packet);
        var decoded = Assert.IsType<ScreenFramePacket>(packet);
        Assert.Equal(original.FrameIndex, decoded.FrameIndex);
        Assert.Equal(original.Width, decoded.Width);
        Assert.Equal(original.Height, decoded.Height);
        Assert.Equal(original.Format, decoded.Format);
        Assert.Equal(original.Data, decoded.Data);
    }

    [Fact]
    public async Task TerminalDataPacket_Roundtrip_Succeeds()
    {
        using var stream = new MemoryStream();
        var original = new TerminalDataPacket
        {
            Data = "Get-Process -Name explorer\r\n"
        };

        await PacketCodec.WritePacketAsync(stream, PacketType.TerminalInput, original);

        stream.Position = 0;
        var (type, packet) = await PacketCodec.ReadPacketAsync(stream);

        Assert.Equal(PacketType.TerminalInput, type);
        var decoded = Assert.IsType<TerminalDataPacket>(packet);
        Assert.Equal(original.Data, decoded.Data);
    }

    [Fact]
    public async Task InvalidMagicHeader_ThrowsInvalidDataException()
    {
        using var stream = new MemoryStream(new byte[] { 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00 });
        await Assert.ThrowsAsync<InvalidDataException>(() => PacketCodec.ReadPacketAsync(stream));
    }
}
