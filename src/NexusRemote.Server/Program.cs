using System.Net.WebSockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NexusRemote.Server.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<DeviceRegistry>();
builder.Services.AddSingleton<RelayBroker>();

var app = builder.Build();

app.UseWebSockets();

// Heartbeat & Agent Registration
app.MapPost("/api/register", (RegisteredAgent agent, HttpContext ctx, DeviceRegistry registry) =>
{
    var remoteIp = ctx.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1";
    agent.PublicIp = remoteIp;
    registry.RegisterOrUpdate(agent);
    return Results.Ok(new { status = "registered", timestamp = DateTime.UtcNow });
});

// List online devices
app.MapGet("/api/devices", (DeviceRegistry registry) =>
{
    return Results.Ok(registry.GetOnlineDevices());
});

// Lookup single device
app.MapGet("/api/devices/{id}", (string id, DeviceRegistry registry) =>
{
    var dev = registry.GetDevice(id);
    return dev != null ? Results.Ok(dev) : Results.NotFound();
});

// Simple STUN Reflector
app.MapGet("/api/stun", (HttpContext ctx) =>
{
    return Results.Ok(new
    {
        ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "127.0.0.1",
        port = ctx.Connection.RemotePort
    });
});

// WebSocket Relay handler
app.Map("/ws/relay", async (HttpContext ctx, RelayBroker broker) =>
{
    if (ctx.WebSockets.IsWebSocketRequest)
    {
        string sessionId = ctx.Request.Query["sessionId"].ToString();
        string role = ctx.Request.Query["role"].ToString();

        if (string.IsNullOrEmpty(sessionId) || string.IsNullOrEmpty(role))
        {
            ctx.Response.StatusCode = 400;
            return;
        }

        using var ws = await ctx.WebSockets.AcceptWebSocketAsync();
        await broker.HandleWebSocketAsync(sessionId, role, ws);
    }
    else
    {
        ctx.Response.StatusCode = 400;
    }
});

app.MapGet("/", () => "NexusRemote Signaling & Relay Server is running.");

app.Run();
