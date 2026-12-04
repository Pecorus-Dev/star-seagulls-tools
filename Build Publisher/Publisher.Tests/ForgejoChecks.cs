using System.Net;
using System.Text;
using StarSeagulls.Publisher;

internal static class ForgejoChecks
{
    private sealed class Replies(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { ct.ThrowIfCancellationRequested(); return Task.FromResult(reply(request)); }
    }
    private static HttpResponseMessage Ok(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    private static string Release(long id, string tag = "v1", string notes = "source notes", bool draft = false, bool prerelease = false) =>
        System.Text.Json.JsonSerializer.Serialize(new { id, name = "Fixture", tag_name = tag, body = notes, draft, prerelease, published_at = "2026-01-01T00:00:00Z" });
    public static async Task<int> Run(string root, string repo, string baseline, string candidate)
    {
        var checks = 0;
        void Check(bool yes, string name) { if (!yes) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS " + name); }
        async Task Reject(Func<Task> run, string name) { try { await run(); } catch (Exception ex) when (ex is PublisherException or OperationCanceledException) { Check(true, name); return; } throw new Exception("FAIL expected rejection " + name); }
        const string fixtureOrigin = "ssh://git@forgejo.invalid:222/fixture/game.git";
        var c = new ForgejoConnection("https://forgejo.invalid/", "fixture", "game").Validate();
        SshRepositoryIdentity.Verify(c, "fixture/game", "git@forgejo.invalid:fixture/game.git", fixtureOrigin);
        Check(true, "SCP-style advertised URL accepted on known API server despite external SSH port");
        SshRepositoryIdentity.Verify(c, "fixture/game", "ssh://git@container.invalid:22/fixture/game.git", fixtureOrigin);
        Check(true, "internal SSH route metadata accepted only with known API host and matching repository");
        Check(SshRepositoryIdentity.Parse("git@forgejo.invalid:fixture/game.git") == SshRepositoryIdentity.Parse("ssh://git@FORGEJO.invalid:22/fixture/game"), "equivalent SSH URL forms normalize to one identity");
        await Reject(() => Task.Run(() => SshRepositoryIdentity.Verify(c, "fixture/other", fixtureOrigin, fixtureOrigin)), "API repository name must match both selection and expected game");
        await Reject(() => Task.Run(() => SshRepositoryIdentity.Verify(c, "fixture/game", "git@forgejo.invalid:fixture/other.git", fixtureOrigin)), "same API host cannot excuse another advertised repository");
        await Reject(() => Task.Run(() => SshRepositoryIdentity.Verify(c with { Server = "https://unrelated.invalid" }, "fixture/game", "git@another.invalid:fixture/game.git", fixtureOrigin)), "unknown API and SSH host combination rejected");
        await Reject(() => Task.Run(() => SshRepositoryIdentity.Verify(c, "fixture/game", "ssh://root@forgejo.invalid:222/fixture/game.git", fixtureOrigin)), "different SSH user rejected");
        var tagged = new ForgejoRelease(8, "Fixture", "v1", "", DateTimeOffset.UtcNow, false);
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("{\"name\":\"v1\",\"commit\":{\"sha\":\"" + candidate + "\"}}")))) { await client.EnsureTagCommit(tagged, candidate); Check(true, "API tag commit matches exact Git content"); }
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("{\"name\":\"v1\",\"commit\":{\"sha\":\"" + baseline + "\"}}")))) await Reject(() => client.EnsureTagCommit(tagged, candidate), "API Git commit disagreement blocks preparation");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("{\"name\":\"other-tag\",\"commit\":{\"sha\":\"" + candidate + "\"}}")))) await Reject(() => client.EnsureTagCommit(tagged, candidate), "API cannot substitute another tag with the same commit");
        Check(ForgejoConnection.FromAddress("192.168.50.10:3000", "fixture", "game").Server == "http://192.168.50.10:3000", "local host and port accepted without protocol and displayed as HTTP");
        Check(ForgejoConnection.FromAddress("forgejo.invalid", "fixture", "game").Server == "https://forgejo.invalid", "public hostname without protocol defaults to HTTPS");
        var pasted = ForgejoConnection.FromAddress("https://forgejo.invalid/base/team/game/releases/tag/v1", "other", "other");
        Check(pasted == new ForgejoConnection("https://forgejo.invalid/base", "team", "game"), "pasted repository or release URL supplies owner and repository");
        await Reject(() => Task.Run(() => ForgejoConnection.FromAddress("https://user:password@forgejo.invalid/team/game", "fixture", "game")), "pasted URL cannot embed credentials");
        var basic = ForgejoAuthorization.Password("fixture-user", "fixture-password:with-colon");
        var restoredAccess = ForgejoAuthorization.FromWindows(basic.ForWindows());
        Check(restoredAccess.IsPassword && restoredAccess.User == basic.User && restoredAccess.Secret == basic.Secret, "password access round trips through Windows credential material");
        Check(ForgejoAuthorization.FromWindows("legacy-token").Header()?.ToString() == "token legacy-token", "previous token access remains compatible");
        Check(!Encoding.UTF8.GetString(Json.Bytes(basic)).Contains(basic.Secret) && !basic.ToString().Contains(basic.Secret), "password is excluded from JSON projection and diagnostics");
        using (var client = new ForgejoClient(c, basic, new Replies(request =>
        {
            var header = request.Headers.Authorization; var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(header!.Parameter!));
            Check(header.Scheme == "Basic" && decoded == basic.User + ":" + basic.Secret && !request.RequestUri!.AbsoluteUri.Contains(basic.User), "username and password travel in Basic authorization only");
            return Ok("[]");
        }))) Check((await client.Releases()).Count == 0, "publication reader supports password authentication");
        Check(c.Server == "https://forgejo.invalid" && c.CredentialTarget != (c with { Repository = "other" }).CredentialTarget, "credential identity bound to normalized server and repository");
        await Reject(() => Task.Run(() => new ForgejoConnection("https://user:password@fixture.invalid", "fixture", "game").Validate()), "credential-bearing server URL rejected");
        await Reject(() => Task.Run(() => new ForgejoConnection("https://fixture.invalid/?access_token=secret", "fixture", "game").Validate()), "query token cannot enter connection settings");
        var visited = new List<string>();
        using (var client = new ForgejoClient(c, "fixture-token", new Replies(request =>
        {
            Check(request.Headers.Authorization?.ToString() == "token fixture-token" && !request.RequestUri!.Query.Contains("token"), "API authorization travels only in header");
            var path = request.RequestUri!.PathAndQuery; visited.Add(path);
            if (path == "/api/v1/version") return Ok("{\"version\":\"15.0.3\"}");
            if (path == "/api/v1/repos/fixture/game") return Ok(System.Text.Json.JsonSerializer.Serialize(new { full_name = "fixture/game", ssh_url = fixtureOrigin }));
            if (path.Contains("page=1&")) return Ok("[" + Release(1) + "," + Release(2, draft: true) + "]");
            if (path.Contains("page=2&")) return Ok("[" + Release(3, "v2-beta", prerelease: true) + "]");
            if (path.Contains("page=3&")) return Ok("[]");
            return Ok(Release(1));
        })))
        {
            Check((await client.TestConnection(fixtureOrigin)).Version == "15.0.3", "API identity and exact SSH origin checked");
            var releases = await client.Releases();
            Check(releases.Count == 2 && releases.Single(r => r.Id == 3).Prerelease && visited.Any(p => p.Contains("page=3&")), "all pages loaded including short pages and prereleases excluding drafts");
            await client.EnsureUnchanged(releases.Single(r => r.Id == 1)); Check(true, "unchanged publication accepted");
        }
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("[]")))) Check((await client.Releases()).Count == 0, "empty release catalog accepted without automatic selection");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("[" + Release(1) + "]")))) await Reject(async () => await client.Releases(), "repeated page never reported as complete");
        using (var client = new ForgejoClient(c, "", new Replies(r => r.RequestUri!.Query.Contains("page=1&") ? Ok("[" + Release(1) + "]") : new(HttpStatusCode.ServiceUnavailable)))) await Reject(async () => await client.Releases(), "interrupted pagination fails without a partial catalog");
        using (var client = new ForgejoClient(c, "", new Replies(_ => new(HttpStatusCode.Forbidden)))) await Reject(async () => await client.Releases(), "read access refused gives a blocker");
        using (var client = new ForgejoClient(c, "", new Replies(_ => new(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://other.invalid/") } }))) await Reject(async () => await client.Releases(), "redirect response is rejected");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("broken json")))) await Reject(async () => await client.Releases(), "invalid API JSON rejected");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("{}")))) await Reject(async () => await client.Releases(), "non-list catalog rejected");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("[]")))) await Reject(async () => await client.TestConnection(fixtureOrigin), "non-object server identity rejected");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("[" + Release(1) + "," + Release(1) + "]")))) await Reject(async () => await client.Releases(), "duplicate release identity rejected");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("[{}]")))) await Reject(async () => await client.Releases(), "incompatible release schema rejected");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok(new string(' ', 4 * 1024 * 1024 + 1))))) await Reject(async () => await client.Releases(), "oversized API body rejected");
        var selected = new ForgejoRelease(1, "Fixture", "v1", "source notes", DateTimeOffset.Parse("2026-01-01T00:00:00Z"), false);
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok(Release(1, notes: "modified"))))) await Reject(() => client.EnsureUnchanged(selected), "changed publication notes require explicit review");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok(Release(1, tag: "different"))))) await Reject(() => client.EnsureUnchanged(selected), "publication retargeted to another tag rejected");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok(Release(1, draft: true))))) await Reject(() => client.EnsureUnchanged(selected), "publication reverted to draft rejected");
        using (var client = new ForgejoClient(c, "", new Replies(_ => new(HttpStatusCode.NotFound)))) await Reject(() => client.EnsureUnchanged(selected), "deleted publication rejected");
        using (var client = new ForgejoClient(c, "", new Replies(r => r.RequestUri!.AbsolutePath.EndsWith("version") ? Ok("{\"version\":\"fixture\"}") : Ok("{\"full_name\":\"fixture/game\",\"ssh_url\":\"ssh://other.invalid/game\"}")))) await Reject(async () => await client.TestConnection(fixtureOrigin), "API cannot select a different Git repository");
        using (var cancelled = new CancellationTokenSource())
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("[]")))) { cancelled.Cancel(); await Reject(async () => await client.Releases(cancelled.Token), "cancelled catalog cannot become current"); }

        var source = new GitSource(repo); var selection = new ReleaseSelection(c, selected, null, DateTimeOffset.UtcNow);
        var originalTag = new BaselineSelection("refs/publisher/tags/baseline/fixture-original", baseline);
        var originalRefs = new RefreshedSources(repo, DateTimeOffset.UtcNow, [new(originalTag.Reference, baseline), new("refs/publisher/tags/v1", candidate), new("refs/remotes/origin/main", candidate)]);
        Check(BaselineChoices.From(originalRefs).Count == 1, "baseline selector excludes game tags and branches");
        Check(BaselineChoices.Verify(originalRefs, originalTag) == baseline, "selected original tag freezes exact fetched commit");
        await Reject(() => Task.Run(() => BaselineChoices.Verify(originalRefs, null)), "manual baseline text cannot replace an explicit tag choice");
        await Reject(() => Task.Run(() => BaselineChoices.Verify(originalRefs, originalTag with { Commit = candidate })), "moved original tag rejected without explicit reselection");
        await Reject(() => Task.Run(() => BaselineChoices.Verify(originalRefs with { Candidates = [] }, originalTag)), "deleted original tag rejected");
        await Reject(() => Task.Run(() => BaselineChoices.Verify(originalRefs, new("refs/publisher/tags/v1", candidate))), "game release tag cannot masquerade as original baseline");
        var refs = new RefreshedSources(repo, DateTimeOffset.UtcNow, [new("refs/publisher/tags/v1", candidate)]);
        Check(ReleaseBinding.Pin(source, refs, baseline, selection).CandidateCommit == candidate, "publication resolves its exact fetched tag to the pinned commit");
        await Reject(() => Task.Run(() => ReleaseBinding.Pin(source, refs with { Candidates = [new("refs/remotes/origin/main", candidate)] }, baseline, selection)), "branch reachability alone cannot prove publication tag");
        await Reject(() => Task.Run(() => ReleaseBinding.Pin(source, refs, baseline, selection with { Commit = baseline })), "moved publication tag cannot change saved candidate");
        var draft = new PreparationDraft { Release = selection with { Commit = candidate }, Baseline = originalTag }; draft.Fields["notesText"] = "my edited notes";
        var store = new DraftStore(Path.Combine(root, "forgejo-draft")); store.Save(draft.Capture()); var restored = PreparationDraft.Restore(store.Load());
        Check(restored.Release == draft.Release && restored.Fields["notesText"] == "my edited notes" && restored.AvailableThrough == 0, "release provenance and edited notes resume without trusting prior verification");
        Check(restored.Baseline == originalTag, "original baseline tag and commit survive draft restart");
        var legacy = draft.Capture() with { Schema = "star-seagulls.publisher-preparation/1", Release = null };
        Check(PreparationDraft.Restore(legacy).Release == null && PreparationDraft.Restore(legacy).Fields["notesText"] == "my edited notes", "legacy drafts retain notes and require explicit publication association");
        Check(!Encoding.UTF8.GetString(Json.Bytes(draft.Capture())).Contains("fixture-token"), "draft contains no API authorization");
        var repoReads = new List<string>();
        using (var client = new ForgejoClient(c, "fixture-token", new Replies(request =>
        {
            repoReads.Add(request.RequestUri!.PathAndQuery);
            return Ok(request.RequestUri.Query.Contains("page=1&") ? "[{\"owner\":{\"login\":\"fixture\"},\"name\":\"game\",\"full_name\":\"fixture/game\",\"ssh_url\":\"git@fixture.invalid:fixture/game.git\"}]" : "[]");
        })))
        {
            var repositories = await client.Repositories();
            Check(repositories.Single().Owner == "fixture" && repositories.Single().Name == "game", "repository list fills owner and name from API");
            Check(repoReads.Count == 2 && repoReads.All(p => p.StartsWith("/api/v1/user/repos?", StringComparison.Ordinal)), "repository refresh never loads publications or Git content");
        }
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("[{\"name\":\"bad\"}]")))) await Reject(async () => await client.Repositories(), "incomplete repository metadata rejected");
        using (var client = new ForgejoClient(c, "", new Replies(_ => new(HttpStatusCode.Unauthorized)))) await Reject(async () => await client.Repositories(), "repository browsing rejects invalid login");
        using (var client = new ForgejoClient(c, "", new Replies(_ => Ok("[{\"owner\":{\"login\":\"fixture\"},\"name\":\"game\",\"full_name\":\"fixture/game\",\"ssh_url\":\"git@fixture.invalid:fixture/game.git\"}]")))) await Reject(async () => await client.Repositories(), "repeated repository pages cannot become a valid partial list");
        return checks;
    }
}
