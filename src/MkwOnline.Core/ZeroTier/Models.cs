namespace MkwOnline.Core.ZeroTier;

/// <summary>Erreur ZeroTier, avec un message prêt à afficher à l'utilisateur.</summary>
public sealed class ZeroTierException(string message, Exception? inner = null) : Exception(message, inner);

// ----- Service ZeroTier de ce PC (API locale) -----

public sealed record ZtStatus(string NodeId, bool Online, string Version);

public sealed record ZtNetwork(string Id, string Name, string Status, string? IPv4, IReadOnlyList<string> Addresses)
{
    /// <summary>Accepté par l'hôte et adresse reçue : le jeu peut être lancé.</summary>
    public bool IsReady => Status == "OK" && IPv4 is not null;
}

public sealed record ZtPeer(string NodeId, int? LatencyMs, bool HasDirectPath, string Role);

// ----- ZeroTier Central (compte de l'hôte) -----

/// <param name="GameOnly">Règles de flux « seulement le jeu » actives (voir ZeroTierCentral.GameOnlyRules).</param>
public sealed record CentralNetwork(string Id, string Name, string Description, IReadOnlyList<string> Routes, bool GameOnly = false)
{
    public string Display => $"{(Name.Length > 0 ? Name : "(sans nom)")}  [{Id}]";
}

public sealed record CentralMember(string NodeId, string Name, bool Authorized, string? IPv4, long LastSeenMs)
{
    public string DisplayName => Name.Length > 0 ? Name : $"Joueur-{NodeId[^4..]}";
}
