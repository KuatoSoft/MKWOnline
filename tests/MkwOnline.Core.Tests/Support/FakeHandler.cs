using System.Net;

namespace MkwOnline.Core.Tests.Support;

/// <summary>Faux serveur HTTP : renvoie la réponse prévue et garde les requêtes reçues.</summary>
public sealed class FakeHandler(HttpStatusCode status, string body = "[]") : HttpMessageHandler
{
    public List<(HttpMethod Method, Uri Uri, string? Body, string? Auth)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var content = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        Requests.Add((request.Method, request.RequestUri!, content, request.Headers.Authorization?.ToString()));
        return new HttpResponseMessage(status) { Content = new StringContent(body) };
    }
}
