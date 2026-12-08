using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using StarSeagulls.Publisher;
using StarSeagulls.Publisher.Web;

internal static class WebGitChecks
{
    internal static async Task<int> Run(string root, string? previewFile=null)
    {
        int checks = 0, authenticated = 0, rejected = 0;
        var denyLfs = false;
        var stall = false;
        var movedBaseline = false;
        var apiReads = 0;
        var requestEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS web Git: " + name); }
        var repo = Path.Combine(root, "http-source"); Directory.CreateDirectory(repo);
        string Git(params string[] args)
        {
            var start = new ProcessStartInfo(ExternalTools.ResolveGit()) { WorkingDirectory = repo, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            ExternalTools.ConfigureGitProcess(start, start.FileName); GitEnvironment.PreserveArguments(start);
            foreach (var arg in args) start.ArgumentList.Add(arg);
            using var p = Process.Start(start)!; var output = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEndAsync(); p.WaitForExit();
            if (p.ExitCode != 0) throw new Exception(error.GetAwaiter().GetResult());
            return output.GetAwaiter().GetResult().Trim();
        }
        void Write(string text) { Directory.CreateDirectory(Path.Combine(repo, "data")); File.WriteAllText(Path.Combine(repo, "data/lfs.bin"), text, new UTF8Encoding(false)); }
        string Commit(string message) { Git("add", "--", "."); Git("-c", "user.name=Web Fixture", "-c", "user.email=fixture@invalid", "-c", "core.hooksPath=NUL", "commit", "-qm", message); return Git("rev-parse", "HEAD"); }
        var contents = new[] { Encoding.UTF8.GetBytes("synthetic original LFS bytes"), Encoding.UTF8.GetBytes("synthetic modified LFS bytes") };
        var objects = contents.ToDictionary(Json.Hash);
        string Pointer(byte[] bytes) => "version https://git-lfs.github.com/spec/v1\noid sha256:" + Json.Hash(bytes) + "\nsize " + bytes.Length + "\n";
        Git("init", "--quiet"); Write(Pointer(contents[0])); var baseline = Commit("original"); Git("tag", "baseline/fixture");
        Write(Pointer(contents[1])); var candidate = Commit("modified"); Git("tag", "v1"); Git("update-server-info");

        var builder = WebApplication.CreateSlimBuilder(); builder.Logging.ClearProviders(); builder.Configuration.Sources.Clear();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        await using var server = builder.Build(); string address = "";
        const string login = "token"; const string secret = "fixture-web-token";
        var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(login + ":" + secret));
        object Release() => new { id = 1, name = "Fixture", tag_name = "v1", body = "Synthetic Web patch", published_at = "2026-12-01T10:00:00Z", draft = false, prerelease = true };
        server.MapGet("/api/v1/{**path}", async (HttpContext context, string path) =>
        {
            if (context.Request.Headers.Authorization != "token " + secret) { context.Response.StatusCode = 401; return; }
            apiReads++;
            if (path == "user/repos") { await context.Response.WriteAsJsonAsync(context.Request.Query["page"] == "1" ? new object[] { new { owner = new { login = "fixture" }, name = "game", full_name = "fixture/game", ssh_url = "ssh://git@fixture.invalid/fixture/game.git" } } : []); return; }
            if (path == "repos/fixture/game") { await context.Response.WriteAsJsonAsync(new { full_name = "fixture/game" }); return; }
            if (path.EndsWith("/releases")) { await context.Response.WriteAsJsonAsync(context.Request.Query["page"] == "1" ? new[] { Release() } : []); return; }
            if (path.EndsWith("/releases/1")) { await context.Response.WriteAsJsonAsync(Release()); return; }
            if (path.Contains("/tags/"))
            {
                var name = Uri.UnescapeDataString(path[(path.IndexOf("/tags/", StringComparison.Ordinal) + 6)..]);
                await context.Response.WriteAsJsonAsync(new { name, commit = new { sha = name.StartsWith("baseline/") && !movedBaseline ? baseline : candidate } }); return;
            }
            context.Response.StatusCode = 404;
        });
        server.MapMethods("/fixture/game.git/{**path}", ["GET", "POST"], async (HttpContext context, string path) =>
        {
            if (context.Request.Headers.Authorization != expected) { Interlocked.Increment(ref rejected); context.Response.StatusCode = 401; return; }
            Interlocked.Increment(ref authenticated);
            if (stall) { requestEntered.TrySetResult(); await Task.Delay(Timeout.Infinite, context.RequestAborted); return; }
            if (path == "info/lfs/objects/batch")
            {
                if (denyLfs) { context.Response.StatusCode = 403; return; }
                using var body = await JsonDocument.ParseAsync(context.Request.Body);
                var requested = body.RootElement.GetProperty("objects").EnumerateArray().Select(o => o.GetProperty("oid").GetString()!).ToList();
                context.Response.ContentType = "application/vnd.git-lfs+json";
                await context.Response.WriteAsJsonAsync(new { transfer = "basic", objects = requested.Select(oid => new { oid, size = objects[oid].Length, actions = new { download = new { href = address + "/fixture/game.git/lfs-data/" + oid } } }) });
                return;
            }
            if (path.StartsWith("lfs-data/"))
            {
                var bytes = objects[path[9..]]; var half = bytes.Length / 2;
                await context.Response.Body.WriteAsync(bytes.AsMemory(0, half)); await context.Response.Body.FlushAsync();
                await Task.Delay(900, context.RequestAborted);
                await context.Response.Body.WriteAsync(bytes.AsMemory(half)); return;
            }
            var file = SafePaths.Under(Path.Combine(repo, ".git"), path);
            if (!File.Exists(file)) { context.Response.StatusCode = 404; return; }
            context.Response.ContentType = "application/octet-stream";
            await context.Response.SendFileAsync(file);
        });
        await server.StartAsync(); address = server.Urls.Single();
        var connection = new ForgejoConnection(address, "fixture", "game");
        var access = new GitHttpAccess(connection, ForgejoAuthorization.Token(secret));
        var passwordInfo = new ProcessStartInfo();
        new GitHttpAccess(connection, ForgejoAuthorization.Password("real-account", "fixture-password")).Configure(passwordInfo);
        Check(passwordInfo.Environment["PUBLISHER_GIT_AUTH"] == "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("real-account:fixture-password")), "optional password mode preserves the actual account login");
        var info = new ProcessStartInfo(); access.Configure(info);
        Check(!string.Join(" ", info.ArgumentList).Contains(secret) && !string.Join(" ", info.ArgumentList).Contains(expected), "secret absent from command arguments");
        Check(!access.Origin.Contains(secret) && info.Environment["PUBLISHER_GIT_AUTH"]!.Contains(expected), "authorization scoped to child environment");
        Check(info.ArgumentList.Contains("protocol.allow=never") && !string.Join(" ", info.ArgumentList).Contains("sshCommand"), "non-Web protocols disabled without SSH setup");
        var resumeProfile = Path.Combine(root, "git-resume-profile");
        var cache = GitSource.HttpTargetCache(Path.Combine(resumeProfile, "repository-caches-web"), access);
        var source = new GitSource(cache, access);
        var refreshed = await source.Refresh(expectedOrigin: access.Origin);
        Check(refreshed.Candidates.Any(c => c.Commit == baseline) && refreshed.Candidates.Any(c => c.Commit == candidate), "authenticated Git fetch and advertised tags match");
        stall = true;
        using (var cancellation = new CancellationTokenSource())
        {
            var waiting = source.Refresh(cancellation.Token, access.Origin);
            await requestEntered.Task.WaitAsync(TimeSpan.FromSeconds(10)); cancellation.Cancel();
            try { await waiting.WaitAsync(TimeSpan.FromSeconds(5)); throw new Exception("FAIL stalled Git accepted"); }
            catch (OperationCanceledException) { Check(true, "cancellation stops a silent HTTP Git request and its child process"); }
        }
        stall = false;
        var transferMessages = new List<string>();
        await source.FetchLfsCommits([baseline, candidate], expectedOrigin: access.Origin, progress: transferMessages.Add);
        Check(transferMessages.First().Contains("cache") && transferMessages.Last().Contains("terminé"), "LFS acquisition reports its phases without exposing raw diagnostics");
        Check(transferMessages.Any(m => m.Contains("octets")), "real Git LFS progress file yields visible transfer counters");
        var original = source.Inspect(baseline); var changed = source.Inspect(candidate);
        Check(original.Files.Single().Sha256 == Json.Hash(contents[0]) && changed.Files.Single().Sha256 == Json.Hash(contents[1]), "both LFS contents downloaded and verified through HTTP");
        Check(authenticated > 3 && rejected == 0, "all Git and LFS requests carry scoped Web authentication");
        var config = File.ReadAllText(Path.Combine(cache, "config"));
        Check(!config.Contains(secret) && !config.Contains("Authorization"), "no credential persisted in cache configuration");
        var oid = Json.Hash(contents[1]);
        var localObject = Path.Combine(cache, "lfs", "objects", oid[..2], oid.Substring(2, 2), oid);
        var held = localObject + ".fixture-held"; File.Move(localObject, held); denyLfs = true;
        try
        {
            try { await source.FetchLfsCommits([candidate], expectedOrigin: access.Origin); throw new Exception("FAIL denied LFS accepted"); }
            catch (PublisherException ex) { Check(!ex.Message.Contains(secret) && !ex.Message.Contains(expected), "LFS access denial gives no credential in error"); }
            var logRoot = Path.Combine(cache, "lfs", "logs");
            Check(!Directory.Exists(logRoot) || Directory.EnumerateFiles(logRoot).All(p => !File.ReadAllText(p).Contains(expected) && !File.ReadAllText(p).Contains(secret)), "LFS failure log does not retain authorization");
        }
        finally { denyLfs = false; File.Move(held, localObject); }
        var rules = Path.Combine(root, "http-rules.json"); File.WriteAllBytes(rules, Json.Bytes(new[] { new ContentRule("data/lfs.bin", "shared", "Choix manuel") }));
        var notes = Path.Combine(root, "http-notes.md"); File.WriteAllText(notes, "Synthetic Web patch");
        var request = new BuildRequest(cache, baseline, candidate, "", rules, null, "web-test", 1, 1, notes, Path.Combine(root, "http-packages"));
        var engine = new Builder(); var analysis = engine.AnalyzeReference(request, source, source);
        var percentages = new List<int>();
        var package = engine.Prepare(analysis, request.OutputRoot, (_, percent) => percentages.Add(percent));
        Check(percentages.First() == 0 && percentages.Last() == 100 && percentages.Zip(percentages.Skip(1)).All(p => p.First <= p.Second) && percentages.All(p => p is >= 0 and <= 100), "preparation progress is bounded, monotonic and includes source rechecks and export");
        var duplicateProgress = false;
        try { engine.Prepare(analysis, request.OutputRoot, (_, _) => duplicateProgress = true); throw new Exception("FAIL duplicate prepared"); }
        catch (PublisherException) { Check(!duplicateProgress, "duplicate rejected before expensive preparation progress begins"); }
        Check(PackageVerifier.Verify(package.Directory).ForgejoRepository == access.Origin, "prepared manifest preserves Web repository provenance");
        Check(File.ReadAllBytes(Path.Combine(package.Directory, "payload/data/lfs.bin")).SequenceEqual(contents[1]), "package contains real modified LFS bytes");
        async Task<JsonElement> Run(Workspace workspace, string action, object data, bool success=true)
        {
            workspace.Start(new(action, JsonSerializer.SerializeToElement(data)));
            var limit = DateTime.UtcNow.AddSeconds(25);
            while (workspace.State().GetProperty("busy").GetBoolean() && DateTime.UtcNow < limit) await Task.Delay(20);
            var state = workspace.State();
            if (state.GetProperty("busy").GetBoolean() || (state.GetProperty("error").GetString() == "") != success) throw new Exception(action + ": " + state.GetProperty("error").GetString());
            return state;
        }
        using (var workspace = new Workspace(resumeProfile))
        {
            await Run(workspace, "new", new { name = "HTTP resume" });
            await Run(workspace, "connect", new { server = address + "/fixture/game", token = true, secret, remember = false });
            await Run(workspace, "inspect", new { baselineRef = BaselineChoices.OriginalPrefix + "fixture", releaseId = 1 });
            await Run(workspace, "decision", new { paths = new[] { "data/lfs.bin" }, usage = "shared" });
            await Run(workspace, "content", new { });
            var frozenState = workspace.State();
            await Run(workspace, "repositories", new { });
            Check(workspace.State().GetProperty("sourcesVerified").GetBoolean() && workspace.State().GetProperty("available").GetInt32() == 3, "browsing repository choices does not discard verified sources or later steps");
            await Run(workspace, "cancel-target-edit", new { });
            await Run(workspace, "refresh", new { });
            Check(workspace.State().GetProperty("sourcesVerified").GetBoolean() && !workspace.State().GetProperty("referencesChanged").GetBoolean() && workspace.State().GetProperty("available").GetInt32() == 3, "unchanged reference refresh retains comparison and navigation frontier");
            var beforeNoOp = authenticated;
            await Run(workspace, "go", new {step=1});
            await Run(workspace, "inspect", new {baselineRef = BaselineChoices.OriginalPrefix + "fixture", releaseId = 1});
            Check(authenticated == beforeNoOp && workspace.State().GetProperty("available").GetInt32() == 3, "unchanged source Next never fetches Git or LFS and retains completed steps");
            await Run(workspace, "go", new {step=3});
        }
        if(previewFile!=null)
        {
            using var preview=new Workspace(resumeProfile);
            preview.ReadCredential=_=>"token "+secret;
            preview.CreateClient=(c,a)=>new(c,a,new ResumeDelayHandler());
            var quit=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var host=await LoopbackHost.Start(preview,()=>quit.SetResult());
            File.WriteAllBytes(previewFile,Json.Bytes(new{url=host.LaunchUrl,profile=resumeProfile}));
            await quit.Task; await server.StopAsync(); return checks;
        }
        var networkBeforeResume = authenticated;
        using (var workspace = new Workspace(resumeProfile))
        {
            using var credentialGate = new ManualResetEventSlim(false);
            using var credentialEntered = new ManualResetEventSlim(false);
            workspace.ReadCredential = _ => {credentialEntered.Set();credentialGate.Wait();return "token "+secret;};
            var savedId=workspace.State().GetProperty("activePreparationId").GetString()!;
            var savedPath=Path.Combine(resumeProfile,"drafts",savedId+".json");var savedBytes=File.ReadAllBytes(savedPath);
            workspace.Start(new("resume",JsonSerializer.SerializeToElement(new{})));
            try {
                Check(credentialEntered.Wait(TimeSpan.FromSeconds(5)),"resume enters controlled access check");
                var loading=workspace.State().GetProperty("resumption");
                Check(loading.GetProperty("status").GetString()=="loading"&&loading.GetProperty("step").GetInt32()==3,"resume exposes requested breadcrumb step before long checks complete");
                try {workspace.Start(new("go",JsonSerializer.SerializeToElement(new{step=1})));throw new Exception("FAIL editable loading resume");}
                catch(PublisherException){Check(true,"loading resume rejects unrelated navigation");}
                Check(workspace.Cancel(),"loading resume remains cancellable");
            } finally {credentialGate.Set();}
            while(workspace.State().GetProperty("busy").GetBoolean())await Task.Delay(10);
            Check(workspace.State().GetProperty("resumption").GetProperty("status").GetString()=="failed"&&File.ReadAllBytes(savedPath).SequenceEqual(savedBytes),"cancelled resume retains requested context without overwriting saved draft");
            workspace.ReadCredential = _ => "token " + secret;
            var state = await Run(workspace, "resume", new { });
            Check(state.GetProperty("draft").GetProperty("step").GetInt32() == 3 && state.GetProperty("sourcesVerified").GetBoolean(), "Forgejo draft resumes exact saved step using real cached Git/LFS content");
            Check(authenticated == networkBeforeResume && apiReads > 4, "resume verifies API identities without fetching Git or LFS again");
            movedBaseline = true;
            state = await Run(workspace, "resume", new { }, false);
            Check(state.GetProperty("resumption").GetProperty("status").GetString() == "failed" && state.GetProperty("resumption").GetProperty("step").GetInt32() == 3 && !state.GetProperty("sourcesVerified").GetBoolean(), "moved baseline failure stays at requested step with explicit recovery choices");
            await Run(workspace,"resume-home",new{});
            Check(workspace.State().GetProperty("home").GetBoolean() && workspace.State().GetProperty("resumption").ValueKind==JsonValueKind.Null,"failed resume can return home without automatically validating sources");
        }
        await server.StopAsync();
        return checks;
    }
}
