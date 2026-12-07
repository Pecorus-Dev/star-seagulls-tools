using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StarSeagulls.Publisher;

// Connection parameters are private local settings; the authorization never belongs in this model.
public sealed record ForgejoConnection(string Server, string Owner, string Repository)
{
    public static ForgejoConnection FromAddress(string address, string owner, string repository)
    {
        address = address.Trim();
        if (address.Length == 0) throw new PublisherException("Indiquez l'adresse du serveur ou collez l'adresse du dépôt Forgejo.");
        if (!address.Contains("://", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate("https://" + address, UriKind.Absolute, out var host)) throw new PublisherException("Adresse Forgejo invalide.");
            var local = host.IsLoopback;
            if (IPAddress.TryParse(host.Host, out var ip))
            {
                var bytes = ip.GetAddressBytes();
                local |= bytes.Length == 4 && (bytes[0] == 10 || bytes[0] == 192 && bytes[1] == 168 || bytes[0] == 172 && bytes[1] is >= 16 and <= 31);
            }
            address = (local ? "http://" : "https://") + address;
        }
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri)) throw new PublisherException("Adresse Forgejo invalide.");
        if (uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0) throw new PublisherException("Collez une adresse sans identifiant, mot de passe ni paramètres.");
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).ToList();
        var releases = segments.IndexOf("releases"); if (releases >= 2) segments = segments.Take(releases).ToList();
        if (segments.Count >= 2)
        {
            owner = Uri.UnescapeDataString(segments[^2]); repository = Uri.UnescapeDataString(segments[^1]);
            if (repository.EndsWith(".git", StringComparison.Ordinal)) repository = repository[..^4];
            var prefix = string.Join('/', segments.Take(segments.Count - 2));
            address = uri.GetLeftPart(UriPartial.Authority) + (prefix.Length == 0 ? "" : "/" + prefix);
        }
        return new ForgejoConnection(address.TrimEnd('/'), owner, repository).Validate();
    }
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

// Secrets are never connection parameters, draft fields or log values. Persist only in Windows Credentials.
public sealed class ForgejoAuthorization
{
    public string User { get; }
    [JsonIgnore] public string Secret { get; }
    public bool IsPassword { get; }
    private ForgejoAuthorization(string user, string secret, bool password) { User = user; Secret = secret; IsPassword = password; }
    public static ForgejoAuthorization Token(string value) => new("", value, false);
    public static ForgejoAuthorization Password(string user, string value)
    {
        if (string.IsNullOrWhiteSpace(user) || user.Contains(':') || user.Any(char.IsControl) || value.Length == 0) throw new PublisherException("Renseignez l'identifiant et le mot de passe Forgejo.");
        return new(user, value, true);
    }
    public AuthenticationHeaderValue? Header()
    {
        if (Secret.Length > 16000 || Secret.Any(char.IsControl)) throw new PublisherException("Identifiant ou autorisation Forgejo invalide.");
        return IsPassword ? new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(User + ":" + Secret))) : Secret.Length == 0 ? null : new("token", Secret);
    }
    public string ForWindows() => Header()?.ToString() ?? "token ";
    public static ForgejoAuthorization FromWindows(string value)
    {
        if (!value.StartsWith("Basic ", StringComparison.Ordinal)) return Token(value.StartsWith("token ", StringComparison.Ordinal) ? value[6..] : value);
        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(value[6..])); var colon = decoded.IndexOf(':');
            if (colon <= 0) throw new FormatException();
            return Password(decoded[..colon], decoded[(colon + 1)..]);
        }
        catch (FormatException) { throw new PublisherException("Accès Windows incompatible. Reconnectez-vous dans les paramètres."); }
    }
    public override string ToString() => "Forgejo authorization (redacted)";
}

public sealed record ForgejoRelease(long Id, string Title, string Tag, string Notes, DateTimeOffset PublishedAt, bool Prerelease)
{
    [JsonIgnore] public string Fingerprint => Json.Hash(Json.Bytes(this));
    public override string ToString() => $"{Tag} — {Title}" + (Prerelease ? " [préversion]" : "");
}
public sealed record ReleaseSelection(ForgejoConnection Connection, ForgejoRelease Release, string? Commit, DateTimeOffset SelectedAt);
public sealed record ForgejoIdentity(string Version, string FullName, string SshUrl);
public sealed record ForgejoRepository(string Owner, string Name, string FullName, string SshUrl)
{
    public override string ToString() => FullName;
}

