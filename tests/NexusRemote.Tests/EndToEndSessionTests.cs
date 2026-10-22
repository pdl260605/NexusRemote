using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using NexusRemote.Core.Models;
using NexusRemote.Core.Protocol;
using NexusRemote.Core.Security;
using Xunit;

namespace NexusRemote.Tests;

public class EndToEndSessionTests
{
    [Fact]
    public async Task EndToEnd_Auth_And_Terminal_Command_Execution_Succeeds()
    {
        int testPort = 52199;
        string testPassword = "IntegrationTestPassword123";
        string deviceId = "999-000-111";

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var listener = new TcpListener(IPAddress.Loopback, testPort);
        listener.Start();

        // 1. Simulate Agent in background
        var agentTask = Task.Run(async () =>
        {
            using var serverClient = await listener.AcceptTcpClientAsync(cts.Token);
            using var stream = serverClient.GetStream();

            // Read AuthRequest
            var (type, packet) = await PacketCodec.ReadPacketAsync(stream, cts.Token);
            Assert.Equal(PacketType.AuthRequest, type);
            var req = Assert.IsType<AuthRequestPacket>(packet);

            // Verify
            bool ok = CryptoService.VerifyToken(testPassword, req.TokenHash);
            await PacketCodec.WritePacketAsync(stream, PacketType.AuthResponse, new AuthResponsePacket
            {
                Success = ok,
                SessionId = "sess-01",
                Hostname = "TestNode",
                OperatingSystem = "Windows"
            }, cts.Token);

            // Read Terminal Input
            var (cmdType, cmdPacket) = await PacketCodec.ReadPacketAsync(stream, cts.Token);
            Assert.Equal(PacketType.TerminalInput, cmdType);
            var termInput = Assert.IsType<TerminalDataPacket>(cmdPacket);

            // Echo response back
            string responseOutput = $"Executed: {termInput.Data.Trim()}\r\nResult: OK";
            await PacketCodec.WritePacketAsync(stream, PacketType.TerminalOutput, new TerminalDataPacket
            {
                Data = responseOutput
            }, cts.Token);
        });

        // 2. Simulate Client connecting
        using var client = new TcpClient();
        await client.ConnectAsync("127.0.0.1", testPort, cts.Token);
        using var clientStream = client.GetStream();

        // Send Auth
        var authReq = new AuthRequestPacket
        {
            DeviceId = deviceId,
            TokenHash = CryptoService.HashToken(testPassword),
            RequestedSession = SessionType.Terminal,
            ClientName = "IntegrationTestClient"
        };
        await PacketCodec.WritePacketAsync(clientStream, PacketType.AuthRequest, authReq, cts.Token);

        // Read Auth Response
        var (respType, respPacket) = await PacketCodec.ReadPacketAsync(clientStream, cts.Token);
        Assert.Equal(PacketType.AuthResponse, respType);
        var authResp = Assert.IsType<AuthResponsePacket>(respPacket);
        Assert.True(authResp.Success);

        // Send Terminal command
        await PacketCodec.WritePacketAsync(clientStream, PacketType.TerminalInput, new TerminalDataPacket
        {
            Data = "whoami"
        }, cts.Token);

        // Receive Terminal output
        var (termRespType, termRespPacket) = await PacketCodec.ReadPacketAsync(clientStream, cts.Token);
        Assert.Equal(PacketType.TerminalOutput, termRespType);
        var termOutput = Assert.IsType<TerminalDataPacket>(termRespPacket);
        Assert.Contains("whoami", termOutput.Data);
        Assert.Contains("Result: OK", termOutput.Data);

        await agentTask;
        listener.Stop();
    }
}
