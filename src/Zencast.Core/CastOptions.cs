using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Zencast.Core.Localization;

namespace Zencast.Core;

/// <summary>
/// Configuration options for the Zencast DLNA receiver.
/// </summary>
public sealed class CastOptions
{
    public string FriendlyName { get; set; } = "Zencast TV";
    public string Manufacturer { get; set; } = "Zencast";
    public string ModelName { get; set; } = "Zencast Renderer";
    public int HttpPort { get; set; } = 8088;
    public string Udn { get; set; } = $"uuid:{Guid.NewGuid():D}";
    public string? AdvertiseIp { get; set; }
    public bool ShowNetworkSpeed { get; set; } = true;
    public bool HumorousBuffering { get; set; } = true;
    public string Language { get; set; } = LanguageHelper.AutoCode;

    /// <summary>
    /// Resolves the IPv4 address advertised over SSDP and UPnP description XML.
    /// </summary>
    public string ResolveAdvertiseIp()
    {
        if (!string.IsNullOrWhiteSpace(AdvertiseIp))
        {
            return AdvertiseIp!.Trim();
        }

        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(nic => nic.OperationalStatus == OperationalStatus.Up
                              && nic.NetworkInterfaceType != NetworkInterfaceType.Loopback
                              && nic.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .OrderByDescending(nic => nic.GetIPProperties().GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
                .ThenBy(nic => nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1);

            foreach (var nic in interfaces)
            {
                foreach (var ua in nic.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ua.Address))
                    {
                        var bytes = ua.Address.GetAddressBytes();
                        // Skip APIPA 169.254.x.x if possible
                        if (bytes[0] == 169 && bytes[1] == 254)
                        {
                            continue;
                        }

                        return ua.Address.ToString();
                    }
                }
            }
        }
        catch
        {
            // Fallback below
        }

        return "127.0.0.1";
    }
}
