using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using StarSeagulls.Publisher;
using StarSeagulls.Publisher.Web;

internal static class PublicationChecks
{
    internal static async Task<int> Run(string root, string? previewFile = null)
    {
        var count = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL publication: " + name); count++; Console.WriteLine("PASS publication: " + name); }
        async Task Reject(Func<Task> action, string name) { try { await action(); } catch (PublisherException) { Check(true, name); return; } throw new Exception("Expected rejection: " + name); }
        var output = Path.Combine(root, "publication-packages"); var directory = Path.Combine(output, "fixture-beta.1");
        Directory.CreateDirectory(Path.Combine(directory, "payload/data"));
        File.WriteAllText(Path.Combine(directory, "payload/data/test.xml"), "synthetic patch bytes");
        File.WriteAllText(Path.Combine(directory, "release-notes.fr.md"), "Synthetic notes");
        var sha = Json.FileHash(Path.Combine(directory, "payload/data/test.xml"));
        var m = new PatchManifest(PackageVerifier.ReferenceSchema, "client", "fixture-beta.1", 1, 1, null,
            "http://10.0.0.7:3000/forgejo/Star-Seagulls-Game.git", new('b', 40), null,
            [new("data/test.xml", "shared", "add", new FileInfo(Path.Combine(directory, "payload/data/test.xml")).Length, sha, null, "payload/data/test.xml")],
            [new("data/test.xml", "shared", null, [sha])], [], Json.FileHash(Path.Combine(directory, "release-notes.fr.md")),
            new(new("forgejo", new('a', 40), new('a', 64)), new("forgejo", new('b', 40), new('b', 64))));
        var manifestPath = Path.Combine(directory, "manifest.json"); File.WriteAllBytes(manifestPath, Json.Bytes(m));
        File.WriteAllText(Path.Combine(directory, "private-report.json"), "never distribute");
        File.WriteAllText(Path.Combine(directory, "unrelated-secret.txt"), "never distribute");
        var hash = Json.FileHash(manifestPath); PackageVerifier.Verify(directory);
        var config = new ForgejoConnection("http://fixture.invalid", "fixture", "patch");
        var fixture = new PublicationFixture(config);
        var percents = new List<int>();
        using (var publisher = new ForgejoPublisher(config, ForgejoAuthorization.Token("synthetic-write-token"), fixture.Handler()))
        {
            fixture.FailAfterUpload = true;
            await Reject(() => publisher.Publish(directory, hash, "beta"), "lost upload response leaves release unpublished");
            Check(fixture.Draft && fixture.Archive != null, "partial archive upload retained behind draft release");
            var receipt = await publisher.Publish(directory, hash, "beta", (_, p) => percents.Add(p));
            Check(!fixture.Draft && receipt.ManifestSha256 == hash && fixture.Commits == 1 && fixture.Uploads == 1, "retry reconciles same commit tag and archive without duplicates");
            Check(percents.SequenceEqual(percents.Order()) && percents[0] == 0 && percents[^1] == 100, "Forgejo progression is bounded and monotonic across full operation");
            using var zip = new ZipArchive(new MemoryStream(fixture.Archive!));
            Check(zip.Entries.Select(e => e.FullName).Order().SequenceEqual(PackageVerifier.PublicFiles(m).Order()), "ZIP contains exactly public whitelist, no private reports or unrelated files");
            await publisher.Publish(directory, hash, "beta");
            Check(fixture.Commits == 1 && fixture.Uploads == 1 && fixture.Announcements == 1, "confirmed publication retry is idempotent");
            await Reject(() => publisher.Publish(directory, hash, "stable"), "existing version cannot silently change its channel");
            fixture.Archive = Encoding.UTF8.GetBytes("corrupted remote bytes");
            await Reject(() => publisher.Publish(directory, hash, "beta"), "remote archive mutation detected");
        }
        Check(fixture.AuthorizationHeaders.All(v => v == "token synthetic-write-token"), "all API and archive requests use scoped token without username");
        var foreign = new PublicationFixture(config) { ForeignDownload = true };
        using (var publisher = new ForgejoPublisher(config, ForgejoAuthorization.Token("synthetic-write-token"), foreign.Handler()))
        { await Reject(() => publisher.Publish(directory, hash, "beta"), "foreign attachment URL rejected before token can leave host"); Check(foreign.ForeignRequests == 0, "no request sent to foreign attachment host"); }
        var statusFixture = new PublicationFixture(config) { Status = HttpStatusCode.Forbidden };
        using (var publisher = new ForgejoPublisher(config, ForgejoAuthorization.Token("synthetic-write-token"), statusFixture.Handler()))
        { try { await publisher.Publish(directory, hash, "beta"); throw new Exception("Expected permission error"); } catch (AccessFailure ex) { Check(ex.Kind == "permission", "write permission refusal distinguished from connection failure"); } }
        var modifiedFixture = new PublicationFixture(config) { Tag = new('c', 40) };
        using (var publisher = new ForgejoPublisher(config, ForgejoAuthorization.Token("synthetic-write-token"), modifiedFixture.Handler()))
            await Reject(() => publisher.Publish(directory, hash, "beta"), "preexisting tag on another commit never overwritten");
        var movedTag = new PublicationFixture(config) { ChangeTagAfterUpload = true };
        using (var publisher = new ForgejoPublisher(config, ForgejoAuthorization.Token("synthetic-write-token"), movedTag.Handler()))
        { await Reject(() => publisher.Publish(directory, hash, "beta"), "tag moved during upload prevents publication confirmation"); Check(movedTag.Draft && movedTag.Announcements == 0, "moved tag leaves release hidden"); }

        // Full Web command boundary, using the existing immutable package viewer and a local transport.
        var profile = Path.Combine(root, "publication-web-profile"); Directory.CreateDirectory(profile);
        var draft = new WebDraft("star-seagulls.publisher-web/1", 3, "forgejo", "forgejo", "", "", "", 0, m.Version, "", output, "", true, 1, [], null, null, null, false);
        File.WriteAllBytes(Path.Combine(profile, "draft.json"), Json.Bytes(draft));
        using var workspace = new Workspace(profile);
        async Task<JsonElement> Run(string action, object data, bool success = true)
        {
            workspace.Start(new(action, JsonSerializer.SerializeToElement(data)));
            var limit = DateTime.UtcNow.AddSeconds(15);
            while (workspace.State().GetProperty("busy").GetBoolean() && DateTime.UtcNow < limit) await Task.Delay(20);
            var state = workspace.State();
            if (state.GetProperty("busy").GetBoolean() || (state.GetProperty("error").GetString() == "") != success) throw new Exception(action + ": " + state.GetProperty("error").GetString());
            return state;
        }
        await Run("recover-draft", new { }); await Run("packages", new { }); await Run("open-package", new { directory });
        await Run("publication-confirm", new { confirmed = true }, false);
        Check(true, "Web publication cannot execute without a reviewed plan");
        var webFixture = new PublicationFixture(config);
        workspace.CreateClient = (c, a) => new(c, a, webFixture.Handler());
        workspace.CreatePublisher = (c, a) => new(c, a, webFixture.Handler());
        await Run("publication-access", new { repository = config.Server + "/fixture/patch", token = true, secret = "synthetic-write-token", remember = false });
        if (previewFile != null)
        {
            var quit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var host = await LoopbackHost.Start(workspace, () => quit.SetResult());
            File.WriteAllBytes(previewFile, Json.Bytes(new { url = host.LaunchUrl, directory, profile }));
            _ = PreviewJournal.Append(workspace, quit.Task);
            await quit.Task; return count;
        }
        var reviewed = await Run("publication-review", new { kind = "forgejo", channel = "beta" });
        Check(webFixture.Commits == 0 && webFixture.Uploads == 0, "Web review performs no remote mutation");
        webFixture.Status = HttpStatusCode.Forbidden;
        var denied = await Run("publication-review", new { kind = "forgejo", channel = "beta" }, false);
        Check(!denied.GetProperty("publicationAccessVerified").GetBoolean() && denied.GetProperty("errorKind").GetString() == "permission", "lost destination permission removes its validation without a false connected state");
        webFixture.Status = null;
        reviewed = await Run("publication-review", new { kind = "forgejo", channel = "beta" });
        var reviewId = reviewed.GetProperty("publicationReview").GetProperty("id").GetString();
        await Run("publication-confirm", new { reviewId, confirmed = false }, false);
        Check(webFixture.Commits == 0, "Web confirmation boolean required");
        var publishedState = await Run("publication-confirm", new { reviewId, confirmed = true });
        Check(publishedState.GetProperty("publicationStatus").GetProperty("forgejo").GetProperty("manifestSha256").GetString() == hash, "Web receipt displays publication of exact viewed package");
        await Run("publication-confirm", new { reviewId, confirmed = true }, false);
        Check(webFixture.Commits == 1 && webFixture.Uploads == 1, "consumed review cannot execute again");
        var previous = await workspace.ReadRemotePrevious(m.ForgejoRepository, m.Sources!.Baseline.Identity, m.Sources.Baseline.InventorySha256, "fixture-beta.2");
        Check(previous != null && Json.FileHash(previous) == hash, "published predecessor read from pinned Forgejo metadata without copying payload");
        await Reject(() => workspace.ReadRemotePrevious(m.ForgejoRepository, m.Sources.Baseline.Identity, m.Sources.Baseline.InventorySha256, m.Version), "already published version rejected by remote history");
        await Reject(() => workspace.ReadRemotePrevious(m.ForgejoRepository, new('e', 40), m.Sources.Baseline.InventorySha256, "fixture-beta.2"), "different baseline cannot silently discard published history");
        var empty = new PublicationFixture(config);
        workspace.CreateClient = (c, a) => new(c, a, empty.Handler()); workspace.CreatePublisher = (c, a) => new(c, a, empty.Handler());
        Check(await workspace.ReadRemotePrevious(m.ForgejoRepository, m.Sources.Baseline.Identity, m.Sources.Baseline.InventorySha256, "fixture-beta.2") == null && empty.Commits == 0, "complete empty remote history determines first package without manual declaration");
        webFixture.Files.Remove("releases/fixture-beta.1/artifact.json");
        workspace.CreateClient = (c, a) => new(c, a, webFixture.Handler()); workspace.CreatePublisher = (c, a) => new(c, a, webFixture.Handler());
        await Reject(() => workspace.ReadRemotePrevious(m.ForgejoRepository, m.Sources.Baseline.Identity, m.Sources.Baseline.InventorySha256, "fixture-beta.2"), "missing remote provenance is a blocker, never proof of a first package");

        var privateRoot = Path.Combine(root, "private-publication-settings"); Directory.CreateDirectory(privateRoot);
        string FileAt(string name) => Path.Combine(privateRoot, name);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        File.WriteAllText(FileAt("signing.pem"), key.ExportECPrivateKeyPem()); File.WriteAllText(FileAt("ssh-key"), "synthetic adapter key, never used for SSH");
        File.WriteAllText(FileAt("contract.txt"), "Synthetic contract, never a production adoption");
        var adoption = new Adoption("star-seagulls.publisher-adoption/1", Json.FileHash(FileAt("contract.txt")), "fixture", "fixture", "fixture", new('a', 64), "fixture-key", key.ExportSubjectPublicKeyInfoPem(), "fixture-reviewer");
        File.WriteAllBytes(FileAt("adoption.json"), Json.Bytes(adoption));
        void Approval(string channel) => File.WriteAllBytes(FileAt("approval.json"), Json.Bytes(new PublicationApproval(hash, channel, 1, "fixture-reviewer")));
        Approval("beta");
        var settings = new WebsitePublicationSettings(FileAt("contract.txt"), FileAt("adoption.json"), FileAt("approval.json"), FileAt("signing.pem"), FileAt("ssh-key"));
        File.WriteAllBytes(FileAt("settings.json"), Json.Bytes(settings));
        var transport = new SandboxTransport(Path.Combine(root, "synthetic-website-distribution"));
        workspace.CreateTransport = _ => transport;
        await Run("website-profile",new {name="Synthetic Web",contractFile=settings.ContractFile,adoptionFile=settings.AdoptionFile,approvalFile=settings.ApprovalFile,signingKeyFile=settings.SigningKeyFile,sshKeyFile=settings.SshKeyFile});
        reviewed = await Run("publication-review", new { kind = "website", channel = "beta" });
        Check(File.Exists(Path.Combine(profile,"website-generated-settings.json")),"normal Web review uses saved profile without manually editing JSON");
        reviewId = reviewed.GetProperty("publicationReview").GetProperty("id").GetString();
        File.AppendAllText(FileAt("contract.txt"), " changed");
        await Run("publication-confirm", new { reviewId, confirmed = true }, false);
        Check(transport.UploadCount == 0, "contract change after confirmation blocks all transfers");
        File.WriteAllText(FileAt("contract.txt"), "Synthetic contract, never a production adoption");
        reviewed = await Run("publication-review", new { kind = "website", channel = "beta", settings = FileAt("settings.json") });
        reviewId = reviewed.GetProperty("publicationReview").GetProperty("id").GetString();
        var distributed = await Run("publication-confirm", new { reviewId, confirmed = true });
        var beta = Json.Read<PublicationReceipt>(Path.Combine(directory, "private-receipt-beta-1.json"));
        Check(distributed.GetProperty("publicationStatus").GetProperty("website").GetArrayLength() == 1 && transport.UploadCount == PackageVerifier.PublicFiles(m).Count + 1, "Web beta distribution uses existing signed engine and public whitelist");
        Approval("stable");
        await Run("publication-review", new { kind = "website", channel = "stable", settings = FileAt("settings.json") }, false);
        Check(true, "stable prerequisite rejected before any remote transfer");
        var acceptance = new Acceptance(hash, beta.IndexSha256, "fixture", "fixture", "fixture", "fixture", "fixture", "fixture", "fixture-reviewer");
        File.WriteAllBytes(FileAt("acceptance.json"), Json.Bytes(acceptance));
        File.WriteAllBytes(FileAt("settings.json"), Json.Bytes(settings with { AcceptanceFile = FileAt("acceptance.json"), BetaReceiptFile = Path.Combine(directory, "private-receipt-beta-1.json") }));
        reviewed = await Run("publication-review", new { kind = "website", channel = "stable", settings = FileAt("settings.json") });
        reviewId = reviewed.GetProperty("publicationReview").GetProperty("id").GetString();
        distributed = await Run("publication-confirm", new { reviewId, confirmed = true });
        Check(distributed.GetProperty("publicationStatus").GetProperty("website").GetArrayLength() == 2 && transport.UploadCount == PackageVerifier.PublicFiles(m).Count + 1, "stable promotes exact distributed beta without duplicating payload upload");
        Check(!distributed.GetRawText().Contains("synthetic-write-token") && !distributed.GetRawText().Contains("PRIVATE KEY"), "Web state and logs contain neither tokens nor signing key");
        return count;
    }
}

