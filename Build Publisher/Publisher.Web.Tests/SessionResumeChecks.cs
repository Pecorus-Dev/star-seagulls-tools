using System.Net;
using System.Text.Json;
using StarSeagulls.Publisher;
using StarSeagulls.Publisher.Web;

internal static class SessionResumeChecks
{
    internal static async Task<int> Run(string root)
    {
        var checks = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL session/resume: " + name); checks++; Console.WriteLine("PASS session/resume: " + name); }
        async Task<JsonElement> Run(Workspace workspace, string action, object data, bool success = true)
        {
            workspace.Start(new(action, JsonSerializer.SerializeToElement(data)));
            var until = DateTime.UtcNow.AddSeconds(25);
            while (workspace.State().GetProperty("busy").GetBoolean() && DateTime.UtcNow < until) await Task.Delay(20);
            var state = workspace.State();
            if (state.GetProperty("busy").GetBoolean() || (state.GetProperty("error").GetString() == "") != success) throw new Exception("Session command " + action + ": " + state.GetProperty("error").GetString());
            return state;
        }
        var source = new ForgejoConnection("http://session.invalid", "fixture", "game");
        var destination = source with { Repository = "patch" };
        var settings = Path.Combine(root, "session-startup"); Directory.CreateDirectory(settings);
        File.WriteAllBytes(Path.Combine(settings, "forgejo-connection.json"), Json.Bytes(source));
        File.WriteAllBytes(Path.Combine(settings, "forgejo-publication-access.json"), Json.Bytes(new PublicationAccessSettings(destination, "", "token")));
        var fixture = new SessionFixture();
        using (var workspace = new Workspace(settings))
        {
            workspace.CreateClient = (c, a) => new(c, a, fixture.Handler());
            workspace.ReadCredential = _ => "token synthetic-session-token";
            workspace.VerifyTools = () => throw new Exception("Startup must not need Git");
            workspace.BeginStartupChecks();
            while (workspace.State().GetProperty("startupChecking").GetBoolean()) await Task.Delay(20);
            var state = workspace.State();
            Check(state.GetProperty("verifiedAccessCount").GetInt32() == 2 && state.GetProperty("home").GetBoolean(), "both remembered accesses checked before starting a publication");
            Check(fixture.Requests.Count == 3 && fixture.Requests.All(r => r.Method == HttpMethod.Get) && fixture.Requests.All(r => !r.Path.Contains("/git/")), "startup only reads repository API, without Git LFS or writes");
            Check(!state.GetRawText().Contains("synthetic-session-token"), "startup token never enters state or journal");
            await Run(workspace, "new", new { name = "Ready session" });
            Check(workspace.State().GetProperty("connected").GetBoolean() && fixture.Requests.Count == 3, "new publication reuses verified access without a second sign-in");
        }
        fixture = new SessionFixture { PublicationStatus = HttpStatusCode.Forbidden };
        using (var workspace = new Workspace(settings))
        {
            workspace.CreateClient = (c, a) => new(c, a, fixture.Handler()); workspace.ReadCredential = _ => "token synthetic-session-token";
            workspace.BeginStartupChecks(); while (workspace.State().GetProperty("startupChecking").GetBoolean()) await Task.Delay(20);
            var state = workspace.State();
            Check(state.GetProperty("verifiedAccessCount").GetInt32() == 1 && state.GetProperty("connected").GetBoolean() && state.GetProperty("error").GetString() == "", "destination denied at launch does not block source reading or local work");
            Check(state.GetProperty("publicationAccessStatus").GetString()!.Contains("403"), "startup rights failure stays explicit and separate from connectivity");
        }
        fixture = new SessionFixture { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        using (var workspace = new Workspace(settings))
        {
            workspace.CreateClient = (c, a) => new(c, a, fixture.Handler()); workspace.ReadCredential = _ => "token synthetic-session-token";
            workspace.BeginStartupChecks();
            await Run(workspace, "new", new { name = "Local work during startup" });
            await Run(workspace, "source-settings", new { baselineMode = "local", candidateMode = "local", remember = false });
            Check(workspace.State().GetProperty("startupChecking").GetBoolean() && workspace.State().GetProperty("error").GetString() == "", "slow startup connection never blocks creation or local source settings");
            fixture.Hold.SetResult();
            while (workspace.State().GetProperty("startupChecking").GetBoolean()) await Task.Delay(20);
        }

        foreach (var target in new[] { "content", "version", "report-empty", "report-verified", "prepared" })
        {
            var folder = Path.Combine(root, "resume-" + target); var original = Path.Combine(folder, "original"); var modified = Path.Combine(folder, "modified"); var profile = Path.Combine(folder, "profile"); var output = Path.Combine(folder, "packages");
            foreach (var input in new[] { original, modified })
            {
                Directory.CreateDirectory(Path.Combine(input, "win64")); Directory.CreateDirectory(Path.Combine(input, "data"));
                File.WriteAllText(Path.Combine(input, "win64/game.exe"), "synthetic executable, never run");
                File.WriteAllText(Path.Combine(input, "data/value.xml"), input == original ? "old" : "new");
            }
            int step; string id; string identity;
            using (var workspace = new Workspace(profile))
            {
                await Run(workspace, "new", new { name = "Resume " + target });
                await Run(workspace, "origins", new { baselineMode = "local", candidateMode = "local" });
                await Run(workspace, "inspect", new { baselineLocal = original, candidateLocal = modified, approveLocal = true });
                if (target != "content")
                {
                    await Run(workspace, "decision", new { paths = new[] { "data/value.xml" }, usage = "shared" });
                    await Run(workspace, "content", new { });
                    await Run(workspace, "stash", new { version = "resume-1", notes = "Saved without clicking Next", output, first = true, minLauncher = 2 });
                }
                if (target.StartsWith("report") || target == "prepared") await Run(workspace, "version", new { version = "resume-1", notes = "Saved without clicking Next", output, first = true, minLauncher = 2 });
                if (target is "report-verified" or "prepared") await Run(workspace, "analyze", new { });
                if (target == "prepared") { await Run(workspace, "prepare", new { }); await Run(workspace, "go", new { step = 2 }); }
                var state = workspace.State(); step = state.GetProperty("draft").GetProperty("step").GetInt32(); id = state.GetProperty("activePreparationId").GetString()!;
                var checkpoint = Json.Read<DraftCheckpoint>(Path.Combine(profile, "drafts", id + ".checkpoint.json")); identity = checkpoint.Candidate.Snapshot.InventorySha256;
            }
            // The mutable source is deliberately changed. Resume must use the approved frozen snapshot.
            File.WriteAllText(Path.Combine(modified, "data/value.xml"), "changed outside Publisher after exit");
            using (var workspace = new Workspace(profile))
            {
                var state = await Run(workspace, "resume", new { id });
                Check(state.GetProperty("draft").GetProperty("step").GetInt32() == step, target + " restores exact saved step without returning through selection");
                Check(state.GetProperty("sourcesVerified").GetBoolean() && Json.Read<DraftCheckpoint>(Path.Combine(profile, "drafts", id + ".checkpoint.json")).Candidate.Snapshot.InventorySha256 == identity, target + " reopens original frozen content without recapturing changed source");
                if (target != "content") Check(state.GetProperty("draft").GetProperty("notes").GetString() == "Saved without clicking Next" && state.GetProperty("draft").GetProperty("minLauncher").GetInt64() == 2, target + " retains edited fields before Next");
                Check((state.GetProperty("report").ValueKind != JsonValueKind.Null) == (target is "report-verified" or "prepared"), target + " rebuilds verified report only when its saved prerequisites exist");
                if (target == "prepared") {
                    Check(state.GetProperty("package").GetProperty("version").GetString() == "resume-1" && state.GetProperty("available").GetInt32() == 5, "earlier visited step restores package and highest completed step after restart");
                    await Run(workspace, "go", new {step = 5});
                }
                Check(!state.GetProperty("logs").GetRawText().Contains("brouillon illisible"), "checkpoint is not misidentified as a named draft");
                if (target == "version")
                {
                    var pointPath = Path.Combine(profile, "drafts", id + ".checkpoint.json");
                    var point = Json.Read<DraftCheckpoint>(pointPath);
                    File.WriteAllBytes(pointPath, Json.Bytes(point with { Fingerprint = new('0', 64) }));
                    await Run(workspace, "resume", new { id }, false);
                    state = await Run(workspace, "recover-draft", new { id });
                    Check(state.GetProperty("draft").GetProperty("step").GetInt32() == 1 && !state.GetProperty("sourcesVerified").GetBoolean(), "invalid checkpoint clears old runtime context and explains source revalidation");
                    Check(state.GetProperty("draft").GetProperty("notes").GetString() == "Saved without clicking Next", "checkpoint failure never discards saved editing fields");
                }
            }
        }
        return checks;
    }
    private sealed class SessionFixture
    {
        internal HttpStatusCode? PublicationStatus;
        internal TaskCompletionSource? Hold;
        internal List<(HttpMethod Method, string Path)> Requests = [];
        internal HttpMessageHandler Handler() => new Reply(this);
        private sealed class Reply(SessionFixture f) : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
            {
                if (f.Hold != null) await f.Hold.Task.WaitAsync(ct);
                lock (f.Requests) f.Requests.Add((req.Method, req.RequestUri!.PathAndQuery));
                if (req.RequestUri!.AbsolutePath.EndsWith("/patch") && f.PublicationStatus is { } status) return new HttpResponseMessage(status);
                object body = req.RequestUri.AbsolutePath.EndsWith("/patch") ? new { full_name = "fixture/patch" } : req.RequestUri.Query.Contains("page=1&") ? new object[] { new { owner = new { login = "fixture" }, name = "game", full_name = "fixture/game", ssh_url = "ssh://git@session.invalid/fixture/game.git" } } : Array.Empty<object>();
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Json.Bytes(body)) };
            }
        }
    }
}
