using System.Diagnostics;
using System.Net;
using MkwOnline.Core.Storage;

namespace MkwOnline.Core.Game;

/// <summary>Lancement du jeu avec la bonne IP de jeu en réseau local.</summary>
public static class GameLauncher
{
    /// <summary>Copie faite une seule fois, avant la première modification de game\mkw.ini.</summary>
    public const string BackupSuffix = ".mkwonline.bak";

    /// <summary>
    /// Le réglage réseau du joueur dans le jeu (menu du jeu : Automatique, Ethernet, ZeroTier…), noté avant la partie
    /// pour être remis tel quel après. Null = la ligne n'existait pas (elle sera retirée, pas laissée).
    /// </summary>
    public sealed record LanBackup(string IniPath, string? Lan, string? LanIp);

    public static LanBackup ReadLanSettings(GameInstall game)
    {
        var text = File.Exists(game.SettingsIni) ? File.ReadAllText(game.SettingsIni) : "";
        return new LanBackup(game.SettingsIni, IniFile.GetValue(text, "language", "lan"), IniFile.GetValue(text, "hacks", "lan_ip"));
    }

    /// <summary>
    /// Après la partie : remet exactement le réglage du joueur (y compris son IP Ethernet ou son choix « Automatique »).
    /// Rien n'est fait si le jeu a changé de dossier entre-temps.
    /// </summary>
    public static void RestoreLanSettings(GameInstall game, LanBackup before)
    {
        if (!string.Equals(game.SettingsIni, before.IniPath, StringComparison.OrdinalIgnoreCase) || !File.Exists(game.SettingsIni)) return;
        var text = File.ReadAllText(game.SettingsIni);
        var updated = before.Lan is { } lan ? IniFile.SetValue(text, "language", "lan", lan) : IniFile.RemoveKey(text, "language", "lan");
        updated = before.LanIp is { } ip ? IniFile.SetValue(updated, "hacks", "lan_ip", ip) : IniFile.RemoveKey(updated, "hacks", "lan_ip");
        if (updated != text) AtomicFile.WriteAllText(game.SettingsIni, updated);
    }

    /// <summary>
    /// Écrit le mode LAN dans game\mkw.ini, aux mêmes endroits que le menu du jeu :
    /// [language] lan, et [hacks] lan_ip. Avec <paramref name="lanIp"/> null, le LAN est coupé.
    /// </summary>
    public static void WriteLanSettings(GameInstall game, IPAddress? lanIp)
    {
        if (lanIp is not null && !Validation.TryParseUsableIPv4(lanIp.ToString(), out _))
            throw new ArgumentException("IP de jeu invalide.", nameof(lanIp));

        var ini = game.SettingsIni;
        var text = File.Exists(ini) ? File.ReadAllText(ini) : "";
        var backup = ini + BackupSuffix;
        if (File.Exists(ini) && !File.Exists(backup)) File.Copy(ini, backup);

        var updated = IniFile.SetValue(text, "language", "lan", lanIp is null ? "0" : "1");
        if (lanIp is not null) updated = IniFile.SetValue(updated, "hacks", "lan_ip", lanIp.ToString());
        if (updated != text) AtomicFile.WriteAllText(ini, updated);
    }

    /// <summary>
    /// Démarre mkw.exe directement en jeu (--play), avec le mod choisi, et donne l'IP de jeu
    /// de deux façons : la variable MKW_LAN_IP et game\mkw.ini (au cas où le jeu ignore la variable).
    /// </summary>
    public static Process Start(GameInstall game, string? mod, IPAddress lanIp)
        => Start(game, string.IsNullOrWhiteSpace(mod) ? [] : [mod], lanIp);

    /// <summary>Comme ci-dessus, avec plusieurs mods (le jeu accepte « --mod NOM » plusieurs fois). Seuls les mods installés sont passés.</summary>
    public static Process Start(GameInstall game, IEnumerable<string> mods, IPAddress lanIp)
    {
        if (GameInstall.IsRunning()) throw new InvalidOperationException("Le jeu est déjà lancé.");
        WriteLanSettings(game, lanIp);

        var start = new ProcessStartInfo(game.ExePath)
        {
            WorkingDirectory = game.InstallDir,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("--play");
        foreach (var mod in ModArguments(mods, game.ListMods()))
        {
            start.ArgumentList.Add("--mod");
            start.ArgumentList.Add(mod);
        }
        start.Environment["MKW_LAN"] = "1";
        start.Environment["MKW_LAN_IP"] = lanIp.ToString();
        return Process.Start(start) ?? throw new InvalidOperationException("Le jeu n'a pas pu démarrer.");
    }

    /// <summary>
    /// Mods à charger au lancement : ceux de la partie (demandés à tous les joueurs) PLUS ceux que le joueur a activés
    /// lui-même dans son jeu (mkw.ini). Un mod perso (graphismes allégés…) décoché dans la partie reste donc chargé chez lui :
    /// décocher veut dire « pas demandé aux autres », jamais « désactivé dans mon jeu ». Les réglages du jeu ne sont pas touchés.
    /// </summary>
    public static IReadOnlyList<string> ModsToLoad(IEnumerable<string> partyMods, IEnumerable<string> personalMods)
        => partyMods.Concat(personalMods).Where(m => !string.IsNullOrWhiteSpace(m))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Les mods à passer au jeu : ceux demandés qui sont installés, avec le nom exact du dossier.</summary>
    public static IReadOnlyList<string> ModArguments(IEnumerable<string> wanted, IReadOnlyList<string> installed)
        => Hosting.PartyMods.Clean(wanted)
            .Select(w => installed.FirstOrDefault(i => string.Equals(i, w, StringComparison.OrdinalIgnoreCase)))
            .Where(m => m is not null).Select(m => m!).ToList();
}
