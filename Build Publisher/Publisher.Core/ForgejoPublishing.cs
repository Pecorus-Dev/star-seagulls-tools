using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace StarSeagulls.Publisher;

public sealed record ForgejoPublicationReceipt(string Repository, string Version, string ManifestSha256,
    string ArchiveSha256, string Commit, long ReleaseId, string Channel, DateTimeOffset At);
public sealed record PublishedPatch(PatchManifest Manifest, byte[] ManifestBytes, string Commit);

// Repository API only: no Git executable, SSH, cookies or credentials in URLs.
// A draft release is exposed only after the uploaded archive has been read back and hashed.
public sealed class ForgejoPublisher : IDisposable
{
    private readonly ForgejoConnection connection;
    private readonly ForgejoAuthorization authorization;
    private readonly HttpClient http;
    public ForgejoPublisher(ForgejoConnection connection, ForgejoAuthorization authorization, HttpMessageHandler? handler = null)
    {
        this.connection = connection.Validate(); this.authorization = authorization;
        http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromMinutes(15) };
    }
    private string Api(string suffix = "") => connection.Server + "/api/v1/" + connection.RepoPath + suffix;
    private async Task<HttpResponseMessage> Send(HttpMethod method, string url, HttpContent? content, CancellationToken ct, bool optional = false)
    {
        using var request = new HttpRequestMessage(method, url) { Content = content };
        request.Headers.Authorization = authorization.Header();
        try
        {
            var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.IsSuccessStatusCode || optional && response.StatusCode == HttpStatusCode.NotFound) return response;
            var status = response.StatusCode; response.Dispose();
            throw status switch
            {
                HttpStatusCode.Unauthorized => new AccessFailure("authentication", "Forgejo : jeton invalide ou expiré (401). Reconnectez l’accès d’écriture."),
                HttpStatusCode.Forbidden => new AccessFailure("permission", "Forgejo : droits d’écriture insuffisants (403). Vérifiez write:repository et la cible du jeton."),
                HttpStatusCode.NotFound => new AccessFailure("not-found-or-hidden", "Dépôt Patch introuvable ou masqué par les droits (404)."),
                HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity => new PublisherException("Conflit Forgejo : aucun objet existant ne sera écrasé. Actualisez puis réessayez pour réconcilier la publication."),
                _ => new AccessFailure((int)status >= 500 ? "server" : "http", $"Publication Forgejo : HTTP {(int)status}. L’envoi peut être partiel ; réessayez pour contrôler les objets existants.")
            };
        }
        catch (HttpRequestException ex) { throw new AccessFailure(ex.HttpRequestError == HttpRequestError.SecureConnectionError ? "tls" : "network", "Connexion au dépôt Patch interrompue. L’envoi peut être partiel ; aucun remplacement automatique n’est effectué."); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AccessFailure("timeout", "Délai Forgejo dépassé. La publication peut être partielle ; réessayez pour réconcilier son état."); }
    }
    private async Task<JsonDocument?> Request(HttpMethod method, string suffix, object? body, CancellationToken ct, bool optional = false)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromSeconds(60));
        try { return await RequestWithinDeadline(method, suffix, body, deadline.Token, optional); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new AccessFailure("timeout", "Délai de réponse Forgejo dépassé. La connexion n’est pas assimilée à un refus de droits ; réessayez pour réconcilier les écritures éventuelles."); }
    }
    private async Task<JsonDocument?> RequestWithinDeadline(HttpMethod method, string suffix, object? body, CancellationToken ct, bool optional)
    {
        using var response = await Send(method, Api(suffix), body == null ? null : new ByteArrayContent(Json.Bytes(body)) { Headers = { ContentType = new("application/json") } }, ct, optional);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var bytes = new MemoryStream(); var buffer = new byte[8192]; int n;
        while ((n = await stream.ReadAsync(buffer, ct)) > 0) { if (bytes.Length + n > 8 * 1024 * 1024) throw new PublisherException("Réponse Forgejo trop volumineuse."); bytes.Write(buffer, 0, n); }
        return JsonDocument.Parse(bytes.ToArray());
    }
    private static string Text(JsonElement e, string key) => e.GetProperty(key).GetString() ?? throw new PublisherException("Réponse Forgejo incomplète.");
    private static string Commit(string value) { if (value.Length != 40 || value.Any(c => !Uri.IsHexDigit(c))) throw new PublisherException("Commit Forgejo invalide."); return value; }
    private async Task RequireTag(string tag, string expected, CancellationToken ct)
    {
        using var current = await Request(HttpMethod.Get, "/tags/" + Uri.EscapeDataString(tag), null, ct);
        if (Text(current!.RootElement.GetProperty("commit"), "sha") != expected) throw new PublisherException("Le tag a changé pendant la publication. Annonce non confirmée ; réconciliez la cible avant toute nouvelle tentative.");
    }
    public async Task<PublishedPatch> ReadPublishedManifest(ForgejoRelease release, CancellationToken ct = default)
    {
        var version = release.Tag.StartsWith('v') ? release.Tag[1..] : release.Tag; SafePaths.Version(version);
        using var tag = await Request(HttpMethod.Get, "/tags/" + Uri.EscapeDataString(release.Tag), null, ct);
        var commit = Commit(Text(tag!.RootElement.GetProperty("commit"), "sha"));
        using var file = await Request(HttpMethod.Get, "/contents/releases/" + version + "/manifest.json?ref=" + commit, null, ct);
        var bytes = Convert.FromBase64String(Text(file!.RootElement, "content"));
        var manifest = JsonSerializer.Deserialize<PatchManifest>(bytes, Json.Options) ?? throw new PublisherException("Manifeste Forgejo vide.");
        PackageVerifier.Validate(manifest); RequirePackage(manifest);
        using var artifactFile = await Request(HttpMethod.Get, "/contents/releases/" + version + "/artifact.json?ref=" + commit, null, ct);
        using var artifact = JsonDocument.Parse(Convert.FromBase64String(Text(artifactFile!.RootElement, "content")));
        if (manifest.Version != version || Text(artifact.RootElement, "manifestSha256") != Json.Hash(bytes)) throw new PublisherException("Métadonnées d’historique Forgejo incompatibles.");
        return new(manifest, bytes, commit);
    }
    public static void RequirePackage(PatchManifest manifest)
    {
        if (manifest.Experiment != null) throw new PublisherException("Essai privé : publication et transfert interdits.");
        if (manifest.Schema is not (PackageVerifier.ReferenceSchema or "star-seagulls.publisher-draft/1")) throw new PublisherException("Le format local/mixte doit être adopté avant distribution.");
        if (manifest.Schema == PackageVerifier.ReferenceSchema && (manifest.Sources?.Baseline.Kind != "forgejo" || manifest.Sources.Candidate.Kind != "forgejo")) throw new PublisherException("Le format local/mixte doit être adopté avant distribution.");
    }
    public async Task<ForgejoPublicationReceipt> Publish(string directory, string expectedHash, string channel, Action<string, int>? progress = null, CancellationToken ct = default)
    {
        var callerToken = ct;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct); deadline.CancelAfter(TimeSpan.FromMinutes(30)); ct = deadline.Token;
        if (channel is not ("beta" or "stable")) throw new PublisherException("Choisissez un canal bêta ou stable.");
        var m = PackageVerifier.Verify(directory); RequirePackage(m);
        if (Json.FileHash(SafePaths.Under(directory, "manifest.json")) != expectedHash) throw new PublisherException("Le paquet a changé depuis sa confirmation.");
        var origin = connection.Server + "/" + connection.Owner + "/" + connection.Repository;
        if (m.ForgejoRepository.TrimEnd('/') == origin + ".git") throw new PublisherException("La destination Patch doit être distincte du dépôt source.");
        progress?.Invoke("Vérification du dépôt Patch", 0);
        using var repo = await Request(HttpMethod.Get, "", null, ct);
        if (Text(repo!.RootElement, "full_name") != connection.Owner + "/" + connection.Repository) throw new PublisherException("Cible Forgejo incohérente.");
        var branch = Text(repo.RootElement, "default_branch");
        var archivePath = SafePaths.Under(directory, "private-upload-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            var files = PackageVerifier.PublicFiles(m);
            using (var zip = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            {
                for (var i = 0; i < files.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var entry = zip.CreateEntry(files[i], CompressionLevel.Optimal); entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
                    using var input = File.OpenRead(SafePaths.Under(directory, files[i])); using var output = entry.Open(); await input.CopyToAsync(output, ct);
                    progress?.Invoke("Archivage : " + files[i], 5 + (i + 1) * 25 / files.Count);
                }
            }
            PackageVerifier.Verify(directory);
            if (Json.FileHash(SafePaths.Under(directory, "manifest.json")) != expectedHash) throw new PublisherException("Manifeste modifié pendant l’archivage.");
            using (var zip = ZipFile.OpenRead(archivePath)) foreach (var entry in zip.Entries)
            {
                var expected = entry.FullName == "manifest.json" ? expectedHash : entry.FullName == "release-notes.fr.md" ? m.NotesSha256 : m.Files.Single(f => f.Download == entry.FullName).Sha256;
                using var input = entry.Open();
                if (Convert.ToHexString(await SHA256.HashDataAsync(input, ct)).ToLowerInvariant() != expected) throw new PublisherException("Le contenu a changé pendant l’archivage. Aucun envoi effectué.");
            }
            var archiveHash = Json.FileHash(archivePath); var assetName = "patch-" + m.Version + ".zip";
            var artifact = Json.Bytes(new { schema = "star-seagulls.publisher-artifact/1", version = m.Version, manifestSha256 = expectedHash, archive = assetName, archiveSha256 = archiveHash, channel });
            var prefix = "releases/" + m.Version + "/";
            var metadata = new Dictionary<string, byte[]> { ["manifest.json"] = File.ReadAllBytes(SafePaths.Under(directory, "manifest.json")), ["release-notes.fr.md"] = File.ReadAllBytes(SafePaths.Under(directory, "release-notes.fr.md")), ["artifact.json"] = artifact };
            var contentsPath = "/contents/" + prefix + "manifest.json";
            var tag = "v" + m.Version;
            using var oldTag = await Request(HttpMethod.Get, "/tags/" + Uri.EscapeDataString(tag), null, ct, true);
            using var existing = await Request(HttpMethod.Get, contentsPath + "?ref=" + Uri.EscapeDataString(branch), null, ct, true);
            string commit;
            if (existing == null)
            {
                if (oldTag != null) throw new PublisherException("Tag déjà présent sans métadonnées correspondantes : aucun commit créé.");
                using var created = await Request(HttpMethod.Post, "/contents", new { branch, message = "Publish patch " + m.Version, files = metadata.Select(f => new { operation = "create", path = prefix + f.Key, content = Convert.ToBase64String(f.Value) }).ToArray() }, ct);
                commit = Commit(Text(created!.RootElement.GetProperty("commit"), "sha"));
            }
            else commit = Commit(Text(existing.RootElement, "last_commit_sha"));
            // Read back every metadata byte at the pinned commit, also on retries after a lost response.
            foreach (var file in metadata)
            {
                using var check = await Request(HttpMethod.Get, "/contents/" + prefix + file.Key + "?ref=" + commit, null, ct);
                if (!Convert.FromBase64String(Text(check!.RootElement, "content")).SequenceEqual(file.Value)) throw new PublisherException("Cette version existe avec un autre contenu ou canal. Choisissez une nouvelle version ; aucun remplacement effectué.");
            }
            progress?.Invoke("Métadonnées enregistrées et contrôlées", 45);
            if (oldTag == null) { using var createdTag = await Request(HttpMethod.Post, "/tags", new { tag_name = tag, target = commit, message = "Patch " + m.Version }, ct); }
            else if (Text(oldTag.RootElement.GetProperty("commit"), "sha") != commit) throw new PublisherException("Tag existant sur un autre commit : publication refusée.");
            using var oldRelease = await Request(HttpMethod.Get, "/releases/tags/" + Uri.EscapeDataString(tag), null, ct, true);
            using var createdRelease = oldRelease == null ? await Request(HttpMethod.Post, "/releases", new { tag_name = tag, target_commitish = commit, name = "Patch " + m.Version, body = File.ReadAllText(SafePaths.Under(directory, "release-notes.fr.md")), draft = true, prerelease = channel == "beta", hide_archive_links = true }, ct) : null;
            var release = (oldRelease ?? createdRelease)!.RootElement;
            var id = release.GetProperty("id").GetInt64(); if (id <= 0 || Text(release, "tag_name") != tag || release.GetProperty("prerelease").GetBoolean() != (channel == "beta")) throw new PublisherException("Publication existante incompatible.");
            using var assets = await Request(HttpMethod.Get, $"/releases/{id}/assets", null, ct);
            var matches = assets!.RootElement.EnumerateArray().Where(a => Text(a, "name") == assetName).ToArray();
            if (matches.Length > 1) throw new PublisherException("Plusieurs archives homonymes : réconciliation manuelle requise.");
            if (matches.Length == 0 && !release.GetProperty("draft").GetBoolean()) throw new PublisherException("Publication exposée sans archive attendue : aucune modification automatique.");
            using var upload = matches.Length == 0 ? new MultipartFormDataContent() : null;
            using var archive = matches.Length == 0 ? File.OpenRead(archivePath) : null;
            JsonDocument? uploaded = null;
            try
            {
                if (upload != null)
                {
                    progress?.Invoke("Envoi de l’archive Patch à Forgejo", 55);
                    upload.Add(new MeasuredFileContent(archive!, p => progress?.Invoke("Envoi de l’archive Patch à Forgejo", 55 + p * 19 / 100)), "attachment", assetName);
                    using var response = await Send(HttpMethod.Post, Api($"/releases/{id}/assets?name=" + Uri.EscapeDataString(assetName)), upload, ct);
                    uploaded = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
                }
                var attachment = uploaded?.RootElement ?? matches[0];
                var url = new Uri(Text(attachment, "browser_download_url")); var server = new Uri(connection.Server);
                // Never send the token to an API-supplied foreign host or follow an attachment redirect.
                if (url.Scheme != server.Scheme || url.Authority != server.Authority || url.UserInfo.Length != 0 || !url.AbsolutePath.StartsWith(server.AbsolutePath.TrimEnd('/') + "/attachments/", StringComparison.Ordinal)) throw new PublisherException("Adresse d’archive Forgejo non approuvée. Aucun jeton transmis.");
                progress?.Invoke("Contrôle de l’archive distante", 75);
                using var downloaded = await Send(HttpMethod.Get, url.AbsoluteUri, null, ct);
                using var stream = await downloaded.Content.ReadAsStreamAsync(ct);
                using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[65536]; long received = 0; var length = new FileInfo(archivePath).Length; int n;
                while ((n = await stream.ReadAsync(buffer, ct)) > 0)
                {
                    received += n; if (received > length) throw new PublisherException("Archive Forgejo plus volumineuse que prévu.");
                    hasher.AppendData(buffer, 0, n); progress?.Invoke("Contrôle de l’archive distante", 75 + (int)(received * 19 / length));
                }
                var remoteHash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
                if (remoteHash != archiveHash) throw new PublisherException("Archive Forgejo différente : la publication reste bloquée.");
            }
            finally { uploaded?.Dispose(); }
            PackageVerifier.Verify(directory);
            if (Json.FileHash(SafePaths.Under(directory, "manifest.json")) != expectedHash) throw new PublisherException("Paquet modifié avant annonce.");
            await RequireTag(tag, commit, ct);
            progress?.Invoke("Validation de la publication Forgejo", 95);
            if (release.GetProperty("draft").GetBoolean()) { using var published = await Request(HttpMethod.Patch, $"/releases/{id}", new { draft = false }, ct); }
            using var confirmed = await Request(HttpMethod.Get, $"/releases/{id}", null, ct);
            if (confirmed!.RootElement.GetProperty("draft").GetBoolean() || Text(confirmed.RootElement, "tag_name") != tag || confirmed.RootElement.GetProperty("prerelease").GetBoolean() != (channel == "beta")) throw new PublisherException("Annonce Forgejo non confirmée. Réessayez pour réconcilier son état.");
            await RequireTag(tag, commit, ct);
            var receipt = new ForgejoPublicationReceipt(origin, m.Version, expectedHash, archiveHash, commit, id, channel, DateTimeOffset.UtcNow);
            File.WriteAllBytes(SafePaths.Under(directory, "private-forgejo-receipt.json"), Json.Bytes(receipt));
            progress?.Invoke("Publication Forgejo confirmée", 100); return receipt;
        }
        catch (OperationCanceledException) when (!callerToken.IsCancellationRequested) { throw new AccessFailure("timeout", "Délai total de publication Forgejo dépassé. L’envoi peut être partiel ; réessayez pour réconcilier son état."); }
        finally { if (File.Exists(archivePath)) File.Delete(archivePath); }
    }
    public void Dispose() => http.Dispose();
}

internal sealed class MeasuredFileContent(FileStream input, Action<int> progress) : HttpContent
{
    protected override bool TryComputeLength(out long length) { length = input.Length; return true; }
    protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => SerializeToStreamAsync(stream, context, CancellationToken.None);
    protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct)
    {
        var buffer = new byte[65536]; int n; long sent = 0;
        while ((n = await input.ReadAsync(buffer, ct)) > 0) { await stream.WriteAsync(buffer.AsMemory(0, n), ct); sent += n; progress((int)(sent * 100 / input.Length)); }
    }
}
