using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace MkwOnline.Core.Relay;

public sealed class RelayException(string message, HttpStatusCode? status = null, TimeSpan? retryAfter = null) : Exception(message)
{
    public HttpStatusCode? Status { get; } = status;
    /// <summary>Délai demandé par le relais avant de réessayer (anti-spam), s'il l'a donné.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;
}

public sealed record RelayUser(string Id, string Username, string? Avatar);
public sealed record RelayHost(string Name, string? Avatar);
public sealed record RelayParty(string NetworkId, string Name, string Mode, string? Region, int Players, int MaxPlayers, RelayHost Host,
    string? Lang = null, string? GameVersion = null, IReadOnlyList<string>? Mods = null);
public sealed record LobbyPlayer(string NodeId, string State, int Bars, string Name, string? Avatar);
public sealed record RelayLobby(RelayParty Party, IReadOnlyList<LobbyPlayer> Players);
public sealed record RelayNotice(string NodeId, string Reason);

/// <summary>Ce que l'hôte envoie pour chaque joueur du salon : jamais de nom ni d'IP, le relais met les noms.</summary>
public sealed record LobbyEntry(string NodeId, string State, int Bars);

/// <summary>
/// Client du relais Cloudflare. HTTPS seulement ; le jeton de connexion Discord est envoyé en « Bearer ».
/// </summary>
public sealed class RelayClient : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly HttpClient _http;

    public RelayClient(string baseUrl, string? sessionToken, HttpMessageHandler? handler = null)
    {
        BaseUrl = NormalizeUrl(baseUrl) ?? throw new ArgumentException("L'adresse du relais doit commencer par https://", nameof(baseUrl));
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.BaseAddress = new Uri(BaseUrl + "/");
        _http.Timeout = TimeSpan.FromSeconds(15);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("MKWOnline/0.2");
        if (!string.IsNullOrWhiteSpace(sessionToken)) _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sessionToken.Trim());
    }

    public string BaseUrl { get; }

    /// <summary>Adresse propre (https, sans « / » final), ou null si elle n'est pas en https.</summary>
    public static string? NormalizeUrl(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0) return null;
        return uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    public async Task<RelayUser> GetMeAsync() => Read<RelayUser>(await SendAsync(HttpMethod.Get, "api/me"));

    public Task LinkNodeAsync(string nodeId)
        => SendAsync(HttpMethod.Post, "api/me/node", new JsonObject { ["nodeId"] = Checked(nodeId, Validation.IsNodeId) });

    public async Task<IReadOnlyList<RelayParty>> ListPartiesAsync() => Read<List<RelayParty>>(await SendAsync(HttpMethod.Get, "api/parties"));

    public Task UpsertPartyAsync(string networkId, string name, string mode, IEnumerable<LobbyEntry> lobby,
        string lang = Hosting.PartyLang.Default, string? gameVersion = null, IEnumerable<string>? mods = null)
    {
        var modList = new JsonArray(Hosting.PartyMods.Clean(mods).Select(m => (JsonNode)JsonValue.Create(m)!).ToArray());
        var list = new JsonArray(lobby.Select(e => (JsonNode)new JsonObject { ["nodeId"] = e.NodeId, ["state"] = e.State, ["bars"] = e.Bars }).ToArray());
        return SendAsync(HttpMethod.Post, "api/parties", new JsonObject
        {
            ["networkId"] = Checked(networkId, Validation.IsNetworkId), ["name"] = name, ["mode"] = mode, ["lobby"] = list,
            ["lang"] = Hosting.PartyLang.Normalize(lang),
            ["gameVersion"] = Game.GameInstall.IsVersion(gameVersion) ? gameVersion : null,
            ["mods"] = modList,
        });
    }

    public Task EndPartyAsync(string networkId) => SendAsync(HttpMethod.Delete, $"api/parties/{Checked(networkId, Validation.IsNetworkId)}");

    public async Task<RelayLobby?> GetLobbyAsync(string networkId)
    {
        try
        {
            var text = await SendAsync(HttpMethod.Get, $"api/parties/{Checked(networkId, Validation.IsNetworkId)}/lobby");
            var node = JsonNode.Parse(text)!;
            var party = node.Deserialize<RelayParty>(Json)!;
            var players = node["lobby"]?.Deserialize<List<LobbyPlayer>>(Json) ?? [];
            return new RelayLobby(party, players);
        }
        catch (RelayException e) when (e.Status == HttpStatusCode.NotFound)
        {
            return null; // partie pas (ou plus) annoncée
        }
    }

    /// <summary>Raison à montrer au joueur : « ended », « removed » ou « banned ».</summary>
    public Task PostNoticeAsync(string networkId, string nodeId, string reason)
        => SendAsync(HttpMethod.Post, $"api/parties/{Checked(networkId, Validation.IsNetworkId)}/notices",
                     new JsonObject { ["nodeId"] = Checked(nodeId, Validation.IsNodeId), ["reason"] = reason });

    public async Task<IReadOnlyList<RelayNotice>> ReadNoticesAsync(string networkId)
        => Read<List<RelayNotice>>(await SendAsync(HttpMethod.Get, $"api/me/notices?networkId={Checked(networkId, Validation.IsNetworkId)}"));

    /// <summary>Compte Discord lié à un PC (null s'il n'y en a pas).</summary>
    public async Task<RelayUser?> GetNodeAsync(string nodeId)
    {
        var node = JsonNode.Parse(await SendAsync(HttpMethod.Get, $"api/nodes/{Checked(nodeId, Validation.IsNodeId)}"));
        var name = node?["username"]?.GetValue<string?>();
        return name is null ? null : new RelayUser(nodeId, name, node?["avatar"]?.GetValue<string?>());
    }

    private async Task<string> SendAsync(HttpMethod method, string path, JsonNode? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request);
        }
        catch (HttpRequestException e)
        {
            throw new RelayException($"Relais injoignable. Vérifiez votre connexion Internet. ({e.Message})");
        }
        catch (TaskCanceledException)
        {
            throw new RelayException("Le relais met trop de temps à répondre.");
        }
        using (response)
        {
            var text = await response.Content.ReadAsStringAsync();
            if (response.IsSuccessStatusCode) return text;
            string? message = null;
            try { message = JsonNode.Parse(text)?["error"]?.GetValue<string>(); }
            catch (JsonException) { /* message générique */ }
            throw new RelayException(message ?? $"Le relais a répondu par une erreur ({(int)response.StatusCode}).", response.StatusCode,
                                     ParseRetryAfter(text, response.Headers.RetryAfter?.Delta));
        }
    }

    /// <summary>
    /// Délai avant de réessayer : champ « retryAfter » en secondes, sinon l'en-tête Retry-After,
    /// sinon le « dans N min » du message (relais plus ancien). Une heure au plus.
    /// </summary>
    public static TimeSpan? ParseRetryAfter(string? body, TimeSpan? header)
    {
        try
        {
            if (body is not null && JsonNode.Parse(body)?["retryAfter"] is JsonValue value && value.TryGetValue<int>(out var seconds) && seconds > 0)
                return TimeSpan.FromSeconds(Math.Min(seconds, 3600));
        }
        catch (JsonException) { /* corps illisible : on regarde le reste */ }
        if (header is { } delta && delta > TimeSpan.Zero) return delta < TimeSpan.FromHours(1) ? delta : TimeSpan.FromHours(1);
        var match = System.Text.RegularExpressions.Regex.Match(body ?? "", @"dans (\d{1,2}) min");
        return match.Success ? TimeSpan.FromMinutes(int.Parse(match.Groups[1].Value)) : null;
    }

    private static T Read<T>(string text) => JsonSerializer.Deserialize<T>(text, Json) ?? throw new RelayException("Réponse du relais illisible.");

    private static string Checked(string value, Func<string, bool> isValid)
        => isValid(value) ? value : throw new ArgumentException("Identifiant invalide.");

    public void Dispose() => _http.Dispose();
}
