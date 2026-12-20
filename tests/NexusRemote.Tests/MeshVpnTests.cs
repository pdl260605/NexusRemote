using System.Threading.Tasks;
using NexusRemote.Core.Network;
using Xunit;

namespace NexusRemote.Tests;

public class MeshVpnTests
{
    [Theory]
    [InlineData("100.64.0.1", true)]
    [InlineData("100.100.55.12", true)]
    [InlineData("100.127.255.254", true)]
    [InlineData("100.63.255.255", false)]
    [InlineData("100.128.0.1", false)]
    [InlineData("192.168.1.50", false)]
    [InlineData("172.18.36.77", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("not-an-ip", false)]
    public void NetworkHelper_IsTailscaleIp_ValidatesRfc6598CgnatRange(string ip, bool expected)
    {
        Assert.Equal(expected, NetworkHelper.IsTailscaleIp(ip));
    }

    [Fact]
    public void MeshVpnService_ParseTailscaleStatusJson_ExtractsSelfIpAndPeers()
    {
        const string sampleJson = """
        {
          "BackendState": "Running",
          "TailscaleIPs": ["100.88.10.5", "fd7a:115c:a1e0::1"],
          "CurrentTailnet": { "Name": "user@gmail.com" },
          "Peer": {
            "nodekey:1": {
              "HostName": "office-pc",
              "DNSName": "office-pc.tail1234.ts.net.",
              "OS": "windows",
              "TailscaleIPs": ["100.88.10.20", "fd7a:115c:a1e0::2"],
              "Online": true
            },
            "nodekey:2": {
              "HostName": "ubuntu-server",
              "DNSName": "ubuntu-server.tail1234.ts.net.",
              "OS": "linux",
              "TailscaleIPs": ["100.88.10.30"],
              "Online": false
            }
          }
        }
        """;

        var status = new MeshVpnStatus();
        MeshVpnService.ParseTailscaleStatusJson(sampleJson, status);

        Assert.True(status.IsTailscaleConnected);
        Assert.True(status.IsAnyConnected);
        Assert.Equal("Tailscale", status.PrimaryProvider);
        Assert.Equal("100.88.10.5", status.TailscaleIp);
        Assert.Equal("100.88.10.5", status.PrimaryMeshIp);
        Assert.Equal("user@gmail.com", status.TailscaleAccount);
        Assert.Equal(2, status.Peers.Count);

        // Online peers sorted first
        Assert.Equal("office-pc", status.Peers[0].HostName);
        Assert.Equal("100.88.10.20", status.Peers[0].IpAddress);
        Assert.True(status.Peers[0].IsOnline);

        Assert.Equal("ubuntu-server", status.Peers[1].HostName);
        Assert.Equal("100.88.10.30", status.Peers[1].IpAddress);
        Assert.False(status.Peers[1].IsOnline);
    }

    [Fact]
    public async Task MeshVpnService_JoinZeroTierNetwork_RejectsInvalidNetworkId()
    {
        var svc = new MeshVpnService();
        var (ok, msg) = await svc.JoinZeroTierNetworkAsync("invalid-id");

        Assert.False(ok);
        Assert.Contains("16-character", msg);
    }
}
