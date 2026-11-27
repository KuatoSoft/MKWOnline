using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MkwOnline.Core.ZeroTier;

/// <summary>
/// API ZeroTier Central (compte de l'hôte). Le token n'est envoyé qu'en HTTPS,
/// et seulement à l'adresse officielle par défaut.
/// </summary>
public sealed class ZeroTierCentral : IDisposable
{
    public const string OfficialBaseUrl = "https://api.zerotier.com/api/v1/";
    public const string SubnetPrefix = "172.30";

    private readonly HttpClient _http;

    public ZeroTierCentral(string token, HttpMessageHandler? handler = null, string baseUrl = OfficialBaseUrl)
    {
        if (string.IsNullOrWhiteSpace(token)) throw new ArgumentException("Token ZeroTier vide.", nameof(token));
        var uri = new Uri(baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/");
        if (uri.Scheme != Uri.UriSchemeHttps) throw new ArgumentException("L'adresse de l'API doit être en https.", nameof(baseUrl));
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.BaseAddress = uri;
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("token", token.Trim());
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("MKWOnline/0.1");
    }

    /// <summary>Où créer un token sur le site ZeroTier (repris dans les messages d'erreur).</summary>
    public const string WhereToCreateKey = "Sur my.zerotier.com : Account → API Access Tokens → New Token.";

    /// <summary>
    /// Repère les erreurs courantes avant d'appeler ZeroTier : un Network ID ou un Node ID
    /// collé à la place du token, ou un token avec des espaces. Renvoie un message clair, ou null.
    /// </summary>
    public static string? CheckKeyShape(string? token)
    {
        var t = token?.Trim() ?? "";
        if (t.Length == 0) return "Collez d'abord votre token ZeroTier.";
        if (Validation.NormalizeNetworkId(t) is not null)
            return $"Ça, c'est un Network ID (l'adresse d'un réseau, à donner aux joueurs), pas un token. {WhereToCreateKey}";
        if (Validation.IsNodeId(t.ToLowerInvariant()))
            return $"Ça, c'est un Node ID (l'adresse d'un PC), pas un token. {WhereToCreateKey}";
        if (t.Any(char.IsWhiteSpace) || t.Any(char.IsControl))
            return "Le token ne doit contenir ni espace ni retour à la ligne. Recopiez-le d'un seul bloc.";
        return null;
    }

    public async Task<IReadOnlyList<CentralNetwork>> ListNetworksAsync(CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Get, "network", null, ct));
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
        var list = new List<CentralNetwork>();
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (ParseNetwork(e) is not { } net) continue;
            // Liste sans les règles : on relit la partie seule, sinon une partie protégée s'afficherait « sans protection ».
            if (!e.TryGetProperty("rulesSource", out _)) net = await GetNetworkAsync(net.Id, ct) ?? net;
            list.Add(net);
        }
        return list;
    }

    public async Task<CentralNetwork> CreateNetworkAsync(string name, string description, int subnetOctet, CancellationToken ct = default)
    {
        if (subnetOctet is < 1 or > 254) throw new ArgumentOutOfRangeException(nameof(subnetOctet));
        var body = new JsonObject
        {
            ["description"] = description,
            ["rulesSource"] = GameOnlyRules,
            ["config"] = new JsonObject
            {
                ["name"] = name,
                ["private"] = true,
                ["enableBroadcast"] = true,
                ["v4AssignMode"] = new JsonObject { ["zt"] = true },
                ["ipAssignmentPools"] = new JsonArray(new JsonObject
                {
                    ["ipRangeStart"] = $"{SubnetPrefix}.{subnetOctet}.2", // .1 est gardée pour l'hôte
                    ["ipRangeEnd"] = $"{SubnetPrefix}.{subnetOctet}.254",
                }),
                ["routes"] = new JsonArray(new JsonObject { ["target"] = $"{SubnetPrefix}.{subnetOctet}.0/24", ["via"] = null }),
            },
        };
        using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Post, "network", body.ToJsonString(), ct));
        var created = ParseNetwork(doc.RootElement) ?? throw new ZeroTierException("ZeroTier n'a pas renvoyé le réseau créé.");
        if (created.GameOnly) return created;
        // ZeroTier ne garde pas toujours les règles envoyées à la création : la protection est posée tout de suite après,
        // pour qu'une partie ne démarre JAMAIS ouverte. Puis on relit ce que ZeroTier a vraiment enregistré.
        return await ApplyRulesAsync(created.Id, true, ct) ?? created;
    }

    /// <summary>La partie, relue seule (avec ses règles).</summary>
    public async Task<CentralNetwork?> GetNetworkAsync(string networkId, CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Get, $"network/{Checked(networkId)}", null, ct));
        return ParseNetwork(doc.RootElement);
    }

    /// <summary>Repère nos règles dans une partie (première ligne de <see cref="GameOnlyRules"/>).</summary>
    public const string GameOnlyMarker = "# MKWOnline:game-only";

    /// <summary>
    /// Règles de flux ZeroTier : entre les joueurs, seul le jeu passe (ARP, ping, UDP 49152 et 35000).
    /// Tout le reste (partage de fichiers, bureau à distance, etc.) est bloqué : un tricheur accepté
    /// dans la partie ne peut pas atteindre le reste des PC.
    /// </summary>
    public const string GameOnlyRules = """
        # MKWOnline:game-only
        # Seul Mario Kart passe entre les joueurs.
        drop not ethertype ipv4 and not ethertype arp;
        accept ethertype arp;
        # Protocoles en numéro : ZeroTier refuse le nom « icmp ». 1 = ICMP (ping), 17 = UDP.
        accept ipprotocol 1;
        accept ipprotocol 17 and dport 49152;
        accept ipprotocol 17 and sport 49152;
        accept ipprotocol 17 and dport 35000;
        accept ipprotocol 17 and sport 35000;
        drop;
        """;

    /// <summary>Règles ouvertes (celles de ZeroTier par défaut) : à n'utiliser que si le jeu ne marche pas protégé.</summary>
    public const string OpenRules = """
        drop not ethertype ipv4 and not ethertype arp and not ethertype ipv6;
        accept;
        """;

    public Task SetGameOnlyAsync(string networkId, bool gameOnly, CancellationToken ct = default)
        => ApplyRulesAsync(networkId, gameOnly, ct);

    /// <summary>Pose les règles (protection ou ouvert), et renvoie la partie telle que ZeroTier l'a enregistrée.</summary>
    private async Task<CentralNetwork?> ApplyRulesAsync(string networkId, bool gameOnly, CancellationToken ct)
    {
        var json = await SendAsync(HttpMethod.Post, $"network/{Checked(networkId)}",
                                   new JsonObject { ["rulesSource"] = gameOnly ? GameOnlyRules : OpenRules }.ToJsonString(), ct);
        try
        {
            using var doc = JsonDocument.Parse(json);
            return ParseNetwork(doc.RootElement);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Change le nom et la description (le mode) d'une partie, sans toucher aux joueurs ni à la connexion.</summary>
    public async Task<CentralNetwork> UpdateNetworkAsync(string networkId, string name, string description, CancellationToken ct = default)
    {
        var body = new JsonObject { ["description"] = description, ["config"] = new JsonObject { ["name"] = name } };
        using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Post, $"network/{Checked(networkId)}", body.ToJsonString(), ct));
        return ParseNetwork(doc.RootElement) ?? throw new ZeroTierException("ZeroTier n'a pas renvoyé la partie modifiée.");
    }

    public Task DeleteNetworkAsync(string networkId, CancellationToken ct = default)
        => SendAsync(HttpMethod.Delete, $"network/{Checked(networkId)}", null, ct);

    public async Task<IReadOnlyList<CentralMember>> ListMembersAsync(string networkId, CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse(await SendAsync(HttpMethod.Get, $"network/{Checked(networkId)}/member", null, ct));
        return doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().Select(ParseMember).Where(m => m is not null).Select(m => m!).ToList()
            : [];
    }

    public Task SetAuthorizedAsync(string networkId, string nodeId, bool authorized, CancellationToken ct = default)
        => UpdateMemberAsync(networkId, nodeId, new JsonObject { ["config"] = new JsonObject { ["authorized"] = authorized } }, ct);

    /// <summary>Donne une IP fixe à un membre (l'hôte reçoit la .1 de la partie).</summary>
    public Task SetMemberIpAsync(string networkId, string nodeId, string ip, CancellationToken ct = default)
    {
        if (!Validation.TryParseUsableIPv4(ip, out _)) throw new ArgumentException("IP invalide.", nameof(ip));
        return UpdateMemberAsync(networkId, nodeId,
            new JsonObject { ["config"] = new JsonObject { ["ipAssignments"] = new JsonArray(ip) } }, ct);
    }

    public Task RenameMemberAsync(string networkId, string nodeId, string name, CancellationToken ct = default)
        => UpdateMemberAsync(networkId, nodeId, new JsonObject { ["name"] = name.Trim() }, ct);

    public Task DeleteMemberAsync(string networkId, string nodeId, CancellationToken ct = default)
        => SendAsync(HttpMethod.Delete, $"network/{Checked(networkId)}/member/{CheckedNode(nodeId)}", null, ct);

    private Task UpdateMemberAsync(string networkId, string nodeId, JsonObject body, CancellationToken ct)
        => SendAsync(HttpMethod.Post, $"network/{Checked(networkId)}/member/{CheckedNode(nodeId)}", body.ToJsonString(), ct);

    /// <summary>Premier sous-réseau 172.30.X.0/24 libre parmi les réseaux du compte.</summary>
    public static int FreeSubnetOctet(IEnumerable<CentralNetwork> networks)
    {
        var used = new HashSet<int>();
        foreach (var route in networks.SelectMany(n => n.Routes))
        {
            var parts = route.Split('/')[0].Split('.');
            if (parts.Length == 4 && $"{parts[0]}.{parts[1]}" == SubnetPrefix && int.TryParse(parts[2], out var octet)) used.Add(octet);
        }
        for (var i = 1; i <= 254; i++)
            if (!used.Contains(i)) return i;
        throw new ZeroTierException("Plus aucun sous-réseau libre sur ce compte.");
    }

    private async Task<string> SendAsync(HttpMethod method, string path, string? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (HttpRequestException e)
        {
            throw new ZeroTierException("Impossible de joindre ZeroTier. Vérifiez votre connexion Internet.", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new ZeroTierException("ZeroTier met trop de temps à répondre. Réessayez.", e);
        }
        using (response)
        {
            if (!response.IsSuccessStatusCode)
                throw new ZeroTierException(ErrorMessage(response.StatusCode, await response.Content.ReadAsStringAsync(ct)));
            return await response.Content.ReadAsStringAsync(ct);
        }
    }

    /// <summary>Message clair, avec l'explication de ZeroTier quand il en donne une (champ « message »).</summary>
    internal static string ErrorMessage(HttpStatusCode status, string? body)
    {
        var message = ErrorMessage(status);
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound || string.IsNullOrWhiteSpace(body)) return message;
        try
        {
            if (JsonNode.Parse(body)?["message"]?.GetValue<string>() is { Length: > 0 } detail)
                message += " Détail : " + (detail.Length > 200 ? detail[..200] + "…" : detail);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { /* corps illisible : message simple */ }
        return message;
    }

    internal static string ErrorMessage(HttpStatusCode status) => status switch
    {
        HttpStatusCode.Unauthorized => $"Token ZeroTier refusé : il est faux ou a été supprimé. {WhereToCreateKey}",
        HttpStatusCode.Forbidden => "Ce token ZeroTier n'a pas les droits nécessaires.",
        HttpStatusCode.NotFound => "Introuvable sur ZeroTier. La partie a peut-être été supprimée.",
        HttpStatusCode.TooManyRequests => "Trop de demandes envoyées à ZeroTier. Réessayez dans un instant.",
        _ => $"ZeroTier a répondu par une erreur ({(int)status}).",
    };

    internal static CentralNetwork? ParseNetwork(JsonElement e)
    {
        var id = (ZtJson.Str(e, "id") ?? "").ToLowerInvariant();
        if (!Validation.IsNetworkId(id)) return null;
        var config = e.TryGetProperty("config", out var c) ? c : default;
        var routes = new List<string>();
        if (config.ValueKind == JsonValueKind.Object && config.TryGetProperty("routes", out var r) && r.ValueKind == JsonValueKind.Array)
            routes.AddRange(r.EnumerateArray().Select(x => ZtJson.Str(x, "target")).Where(t => t is not null)!);
        var gameOnly = (ZtJson.Str(e, "rulesSource") ?? "").Contains(GameOnlyMarker, StringComparison.Ordinal);
        return new CentralNetwork(id, ZtJson.Str(config, "name") ?? "", ZtJson.Str(e, "description") ?? "", routes, gameOnly);
    }

    internal static CentralMember? ParseMember(JsonElement e)
    {
        var node = (ZtJson.Str(e, "nodeId") ?? "").ToLowerInvariant();
        if (!Validation.IsNodeId(node)) return null;
        var config = e.TryGetProperty("config", out var c) ? c : default;
        var ips = ZtJson.Strings(config, "ipAssignments");
        long lastSeen = 0;
        foreach (var field in new[] { "lastOnline", "lastSeen" })
            if (e.TryGetProperty(field, out var v) && v.TryGetInt64(out var ms) && ms > lastSeen) lastSeen = ms;
        return new CentralMember(node, ZtJson.Str(e, "name") ?? "", ZtJson.Bool(config, "authorized"), Validation.FirstUsableIPv4(ips), lastSeen);
    }

    private static string Checked(string networkId)
        => Validation.IsNetworkId(networkId) ? networkId : throw new ArgumentException("ID de réseau invalide.", nameof(networkId));

    private static string CheckedNode(string nodeId)
        => Validation.IsNodeId(nodeId) ? nodeId : throw new ArgumentException("Node ID invalide.", nameof(nodeId));

    public void Dispose() => _http.Dispose();
}
