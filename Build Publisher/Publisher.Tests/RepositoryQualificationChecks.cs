using System.Diagnostics;
using StarSeagulls.Publisher;

internal static class RepositoryQualificationChecks
{
    internal static int Run(string root)
    {
        var repo = Path.Combine(root, "repository-proof"); Directory.CreateDirectory(repo); int checks = 0;
        string Git(params string[] args)
        {
            var start = new ProcessStartInfo { WorkingDirectory = repo, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            ExternalTools.ConfigureGitProcess(start, ExternalTools.ResolveGit()); GitEnvironment.PreserveArguments(start); foreach (var arg in args) start.ArgumentList.Add(arg);
            using var process = Process.Start(start)!; var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync(); process.WaitForExit(); if (process.ExitCode != 0) throw new Exception(error.GetAwaiter().GetResult()); return output.GetAwaiter().GetResult().Trim();
        }
        string Commit(string file, string value) { var destination = Path.Combine(repo, file); Directory.CreateDirectory(Path.GetDirectoryName(destination)!); File.WriteAllText(destination, value); Git("add", "--", file); Git("commit", "-qm", "Synthetic metadata fixture"); return Git("rev-parse", "HEAD"); }
        void Check(bool value, string name) { if (!value) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS " + name); }
        void Reject(Action action, string name) { try { action(); } catch (PublisherException) { Check(true, name); return; } throw new Exception("FAIL expected rejection: " + name); }
        Git("init", "--initial-branch=main"); Git("config", "user.name", "Fixture"); Git("config", "user.email", "fixture@invalid"); Git("config", "core.autocrlf", "false");
        var baseline = Commit("data/game.txt", "Original fixture"); var source = new GitSource(repo); var inventory = source.Inspect(baseline);
        Git("remote", "add", "origin", GitSource.GameOrigin); // Metadata only; fixture never contacts Forgejo.
        var candidate = Commit("data/game.txt", "Mod fixture");
        var refs = new RefreshedSources(repo, DateTimeOffset.UtcNow, [new("refs/publisher/tags/baseline/fixture", baseline), new("refs/publisher/tags/fixture-release", candidate)]);
        Check(RepositoryQualifications.Find(source, baseline, candidate, refs) == null, "baseline tag alone does not fabricate Steam qualification");
        var qualification = new SteamQualification(baseline, inventory.InventorySha256, "212070", "999999", new() { ["999999"] = "999999" }, "Synthetic independent acquisition evidence", "fixture", DateTimeOffset.UtcNow.AddMinutes(-1));
        var metadataPath = RepositoryQualifications.PathFor(baseline);
        var metadataCommit = Commit(metadataPath, System.Text.Encoding.UTF8.GetString(Json.Bytes(qualification)));
        var fixtureProof = Path.Combine(root, "repo-proof.seed.json"); File.WriteAllBytes(fixtureProof, Json.Bytes(qualification));
        var fixtureRules = Path.Combine(root, "repo-proof.rules.json"); File.WriteAllBytes(fixtureRules, Json.Bytes(new List<ContentRule> { new("data/game.txt", "shared", "Synthetic changed file") }));
        var fixtureNotes = Path.Combine(root, "repo-proof.notes.md"); File.WriteAllText(fixtureNotes, "Synthetic repository-native preparation.");
        File.WriteAllBytes(Path.Combine(root, "ui-repository-session.json"), Json.Bytes(new BuildRequest(repo, baseline, metadataCommit, fixtureProof, fixtureRules, null, "ui-repository-fixture", 1, 1, fixtureNotes, Path.Combine(root, "repo-gui-packages"))));
        var direct = RepositoryQualifications.Find(source, baseline, metadataCommit, refs)!;
        Check(direct.MetadataCommit == metadataCommit && direct.Qualification.BuildId == qualification.BuildId, "qualified publication is usable without Git Builder export");
        PublisherInputs.VerifyInventory(direct.Qualification, inventory); Check(true, "repository qualification verifies original effective inventory");
        Git("update-ref", RepositoryQualifications.MetadataReference, metadataCommit);
        var catalogRefs = refs with { Candidates = [.. refs.Candidates, new(RepositoryQualifications.MetadataReference, metadataCommit)] };
        var catalog = RepositoryQualifications.Find(source, baseline, candidate, catalogRefs)!;
        Check(catalog.MetadataCommit == metadataCommit && catalog.Path == metadataPath, "separate versioned metadata qualifies immutable older release without moving its tag");
        Check(source.Resolve(candidate) == candidate && source.Inspect(baseline).InventorySha256 == inventory.InventorySha256, "qualification catalog never changes original baseline or selected candidate");
        var changed = Commit(metadataPath, System.Text.Encoding.UTF8.GetString(Json.Bytes(qualification with { Evidence = "Revised synthetic evidence" })));
        Git("update-ref", RepositoryQualifications.MetadataReference, changed);
        Reject(() => RepositoryQualifications.Find(source, baseline, candidate, catalogRefs), "changed local catalog ref requires new repository refresh");
        var newer = refs with { Candidates = [.. refs.Candidates, new(RepositoryQualifications.MetadataReference, changed)] };
        Check(RepositoryQualifications.Find(source, baseline, candidate, newer)!.Fingerprint != catalog.Fingerprint, "updated qualification has distinct auditable metadata identity");
        Reject(() => RepositoryQualifications.Find(source, baseline, metadataCommit, newer), "conflicting release and catalog qualifications block selection");
        var wrong = Commit(metadataPath, System.Text.Encoding.UTF8.GetString(Json.Bytes(qualification with { Commit = candidate })));
        Reject(() => RepositoryQualifications.Find(source, baseline, wrong, refs), "repository proof cannot qualify a different original commit");
        var malformed = Commit(metadataPath, "not qualified JSON"); Reject(() => RepositoryQualifications.Find(source, baseline, malformed, refs), "malformed versioned qualification rejected clearly");
        Reject(() => RepositoryQualifications.Find(source, baseline, candidate, refs with { Repository = Path.Combine(root, "unrelated") }), "qualification lookup cannot use another repository refresh");
        return checks;
    }
}
