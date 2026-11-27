using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using MkwOnline.Core.Storage;

namespace MkwOnline.Core.Networking;

public sealed record NetworkAdapter(string Id, string Name, string Description, string IPv4, bool IsZeroTier)
{
    public string Display => $"{Name}  ·  {IPv4}";
}

/// <summary>Cartes réseau de ce PC, pour choisir celle que le jeu utilise (la demande de la v1).</summary>
public static class NetworkAdapters
{
    /// <summary>Cartes actives qui ont une IPv4 utilisable.</summary>
    public static IReadOnlyList<NetworkAdapter> List()
    {
        var list = new List<NetworkAdapter>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            var ip = nic.GetIPProperties().UnicastAddresses
                .Select(a => a.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && Validation.TryParseUsableIPv4(a.ToString(), out _));
            if (ip is null) continue;
            var isZeroTier = nic.Description.Contains("ZeroTier", StringComparison.OrdinalIgnoreCase)
                          || nic.Name.Contains("ZeroTier", StringComparison.OrdinalIgnoreCase);
            list.Add(new NetworkAdapter(nic.Id, nic.Name, nic.Description, ip.ToString(), isZeroTier));
        }
        return list;
    }

    /// <summary>
    /// IP à donner au jeu : en mode automatique, celle de la partie ZeroTier ;
    /// sinon celle de la carte choisie. Null si elle n'est pas disponible.
    /// </summary>
    public static IPAddress? ResolveLanIp(string adapterId, string? zeroTierIp, IReadOnlyList<NetworkAdapter> adapters)
    {
        var text = adapterId == AppSettings.AutoAdapter
            ? zeroTierIp
            : adapters.FirstOrDefault(a => a.Id == adapterId)?.IPv4;
        return Validation.TryParseUsableIPv4(text, out var ip) ? ip : null;
    }
}
