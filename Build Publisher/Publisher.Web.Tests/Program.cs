using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using StarSeagulls.Publisher;
using StarSeagulls.Publisher.Web;

var root = Path.Combine(Path.GetTempPath(), "PublisherWebTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var checks = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS " + name); }
void Write(string folder, string path, string value) { var destination = Path.Combine(folder, path); Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.WriteAllText(destination, value, new UTF8Encoding(false)); }
var original = Path.Combine(root, "original"); var modified = Path.Combine(root, "modified"); var output = Path.Combine(root, "packages");
foreach (var folder in new[] { original, modified })
{
    Write(folder, "win64/game.exe", "synthetic executable, never run");
    Write(folder, "data/unchanged.pak", "same"); Write(folder, "data/strings.pak", folder == original ? "original" : "modified");
    Write(folder, "cloud/data/special_values.xml", folder == original ? "original server" : "modified server");
    Write(folder, "AGENTS.md", "must never ship"); Write(folder, ".publisher/private.json", "must never ship");
}
Write(modified, "data/new.xml", "added");
var profile = Path.Combine(root, "profile");
using var workspace = new Workspace(profile);
var quit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
await using var host = await LoopbackHost.Start(workspace, () => quit.SetResult());
if (args.Length == 2 && args[0] == "--preview-file")
{
    File.WriteAllBytes(args[1], Json.Bytes(new { url = host.LaunchUrl, original, modified, output, profile }));
    await quit.Task;
    return;
}
using var http = new HttpClient { BaseAddress = new Uri(host.Address), Timeout = TimeSpan.FromSeconds(30) };
Check(new Uri(host.Address).Host == "127.0.0.1", "loopback IPv4 only");
Check(host.Token.Length == 64, "random per-process token");
var page = await http.GetAsync("/");
Check(page.IsSuccessStatusCode && (await page.Content.ReadAsStringAsync()).Contains("Quitter Publisher"), "embedded interface served");
Check(page.Headers.Contains("Content-Security-Policy") && page.Headers.CacheControl?.NoStore == true, "CSP and no-store");
Check((await http.GetAsync("/api/state")).StatusCode == HttpStatusCode.Unauthorized, "unauthenticated state rejected");
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
using (var badOrigin = new HttpRequestMessage(HttpMethod.Get, "/api/state"))
{
    badOrigin.Headers.Add("Origin", "https://unrelated.invalid");
    Check((await http.SendAsync(badOrigin)).StatusCode == HttpStatusCode.Forbidden, "foreign origin rejected");
}
using (var badHost = new HttpRequestMessage(HttpMethod.Get, "/api/state"))
{
    badHost.Headers.Host = "unrelated.invalid";
    Check((await http.SendAsync(badHost)).StatusCode == HttpStatusCode.Forbidden, "DNS rebinding host rejected");
}
async Task<JsonElement> State() => JsonDocument.Parse(await http.GetStringAsync("/api/state")).RootElement.Clone();
async Task<JsonElement> Command(string action, object data, bool expectSuccess = true)
{
    var response = await http.PostAsync("/api/command", new StringContent(JsonSerializer.Serialize(new { action, data }), Encoding.UTF8, "application/json"));
    Check(response.StatusCode == HttpStatusCode.Accepted, action + " accepted");
    var deadline = DateTime.UtcNow.AddSeconds(25); JsonElement state;
    do { await Task.Delay(20); state = await State(); } while (state.GetProperty("busy").GetBoolean() && DateTime.UtcNow < deadline);
    Check(!state.GetProperty("busy").GetBoolean(), action + " completes");
    var error = state.GetProperty("error").GetString();
    Check(expectSuccess ? error == "" : error != "", action + (expectSuccess ? " succeeds" : " rejected safely") + (error == "" ? "" : " : " + error));
    return state;
}
await Command("new", new { });
await Command("origins", new { baselineMode = "local", candidateMode = "local" });
await Command("inspect", new { baselineLocal = original, candidateLocal = modified, approveLocal = false }, false);
Check(!Directory.Exists(Path.Combine(profile, "source-snapshots")), "local approval checked before copying");
var inspected = await Command("inspect", new { baselineLocal = original, candidateLocal = modified, approveLocal = true });
Check(inspected.GetProperty("draft").GetProperty("rules").GetArrayLength() == 3, "only three real differences, administrative files excluded");
Check(inspected.GetProperty("draft").GetProperty("rules").EnumerateArray().All(r => r.GetProperty("usage").GetString() == "review"), "unclassified differences require approval");
await Command("content", new { }, false);
await Command("decision", new { paths = new[] { "AGENTS.md" }, usage = "shared" }, false);
await Command("decision", new { paths = new[] { "data/strings.pak", "data/new.xml", "cloud/data/special_values.xml" }, usage = "shared" });
await Command("content", new { });
await Command("version", new { version = "0.1.0-local.1", notes = "Synthetic local package", output, first = false, minLauncher = 1 });
await Command("analyze", new { }, false);
await Command("version", new { version = "0.1.0-local.1", notes = "Synthetic local package", output, first = true, minLauncher = 1 });
var analyzed = await Command("analyze", new { });
Check(analyzed.GetProperty("report").GetProperty("blockers").GetArrayLength() == 0, "existing engine report succeeds");
var prepared = await Command("prepare", new { });
var packageRoot = prepared.GetProperty("package").GetProperty("directory").GetString()!;
var manifest = PackageVerifier.Verify(packageRoot);
Check(manifest.Files.Count == 3 && manifest.Files.Any(f => f.Path.StartsWith("cloud/")), "full patch includes localhost server");
Check(manifest.Files.All(f => !f.Path.Contains("unchanged") && !f.Path.Contains("AGENTS")), "no complete game or administrative files exported");
Check(File.Exists(Path.Combine(profile, "draft.json")), "single draft persisted");
Check(!(await http.GetStringAsync("/api/state")).Contains(host.Token), "session key never included in state");
using var secondTab = new HttpClient { BaseAddress = new Uri(host.Address) };
secondTab.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
Check((await secondTab.GetStringAsync("/api/state")).Contains("0.1.0-local.1"), "page reconnect retains package context");
await Command("prepare", new { }, false);
Check(PackageVerifier.Verify(packageRoot).Version == manifest.Version, "immutable package preserved on duplicate attempt");
// Reopening the browser does not release the process or profile lock.
Check(workspace.TryClose(), "close request can acquire idle workspace"); workspace.Reopen();
try { using var other = new Workspace(profile); throw new Exception("FAIL duplicate profile allowed"); }
catch (IOException) { Check(true, "second writer rejected"); }
await Command("go", new { step = 2 });
await Command("decision", new { paths = new[] { "data/new.xml" }, usage = "review" });
var invalidated = await State();
Check(invalidated.GetProperty("report").ValueKind == JsonValueKind.Null && invalidated.GetProperty("package").ValueKind == JsonValueKind.Null, "editing invalidates report and active package together");
Check(!invalidated.GetProperty("logs").EnumerateArray().Any(l => l.GetString()!.Contains("Authorization")), "no authorization in logs");
await Command("decision", new { paths = new[] { "data/new.xml" }, usage = "shared" });
await Command("content", new { });
await Command("stash", new { version = "0.1.0-local.2", notes = "Notes kept on exit", output, first = true, minLauncher = 1 });
await Command("display", new { scale = 150 });
Check((await State()).GetProperty("readingScale").GetInt32() == 150, "reading size applied without changing workflow");
var exitResponse = await http.PostAsync("/api/quit", new StringContent("{}", Encoding.UTF8, "application/json"));
Check(exitResponse.IsSuccessStatusCode, "browser quit accepted");
await quit.Task.WaitAsync(TimeSpan.FromSeconds(3));
Check(true, "browser quit reaches lifetime callback");
await host.DisposeAsync();
try { await http.GetAsync("/api/state"); throw new Exception("FAIL listener survives shutdown"); }
catch (HttpRequestException) { Check(true, "listener stops on quit"); }
workspace.Dispose();
using (var reopened = new Workspace(profile))
{
    Check(reopened.State().GetProperty("hasDraft").GetBoolean(), "draft discovered without any network request");
    Check(reopened.State().GetProperty("readingScale").GetInt32() == 150, "reading size survives process restart");
    async Task<JsonElement> ResumeCommand(string action, object data)
    {
        reopened.Start(new(action, JsonSerializer.SerializeToElement(data)));
        var deadline = DateTime.UtcNow.AddSeconds(25); JsonElement result;
        do { await Task.Delay(20); result = reopened.State(); } while (result.GetProperty("busy").GetBoolean() && DateTime.UtcNow < deadline);
        Check(result.GetProperty("error").GetString() == "", "restart " + action);
        return result;
    }
    await ResumeCommand("resume", new { });
    Check(reopened.State().GetProperty("report").ValueKind == JsonValueKind.Null, "restart never trusts old report");
    await ResumeCommand("origins", new { baselineMode = "local", candidateMode = "local" });
    var restored = await ResumeCommand("inspect", new { approveLocal = true });
    Check(restored.GetProperty("draft").GetProperty("step").GetInt32() == 3, "returns to saved version step after source revalidation");
    Check(restored.GetProperty("draft").GetProperty("notes").GetString() == "Notes kept on exit", "saved editing fields survive restart");
    Check(restored.GetProperty("draft").GetProperty("rules").EnumerateArray().All(r => r.GetProperty("reason").GetString() == "Restauré (\"Choix manuel\")"), "restored reasons keep original manual provenance");
    await ResumeCommand("version", new { version = "0.1.0-local.2", notes = "Second package", output, previous = Path.Combine(packageRoot, "manifest.json"), minLauncher = 1 });
    await ResumeCommand("analyze", new { });
    var second = await ResumeCommand("prepare", new { });
    var secondManifest = PackageVerifier.Verify(second.GetProperty("package").GetProperty("directory").GetString()!);
    Check(secondManifest.Build == 2 && secondManifest.Files.Count == 3, "next package is complete and build increases using previous manifest");
    Check(secondManifest.PreviousManifestSha256 == Json.FileHash(Path.Combine(packageRoot, "manifest.json")), "history binds exact previous bytes");
    await ResumeCommand("packages", new { });
    var beforeConsultation = reopened.State().GetProperty("package").GetRawText();
    await ResumeCommand("open-package", new { directory = packageRoot });
    Check(reopened.State().GetProperty("viewingRetained").GetBoolean() && reopened.State().GetProperty("package").GetProperty("version").GetString() == "0.1.0-local.1", "retained package has its own explicit context");
    try { reopened.Start(new("go", JsonSerializer.SerializeToElement(new { step = 3 }))); throw new Exception("FAIL retained view navigates draft"); }
    catch (PublisherException) { Check(true, "retained view cannot progress or edit draft"); }
    await ResumeCommand("return", new { });
    Check(reopened.State().GetProperty("package").GetRawText() == beforeConsultation, "return restores complete current package identity and status");
}
Console.WriteLine($"{checks} checks passed. Private synthetic fixtures retained at {root}");

