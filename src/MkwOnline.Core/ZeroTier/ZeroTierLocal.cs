using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace MkwOnline.Core.ZeroTier;

/// <summary>
/// Dialogue avec le service ZeroTier de ce PC par son API locale (127.0.0.1),
/// avec le jeton que l'application ZeroTier copie pour l'utilisateur.
/// Ni PowerShell, ni zerotier-cli, ni droits administrateur.
/// </summary>
public sealed class ZeroTierLocal : IDisposable
{
    private readonly HttpClient _http;

    /// <summary>Dossier du service ZeroTier (C:\ProgramData\ZeroTier\One).</summary>
    public static string ServiceHome { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ZeroTier", "One");

    public static bool IsInstalled =>
        File.Exists(Path.Combine(ServiceHome, "zerotier-one_x64.exe")) ||
        File.Exists(Path.Combine(ServiceHome, "zerotier-one_x86.exe"));

    public ZeroTierLocal(HttpMessageHandler? handler = null, string? token = null, int? port = null)
    {
        token ??= ReadToken();
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.BaseAddress = new Uri($"http://127.0.0.1:{port ?? ReadPort()}/");
        _http.Timeout = TimeSpan.FromSeconds(5);
        _http.DefaultRequestHeaders.Add("X-ZT1-Auth", token);
    }

    public async Task<ZtStatus> GetStatusAsync(CancellationToken ct = default)
        => ZtJson.ParseStatus(await GetAsync("status", ct));

    public async Task<IReadOnlyList<ZtNetwork>> GetNetworksAsync(CancellationToken ct = default)
        => ZtJson.ParseNetworks(await GetAsync("network", ct));

    public async Task<IReadOnlyList<ZtPeer>> GetPeersAsync(CancellationToken ct = default)
        => ZtJson.ParsePeers(await GetAsync("peer", ct));

    public Task JoinAsync(string networkId, CancellationToken ct = default)
        => SendAsync(HttpMethod.Post, NetworkPath(networkId), "{}", ct);

    public Task LeaveAsync(string networkId, CancellationToken ct = default)
        => SendAsync(HttpMethod.Delete, NetworkPath(networkId), null, ct);

    private static string NetworkPath(string networkId)
        => Validation.IsNetworkId(networkId) ? $"network/{networkId}" : throw new ArgumentException("ID de réseau invalide.", nameof(networkId));

    private async Task<string> GetAsync(string path, CancellationToken ct)
    {
        using var response = await SendRawAsync(new HttpRequestMessage(HttpMethod.Get, path), ct);
        return await response.Content.ReadAsStringAsync(ct);
    }

    private async Task SendAsync(HttpMethod method, string path, string? body, CancellationToken ct)
    {
        var request = new HttpRequestMessage(method, path);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, new MediaTypeHeaderValue("application/json"));
        using var _ = await SendRawAsync(request, ct);
    }

    private async Task<HttpResponseMessage> SendRawAsync(HttpRequestMessage request, CancellationToken ct)
    {
        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, ct);
        }
        catch (HttpRequestException e)
        {
            throw new ZeroTierException("ZeroTier ne répond pas sur ce PC. Vérifiez qu'il est installé et lancé.", e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new ZeroTierException("ZeroTier met trop de temps à répondre.", e);
        }
        finally
        {
            request.Dispose();
        }

        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw new ZeroTierException(status == HttpStatusCode.Unauthorized
            ? "ZeroTier refuse l'accès. Ouvrez une fois l'application ZeroTier, puis réessayez."
            : $"ZeroTier a répondu par une erreur ({(int)status}).");
    }

    private static string ReadToken()
    {
        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZeroTier", "authtoken.secret"),
            Path.Combine(ServiceHome, "authtoken.secret"),
        };
        foreach (var file in candidates)
        {
            try
            {
                if (File.Exists(file)) return File.ReadAllText(file).Trim();
            }
            catch (UnauthorizedAccessException)
            {
                // Le jeton du service est réservé aux administrateurs : on essaie le suivant.
            }
        }
        throw new ZeroTierException(IsInstalled
            ? "ZeroTier est installé mais pas encore prêt. Ouvrez une fois l'application ZeroTier, puis réessayez."
            : "ZeroTier n'est pas installé sur ce PC.");
    }

    private static int ReadPort()
    {
        try
        {
            var text = File.ReadAllText(Path.Combine(ServiceHome, "zerotier-one.port")).Trim();
            return int.TryParse(text, out var port) && port is > 0 and < 65536 ? port : 9993;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return 9993;
        }
    }

    public void Dispose() => _http.Dispose();
}
