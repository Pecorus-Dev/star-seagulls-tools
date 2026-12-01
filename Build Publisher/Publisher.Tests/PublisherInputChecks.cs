using StarSeagulls.Publisher;

internal static class PublisherInputChecks
{
    internal static int Run(string root, string repository, string baseline, string candidate, SteamQualification qualification)
    {
        int checks = 0;
        void Check(bool value, string name) { if (!value) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS " + name); }
        void Reject(Action action, string name) { try { action(); } catch (Exception ex) when (ex is PublisherException or IOException) { Check(true, name); return; } throw new Exception("FAIL expected rejection: " + name); }
        var source = new GitSource(repository);
        var input = new PublisherInput(PublisherInputs.Schema, GitSource.GameOrigin, "fixture-release", candidate, "baseline/fixture-original", qualification);
        var references = new RefreshedSources(repository, DateTimeOffset.UtcNow, [new("refs/publisher/tags/fixture-release", candidate), new("refs/publisher/tags/baseline/fixture-original", baseline)]);
        var release = new ReleaseSelection(new("https://forgejo.invalid", "fixture", "game"), new(1, "Synthetic", "fixture-release", "Synthetic notes", DateTimeOffset.UtcNow, false), candidate, DateTimeOffset.UtcNow);
        var pins = new PinnedSources(repository, baseline, candidate, DateTimeOffset.UtcNow);
        var file = Path.Combine(root, "publisher-input.fixture.json"); File.WriteAllBytes(file, Json.Bytes(input));
        Check(PublisherInputs.Read(file).CandidateCommit == candidate, "Git Builder reference is portable data without source folder paths");
        PublisherInputs.VerifyBinding(input, references, release, pins); Check(true, "Git Builder reference binds exact publication and both fetched tags");
        PublisherInputs.VerifyInventory(qualification, source.Inspect(baseline)); Check(true, "qualified input verifies effective committed baseline without Steam installation");
        Reject(() => PublisherInputs.Validate(input with { Schema = "unknown" }), "unknown input schema rejected");
        Reject(() => PublisherInputs.Validate(input with { ForgejoRepository = "https://unrelated.invalid/game" }), "input for unrelated repository rejected");
        Reject(() => PublisherInputs.Validate(input with { CandidateCommit = "main" }), "input must freeze a candidate commit rather than branch name");
        Reject(() => PublisherInputs.Validate(input with { BaselineTag = "main" }), "input cannot substitute mod main for original tag");
        Reject(() => PublisherInputs.Validate(input with { ReleaseTag = "../main" }), "unsafe input tag rejected");
        Reject(() => PublisherInputs.Validate(input with { Steam = qualification with { QualifiedBy = "" } }), "input requires qualification author");
        Reject(() => PublisherInputs.Validate(input with { Steam = qualification with { Evidence = "" } }), "input requires acquisition evidence");
        Reject(() => PublisherInputs.Validate(input with { Steam = qualification with { AppId = "999999" } }), "another game cannot become a qualified Publisher input");
        Reject(() => PublisherInputs.Validate(input with { Steam = qualification with { DepotManifests = [] } }), "qualification without Steam depot manifests rejected");
        Reject(() => PublisherInputs.Validate(input with { Steam = qualification with { QualifiedAt = DateTimeOffset.UtcNow.AddDays(1) } }), "future qualification cannot be imported");
        Reject(() => PublisherInputs.VerifyBinding(input, references, release, pins with { CandidateCommit = baseline }), "input cannot bind another candidate commit");
        Reject(() => PublisherInputs.VerifyBinding(input, references, release with { Release = release.Release with { Tag = "another" } }, pins), "input cannot silently bind another Forgejo release");
        Reject(() => PublisherInputs.VerifyBinding(input, references with { Candidates = [new("refs/publisher/tags/fixture-release", baseline), new("refs/publisher/tags/baseline/fixture-original", baseline)] }, release, pins), "moved release tag invalidates imported input");
        Reject(() => PublisherInputs.VerifyBinding(input, references with { Candidates = [new("refs/publisher/tags/fixture-release", candidate)] }, release, pins), "missing baseline invalidates imported input");
        Reject(() => PublisherInputs.VerifyInventory(qualification with { InventorySha256 = new('a', 64) }, source.Inspect(baseline)), "mismatched effective inventory blocks imported input");
        Reject(() => PublisherInputs.VerifyInventory(qualification, source.Inspect(candidate)), "candidate cannot masquerade as qualified original");
        Check(typeof(Builder).Assembly.GetType("StarSeagulls.Publisher.SteamMaintenance") == null && typeof(Builder).Assembly.GetType("StarSeagulls.Publisher.SteamCmd") == null, "Publisher runtime no longer contains Steam acquisition or Git mutation workflows");
        return checks;
    }
}
