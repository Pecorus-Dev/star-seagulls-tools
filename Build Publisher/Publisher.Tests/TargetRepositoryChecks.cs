using System.Diagnostics;
using StarSeagulls.Publisher;

internal static class TargetRepositoryChecks
{
    private sealed class Replies(string name, string ssh, List<string> routes) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            routes.Add(request.RequestUri!.PathAndQuery);
            var json = request.RequestUri.AbsolutePath.EndsWith("/releases") ? "[]" : System.Text.Json.JsonSerializer.Serialize(new { full_name = name, ssh_url = ssh });
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
    private static void Git(string repository, params string[] args)
    {
        var start = new ProcessStartInfo(ExternalTools.ResolveGit()) { WorkingDirectory = repository, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        ExternalTools.ConfigureGitProcess(start, start.FileName);
        GitEnvironment.PreserveArguments(start);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!; var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync(); process.WaitForExit();
        if (process.ExitCode != 0) throw new Exception(error.GetAwaiter().GetResult()); output.GetAwaiter().GetResult();
    }
    internal static async Task<int> Run(string root, BuildRequest request)
    {
        var checks = 0;
        void Check(bool ok, string text) { if (!ok) throw new Exception(text); checks++; Console.WriteLine("PASS target: " + text); }
        void Reject(Action action, string text) { try { action(); } catch (PublisherException) { Check(true, text); return; } throw new Exception(text); }
        var connection = new ForgejoConnection("http://10.0.0.7:3000", "fixture", "another");
        var identity = new ForgejoIdentity("", "fixture/another", "ssh://git@container.invalid:22/fixture/another.git");
        var routes = new List<string>();
        using (var client = new ForgejoClient(connection, "fixture", new Replies(identity.FullName, identity.SshUrl, routes)))
        {
            Check((await client.TestSelectedRepository()).FullName == identity.FullName, "another selected repository is accepted without a hardcoded game name");
            Check((await client.Releases()).Count == 0, "missing publications is an empty list rather than a wrong repository");
            Check(routes.All(r => !r.Contains("/version") && !r.Contains("/user/repos")), "selected target validation reads only its own metadata");
        }
        Reject(() => SshRepositoryIdentity.VerifySelection(connection, "fixture/wrong", identity.SshUrl), "API cannot substitute another target");
        var initialOrigin = new GitSource(request.Repository).Origin;
        Check(GitSource.KnownOrigin(Path.Combine(root, "never-saved-source-settings.json"), request.Repository) == initialOrigin,
            "migration retains default clone SSH route even when settings were never saved");
        var caches = Path.Combine(root, "target-caches");
        var cache = GitSource.TargetCache(caches, request.Repository, connection, identity);
        var origin = new GitSource(cache).Origin;
        Check(origin == "ssh://git@10.0.0.7:222/fixture/another.git", "known SSH route is retained for another repository on the same Forgejo host");
        Check(cache != request.Repository && new GitSource(request.Repository).Origin == initialOrigin, "a different target gets an isolated cache without changing the configured clone");
        Check(GitSource.TargetCache(caches, cache, connection, identity) == cache, "matching target cache is reused");
        var source = new GitSource(request.Repository); var baseline = source.Resolve(request.BaselineRef); var candidate = source.Resolve(request.CandidateRef);
        Git(cache, "fetch", "--no-tags", request.Repository, baseline + ":refs/publisher/tags/baseline/fixture", candidate + ":refs/publisher/tags/v1");
        var lfs = Path.Combine(request.Repository, ".git", "lfs");
        if (Directory.Exists(lfs)) foreach (var file in Directory.EnumerateFiles(lfs, "*", SearchOption.AllDirectories))
        { var target = Path.Combine(cache, "lfs", Path.GetRelativePath(lfs, file)); Directory.CreateDirectory(Path.GetDirectoryName(target)!); File.Copy(file, target, true); }
        var generic = request with { Repository = cache, BaselineRef = baseline, CandidateRef = candidate, PreviousManifest = null, Version = "generic-target", OutputRoot = Path.Combine(root, "generic-target-packages") };
        var builder = new Builder(); var analysis = builder.AnalyzeReference(generic);
        Check(analysis.Report.Blockers.Count == 0 && analysis.Manifest.ForgejoRepository == origin, "reference comparison preserves the selected repository provenance");
        var package = builder.Prepare(analysis, generic.OutputRoot); PackageVerifier.Verify(package.Directory);
        Check(!PackageVerifier.PublicationFormat(package.Manifest), "another repository cannot be published through the Star Seagulls deployment profile");
        Check(BaselineChoices.From(new(cache, DateTimeOffset.UtcNow, [new("refs/publisher/tags/v1", candidate)])).Count == 0, "missing baseline remains an empty selector");
        Git(cache, "remote", "set-url", "origin", GitSource.GameOrigin);
        Reject(() => GitSource.TargetCache(caches, request.Repository, connection, identity), "retargeted private cache is rejected without overwriting its remote");
        return checks;
    }
}
