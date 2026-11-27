using System.Net;
using System.Net.NetworkInformation;

namespace MkwOnline.Core.Networking;

/// <summary>
/// Vrai ping vers l'IP de partie d'un joueur (ICMP, autorisé par la protection « seulement le jeu »).
/// Très léger : un paquet de 32 octets par joueur toutes les quelques secondes.
/// On garde les 3 dernières mesures et on affiche la médiane, pour éviter que le chiffre saute.
/// </summary>
public sealed class PingMeter
{
    private const int Keep = 3;
    private readonly Dictionary<string, Queue<int?>> _history = [];

    /// <summary>Mesure toutes les IP en même temps (1 s au plus) et renvoie le ping lissé de chacune.</summary>
    public async Task<IReadOnlyDictionary<string, int?>> MeasureAsync(IEnumerable<string> ips)
    {
        var targets = ips.Where(ip => Validation.TryParseUsableIPv4(ip, out _)).Distinct().ToList();
        var results = await Task.WhenAll(targets.Select(PingOnceAsync));
        var map = new Dictionary<string, int?>();
        for (var i = 0; i < targets.Count; i++) map[targets[i]] = Record(targets[i], results[i]);
        foreach (var gone in _history.Keys.Except(targets).ToList()) _history.Remove(gone);
        return map;
    }

    /// <summary>Ajoute une mesure et renvoie la médiane des dernières réponses (null si aucune).</summary>
    internal int? Record(string ip, int? ms)
    {
        if (!_history.TryGetValue(ip, out var queue)) _history[ip] = queue = new Queue<int?>();
        queue.Enqueue(ms);
        while (queue.Count > Keep) queue.Dequeue();
        var answered = queue.Where(v => v is not null).Select(v => v!.Value).Order().ToList();
        return answered.Count == 0 ? null : answered[answered.Count / 2];
    }

    private static async Task<int?> PingOnceAsync(string ip)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(IPAddress.Parse(ip), 1000);
            return reply.Status == IPStatus.Success ? (int)Math.Max(1, reply.RoundtripTime) : null;
        }
        catch (PingException)
        {
            return null;
        }
    }

    /// <summary>Barres de signal, comme dans les jeux : 4 excellent, 3 bon, 2 moyen, 1 mauvais, 0 inconnu.</summary>
    public static int Bars(int? ms) => ms switch
    {
        null => 0,
        <= 40 => 4,
        <= 70 => 3,
        <= 110 => 2,
        _ => 1,
    };
}
