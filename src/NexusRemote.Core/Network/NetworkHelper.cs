using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace NexusRemote.Core.Network;

public record MeshVpnInterfaceInfo(string Provider, string AdapterName, string IpAddress);

public static class NetworkHelper
{
    /// <summary>
    /// Returns true if the IPv4 address falls within Tailscale's CGNAT range (100.64.0.0/10: 100.64.0.0 - 100.127.255.255).
    /// </summary>
    public static bool IsTailscaleIp(IPAddress ip)
    {
        if (ip.AddressFamily != AddressFamily.InterNetwork) return false;
        byte[] b = ip.GetAddressBytes();
        return b[0] == 100 && b[1] >= 64 && b[1] <= 127;
    }

    /// <summary>
    /// Returns true if the IP string is within Tailscale's 100.64.0.0/10 range.
    /// </summary>
    public static bool IsTailscaleIp(string? ipString)
    {
        return !string.IsNullOrWhiteSpace(ipString) &&
               IPAddress.TryParse(ipString.Trim(), out var ip) &&
               IsTailscaleIp(ip);
    }

    /// <summary>
    /// Detects all active Mesh VPN IPv4 addresses (Tailscale and ZeroTier) on this machine.
    /// </summary>
    public static List<MeshVpnInterfaceInfo> GetMeshVpnInterfaces()
    {
        var results = new List<MeshVpnInterfaceInfo>();

        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            foreach (var ni in interfaces)
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                string combined = (ni.Name + " " + ni.Description).ToLowerInvariant();
                bool isTailscaleAdapter = combined.Contains("tailscale");
                bool isZeroTierAdapter = combined.Contains("zerotier");

                var ipProps = ni.GetIPProperties();
                foreach (var unicast in ipProps.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;

                    byte[] b = unicast.Address.GetAddressBytes();
                    if (b[0] == 169 && b[1] == 254) continue; // skip APIPA

                    if (isTailscaleAdapter || IsTailscaleIp(unicast.Address))
                    {
                        results.Add(new MeshVpnInterfaceInfo("Tailscale", ni.Name, unicast.Address.ToString()));
                    }
                    else if (isZeroTierAdapter)
                    {
                        results.Add(new MeshVpnInterfaceInfo("ZeroTier", ni.Name, unicast.Address.ToString()));
                    }
                }
            }
        }
        catch
        {
            // Ignore adapter enumeration errors
        }

        return results;
    }

    /// <summary>
    /// Gets the primary active Mesh VPN IP address (prioritizing Tailscale, then ZeroTier).
    /// </summary>
    public static MeshVpnInterfaceInfo? GetPrimaryMeshVpnInterface()
    {
        var all = GetMeshVpnInterfaces();
        return all.FirstOrDefault(x => x.Provider == "Tailscale") ?? all.FirstOrDefault();
    }

    /// <summary>
    /// Gets all active subnet broadcast addresses across all operational network interfaces.
    /// This includes physical adapters (Wi-Fi, Ethernet) and 255.255.255.255.
    /// </summary>
    public static List<IPAddress> GetSubnetBroadcastAddresses()
    {
        var broadcasts = new HashSet<IPAddress> { IPAddress.Broadcast };

        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            foreach (var ni in interfaces)
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                var ipProps = ni.GetIPProperties();
                foreach (var unicast in ipProps.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;

                    var ip = unicast.Address;
                    var mask = unicast.IPv4Mask;

                    if (mask == null || mask.Equals(IPAddress.Any) || mask.Equals(IPAddress.None))
                    {
                        mask = GetMaskFromPrefixLength(unicast.PrefixLength);
                    }

                    if (mask == null || mask.Equals(IPAddress.Any) || mask.Equals(IPAddress.None))
                        continue;

                    byte[] ipBytes = ip.GetAddressBytes();
                    byte[] maskBytes = mask.GetAddressBytes();
                    byte[] broadcastBytes = new byte[4];

                    for (int i = 0; i < 4; i++)
                    {
                        broadcastBytes[i] = (byte)(ipBytes[i] | (~maskBytes[i] & 0xFF));
                    }

                    broadcasts.Add(new IPAddress(broadcastBytes));
                }
            }
        }
        catch
        {
            // Fallback to general broadcast
        }

        return broadcasts.ToList();
    }

    /// <summary>
    /// Computes IPv4 subnet mask from CIDR prefix length (e.g. 24 -> 255.255.255.0).
    /// </summary>
    public static IPAddress GetMaskFromPrefixLength(int prefixLength)
    {
        if (prefixLength < 0 || prefixLength > 32) prefixLength = 24;
        uint mask = prefixLength == 0 ? 0 : 0xFFFFFFFF << (32 - prefixLength);
        byte[] bytes = new byte[4]
        {
            (byte)((mask >> 24) & 0xFF),
            (byte)((mask >> 16) & 0xFF),
            (byte)((mask >> 8) & 0xFF),
            (byte)(mask & 0xFF)
        };
        return new IPAddress(bytes);
    }

    /// <summary>
    /// Gets all active non-loopback IPv4 addresses on this machine,
    /// prioritizing physical adapters (Wi-Fi, Ethernet) over virtual adapters (VMware, VirtualBox, WSL, VPN).
    /// </summary>
    public static List<IPAddress> GetAllLocalIpAddresses()
    {
        var physicalIps = new List<IPAddress>();
        var virtualIps = new List<IPAddress>();

        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces();
            foreach (var ni in interfaces)
            {
                if (ni.OperationalStatus != OperationalStatus.Up)
                    continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    continue;

                bool isVirtual = IsVirtualInterface(ni);

                var ipProps = ni.GetIPProperties();
                foreach (var unicast in ipProps.UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                        continue;

                    byte[] b = unicast.Address.GetAddressBytes();
                    if (b[0] == 169 && b[1] == 254)
                        continue;

                    if (isVirtual || IsTailscaleIp(unicast.Address))
                    {
                        virtualIps.Add(unicast.Address);
                    }
                    else
                    {
                        physicalIps.Add(unicast.Address);
                    }
                }
            }
        }
        catch
        {
            // Ignore
        }

        var result = new List<IPAddress>();
        result.AddRange(physicalIps);
        result.AddRange(virtualIps);

        if (result.Count == 0)
        {
            result.Add(IPAddress.Loopback);
        }

        return result;
    }

    /// <summary>
    /// Gets the most likely primary LAN IP address (e.g. 192.168.x.x or 172.x.x.x on Wi-Fi/Ethernet).
    /// </summary>
    public static IPAddress GetPrimaryLanIpAddress()
    {
        var ips = GetAllLocalIpAddresses();
        return ips.FirstOrDefault() ?? IPAddress.Loopback;
    }

    private static bool IsVirtualInterface(NetworkInterface ni)
    {
        string name = (ni.Name + " " + ni.Description).ToLowerInvariant();
        return name.Contains("vmware") ||
               name.Contains("virtual") ||
               name.Contains("vbox") ||
               name.Contains("hyper-v") ||
               name.Contains("vethernet") ||
               name.Contains("wsl") ||
               name.Contains("docker") ||
               name.Contains("tap") ||
               name.Contains("vpn") ||
               name.Contains("tailscale") ||
               name.Contains("zerotier") ||
               name.Contains("wintun") ||
               name.Contains("wireguard") ||
               name.Contains("npcap");
    }
}