// Exercise the real STA message loop, NotifyIcon, dispatcher and browser-quit callback.
// The injected browser opener prevents opening or manipulating the user's browser.
var opened = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var thread = new Thread(() =>
{
    try
    {
        using var lifetimeWorkspace = new Workspace(Path.Combine(root, "lifetime"));
        using var context = new TrayContext(lifetimeWorkspace, url => opened.TrySetResult(url));
        Application.Run(context);
        finished.SetResult();
    }
    catch (Exception ex) { finished.TrySetException(ex); opened.TrySetException(ex); }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
var launch = new Uri(await opened.Task.WaitAsync(TimeSpan.FromSeconds(10)));
using (var browser = new HttpClient { BaseAddress = new Uri(launch.GetLeftPart(UriPartial.Authority)) })
{
    browser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", launch.Fragment[1..]);
    Check((await browser.GetAsync("/api/state")).IsSuccessStatusCode, "tray starts real local host");
}
// Disposing that browser connection must not stop the native application.
Check(!finished.Task.IsCompleted, "closing browser client leaves native application available");
using (var browser = new HttpClient { BaseAddress = new Uri(launch.GetLeftPart(UriPartial.Authority)) })
{
    browser.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", launch.Fragment[1..]);
    Check((await browser.PostAsync("/api/quit", new StringContent("{}", Encoding.UTF8, "application/json"))).IsSuccessStatusCode, "real tray host accepts browser quit");
}
await finished.Task.WaitAsync(TimeSpan.FromSeconds(10));
Check(thread.Join(TimeSpan.FromSeconds(2)), "quit disposes tray and exits native message loop");
Console.WriteLine($"FINAL: {checks} checks passed.");

using (var authentication = new Workspace(Path.Combine(root, "authentication")))
{
    var replies = new ConnectionFixture();
    authentication.CreateClient = (c, a) => new ForgejoClient(c, a, replies.Handler());
    authentication.VerifyTools = () => throw new PublisherException("Git fixture unavailable");
    async Task<JsonElement> SignIn(bool token = false)
    {
        authentication.Start(new("connect", JsonSerializer.SerializeToElement(new { server = "http://fixture.invalid", user = "fixture", secret = "synthetic-password", remember = false, token })));
        var deadline = DateTime.UtcNow.AddSeconds(5); JsonElement result;
        do { await Task.Delay(20); result = authentication.State(); } while (result.GetProperty("busy").GetBoolean() && DateTime.UtcNow < deadline);
        return result;
    }
    Check(authentication.State().GetProperty("repositories").GetArrayLength() == 0, "no repositories displayed before authenticated account query");
    var connected = await SignIn();
    Check(connected.GetProperty("connected").GetBoolean() && connected.GetProperty("repositories").GetArrayLength() == 1, "repositories come from successful API authentication");
    Check(connected.GetProperty("error").GetString() == "" && connected.GetProperty("referenceError").GetString()!.Contains("Git fixture"), "Git failure does not invalidate HTTP sign-in or request another password");
    Check(!connected.GetProperty("targetValidated").GetBoolean() && connected.GetProperty("baselines").GetArrayLength() == 0, "unverified references stay unavailable after Git failure");
    var tokenConnected = await SignIn(true);
    Check(tokenConnected.GetProperty("connected").GetBoolean() && tokenConnected.GetProperty("repositories").GetArrayLength() == 1, "repository-scoped token uses supplied login without profile permission");
    Check(replies.ProfileRequests == 0, "no read:user endpoint queried for connection or repository listing");
    replies.Reject = true;
    var rejected = await SignIn();
    Check(!rejected.GetProperty("connected").GetBoolean() && rejected.GetProperty("repositories").GetArrayLength() == 0, "failed reconnect clears previous account repository list");
    Check(!rejected.GetProperty("error").GetString()!.Contains("synthetic-password"), "authentication failure never exposes submitted password");
}
checks += await WebGitChecks.Run(root);
Console.WriteLine($"ALL: {checks} checks passed.");

internal sealed class ConnectionFixture
{
    internal bool Reject;
    internal int ProfileRequests;
    internal HttpMessageHandler Handler() => new Reply(this);
    private sealed class Reply(ConnectionFixture fixture) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/api/v1/user")
            { fixture.ProfileRequests++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)); }
            if (fixture.Reject) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            var first = request.RequestUri!.Query.Contains("page=1&", StringComparison.Ordinal);
            var json = request.RequestUri.AbsolutePath == "/api/v1/user" ? "{\"login\":\"fixture\"}" : first ? "[{\"owner\":{\"login\":\"forgejo\"},\"name\":\"Star-Seagulls-Game\",\"full_name\":\"forgejo/Star-Seagulls-Game\",\"ssh_url\":\"ssh://git@fixture.invalid:22/forgejo/Star-Seagulls-Game.git\"}]" : "[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
}
