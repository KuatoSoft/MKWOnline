using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace MkwOnline.Core.Relay;

/// <summary>
/// Connexion avec Discord, comme les applis de bureau : le navigateur s'ouvre sur Discord, puis revient
/// vers l'outil sur 127.0.0.1 (un port libre, une seule requête attendue, 3 minutes au plus).
/// Le « state » aléatoire empêche qu'une autre page injecte un faux jeton.
/// </summary>
public static class DiscordLogin
{
    public static async Task<string> SignInAsync(string relayUrl, CancellationToken ct = default)
    {
        var baseUrl = RelayClient.NormalizeUrl(relayUrl) ?? throw new RelayException("L'adresse du relais doit commencer par https://");
        var state = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            Process.Start(new ProcessStartInfo($"{baseUrl}/auth/start?port={port}&state={state}") { UseShellExecute = true });

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(timeout.Token);
                var query = await ReadQueryAsync(client, timeout.Token);
                if (query is null || Get(query, "state") != state) // pas notre retour : on attend le bon
                {
                    await RespondAsync(client, "Page inattendue.", timeout.Token);
                    continue;
                }
                var error = Get(query, "error");
                var token = Get(query, "token");
                await RespondAsync(client, error is null && token is not null
                    ? "Connecté ! Tu peux fermer cette page et revenir dans MKW Online."
                    : "Connexion refusée. Reviens dans MKW Online.", timeout.Token);
                return error switch
                {
                    null when token is { Length: >= 20 } => token,
                    "not_member" => throw new RelayException("Ce compte Discord n'est pas membre du serveur (ou il en est banni)."),
                    "denied" => throw new RelayException("Connexion annulée sur Discord."),
                    _ => throw new RelayException("Discord n'a pas pu confirmer la connexion. Réessayez."),
                };
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new RelayException("Connexion Discord trop longue : réessayez.");
        }
        finally
        {
            listener.Stop();
        }
    }

    internal static Dictionary<string, string>? ParseRequestLine(string? line)
    {
        // « GET /callback?state=…&token=… HTTP/1.1 »
        var parts = line?.Split(' ');
        if (parts is not { Length: 3 } || parts[0] != "GET" || !parts[1].StartsWith("/callback?", StringComparison.Ordinal)) return null;
        return parts[1]["/callback?".Length..].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Split('=', 2))
            .Where(kv => kv.Length == 2)
            .GroupBy(kv => Uri.UnescapeDataString(kv[0]))
            .ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1]));
    }

    private static string? Get(Dictionary<string, string> query, string key) => query.TryGetValue(key, out var v) ? v : null;

    private static async Task<Dictionary<string, string>?> ReadQueryAsync(TcpClient client, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var read = await client.GetStream().ReadAsync(buffer, ct);
        var firstLine = Encoding.ASCII.GetString(buffer, 0, read).Split("\r\n")[0];
        return ParseRequestLine(firstLine);
    }

    private static async Task RespondAsync(TcpClient client, string message, CancellationToken ct)
    {
        var body = $"<!doctype html><meta charset=\"utf-8\"><title>MKW Online</title><body style=\"font-family:system-ui;background:#0f1115;color:#e8eaed;display:grid;place-items:center;height:100vh;margin:0\"><h2>{WebUtility.HtmlEncode(message)}</h2></body>";
        var bytes = Encoding.UTF8.GetBytes(body);
        var head = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n");
        var stream = client.GetStream();
        await stream.WriteAsync(head, ct);
        await stream.WriteAsync(bytes, ct);
    }
}
