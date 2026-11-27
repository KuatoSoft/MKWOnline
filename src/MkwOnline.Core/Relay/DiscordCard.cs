using System.Net;

namespace MkwOnline.Core.Relay;

public enum CardState
{
    /// <summary>Premier envoi en cours (ou pas encore fait).</summary>
    Sending,
    /// <summary>La carte est dans #parties et à jour.</summary>
    Published,
    /// <summary>Anti-spam du relais : la carte part toute seule à la fin du compte à rebours.</summary>
    Waiting,
    /// <summary>Le relais ou Discord a refusé : nouvel essai automatique, ou « Réessayer ».</summary>
    Failed,
}

/// <summary>
/// État de la carte de la partie dans #parties, pour le bloc « Carte Discord » de « Ma partie ».
/// Décide aussi quand renvoyer : à chaque changement, sinon une fois par minute pour dire au relais
/// que la partie est toujours là ; après un refus, à l'heure prévue (anti-spam) ou une minute plus tard.
/// </summary>
public sealed class DiscordCard
{
    public static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan RetryAfterError = TimeSpan.FromSeconds(60);
    /// <summary>Le relais accepte une nouvelle carte toutes les 2 minutes par personne (ANNOUNCE_GAP_MS du relais).</summary>
    public static readonly TimeSpan AnnounceGap = TimeSpan.FromMinutes(2);

    private string? _key;
    private DateTime _sentAt;

    public string? NetworkId { get; private set; }
    public CardState State { get; private set; } = CardState.Sending;
    /// <summary>Dernière réponse positive du relais.</summary>
    public DateTime? UpdatedAt { get; private set; }
    /// <summary>Prochain essai automatique (attente anti-spam ou après un refus).</summary>
    public DateTime? NextTryAt { get; private set; }
    public string? Problem { get; private set; }

    /// <summary>Un envoi est en cours : aucun autre ne part avant sa réponse (sinon le relais publiait deux cartes).</summary>
    public bool Sending { get; private set; }

    /// <summary>
    /// <paramref name="key"/> résume ce que montre la carte : un changement la renvoie tout de suite.
    /// Quand la réponse est oui, l'envoi est réservé : appeler <see cref="EndSend"/> une fois la réponse reçue.
    /// </summary>
    public bool ShouldSend(string networkId, string key, DateTime now, bool userAction)
    {
        if (Sending) return false;
        var send = Decide(networkId, key, now, userAction);
        Sending = send;
        return send;
    }

    /// <summary>Fin de l'envoi réservé par <see cref="ShouldSend"/> (réussi, refusé ou en erreur).</summary>
    public void EndSend() => Sending = false;

    private bool Decide(string networkId, string key, DateTime now, bool userAction)
    {
        if (networkId != NetworkId)
        {
            Reset(networkId);
            return true;
        }
        if (userAction) return true;
        if (State is CardState.Waiting or CardState.Failed) return NextTryAt is { } next && now >= next;
        return key != _key || now - _sentAt >= KeepAlive;
    }

    public void Succeeded(string networkId, string key, DateTime now)
    {
        Remember(networkId, key, now);
        State = CardState.Published;
        UpdatedAt = now;
        NextTryAt = null;
        Problem = null;
    }

    public void Failed(string networkId, string key, RelayException error, DateTime now)
    {
        Remember(networkId, key, now);
        Problem = error.Message;
        if (error.Status == HttpStatusCode.TooManyRequests)
        {
            State = CardState.Waiting;
            NextTryAt = now + (error.RetryAfter ?? RetryAfterError);
        }
        else
        {
            State = CardState.Failed;
            NextTryAt = now + RetryAfterError;
        }
    }

    /// <summary>Partie terminée, supprimée, ou une autre partie choisie : on repart de zéro.</summary>
    public void Reset(string? networkId = null)
    {
        NetworkId = networkId;
        State = CardState.Sending;
        UpdatedAt = null;
        NextTryAt = null;
        Problem = null;
        _key = null;
    }

    public TimeSpan Remaining(DateTime now) => NextTryAt is { } next && next > now ? next - now : TimeSpan.Zero;

    /// <summary>Avancée de l'attente anti-spam, de 0 à 1 (la barre qui se remplit).</summary>
    public double WaitProgress(DateTime now)
        => State == CardState.Waiting ? Math.Clamp(1 - Remaining(now) / AnnounceGap, 0, 1) : 0;

    /// <summary>Compte à rebours « 2:59 ».</summary>
    public static string Countdown(TimeSpan left)
    {
        var seconds = (int)Math.Ceiling(Math.Max(0, left.TotalSeconds));
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    /// <summary>« il y a 20 s », « il y a 3 min ».</summary>
    public static string Ago(TimeSpan elapsed)
    {
        var seconds = (int)Math.Max(0, elapsed.TotalSeconds);
        return seconds < 60 ? $"il y a {Math.Max(1, seconds)} s" : $"il y a {seconds / 60} min";
    }

    private void Remember(string networkId, string key, DateTime now)
    {
        NetworkId = networkId;
        _key = key;
        _sentAt = now;
    }
}
