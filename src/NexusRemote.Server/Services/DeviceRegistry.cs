using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using NexusRemote.Core.Models;

namespace NexusRemote.Server.Services;

public class RegisteredAgent
{
    public string DeviceId { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;
    public string Hostname { get; set; } = string.Empty;
    public string OperatingSystem { get; set; } = string.Empty;
    public string LocalIp { get; set; } = string.Empty;
    public string PublicIp { get; set; } = string.Empty;
    public int Port { get; set; } = 52100;
    public DateTime LastHeartbeat { get; set; } = DateTime.UtcNow;
    public int ScreenWidth { get; set; } = 1920;
    public int ScreenHeight { get; set; } = 1080;
}

public class DeviceRegistry
{
    private readonly ConcurrentDictionary<string, RegisteredAgent> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly TimeSpan _timeout = TimeSpan.FromSeconds(35);

    public void RegisterOrUpdate(RegisteredAgent agent)
    {
        agent.LastHeartbeat = DateTime.UtcNow;
        _devices[agent.DeviceId] = agent;
    }

    public RegisteredAgent? GetDevice(string deviceId)
    {
        if (_devices.TryGetValue(deviceId, out var agent))
        {
            if (DateTime.UtcNow - agent.LastHeartbeat <= _timeout)
            {
                return agent;
            }
        }
        return null;
    }

    public IEnumerable<RemoteDevice> GetOnlineDevices()
    {
        var now = DateTime.UtcNow;
        return _devices.Values
            .Where(a => now - a.LastHeartbeat <= _timeout)
            .Select(a => new RemoteDevice
            {
                Id = a.DeviceId,
                Name = a.DeviceName,
                Hostname = a.Hostname,
                OperatingSystem = a.OperatingSystem,
                IpAddress = string.IsNullOrEmpty(a.PublicIp) ? a.LocalIp : a.PublicIp,
                Port = a.Port,
                Status = DeviceStatus.Online,
                Mode = ConnectionMode.P2PInternet,
                LastSeen = a.LastHeartbeat,
                ScreenWidth = a.ScreenWidth,
                ScreenHeight = a.ScreenHeight
            });
    }
}
