using System.Net;
using NexusRemote.Core.Network;
using Xunit;

namespace NexusRemote.Tests;

public class NetworkHelperTests
{
    [Theory]
    [InlineData(24, "255.255.255.0")]
    [InlineData(19, "255.255.224.0")]
    [InlineData(16, "255.255.0.0")]
    [InlineData(8, "255.0.0.0")]
    [InlineData(32, "255.255.255.255")]
    [InlineData(0, "0.0.0.0")]
    public void GetMaskFromPrefixLength_ShouldReturnCorrectSubnetMask(int prefix, string expectedMask)
    {
        var mask = NetworkHelper.GetMaskFromPrefixLength(prefix);
        Assert.Equal(expectedMask, mask.ToString());
    }

    [Fact]
    public void GetAllLocalIpAddresses_ShouldReturnNonEmptyList()
    {
        var ips = NetworkHelper.GetAllLocalIpAddresses();
        Assert.NotEmpty(ips);
        foreach (var ip in ips)
        {
            Assert.Equal(System.Net.Sockets.AddressFamily.InterNetwork, ip.AddressFamily);
        }
    }

    [Fact]
    public void GetPrimaryLanIpAddress_ShouldReturnValidIp()
    {
        var ip = NetworkHelper.GetPrimaryLanIpAddress();
        Assert.NotNull(ip);
        Assert.Equal(System.Net.Sockets.AddressFamily.InterNetwork, ip.AddressFamily);
    }

    [Fact]
    public void GetSubnetBroadcastAddresses_ShouldIncludeGeneralBroadcast()
    {
        var broadcasts = NetworkHelper.GetSubnetBroadcastAddresses();
        Assert.NotEmpty(broadcasts);
        Assert.Contains(IPAddress.Broadcast, broadcasts);
    }
}
