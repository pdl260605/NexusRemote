using System;
using System.Linq;
using NexusRemote.Server.Services;
using Xunit;

namespace NexusRemote.Tests;

public class DeviceRegistryTests
{
    [Fact]
    public void RegisterAndQuery_ReturnsOnlineDevice()
    {
        var registry = new DeviceRegistry();
        var agent = new RegisteredAgent
        {
            DeviceId = "111-222-333",
            DeviceName = "Test Worker",
            Hostname = "node-1",
            OperatingSystem = "Linux",
            LocalIp = "192.168.1.10",
            PublicIp = "203.0.113.1",
            Port = 52100
        };

        registry.RegisterOrUpdate(agent);

        var retrieved = registry.GetDevice("111-222-333");
        Assert.NotNull(retrieved);
        Assert.Equal("node-1", retrieved.Hostname);

        var onlineList = registry.GetOnlineDevices().ToList();
        Assert.Single(onlineList);
        Assert.Equal("111-222-333", onlineList[0].Id);
        Assert.Equal("203.0.113.1", onlineList[0].IpAddress);
    }
}
