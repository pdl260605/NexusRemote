using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace NexusRemote.Core.Protocol;

public static class PacketCodec
{
    private static readonly byte[] MagicBytes = new byte[] { 0x4E, 0x58, 0x52, 0x31 }; // "NXR1"
    private const int HeaderSize = 10; // 4 magic + 2 type + 4 length
    private const int MaxPayloadSize = 32 * 1024 * 1024; // 32MB safety limit

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static async Task WritePacketAsync<T>(Stream stream, PacketType type, T packet, CancellationToken ct = default)
    {
        byte[] payloadBytes;
        if (type == PacketType.ScreenFrame && packet is ScreenFramePacket frame)
        {
            // Binary optimized layout:
            // 8 bytes FrameIndex + 4 bytes X + 4 bytes Y + 4 bytes Width + 4 bytes Height + 1 byte Format + Data
            int headerLen = 8 + 4 + 4 + 4 + 4 + 1;
            payloadBytes = new byte[headerLen + frame.Data.Length];
            BinaryPrimitives.WriteInt64BigEndian(payloadBytes.AsSpan(0, 8), frame.FrameIndex);
            BinaryPrimitives.WriteInt32BigEndian(payloadBytes.AsSpan(8, 4), frame.X);
            BinaryPrimitives.WriteInt32BigEndian(payloadBytes.AsSpan(12, 4), frame.Y);
            BinaryPrimitives.WriteInt32BigEndian(payloadBytes.AsSpan(16, 4), frame.Width);
            BinaryPrimitives.WriteInt32BigEndian(payloadBytes.AsSpan(20, 4), frame.Height);
            payloadBytes[24] = (byte)frame.Format;
            Buffer.BlockCopy(frame.Data, 0, payloadBytes, 25, frame.Data.Length);
        }
        else
        {
            string json = JsonSerializer.Serialize(packet, JsonOptions);
            payloadBytes = Encoding.UTF8.GetBytes(json);
        }

        byte[] header = new byte[HeaderSize];
        Buffer.BlockCopy(MagicBytes, 0, header, 0, 4);
        BinaryPrimitives.WriteUInt16BigEndian(header.AsSpan(4, 2), (ushort)type);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(6, 4), payloadBytes.Length);

        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        if (payloadBytes.Length > 0)
        {
            await stream.WriteAsync(payloadBytes, ct).ConfigureAwait(false);
        }
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<(PacketType type, object? packet)> ReadPacketAsync(Stream stream, CancellationToken ct = default)
    {
        byte[] header = new byte[HeaderSize];
        await ReadExactAsync(stream, header, 0, HeaderSize, ct).ConfigureAwait(false);

        // Verify magic
        if (header[0] != MagicBytes[0] || header[1] != MagicBytes[1] ||
            header[2] != MagicBytes[2] || header[3] != MagicBytes[3])
        {
            throw new InvalidDataException("Invalid packet magic header");
        }

        ushort rawType = BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(4, 2));
        int length = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(6, 4));

        if (length < 0 || length > MaxPayloadSize)
        {
            throw new InvalidDataException($"Packet length {length} exceeds maximum allowable size");
        }

        byte[] payload = new byte[length];
        if (length > 0)
        {
            await ReadExactAsync(stream, payload, 0, length, ct).ConfigureAwait(false);
        }

        var packetType = (PacketType)rawType;

        if (packetType == PacketType.ScreenFrame)
        {
            if (length < 25) throw new InvalidDataException("ScreenFrame packet too short");
            var frame = new ScreenFramePacket
            {
                FrameIndex = BinaryPrimitives.ReadInt64BigEndian(payload.AsSpan(0, 8)),
                X = BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(8, 4)),
                Y = BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(12, 4)),
                Width = BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(16, 4)),
                Height = BinaryPrimitives.ReadInt32BigEndian(payload.AsSpan(20, 4)),
                Format = (FrameFormat)payload[24]
            };
            int dataLen = length - 25;
            frame.Data = new byte[dataLen];
            Buffer.BlockCopy(payload, 25, frame.Data, 0, dataLen);
            return (packetType, frame);
        }

        string json = Encoding.UTF8.GetString(payload);
        object? parsed = packetType switch
        {
            PacketType.AuthRequest => JsonSerializer.Deserialize<AuthRequestPacket>(json, JsonOptions),
            PacketType.AuthResponse => JsonSerializer.Deserialize<AuthResponsePacket>(json, JsonOptions),
            PacketType.HeartbeatPing or PacketType.HeartbeatPong => JsonSerializer.Deserialize<HeartbeatPacket>(json, JsonOptions),
            PacketType.ScreenResolution => JsonSerializer.Deserialize<ScreenResolutionPacket>(json, JsonOptions),
            PacketType.QualityChangeRequest => JsonSerializer.Deserialize<QualityChangePacket>(json, JsonOptions),
            PacketType.InputEvent => JsonSerializer.Deserialize<InputEventPacket>(json, JsonOptions),
            PacketType.TerminalInit => JsonSerializer.Deserialize<TerminalInitPacket>(json, JsonOptions),
            PacketType.TerminalInput or PacketType.TerminalOutput or PacketType.TerminalExit => JsonSerializer.Deserialize<TerminalDataPacket>(json, JsonOptions),
            PacketType.TerminalResize => JsonSerializer.Deserialize<TerminalResizePacket>(json, JsonOptions),
            PacketType.Disconnect => JsonSerializer.Deserialize<DisconnectPacket>(json, JsonOptions),
            _ => json
        };

        return (packetType, parsed);
    }

    private static async Task ReadExactAsync(Stream stream, byte[] buffer, int offset, int count, CancellationToken ct)
    {
        int totalRead = 0;
        while (totalRead < count)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset + totalRead, count - totalRead), ct).ConfigureAwait(false);
            if (read == 0)
            {
                throw new EndOfStreamException("Connection closed by remote host while reading packet");
            }
            totalRead += read;
        }
    }
}
