using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using StarSeagulls.Publisher;
using StarSeagulls.Publisher.Web;

var root = Path.Combine(Path.GetTempPath(), "PublisherWebTests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
if (args.Length == 3 && args[0] == "--preview-resume-file")
{
    using var resumedWorkspace = new Workspace(args[2]);
    resumedWorkspace.Start(new("resume", JsonSerializer.SerializeToElement(new { })));
    while (resumedWorkspace.State().GetProperty("busy").GetBoolean()) await Task.Delay(20);
    if (resumedWorkspace.State().GetProperty("error").GetString() != "") throw new Exception("Preview resume failed");
    var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    await using var resumedHost = await LoopbackHost.Start(resumedWorkspace, () => stopped.SetResult());
    File.WriteAllBytes(args[1], Json.Bytes(new { url = resumedHost.LaunchUrl, profile = args[2] }));
    await stopped.Task; return;
}
if (args.Length == 2 && args[0] == "--preview-resume-state-file") { await WebGitChecks.Run(root,args[1]); return; }
if (args.Length == 2 && args[0] == "--preview-publication-file") { await PublicationChecks.Run(root, args[1]); return; }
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
if (args.Length == 2 && args[0] is "--preview-file" or "--preview-stall-file" or "--preview-version-file")
{
    if (args[0] == "--preview-stall-file")
    {
        var fixture = new ConnectionFixture { Stall = true };
        workspace.CreateClient = (c, a) => new ForgejoClient(c, a, fixture.Handler());
    }
    if (args[0] == "--preview-version-file")
    {
        async Task PreviewCommand(string action, object data)
        {
            workspace.Start(new(action, JsonSerializer.SerializeToElement(data)));
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (workspace.State().GetProperty("busy").GetBoolean() && DateTime.UtcNow < deadline) await Task.Delay(20);
            if (workspace.State().GetProperty("busy").GetBoolean() || workspace.State().GetProperty("error").GetString() != "") throw new Exception("Preview setup failed");
        }
        await PreviewCommand("new", new { });
        await PreviewCommand("origins", new { baselineMode = "local", candidateMode = "local" });
        await PreviewCommand("inspect", new { baselineLocal = original, candidateLocal = modified, approveLocal = true });
        await PreviewCommand("decision", new { paths = new[] { "data/strings.pak", "data/new.xml", "cloud/data/special_values.xml" }, usage = "shared" });
        await PreviewCommand("content", new { });
        await PreviewCommand("stash", new { version = "fixture.1", output, first = true, minLauncher = 1, notes = "Synthetic preview" });
        await PreviewCommand("version", new { version = "fixture.1", output, first = true, minLauncher = 1, notes = "Synthetic preview" });
        await PreviewCommand("analyze", new { }); await PreviewCommand("prepare", new { }); await PreviewCommand("go", new { step = 3 });
    }
    File.WriteAllBytes(args[1], Json.Bytes(new { url = host.LaunchUrl, original, modified, output, profile }));
    _ = PreviewJournal.Append(workspace, quit.Task);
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
Check((await http.PostAsync("/api/version-check", new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode == HttpStatusCode.Unauthorized, "version availability requires the local session token");
Check((await http.PostAsync("/api/cancel", new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode == HttpStatusCode.Unauthorized, "cancellation endpoint requires the local session token");
http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", host.Token);
Check((await http.PostAsync("/api/cancel", new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode == HttpStatusCode.Conflict, "idle cancellation does not start or alter an operation");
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
var checkResponse = await http.PostAsync("/api/version-check", new StringContent(JsonSerializer.Serialize(new { version = manifest.Version, output }), Encoding.UTF8, "application/json"));
var availability = JsonDocument.Parse(await checkResponse.Content.ReadAsStringAsync()).RootElement;
Check(availability.GetProperty("available").GetBoolean() && availability.GetProperty("reuse").GetBoolean(), "own unchanged prepared package is reusable without duplicate preparation");
await Command("go", new { step = 3 });
var earlyConflict = await Command("version", new { version = manifest.Version, notes = "Should not replace", output, first = true, minLauncher = 1, confirmChange = true }, false);
Check(earlyConflict.GetProperty("draft").GetProperty("step").GetInt32() == 3 && earlyConflict.GetProperty("error").GetString()!.Contains("déjà préparée"), "duplicate version blocked at version step without advancing or replacing notes");
await Command("go", new { step = 5 });
var unusedOutput = Path.Combine(root, "availability-only");
PackagePlanning.RequireAvailableVersion(unusedOutput, "available.1");
Check(!Directory.Exists(unusedOutput), "availability preflight never creates a package or output folder");
// Browsing a completed workflow must not destroy its frozen inputs or artifact.
await Command("go", new { step = 1 });
var prior = await State();
await Command("inspect", new { baselineLocal = original, candidateLocal = modified });
Check((await State()).GetProperty("package").GetProperty("manifestSha256").GetString() == prior.GetProperty("package").GetProperty("manifestSha256").GetString() && (await State()).GetProperty("report").ValueKind != JsonValueKind.Null, "unchanged source Next preserves report and package without local recapture approval");
await Command("decision", new { paths = new[] { "data/new.xml" }, usage = "shared" });
Check((await State()).GetProperty("report").ValueKind != JsonValueKind.Null, "identical decision does not invalidate completed report");
await Command("decision", new { paths = new[] { "data/new.xml" }, usage = "exclude" }, false);
Check((await State()).GetProperty("package").ValueKind != JsonValueKind.Null, "unconfirmed actual decision change preserves package");
await Command("content", new { });
var unchangedDraft = (await State()).GetProperty("draft");
await Command("version", new { version = unchangedDraft.GetProperty("version").GetString(), notes = unchangedDraft.GetProperty("notes").GetString(), output, first = true, minLauncher = 1 });
Check((await State()).GetProperty("report").ValueKind != JsonValueKind.Null && (await State()).GetProperty("available").GetInt32() == 5, "unchanged version Next retains report and final navigation despite occupied version");
await Command("go", new { step = 1 });
await Command("edit-sources", new { confirmChange = true });
await Command("cancel-source-edit", new { });
Check((await State()).GetProperty("sourcesVerified").GetBoolean() && (await State()).GetProperty("package").ValueKind != JsonValueKind.Null, "cancel source editing preserves all completed work");
await Command("go", new { step = 5 });
// Reopening the browser does not release the process or profile lock.
Check(workspace.TryClose(), "close request can acquire idle workspace"); workspace.Reopen();
try { using var other = new Workspace(profile); throw new Exception("FAIL duplicate profile allowed"); }
catch (IOException) { Check(true, "second writer rejected"); }
await Command("go", new { step = 2 });
await Command("decision", new { paths = new[] { "data/new.xml" }, usage = "review", confirmChange = true });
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
    var restored = reopened.State();
    Check(restored.GetProperty("draft").GetProperty("step").GetInt32() == 3, "resumes saved version step directly after automatic source revalidation");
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
checks += await DraftChecks.Run(root, profile, output);
checks += await SourceSettingsChecks.Run(root, original, modified);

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
    Check(authentication.State().GetProperty("verifiedAccessCount").GetInt32() == 0, "neither access is trusted before verification");
    Check(authentication.State().GetProperty("sourceMode").GetString() == "token", "new source access defaults to token mode");
    authentication.CreateClient = (c, a) => new ForgejoClient(c, a, replies.Handler());
    authentication.VerifyTools = () => throw new PublisherException("Git fixture unavailable");
    async Task<JsonElement> SignIn(bool token = false)
    {
        authentication.Start(new("connect", JsonSerializer.SerializeToElement(new { server = "http://fixture.invalid", user = token ? "" : "fixture", secret = "synthetic-password", remember = false, token })));
        var deadline = DateTime.UtcNow.AddSeconds(5); JsonElement result;
        do { await Task.Delay(20); result = authentication.State(); } while (result.GetProperty("busy").GetBoolean() && DateTime.UtcNow < deadline);
        return result;
    }
    Check(authentication.State().GetProperty("repositories").GetArrayLength() == 0, "no repositories displayed before authenticated account query");
    var connected = await SignIn();
    Check(connected.GetProperty("verifiedAccessCount").GetInt32() == 1 && !connected.GetProperty("publicationAccessVerified").GetBoolean(), "source alone gives one verified access");
    Check(connected.GetProperty("connected").GetBoolean() && connected.GetProperty("repositories").GetArrayLength() == 1, "repositories come from successful API authentication");
    Check(connected.GetProperty("error").GetString() == "" && connected.GetProperty("referenceError").GetString()!.Contains("Git fixture"), "Git failure does not invalidate HTTP sign-in or request another password");
    Check(!connected.GetProperty("targetValidated").GetBoolean() && connected.GetProperty("baselines").GetArrayLength() == 0, "unverified references stay unavailable after Git failure");
    var tokenConnected = await SignIn(true);
    Check(tokenConnected.GetProperty("connected").GetBoolean() && tokenConnected.GetProperty("repositories").GetArrayLength() == 1 && tokenConnected.GetProperty("accountLogin").GetString() == "", "repository-scoped token works without login or profile permission");
    Check(replies.ProfileRequests == 0, "no read:user endpoint queried for connection or repository listing");
    authentication.Start(new("source-check", JsonSerializer.SerializeToElement(new { })));
    while (authentication.State().GetProperty("busy").GetBoolean()) await Task.Delay(20);
    Check(authentication.State().GetProperty("error").GetString() == "" && !authentication.State().GetProperty("publicationAccessVerified").GetBoolean(), "origin-stage read check needs no publication access");
    replies.Stall = true;
    authentication.Start(new("source-check", JsonSerializer.SerializeToElement(new { })));
    await replies.RequestBlocked.Task.WaitAsync(TimeSpan.FromSeconds(5));
    Check(authentication.State().GetProperty("canCancel").GetBoolean() && authentication.Cancel(), "waiting source operation exposes cooperative cancellation");
    var cancellationDeadline = DateTime.UtcNow.AddSeconds(5);
    while (authentication.State().GetProperty("busy").GetBoolean() && DateTime.UtcNow < cancellationDeadline) await Task.Delay(20);
    Check(!authentication.State().GetProperty("busy").GetBoolean() && authentication.State().GetProperty("errorKind").GetString() == "cancelled", "cancelled operation releases workspace and reports cancellation instead of authentication failure");
    replies.Stall = false; await SignIn(true);
    authentication.VerifyTools = () => throw new AccessFailure("network", "synthetic connection interrupted after login");
    var interrupted = await SignIn(true);
    Check(!interrupted.GetProperty("connected").GetBoolean() && interrupted.GetProperty("repositories").GetArrayLength() == 0 && interrupted.GetProperty("referenceErrorKind").GetString() == "network", "connection lost after login disables stale repository choices and retains network category");
    authentication.VerifyTools = () => throw new PublisherException("Git fixture unavailable");
    replies.Reject = true;
    var rejected = await SignIn();
    Check(!rejected.GetProperty("connected").GetBoolean() && rejected.GetProperty("repositories").GetArrayLength() == 0, "failed reconnect clears previous account repository list");
    Check(!rejected.GetProperty("error").GetString()!.Contains("synthetic-password"), "authentication failure never exposes submitted password");
    Check(rejected.GetProperty("errorKind").GetString() == "authentication", "401 is an authentication failure rather than a network error");
    replies.Reject = false; await SignIn(true);
    var beforeSource = authentication.State().GetProperty("connection").GetRawText();
    var patchName = "patch-" + Guid.NewGuid().ToString("N");
    var patch = new ForgejoConnection("http://fixture.invalid", "fixture", patchName);
    var destinationTarget = PublicationAccessSettings.CredentialTarget(patch);
    Check(destinationTarget != patch.CredentialTarget, "publication credential has its own role even for an identical repository");
    async Task<JsonElement> ConfigurePatch(bool tokenMode, bool remember, string secret)
    {
        authentication.Start(new("publication-access", JsonSerializer.SerializeToElement(new { repository = patch.Server + "/" + patch.Owner + "/" + patch.Repository, user = tokenMode ? "" : "fixture", secret, token = tokenMode, remember })));
        var deadline = DateTime.UtcNow.AddSeconds(5); JsonElement result;
        do { await Task.Delay(20); result = authentication.State(); } while (result.GetProperty("busy").GetBoolean() && DateTime.UtcNow < deadline);
        return result;
    }
    try
    {
        var destination = await ConfigurePatch(true, true, "synthetic-write-token");
        Check(destination.GetProperty("verifiedAccessCount").GetInt32() == 2 && destination.GetProperty("publicationAccessVerified").GetBoolean(), "both successful verifications give two validated accesses");
        Check(destination.GetProperty("publicationAccess").GetProperty("login").GetString() == "", "publication token needs no account login");
        Check(destination.GetProperty("error").GetString() == "" && destination.GetProperty("publicationAccessStatus").GetString()!.Contains("écriture non testée"), "destination verified without pretending write permission has been tested");
        Check(StarSeagulls.Publisher.Windows.WindowsCredentials.Read(destinationTarget) == "token synthetic-write-token", "publication token stored under independent Windows credential");
        Check(destination.GetProperty("connected").GetBoolean() && destination.GetProperty("connection").GetRawText() == beforeSource, "configuring publication never substitutes source connection");
        Check(!destination.GetRawText().Contains("synthetic-write-token"), "publication secret absent from state and logs");
        authentication.Start(new("patch-publications", JsonSerializer.SerializeToElement(new { })));
        while (authentication.State().GetProperty("busy").GetBoolean()) await Task.Delay(20);
        Check(authentication.State().GetProperty("error").GetString() == "" && authentication.State().GetProperty("patchPublications").GetArrayLength() == 1 && authentication.State().GetProperty("connected").GetBoolean(), "Patch publication catalog is read separately without replacing source connection or draft");
        var settingsText = File.ReadAllText(Path.Combine(root, "authentication", "forgejo-publication-access.json"));
        var restartedProfile = Path.Combine(root, "remembered-only"); Directory.CreateDirectory(restartedProfile);
        File.WriteAllText(Path.Combine(restartedProfile, "forgejo-publication-access.json"), settingsText);
        using (var restarted = new Workspace(restartedProfile))
            Check(restarted.State().GetProperty("verifiedAccessCount").GetInt32() == 0 && !restarted.State().GetProperty("publicationAccessVerified").GetBoolean(), "remembered destination never restores a verified flag after restart");
        Check(!settingsText.Contains("synthetic-write-token") && settingsText.Contains(patchName), "only publication path, mode and login saved in settings");
        replies.PublicationStatus = HttpStatusCode.Forbidden;
        authentication.Start(new("source-check", JsonSerializer.SerializeToElement(new { })));
        while (authentication.State().GetProperty("busy").GetBoolean()) await Task.Delay(20);
        var deferredWrite = authentication.State();
        Check(deferredWrite.GetProperty("error").GetString() == "" && deferredWrite.GetProperty("connected").GetBoolean() && !deferredWrite.GetProperty("publicationAccessVerified").GetBoolean(), "optional publication recheck failure does not block read preparation or demand a write token");
        replies.PublicationStatus = null;
        authentication.Start(new("source-check", JsonSerializer.SerializeToElement(new { })));
        while (authentication.State().GetProperty("busy").GetBoolean()) await Task.Delay(20);
        Check(authentication.State().GetProperty("verifiedAccessCount").GetInt32() == 2, "origin-stage recheck silently validates the remembered publication access too");
        var wrongMode = await ConfigurePatch(false, false, "");
        Check(wrongMode.GetProperty("verifiedAccessCount").GetInt32() == 1, "failed destination recheck removes its previous validation");
        Check(wrongMode.GetProperty("error").GetString() != "", "token is never silently reused as password mode");
        replies.Status = HttpStatusCode.Forbidden;
        var forbidden = await ConfigurePatch(true, false, "synthetic-write-token");
        Check(forbidden.GetProperty("verifiedAccessCount").GetInt32() == 1 && !forbidden.GetProperty("publicationAccessVerified").GetBoolean(), "destination permission denial retains only source validation");
        Check(forbidden.GetProperty("errorKind").GetString() == "permission" && forbidden.GetProperty("connected").GetBoolean(), "destination 403 distinguished from network without disconnecting source");
        replies.Status = HttpStatusCode.OK; await ConfigurePatch(true, false, "synthetic-write-token"); replies.NetworkFailure = true;
        var offline = await SignIn(true);
        Check(offline.GetProperty("verifiedAccessCount").GetInt32() == 1 && offline.GetProperty("publicationAccessVerified").GetBoolean() && !offline.GetProperty("connected").GetBoolean(), "source failure retains independently verified destination only");
        Check(offline.GetProperty("errorKind").GetString() == "network", "network loss is distinguished from token rights");
        replies.NetworkFailure = false;
        authentication.Start(new("publication-forget", JsonSerializer.SerializeToElement(new { })));
        while (authentication.State().GetProperty("busy").GetBoolean()) await Task.Delay(20);
        Check(authentication.State().GetProperty("verifiedAccessCount").GetInt32() == 0, "forgetting last verified access clears global validation");
        Check(replies.Methods.All(m => m == HttpMethod.Get), "access verification never sends a commit, tag or release");
    }
    finally { StarSeagulls.Publisher.Windows.WindowsCredentials.Forget(destinationTarget); }
}
checks += await WebGitChecks.Run(root);
checks += await AccessErrorChecks.Run();
checks += await PublicationChecks.Run(root);
checks += await WebsiteProfileChecks.Run(root);
checks += await SessionResumeChecks.Run(root);
Console.WriteLine($"ALL: {checks} checks passed.");

internal sealed class ConnectionFixture
{
    internal bool Stall;
    internal TaskCompletionSource RequestBlocked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal bool Reject;
    internal int ProfileRequests;
    internal HttpStatusCode Status = HttpStatusCode.OK;
    internal HttpStatusCode? PublicationStatus;
    internal bool NetworkFailure;
    internal List<HttpMethod> Methods = [];
    internal HttpMessageHandler Handler() => new Reply(this);
    private sealed class Reply(ConnectionFixture fixture) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (fixture.Stall) { fixture.RequestBlocked.TrySetResult(); return Wait(cancellationToken); }
            fixture.Methods.Add(request.Method);
            if (fixture.PublicationStatus is { } publicationStatus && request.RequestUri!.AbsolutePath.StartsWith("/api/v1/repos/fixture/patch-")) return Task.FromResult(new HttpResponseMessage(publicationStatus));
            if (fixture.NetworkFailure) throw new HttpRequestException(HttpRequestError.ConnectionError, "synthetic network failure");
            if (fixture.Status != HttpStatusCode.OK) return Task.FromResult(new HttpResponseMessage(fixture.Status));
            if (request.RequestUri!.AbsolutePath == "/api/v1/user")
            { fixture.ProfileRequests++; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)); }
            if (fixture.Reject) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            var first = request.RequestUri!.Query.Contains("page=1&", StringComparison.Ordinal);
            if (request.RequestUri.AbsolutePath.EndsWith("/releases")) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(first ? "[{\"id\":1,\"name\":\"Published patch\",\"tag_name\":\"v1\",\"body\":\"Published notes\",\"published_at\":\"2026-12-01T10:00:00Z\",\"prerelease\":true,\"draft\":false}]" : "[]") });
            var json = request.RequestUri.AbsolutePath.StartsWith("/api/v1/repos/") ? JsonSerializer.Serialize(new { full_name = request.RequestUri.AbsolutePath[14..] }) : first ? "[{\"owner\":{\"login\":\"forgejo\"},\"name\":\"Star-Seagulls-Game\",\"full_name\":\"forgejo/Star-Seagulls-Game\",\"ssh_url\":\"ssh://git@fixture.invalid:22/forgejo/Star-Seagulls-Game.git\"}]" : "[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json) });
        }
        private static async Task<HttpResponseMessage> Wait(CancellationToken ct) { await Task.Delay(Timeout.Infinite, ct); throw new InvalidOperationException(); }
    }
}
