using System.ComponentModel;
using System.Diagnostics;

namespace MkwOnline.Core.Networking;

/// <summary>
/// Règles du pare-feu Windows pour jouer entre joueurs, et rien d'autre :
/// <list type="bullet">
/// <item>le jeu : UDP 49152 et 35000 (les ports du mode LAN de Mario Kart World) ;</item>
/// <item>le ping (ICMP « echo »), pour les barres de signal.</item>
/// </list>
/// Seulement depuis les IP des parties (172.30.x.x), sur tous les profils : Windows classe chaque partie
/// ZeroTier en réseau « Public », où tout ce qui arrive vers le jeu est bloqué. Sans la règle du jeu,
/// l'hôte ne reçoit rien des autres joueurs, même si le ping passe.
/// Ajoutées avec l'accord du joueur (une seule demande « Oui » de Windows), retirables dans Réglages.
/// </summary>
public static class PingFirewall
{
    public const string RuleName = "MKW Online - ping entre joueurs";
    public const string GameRuleName = "MKW Online - jeu entre joueurs";
    public const string PartyRange = "172.30.0.0/16";
    public const string GamePorts = "49152,35000";

    /// <summary>Les deux règles sont en place.</summary>
    public static bool IsAllowed() => RuleExists(RuleName) && RuleExists(GameRuleName);

    /// <summary>Commandes netsh lancées (avec « Oui » de Windows) : on retire d'abord les anciennes, puis on ajoute les deux règles.</summary>
    public static string AllowCommands() =>
        $"netsh advfirewall firewall delete rule name=\"{RuleName}\" >nul 2>&1 & " +
        $"netsh advfirewall firewall delete rule name=\"{GameRuleName}\" >nul 2>&1 & " +
        $"netsh advfirewall firewall add rule name=\"{GameRuleName}\" dir=in action=allow protocol=udp localport={GamePorts} " +
        $"remoteip={PartyRange} profile=any description=\"Laisse les joueurs de MKW Online se rejoindre dans Mario Kart World (UDP 49152 et 35000). Rien d'autre.\" && " +
        $"netsh advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow protocol=icmpv4:8,any " +
        $"remoteip={PartyRange} profile=any description=\"Laisse les joueurs de MKW Online mesurer leur ping. Rien d'autre.\"";

    public static string RemoveCommands() =>
        $"netsh advfirewall firewall delete rule name=\"{RuleName}\" >nul 2>&1 & " +
        $"netsh advfirewall firewall delete rule name=\"{GameRuleName}\" >nul 2>&1 & exit /b 0";

    public static Task AllowAsync() => RunElevatedAsync(AllowCommands());

    public static Task RemoveAsync() => RunElevatedAsync(RemoveCommands());

    private static bool RuleExists(string name)
    {
        try
        {
            var start = new ProcessStartInfo("netsh", $"advfirewall firewall show rule name=\"{name}\"")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            };
            using var p = Process.Start(start)!;
            var output = p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return p.ExitCode == 0 && output.Contains(name, StringComparison.Ordinal);
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    private static async Task RunElevatedAsync(string commands)
    {
        Process? p;
        try
        {
            p = Process.Start(new ProcessStartInfo("cmd.exe", $"/c {commands}") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch (Win32Exception e) when (e.NativeErrorCode == 1223)
        {
            throw new InvalidOperationException("Annulé : il faut répondre « Oui » à Windows.");
        }
        if (p is null) throw new InvalidOperationException("Impossible de modifier le pare-feu Windows.");
        using (p)
        {
            await p.WaitForExitAsync();
            if (p.ExitCode != 0) throw new InvalidOperationException($"Le pare-feu Windows a refusé la modification (code {p.ExitCode}).");
        }
    }
}
