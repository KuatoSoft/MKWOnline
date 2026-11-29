using System.Windows.Media;
using MkwOnline.Core.Hosting;
using MkwOnline.Core.ZeroTier;

namespace MkwOnline.App.ViewModels;

/// <summary>
/// Tons d'état utilisés par les styles ToneText et Pill (Tag = "Ok", "Warn", "Bad", "Accent").
/// Les couleurs elles-mêmes sont dans le thème, pour suivre le mode clair ou sombre.
/// </summary>
public static class Tone
{
    public const string Ok = "Ok";
    public const string Warn = "Warn";
    public const string Bad = "Bad";
    public const string Accent = "Accent";
    public const string Neutral = "";

    /// <summary>Latence : vert jusqu'à 40 ms, orange jusqu'à 80 ms, rouge au-delà (comme la maquette).</summary>
    public static string ForLatency(int? ms) => ms switch
    {
        null => Neutral,
        <= 40 => Ok,
        <= 80 => Warn,
        _ => Bad,
    };
}

/// <summary>Avatars ronds avec initiale, aux couleurs de la maquette.</summary>
public static class Avatars
{
    private static readonly Brush[] Palette =
    [
        Frozen(0x3B, 0x6C, 0xF6), Frozen(0x14, 0xA3, 0x7F), Frozen(0xE0, 0x66, 0x3A),
        Frozen(0x8B, 0x5C, 0xF6), Frozen(0xD9, 0x47, 0x7A), Frozen(0xC9, 0x94, 0x00),
    ];

    /// <summary>Toujours la même couleur pour un même identifiant.</summary>
    public static Brush For(string key)
    {
        var hash = 0;
        foreach (var c in key) hash = unchecked(hash * 31 + c);
        return Palette[(int)((uint)hash % Palette.Length)];
    }

    public static string Initial(string name)
    {
        var first = name.FirstOrDefault(char.IsLetterOrDigit);
        return first == default ? "?" : char.ToUpperInvariant(first).ToString();
    }

    private static Brush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Une partie rejointe sur ce PC (écran Rejoindre). <paramref name="isOpen"/> : la partie est-elle ouverte par son hôte
/// (liste du relais) ? Null si on ne le sait pas (pas de connexion Discord).
/// </summary>
public sealed class JoinedRow(ZtNetwork net, bool? isOpen = null)
{
    public string Id => net.Id;
    public string Name => net.Name.Length > 0 ? net.Name : "(sans nom)";
    public string? Ip => net.IPv4;
    public bool IsReady => net.IsReady;
    public string Initial => Avatars.Initial(Name);
    public Brush AvatarBrush => Avatars.For(net.Id);

    public string StatusText => net.Status switch
    {
        "OK" when net.IPv4 is not null => $"Prêt · {net.IPv4}",
        "OK" => "Adresse en cours…",
        // Partie en pause (hôte absent) : sa demande attend, l'hôte la verra en cliquant « Reprendre ».
        "ACCESS_DENIED" when isOpen == false => "En pause : l'hôte est absent",
        "ACCESS_DENIED" => "En attente de l'hôte",
        "REQUESTING_CONFIGURATION" => "Connexion…",
        "NOT_FOUND" => "Partie introuvable",
        "PORT_ERROR" => "Pare-feu : port bloqué",
        "CLIENT_TOO_OLD" => "ZeroTier trop ancien",
        _ => net.Status,
    };

    public string StatusTone => net.Status switch
    {
        "OK" when net.IPv4 is not null => Tone.Ok,
        "ACCESS_DENIED" or "REQUESTING_CONFIGURATION" or "OK" => Tone.Warn,
        _ => Tone.Bad,
    };
}

/// <summary>Un joueur de la partie hébergée (écran Ma partie).</summary>
public sealed class MemberVm(MemberRow row, ZtPeer? peer, int? pingMs = null)
{
    /// <summary>Barres de signal (0 à 4) d'après le vrai ping mesuré par l'outil.</summary>
    public int Bars => MkwOnline.Core.Networking.PingMeter.Bars(pingMs);
    public bool ShowBars => row.State == MemberState.Accepted;
    public string BarsTip => pingMs is { } ms
        ? $"{ms} ms · {PathText}"
        : "Ping inconnu : le PC du joueur ne répond pas encore au ping.";

    public string NodeId => row.Member.NodeId;
    /// <summary>Nom enregistré sur ZeroTier, vide s'il n'y en a pas (pour pré-remplir « Renommer »).</summary>
    public string RawName => row.Member.Name;
    public string Name => row.State == MemberState.Host ? $"{row.Member.DisplayName} (vous)" : row.Member.DisplayName;
    public string Initial => Avatars.Initial(row.Member.DisplayName);
    public Brush AvatarBrush => Avatars.For(row.Member.NodeId);
    public string Details => row.Member.IPv4 is { } ip ? $"{row.Member.NodeId} · {ip}" : row.Member.NodeId;

    public string StateText => row.State switch
    {
        MemberState.Host => "Hôte",
        MemberState.Accepted => "Accepté",
        MemberState.Pending => "Veut rejoindre",
        _ => "Banni",
    };

    public string StateTone => row.State switch
    {
        MemberState.Host => Tone.Neutral,
        MemberState.Accepted => Tone.Ok,
        MemberState.Pending => Tone.Accent,
        _ => Tone.Bad,
    };

    private bool ShowsNetwork => row.State is MemberState.Accepted && peer is not null;
    public bool ShowPath => ShowsNetwork;
    public bool IsRelay => ShowsNetwork && !peer!.HasDirectPath;
    public string PathText => IsRelay ? "Relais" : "Direct";

    /// <summary>Joueur accepté : Renommer, Retirer, Bannir sur sa ligne. L'hôte se renomme dans Réglages (son pseudo), pas ici.</summary>
    public bool ShowRename => row.State == MemberState.Accepted;
    public bool ShowRemove => row.State == MemberState.Accepted;
    public bool ShowBan => row.State == MemberState.Accepted;
    /// <summary>Demande en attente : Accepter, Refuser, Renommer, Bannir sur une 2e ligne, sous le pseudo.</summary>
    public bool ShowPendingActions => row.State == MemberState.Pending;
    public bool ShowUnban => row.State == MemberState.Banned;
    public bool ShowStatePill => row.State != MemberState.Accepted;
}

/// <summary>Un joueur de la partie rejointe (écran Rejoindre), d'après le salon partagé du relais.</summary>
public sealed class LobbyPlayerVm(MkwOnline.Core.Relay.LobbyPlayer p, string? myNodeId, string? myIp)
{
    private bool IsHost => p.State == "host";
    private bool IsMe => !IsHost && p.NodeId == myNodeId;

    public string Name => p.Name;
    /// <summary>Couronne dorée devant le nom de l'hôte.</summary>
    public bool ShowCrown => IsHost;
    public string Initial => Avatars.Initial(p.Name);
    public Brush AvatarBrush => Avatars.For(p.NodeId);
    public string Details => IsHost ? "Hôte" : IsMe ? (myIp is { } ip ? $"Toi · {ip}" : "Toi") : "Joueur";
    /// <summary>Barres mesurées par l'hôte (sa connexion vers chaque joueur).</summary>
    public int Bars => p.Bars;
    public string BarsTip => IsHost ? "L'hôte" : "Connexion de ce joueur vers l'hôte";
    public bool ShowPill => IsHost || IsMe;
    public string PillText => IsHost ? "Hôte" : "Toi";
    public string PillTone => IsHost ? Tone.Neutral : Tone.Accent;
}

public sealed record AdapterChoice(string Id, string Display);
