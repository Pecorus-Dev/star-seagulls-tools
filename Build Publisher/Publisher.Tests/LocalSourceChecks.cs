using System.Diagnostics;
using System.Security.Cryptography;
using StarSeagulls.Publisher;

internal static class LocalSourceChecks
{
    private sealed class NoTransfer : IPublicationTransport
    {
        public int Calls;
        private Task Stop() { Calls++; throw new Exception("A local draft must never reach transport before adoption."); }
        public Task<byte[]?> ReadIndex(string channel, CancellationToken ct) { Calls++; throw new Exception("Unexpected network read"); }
        public Task UploadImmutable(string path, byte[] bytes, CancellationToken ct) => Stop();
        public Task UploadImmutableFile(string path, string file, CancellationToken ct) => Stop();
        public Task VerifyRemote(string path, string hash, CancellationToken ct) => Stop();
        public Task ReplaceIndex(string channel, byte[] bytes, string? old, CancellationToken ct) => Stop();
    }
    public static async Task<int> Run(string fixtureRoot)
    {
        var root = Path.Combine(fixtureRoot, "local-source-checks"); Directory.CreateDirectory(root);
        var privateRoot = Path.Combine(Path.GetTempPath(), "PublisherLocalSources-" + Guid.NewGuid().ToString("N")); var cas = Path.Combine(privateRoot, "snapshots");
        var original = Path.Combine(root, "original"); var modified = Path.Combine(root, "modified"); var repo = Path.Combine(root, "repo");
        int checks = 0;
        void Check(bool value, string name) { if (!value) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS " + name); }
        void Reject(Action action, string name) { try { action(); } catch (Exception ex) when (ex is PublisherException or IOException or OperationCanceledException) { Check(true, name); return; } throw new Exception("FAIL expected rejection: " + name); }
        void Write(string directory, string relative, string value) { var file = Path.Combine(directory, relative); Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, value); }
        void Tree(string directory, bool patch)
        {
            Write(directory, "win64/game.exe", "Synthetic executable never launched"); Write(directory, "data/a.pak", patch ? "Synthetic patched archive" : "Synthetic original archive");
            Write(directory, "cloud/server.xml", patch ? "Modified Solo" : "Original Solo"); Write(directory, "settings/player.ini", patch ? "personal fixture" : "original settings");
            Write(directory, "accounts/private.txt", "Synthetic account, do not capture"); Write(directory, ".publisher/private.json", "Synthetic admin"); Write(directory, "README.md", "admin");
            if (patch) Write(directory, "data/add.lua", "Synthetic added mod");
        }
        Tree(original, false); Tree(modified, true); Tree(repo, false);
        var uiOriginal = Path.Combine(root, "ui-original"); var uiModified = Path.Combine(root, "ui-modified"); Tree(uiOriginal, false); Tree(uiModified, true);
        string Git(params string[] args)
        {
            var start = new ProcessStartInfo { WorkingDirectory = repo, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            ExternalTools.ConfigureGitProcess(start, ExternalTools.ResolveGit()); GitEnvironment.PreserveArguments(start); foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!; var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync(); process.WaitForExit(); if (process.ExitCode != 0) throw new Exception(error.GetAwaiter().GetResult()); return output.GetAwaiter().GetResult().Trim();
        }
        string Commit() { Git("add", "--", "win64", "data", "cloud", "settings", "accounts", ".publisher", "README.md"); Git("commit", "-qm", "Synthetic source fixture"); return Git("rev-parse", "HEAD"); }
        Git("init", "--initial-branch=main"); Git("config", "user.name", "Fixture"); Git("config", "user.email", "fixture@invalid"); Git("config", "core.autocrlf", "false"); Git("remote", "add", "origin", GitSource.GameOrigin);
        var baselineCommit = Commit(); Tree(repo, true); var candidateCommit = Commit(); var git = new GitSource(repo);
        Reject(() => FrozenDirectorySource.Capture(original, cas, false), "local working bytes require explicit capture approval");
        var frozenBase = FrozenDirectorySource.Capture(original, cas, true); var frozenCandidate = FrozenDirectorySource.Capture(modified, cas, true);
        var originalSnapshot = frozenBase.Inspect(frozenBase.Identity); var candidateSnapshot = frozenCandidate.Inspect(frozenCandidate.Identity);
        Check(originalSnapshot.Commit.StartsWith("local-sha256:") && candidateSnapshot.Commit.StartsWith("local-sha256:"), "local snapshots use truthful SHA256 identities rather than invented Git commits");
        Check(candidateSnapshot.Files.All(f => !f.Path.StartsWith("accounts/") && !f.Path.StartsWith(".publisher/") && !f.Path.StartsWith("README")), "private and administrative local content excluded before copying");
        var expectedObjects = originalSnapshot.Files.Concat(candidateSnapshot.Files).Select(f => f.Sha256).Distinct().Count();
        Check(Directory.GetFiles(Path.Combine(cas, "objects"), "*", SearchOption.AllDirectories).Length == expectedObjects, "identical local files stored once across baseline and candidate snapshots");
        var repeated = FrozenDirectorySource.Capture(modified, cas, true);
        Check(repeated.Identity == frozenCandidate.Identity && Directory.GetFiles(Path.Combine(cas, "objects"), "*", SearchOption.AllDirectories).Length == expectedObjects, "repeat capture reuses immutable content without another full copy");
        Write(modified, "data/a.pak", "LATER CHANGES MUST NOT SHIP");
        Check(frozenCandidate.Inspect(frozenCandidate.Identity).InventorySha256 == candidateSnapshot.InventorySha256, "later edits in local working folder do not mutate captured source");
        var proofBase = new SteamQualification(originalSnapshot.Commit, originalSnapshot.InventorySha256, "212070", "999991", new() { ["999999"] = "999999" }, "Synthetic independent evidence", "fixture", DateTimeOffset.UtcNow.AddMinutes(-1));
        var gitBase = git.Inspect(baselineCommit); var proofGit = proofBase with { Commit = baselineCommit, InventorySha256 = gitBase.InventorySha256 };
        var localProofFile = Path.Combine(root, "local-proof.json"); var gitProofFile = Path.Combine(root, "git-proof.json"); File.WriteAllBytes(localProofFile, Json.Bytes(proofBase)); File.WriteAllBytes(gitProofFile, Json.Bytes(proofGit));
        Reject(() => PublisherInputs.VerifyInventory(proofGit, originalSnapshot, true), "Git qualification cannot silently qualify a different local source identity");
        Reject(() => PublisherInputs.VerifyInventory(proofBase with { InventorySha256 = new('a',64) }, originalSnapshot, true), "local original must match its qualified inventory");
        var rules = Path.Combine(root, "rules.json"); File.WriteAllBytes(rules, Json.Bytes(new List<ContentRule> { new("data/a.pak", "shared", "Synthetic modified archive"), new("cloud/server.xml", "solo", "Synthetic Solo modification"), new("data/add.lua", "solo", "Synthetic addition"), new("settings/player.ini", "preserve", "Personal configuration") }));
        var notes = Path.Combine(root, "notes.md"); File.WriteAllText(notes, "Synthetic local/mixed source fixture");
        File.WriteAllBytes(Path.Combine(fixtureRoot, "ui-source-choices.json"), Json.Bytes(new { repository = repo, baselineCommit, candidateCommit, originalDirectory = uiOriginal, modifiedDirectory = uiModified, localQualification = localProofFile, repositoryQualification = gitProofFile, rulesFile = rules, notesFile = notes, snapshotStore = Path.Combine(privateRoot, "ui-snapshots") }));
        foreach (var localBaseline in new[] { false, true }) foreach (var localCandidate in new[] { false, true })
        {
            IContentSource b = localBaseline ? frozenBase : git, c = localCandidate ? frozenCandidate : git;
            var bs = b.Inspect(localBaseline ? frozenBase.Identity : baselineCommit); var cs = c.Inspect(localCandidate ? frozenCandidate.Identity : candidateCommit);
            var q = localBaseline ? proofBase : proofGit; var qfile = Path.Combine(root, "proof.json"); File.WriteAllBytes(qfile, Json.Bytes(q));
            var version = $"fixture-{(localBaseline ? "local" : "git")}-{(localCandidate ? "local" : "git")}";
            var request = new BuildRequest(repo, bs.Commit, cs.Commit, qfile, rules, null, version, 1, 1, notes, Path.Combine(privateRoot, "packages"));
            SourceProvenance? provenance = localBaseline || localCandidate ? new(new(localBaseline ? "local" : "forgejo", bs.Commit, bs.InventorySha256), new(localCandidate ? "local" : "forgejo", cs.Commit, cs.InventorySha256)) : null;
            var analysis = new Builder().Analyze(request, b, c, q, provenance);
            Check(analysis.Report.Blockers.Count == 0 && analysis.Manifest.Files.Count == 3 && analysis.Manifest.Files.Any(f => f.Usage == "solo"), "full client/Solo analysis for " + version);
            var package = new Builder().Prepare(analysis, request.OutputRoot); PackageVerifier.Verify(package.Directory);
            Check(File.ReadAllText(Path.Combine(package.Directory, "payload/data/a.pak")) == "Synthetic patched archive", "package exports frozen effective bytes for " + version);
            if (provenance != null)
            {
                Check(package.Manifest.Sources == provenance && package.Manifest.Schema == "star-seagulls.publisher-local-draft/1", "manifest declares local/mixed provenance for " + version);
                Reject(() => PackageVerifier.Validate(package.Manifest with { Schema = "star-seagulls.publisher-draft/1", Sources = null, ForgejoRepository = GitSource.GameOrigin }), "local identity cannot masquerade as legacy Git-only manifest for " + version);
                using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256); var transport = new NoTransfer();
                try { await new PublicationService().Publish(package.Directory, "beta", 1, DateTimeOffset.UtcNow.AddHours(1), "unused", null!, new(package.ManifestSha256, "beta", 1, "fixture"), key, transport); throw new Exception("Local source publication bypassed adoption"); }
                catch (PublisherException) { Check(transport.Calls == 0, "local/mixed package cannot be announced with unadopted source contract for " + version); }
            }
        }
        var forbidden = Path.Combine(privateRoot, "nested-repo"); Directory.CreateDirectory(forbidden); File.WriteAllText(Path.Combine(forbidden, ".git"), "fixture marker");
        Reject(() => FrozenDirectorySource.Capture(original, Path.Combine(forbidden, "objects"), true), "full local game snapshots cannot be placed under a Git repository");
        Reject(() => FrozenDirectorySource.Capture(original, Path.Combine(original, "snapshots"), true), "snapshot store cannot write into its source tree");
        Write(modified, "data/missing.pak", "version https://git-lfs.github.com/spec/v1\noid sha256:" + new string('a',64) + "\nsize 100\n");
        Reject(() => FrozenDirectorySource.Capture(modified, cas, true), "local LFS pointer without its content blocks snapshot creation");
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel(); Reject(() => FrozenDirectorySource.Capture(original, Path.Combine(privateRoot,"cancelled"), true, ct: cancelled.Token), "cancelled local capture never returns a validated source");
        var tamperRequest = new BuildRequest(repo, originalSnapshot.Commit, candidateSnapshot.Commit, localProofFile, rules, null, "fixture-revalidate-snapshot", 1, 1, notes, Path.Combine(privateRoot, "tamper-packages"));
        var tamperProvenance = new SourceProvenance(new("local", originalSnapshot.Commit, originalSnapshot.InventorySha256), new("local", candidateSnapshot.Commit, candidateSnapshot.InventorySha256));
        var beforeTampering = new Builder().Analyze(tamperRequest, frozenBase, frozenCandidate, proofBase, tamperProvenance);
        var unchangedFile = candidateSnapshot.Files.Single(f => f.Path == "win64/game.exe"); File.WriteAllText(Path.Combine(cas,"objects",unchangedFile.Sha256[..2],unchangedFile.Sha256), "tampered unchanged object");
        Reject(() => new Builder().Prepare(beforeTampering, tamperRequest.OutputRoot), "final preparation rechecks unchanged frozen files as well as payload files");
        Check(!Directory.Exists(Path.Combine(tamperRequest.OutputRoot,tamperRequest.Version)), "snapshot alteration cannot leave an announced complete package");
        var objectFile = candidateSnapshot.Files.Single(f => f.Path == "data/a.pak"); var stored = Path.Combine(cas, "objects", objectFile.Sha256[..2], objectFile.Sha256); File.WriteAllText(stored, "tampered");
        Reject(() => frozenCandidate.Inspect(frozenCandidate.Identity), "tampered private snapshot detected before further preparation");
        Check(File.ReadAllText(Path.Combine(original,"data/a.pak")) == "Synthetic original archive" && File.ReadAllText(Path.Combine(modified,"data/a.pak")) == "LATER CHANGES MUST NOT SHIP", "local capture never rewrites original or active working files");
        return checks;
    }
}
