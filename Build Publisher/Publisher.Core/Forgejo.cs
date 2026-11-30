using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StarSeagulls.Publisher;

// Connection parameters are private local settings; the authorization never belongs in this model.
public sealed record ForgejoConnection(string Server, string Owner, string Repository)
{
    public ForgejoConnection Validate()
    {
        if (!Uri.TryCreate(Server.TrimEnd('/') + "/", UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new PublisherException("Adresse Forgejo invalide : indiquez l'adresse du serveur sans identifiant ni paramètres.");
        foreach (var value in new[] { Owner, Repository })
            if (string.IsNullOrWhiteSpace(value) || value is "." or ".." || value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')))
                throw new PublisherException("Propriétaire ou nom de dépôt Forgejo invalide.");
        return this with { Server = uri.AbsoluteUri.TrimEnd('/') };
    }
    [JsonIgnore] public string CredentialTarget => "StarSeagullsPublisher/Forgejo/" + Json.Hash(Json.Bytes(Validate()));
    [JsonIgnore] public string RepoPath => $"repos/{Uri.EscapeDataString(Owner)}/{Uri.EscapeDataString(Repository)}";
}

public sealed record ForgejoRelease(long Id, string Title, string Tag, string Notes, DateTimeOffset PublishedAt, bool Prerelease)
{
    [JsonIgnore] public string Fingerprint => Json.Hash(Json.Bytes(this));
    public override string ToString() => $"{Tag} — {Title}" + (Prerelease ? " [préversion]" : "");
}
public sealed record ReleaseSelection(ForgejoConnection Connection, ForgejoRelease Release, string? Commit, DateTimeOffset SelectedAt);
public sealed record ForgejoIdentity(string Version, string FullName, string SshUrl);

public sealed class ForgejoClient : IDisposable
{
    private readonly HttpClient http;
    private readonly ForgejoConnection connection;
    private readonly string token;
    public ForgejoClient(ForgejoConnection connection, string token, HttpMessageHandler? handler = null)
    {
        this.connection = connection.Validate(); this.token = token;
        if (token.Length > 16000 || token.Any(char.IsControl)) throw new PublisherException("Autorisation Forgejo invalide.");
        http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
    }
    private async Task<JsonDocument> Get(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, connection.Server + "/api/v1/" + path);
        if (token.Length != 0) request.Headers.Authorization = new AuthenticationHeaderValue("token", token);
        request.Headers.Accept.Add(new("application/json"));
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new PublisherException("Autorisation Forgejo refusée. Vérifiez l'accès en lecture du dépôt.");
            if (response.StatusCode == HttpStatusCode.NotFound) throw new PublisherException("Dépôt ou publication introuvable, ou accès non autorisé.");
            if (!response.IsSuccessStatusCode) throw new PublisherException($"Lecture Forgejo impossible (HTTP {(int)response.StatusCode}). Aucune actualisation n'est validée.");
            using var bytes = new MemoryStream(); using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[8192]; int read;
            while ((read = await stream.ReadAsync(buffer, ct)) != 0)
            {
                if (bytes.Length + read > 4 * 1024 * 1024) throw new PublisherException("Réponse Forgejo trop volumineuse.");
                bytes.Write(buffer, 0, read);
            }
            return JsonDocument.Parse(bytes.ToArray(), new() { MaxDepth = 32 });
        }
        catch (HttpRequestException) { throw new PublisherException("Connexion Forgejo impossible. Vérifiez l'adresse, le réseau et le certificat du serveur."); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new PublisherException("Forgejo n'a pas répondu à temps. Recommencez l'actualisation."); }
        catch (JsonException) { throw new PublisherException("Réponse Forgejo invalide : format JSON incompatible."); }
    }
    private static string Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new PublisherException("Réponse Forgejo incompatible : champ texte manquant.");
    private static bool Flag(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw new PublisherException("Réponse Forgejo incompatible : indicateur manquant.");
    public async Task<ForgejoIdentity> TestConnection(string expectedSshOrigin, CancellationToken ct = default)
    {
        using var version = await Get("version", ct); using var repo = await Get(connection.RepoPath, ct);
        if (version.RootElement.ValueKind != JsonValueKind.Object || repo.RootElement.ValueKind != JsonValueKind.Object) throw new PublisherException("Identité Forgejo incompatible.");
        var fullName = Text(repo.RootElement, "full_name"); var ssh = Text(repo.RootElement, "ssh_url");
        if (!string.Equals(fullName, connection.Owner + "/" + connection.Repository, StringComparison.OrdinalIgnoreCase) || ssh != expectedSshOrigin)
            throw new PublisherException("Le dépôt de l'API ne correspond pas à l'origin SSH attendu du jeu.");
        return new(Text(version.RootElement, "version"), fullName, ssh);
    }
    private static ForgejoRelease? ParseRelease(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) throw new PublisherException("Publication Forgejo invalide.");
        if (Flag(e, "draft")) return null;
        if (!e.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out var number) || number <= 0 ||
            !DateTimeOffset.TryParse(Text(e, "published_at"), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at))
            throw new PublisherException("Identité ou date de publication Forgejo invalide.");
        var tag = Text(e, "tag_name");
        if (tag.Length == 0 || tag.Length > 512 || tag.Any(char.IsControl)) throw new PublisherException("Tag de publication invalide.");
        return new(number, Text(e, "name"), tag, Text(e, "body"), at, Flag(e, "prerelease"));
    }
    public async Task<List<ForgejoRelease>> Releases(CancellationToken ct = default)
    {
        var releases = new List<ForgejoRelease>(); var ids = new HashSet<long>(); var pages = new HashSet<string>();
        for (var page = 1; page <= 1000; page++)
        {
            using var doc = await Get(connection.RepoPath + $"/releases?page={page}&limit=50", ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new PublisherException("Liste de publications Forgejo invalide.");
            if (doc.RootElement.GetArrayLength() == 0) return releases.OrderByDescending(r => r.PublishedAt).ThenByDescending(r => r.Id).ToList();
            if (!pages.Add(Json.Hash(Encoding.UTF8.GetBytes(doc.RootElement.GetRawText())))) throw new PublisherException("Pagination Forgejo répétée : liste incomplète.");
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var release = ParseRelease(item); if (release == null) continue;
                if (!ids.Add(release.Id)) throw new PublisherException("Les publications ont changé pendant la lecture. Actualisez de nouveau.");
                releases.Add(release);
            }
        }
        throw new PublisherException("Trop de pages de publications. Aucune liste complète n'est validée.");
    }
    public async Task EnsureUnchanged(ForgejoRelease selected, CancellationToken ct = default)
    {
        using var doc = await Get(connection.RepoPath + "/releases/" + selected.Id, ct);
        var current = ParseRelease(doc.RootElement);
        if (current == null || current.Fingerprint != selected.Fingerprint)
            throw new PublisherException("La publication a changé ou est devenue un brouillon. Actualisez et confirmez explicitement votre choix.");
    }
    public void Dispose() => http.Dispose();
}

public static class ReleaseBinding
{
    public static PinnedSources Pin(GitSource source, RefreshedSources refreshed, string baseline, ReleaseSelection selection, string expectedOrigin = GitSource.GameOrigin)
    {
        var reference = "refs/publisher/tags/" + selection.Release.Tag;
        var remote = refreshed.Candidates.SingleOrDefault(c => c.Reference == reference) ?? throw new PublisherException("Le tag exact de cette publication n'est pas disponible sur Forgejo.");
        if (selection.Commit != null && selection.Commit != remote.Commit) throw new PublisherException("Le tag de cette publication a été déplacé. Revoyez et confirmez une nouvelle sélection.");
        return source.Pin(refreshed, baseline, remote.Commit, expectedOrigin);
    }
}