public sealed class ForgejoClient : IDisposable
{
    public async Task VerifyWebRepository(CancellationToken ct = default)
    {
        using var repo = await Get(connection.RepoPath, ct);
        if (Text(repo.RootElement, "full_name") != connection.Owner + "/" + connection.Repository)
            throw new PublisherException("Le dépôt retourné par Forgejo ne correspond pas à la cible choisie.");
    }
    private readonly HttpClient http;
    private readonly ForgejoConnection connection;
    private readonly AuthenticationHeaderValue? authorization;
    public ForgejoClient(ForgejoConnection connection, string token, HttpMessageHandler? handler = null)
        : this(connection, ForgejoAuthorization.Token(token), handler) { }
    public ForgejoClient(ForgejoConnection connection, ForgejoAuthorization access, HttpMessageHandler? handler = null)
    {
        this.connection = connection.Validate(); authorization = access.Header();
        http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
    }
    private async Task<JsonDocument> Get(string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, connection.Server + "/api/v1/" + path);
        request.Headers.Authorization = authorization;
        request.Headers.Accept.Add(new("application/json"));
        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
                throw new AccessFailure("authentication", "Identification refusée (401) : jeton invalide ou expiré, ou identifiant/mot de passe incorrect. Reconnectez-vous avec un accès valide.");
            if (response.StatusCode == HttpStatusCode.Forbidden)
                throw new AccessFailure("permission", "Droits insuffisants (403) pour cette opération. Vérifiez les permissions du jeton et les dépôts auxquels il est limité.");
            if (response.StatusCode == HttpStatusCode.NotFound) throw new AccessFailure("not-found-or-hidden", "Dépôt ou publication introuvable, ou masqué par les droits de cet accès (404). Vérifiez la cible et les dépôts autorisés du jeton.");
            if (!response.IsSuccessStatusCode) throw new AccessFailure((int)response.StatusCode >= 500 ? "server" : "http", $"Le serveur Forgejo a répondu HTTP {(int)response.StatusCode}. Réessayez ou vérifiez son état ; cette réponse ne prouve pas un mauvais identifiant.");
            using var bytes = new MemoryStream(); using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[8192]; int read;
            while ((read = await stream.ReadAsync(buffer, ct)) != 0)
            {
                if (bytes.Length + read > 4 * 1024 * 1024) throw new PublisherException("Réponse Forgejo trop volumineuse.");
                bytes.Write(buffer, 0, read);
            }
            return JsonDocument.Parse(bytes.ToArray(), new() { MaxDepth = 32 });
        }
        catch (HttpRequestException ex) { throw new AccessFailure(ex.HttpRequestError == HttpRequestError.SecureConnectionError ? "tls" : "network", ex.HttpRequestError == HttpRequestError.SecureConnectionError ? "Connexion TLS impossible : vérifiez le certificat du serveur. Aucun contournement de certificat n'est appliqué." : "Serveur Forgejo injoignable : vérifiez le réseau, le VPN et l'adresse. Cette erreur ne prouve pas un problème de jeton."); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AccessFailure("timeout", "Le serveur Forgejo n'a pas répondu dans le délai prévu. Réessayez ; aucun refus d'identification n'a été reçu."); }
        catch (JsonException) { throw new PublisherException("Réponse Forgejo invalide : format JSON incompatible."); }
    }
    private static string Text(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : throw new PublisherException("Réponse Forgejo incompatible : champ texte manquant.");
    private static bool Flag(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : throw new PublisherException("Réponse Forgejo incompatible : indicateur manquant.");
    public async Task<List<ForgejoRepository>> Repositories(CancellationToken ct = default)
    {
        var result = new List<ForgejoRepository>();
        for (var page = 1; page <= 100; page++)
        {
            using var document = await Get($"user/repos?page={page}&limit=50", ct);
            if (document.RootElement.ValueKind != JsonValueKind.Array) throw new PublisherException("Liste des dépôts Forgejo incompatible.");
            if (document.RootElement.GetArrayLength() == 0) return result.OrderBy(r => r.FullName, StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var item in document.RootElement.EnumerateArray())
            {
                if (!item.TryGetProperty("owner", out var ownerData) || ownerData.ValueKind != JsonValueKind.Object) throw new PublisherException("Propriétaire absent dans la liste des dépôts.");
                var name = Text(item, "name"); var owner = Text(ownerData, "login"); var full = Text(item, "full_name");
                _ = new ForgejoConnection(connection.Server, owner, name).Validate();
                if (full != owner + "/" + name || result.Any(r => r.FullName == full)) throw new PublisherException("Liste des dépôts incohérente ou pagination répétée.");
                result.Add(new(owner, name, full, Text(item, "ssh_url")));
            }
        }
        throw new PublisherException("Trop de dépôts : aucune liste partielle n'est validée.");
    }
    public async Task<ForgejoIdentity> TestConnection(string expectedSshOrigin, CancellationToken ct = default)
    {
        using var version = await Get("version", ct); using var repo = await Get(connection.RepoPath, ct);
        if (version.RootElement.ValueKind != JsonValueKind.Object || repo.RootElement.ValueKind != JsonValueKind.Object) throw new PublisherException("Identité Forgejo incompatible.");
        var fullName = Text(repo.RootElement, "full_name"); var ssh = Text(repo.RootElement, "ssh_url");
        SshRepositoryIdentity.Verify(connection, fullName, ssh, expectedSshOrigin);
        return new(Text(version.RootElement, "version"), fullName, ssh);
    }
    public async Task<ForgejoIdentity> TestSelectedRepository(CancellationToken ct = default)
    {
        using var repo = await Get(connection.RepoPath, ct);
        if (repo.RootElement.ValueKind != JsonValueKind.Object) throw new PublisherException("Identité du dépôt Forgejo incompatible.");
        var fullName = Text(repo.RootElement, "full_name"); var ssh = Text(repo.RootElement, "ssh_url");
        SshRepositoryIdentity.VerifySelection(connection, fullName, ssh);
        return new("", fullName, ssh);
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
    public async Task EnsureTagCommit(ForgejoRelease release, string expectedCommit, CancellationToken ct = default)
    {
        using var doc = await Get(connection.RepoPath + "/tags/" + Uri.EscapeDataString(release.Tag), ct);
        var tag = doc.RootElement;
        if (tag.ValueKind != JsonValueKind.Object || Text(tag, "name") != release.Tag || !tag.TryGetProperty("commit", out var commit) || commit.ValueKind != JsonValueKind.Object || Text(commit, "sha") != expectedCommit)
            throw new PublisherException("Le commit du tag annoncé par l'API diffère de celui récupéré par Git. Actualisez et revoyez la sélection avant de préparer le paquet.");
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
