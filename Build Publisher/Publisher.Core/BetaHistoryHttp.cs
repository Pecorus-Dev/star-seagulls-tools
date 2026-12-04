using System.Net;
namespace StarSeagulls.Publisher;

public sealed class BetaHistoryHttp : IDisposable
{
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
    public const string Origin = "https://starseagulls.nawakseagulls.fr/updates/client/";
    public async Task<byte[]?> Read(string relative, CancellationToken ct)
    {
        var url = Origin + string.Join('/', SafePaths.Relative(relative).Split('/').Select(Uri.EscapeDataString));
        using var request = new HttpRequestMessage(HttpMethod.Get, url); request.Headers.CacheControl = new() { NoCache = true, NoStore = true };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        if ((int)response.StatusCode is >= 300 and < 400) throw new PublisherException("Redirection du site refusée pour l'historique.");
        response.EnsureSuccessStatusCode(); using var input = await response.Content.ReadAsStreamAsync(ct); using var output = new MemoryStream();
        var buffer = new byte[32768]; int count;
        while ((count = await input.ReadAsync(buffer, ct)) > 0) { output.Write(buffer, 0, count); if (output.Length > 16 * 1024 * 1024) throw new PublisherException("Métadonnée d'historique trop volumineuse."); }
        return output.ToArray();
    }
    public void Dispose() => http.Dispose();
}