internal sealed class PublicationFixture(ForgejoConnection config)
{
    internal readonly Dictionary<string, byte[]> Files = [];
    internal readonly List<string?> AuthorizationHeaders = [];
    internal int Commits, Uploads, Announcements, ForeignRequests;
    internal bool Draft = true, Release, FailAfterUpload, ForeignDownload, ChangeTagAfterUpload;
    internal HttpStatusCode? Status;
    internal string? Tag;
    internal byte[]? Archive;
    private const string Commit = "dddddddddddddddddddddddddddddddddddddddd";
    internal HttpMessageHandler Handler() => new HandlerImpl(this, config);
    private sealed class HandlerImpl(PublicationFixture f, ForgejoConnection config) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            f.AuthorizationHeaders.Add(req.Headers.Authorization?.ToString());
            HttpResponseMessage Reply(object? value, HttpStatusCode code = HttpStatusCode.OK) => new(code) { Content = new ByteArrayContent(Json.Bytes(value)) };
            if (req.RequestUri!.Host != "fixture.invalid") { f.ForeignRequests++; return Reply(null, HttpStatusCode.BadRequest); }
            if (f.Status is { } status) return Reply(null, status);
            var path = req.RequestUri.AbsolutePath;
            if (path == "/attachments/fixture") return new(HttpStatusCode.OK) { Content = new ByteArrayContent(f.Archive!) };
            path = path[("/api/v1/" + config.RepoPath).Length..];
            object Attachment() => new { name = "patch-fixture-beta.1.zip", browser_download_url = f.ForeignDownload ? "http://foreign.invalid/attachments/fixture" : config.Server + "/attachments/fixture" };
            object Release() => new { id = 1, tag_name = "vfixture-beta.1", prerelease = true, draft = f.Draft, name = "Patch fixture-beta.1", body = "Synthetic notes", published_at = "2026-12-01T10:00:00Z" };
            if (path == "") return Reply(new { full_name = "fixture/patch", default_branch = "main" });
            if (path == "/contents" && req.Method == HttpMethod.Post)
            {
                using var body = JsonDocument.Parse(await req.Content!.ReadAsByteArrayAsync(ct));
                foreach (var file in body.RootElement.GetProperty("files").EnumerateArray()) f.Files.Add(file.GetProperty("path").GetString()!, Convert.FromBase64String(file.GetProperty("content").GetString()!));
                f.Commits++; return Reply(new { commit = new { sha = Commit } });
            }
            if (path.StartsWith("/contents/")) return f.Files.TryGetValue(path[10..], out var bytes) ? Reply(new { content = Convert.ToBase64String(bytes), last_commit_sha = Commit }) : Reply(null, HttpStatusCode.NotFound);
            if (path.StartsWith("/tags/")) return f.Tag == null ? Reply(null, HttpStatusCode.NotFound) : Reply(new { name = "vfixture-beta.1", commit = new { sha = f.Tag } });
            if (path == "/tags") { f.Tag = Commit; return Reply(new { }); }
            if (path.StartsWith("/releases/tags/")) return f.Release ? Reply(Release()) : Reply(null, HttpStatusCode.NotFound);
            if (path == "/releases")
            {
                if (req.Method == HttpMethod.Get) return Reply(f.Release && !f.Draft && req.RequestUri.Query.Contains("page=1&") ? new[] { Release() } : Array.Empty<object>());
                f.Release = true; return Reply(Release());
            }
            if (path == "/releases/1/assets")
            {
                if (req.Method == HttpMethod.Get) return Reply(f.Archive == null ? Array.Empty<object>() : new[] { Attachment() });
                var multipart = (MultipartFormDataContent)req.Content!;
                f.Archive = await multipart.Single().ReadAsByteArrayAsync(ct); f.Uploads++;
                if (f.ChangeTagAfterUpload) f.Tag = new('e', 40);
                if (f.FailAfterUpload) { f.FailAfterUpload = false; throw new HttpRequestException("synthetic interrupted upload response"); }
                return Reply(Attachment());
            }
            if (path == "/releases/1") { if (req.Method == HttpMethod.Patch) { f.Draft = false; f.Announcements++; } return Reply(Release()); }
            throw new Exception("Unexpected publication request " + req.Method + " " + path);
        }
    }
}
