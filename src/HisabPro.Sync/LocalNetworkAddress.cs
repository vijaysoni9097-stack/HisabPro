using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace HisabPro.Sync;

public static class LocalNetworkAddress
{
    public static bool IsPrivateAddress(string value) => IPAddress.TryParse(value, out var address) && IsPrivateAddress(address);
    public static bool IsPrivateAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var bytes = address.GetAddressBytes();
        return bytes[0] == 10 || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
            (bytes[0] == 192 && bytes[1] == 168) || (bytes[0] == 169 && bytes[1] == 254);
    }

    public static IPAddress FindDesktopAddress()
    {
        var choices = NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => network.OperationalStatus == OperationalStatus.Up &&
                network.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) &&
                !network.Name.StartsWith("utun", StringComparison.OrdinalIgnoreCase))
            .SelectMany(network => network.GetIPProperties().UnicastAddresses
                .Where(entry => entry.Address.AddressFamily == AddressFamily.InterNetwork &&
                    !IPAddress.IsLoopback(entry.Address) && IsPrivateAddress(entry.Address))
                .Select(entry => new { entry.Address, HasGateway = network.GetIPProperties().GatewayAddresses.Any(gateway =>
                    gateway.Address.AddressFamily == AddressFamily.InterNetwork && !gateway.Address.Equals(IPAddress.Any)) }))
            .OrderByDescending(choice => choice.HasGateway).ToArray();
        return choices.FirstOrDefault()?.Address ?? throw new InvalidOperationException(
            "Connect this desktop to Wi-Fi or a local Ethernet network, then start local pairing again.");
    }
}
