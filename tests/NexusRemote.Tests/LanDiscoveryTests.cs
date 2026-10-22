using System;
using System.Threading.Tasks;
using NexusRemote.Core.Models;
using NexusRemote.Core.Network;
using Xunit;

namespace NexusRemote.Tests;

public class LanDiscoveryTests
{
    [Fact]
    public async Task LanDiscovery_ShouldDiscoverAgentOnLocalhost()
    {
        var testDevice = new RemoteDevice
        {
            Id = "NXR-TEST-123",
            Name = "Unit Test Agent",
            Port = 52100
        };

        using var responder = new LanDiscoveryService();
        responder.StartAgentResponder(testDevice);

        using var client = new LanDiscoveryService();
        client.StartClientListener();

        // Allow socket binds
        await Task.Delay(100);

        var discovered = await client.DiscoverDeviceByIdAsync("NXR-TEST-123", TimeSpan.FromSeconds(2));

        Assert.NotNull(discovered);
        Assert.Equal("NXR-TEST-123", discovered.Id);
        Assert.Equal(52100, discovered.Port);
        Assert.False(string.IsNullOrEmpty(discovered.IpAddress));
    }
}
