using System;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;

namespace NexusRemote.Server.Services;

public class RelaySession
{
    public string SessionId { get; set; } = string.Empty;
    public WebSocket? AgentSocket { get; set; }
    public WebSocket? ClientSocket { get; set; }
    public SemaphoreSlim AgentReady { get; } = new(0, 1);
    public SemaphoreSlim ClientReady { get; } = new(0, 1);
}

public class RelayBroker
{
    private readonly ConcurrentDictionary<string, RelaySession> _sessions = new();

    public async Task HandleWebSocketAsync(string sessionId, string role, WebSocket socket)
    {
        var session = _sessions.GetOrAdd(sessionId, id => new RelaySession { SessionId = id });

        if (role.Equals("agent", StringComparison.OrdinalIgnoreCase))
        {
            session.AgentSocket = socket;
            session.AgentReady.Release();

            // Wait for client to connect
            await session.ClientReady.WaitAsync();
            await PipeAsync(socket, session.ClientSocket!);
        }
        else
        {
            session.ClientSocket = socket;
            session.ClientReady.Release();

            // Wait for agent to connect
            await session.AgentReady.WaitAsync();
            await PipeAsync(socket, session.AgentSocket!);
        }

        _sessions.TryRemove(sessionId, out _);
    }

    private static async Task PipeAsync(WebSocket source, WebSocket destination)
    {
        byte[] buffer = new byte[64 * 1024];
        try
        {
            while (source.State == WebSocketState.Open && destination.State == WebSocketState.Open)
            {
                var result = await source.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await destination.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closed", CancellationToken.None);
                    break;
                }

                await destination.SendAsync(
                    new ArraySegment<byte>(buffer, 0, result.Count),
                    result.MessageType,
                    result.EndOfMessage,
                    CancellationToken.None
                );
            }
        }
        catch
        {
            // Socket disconnected
        }
    }
}
