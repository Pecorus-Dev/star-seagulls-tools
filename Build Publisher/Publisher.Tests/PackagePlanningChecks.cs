using System.Security.Cryptography;
using StarSeagulls.Publisher;

internal static class PackagePlanningChecks
{
    internal static async Task<int> Run(string root, PreparedPackage first, PreparedPackage second, Adoption adoption, byte[] contract, ECDsa key, string web)
    {
        var checks = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS planning: " + name); }
        void Reject(Action action, string name) { try { action(); } catch (Exception ex) when (ex is PublisherException or IOException or OverflowException) { Check(true, name); return; } throw new Exception("Expected rejection: " + name); }
        async Task RejectAsync(Func<Task> action, string name) { try { await action(); } catch (Exception ex) when (ex is PublisherException or IOException or HttpRequestException) { Check(true, name); return; } throw new Exception("Expected rejection: " + name); }
        var names = Path.Combine(root, "planning-names"); Directory.CreateDirectory(names);
        Check(PackagePlanning.VersionFromTag("v0.1.0-Beta.1") == "0.1.0-beta.1", "tag normalized without silently losing version components");
        Check(PackagePlanning.SuggestVersion("v0.1.0", true, names) == "0.1.0-test.1", "first private iteration");
        Directory.CreateDirectory(Path.Combine(names, "0.1.0-test.3")); File.WriteAllText(Path.Combine(names, "0.1.0-test.8"), "reserved");
        Check(PackagePlanning.SuggestVersion("v0.1.0", true, names) == "0.1.0-test.9", "reserved files and iteration gaps never reused");
        Check(PackagePlanning.SuggestVersion("v0.1.0", false, names) == "0.1.0", "publishable version has no test suffix");
        Reject(() => PackagePlanning.VersionFromTag("v1/unsafe"), "unsafe tag requires explicit name");
        Reject(() => PackagePlanning.VersionFromTag(new string('a', 81)), "long tag never silently truncated");
        Directory.CreateDirectory(Path.Combine(names, "1-test." + long.MaxValue)); Reject(() => PackagePlanning.SuggestVersion("1", true, names), "iteration overflow blocked");
        var catalog = Path.Combine(root, "planning-history"); Directory.CreateDirectory(catalog);
        void Add(string name, PreparedPackage package) { var dir = Path.Combine(catalog, name); Directory.CreateDirectory(dir); File.Copy(Path.Combine(package.Directory, "manifest.json"), Path.Combine(dir, "manifest.json")); }
        var baseline = first.Manifest.Steam!;
        LocalHistory Find() => PackagePlanning.FindLocal(catalog, baseline.Commit, baseline.InventorySha256, "publication");
        Check(Find().Tips.Count == 0 && Find().Incompatible == 0, "empty local catalog explicit");
        Add("newest-name", first); Add("oldest-name", second); Add("duplicate-first", first);
        Check(Find().Tips.Single().ManifestSha256 == second.ManifestSha256, "chain head comes from parent hashes rather than names or timestamps");
        Check(PackagePlanning.Compatible(first.Manifest, baseline.Commit, baseline.InventorySha256, "publication"), "same qualified baseline accepted");
        Check(!PackagePlanning.Compatible(first.Manifest, baseline.Commit, new string('b', 64), "publication"), "same commit with other inventory refused");
        Check(!PackagePlanning.Compatible(first.Manifest, baseline.Commit, baseline.InventorySha256, "experiment"), "normal package excluded from experimental history");
        var branchDir = Path.Combine(catalog, "parallel"); Directory.CreateDirectory(branchDir);
        File.WriteAllBytes(Path.Combine(branchDir, "manifest.json"), Json.Bytes(second.Manifest with { Version = "parallel" }));
        Check(Find().Tips.Count == 2, "parallel compatible histories require explicit selection");
        var bad = Path.Combine(catalog, "broken"); Directory.CreateDirectory(bad); File.WriteAllText(Path.Combine(bad, "manifest.json"), "{");
        Check(Find().Issues.Count == 1, "unreadable manifest is an issue rather than ignored history");
        var valid = new HistoryCandidate(Path.Combine(first.Directory, "manifest.json"), first.ManifestSha256, first.Manifest);
        Check(PackagePlanning.VerifyLocal(valid) == valid, "selected local previous payload verified");
        var partial = new HistoryCandidate(Path.Combine(catalog, "newest-name", "manifest.json"), first.ManifestSha256, first.Manifest);
        Reject(() => PackagePlanning.VerifyLocal(partial), "manifest alone cannot masquerade as complete local package");
        Task<byte[]?> Read(string path, CancellationToken ct) { ct.ThrowIfCancellationRequested(); var file = SafePaths.Under(web, path); return Task.FromResult(File.Exists(file) ? File.ReadAllBytes(file) : null); }
        var beta = await BetaHistory.Read(Read, adoption, contract);
        Check(beta?.Index.ManifestSha256 == second.ManifestSha256, "published signed beta selected independently of local prepared packages");
        Check(await BetaHistory.Read((_, _) => Task.FromResult<byte[]?>(null), adoption, contract) == null, "confirmed absent beta produces first package");
        await RejectAsync(() => BetaHistory.Read((_, _) => throw new HttpRequestException("offline"), adoption, contract), "network failure never converted into first package");
        await RejectAsync(() => BetaHistory.Read(Read, adoption, [1, 2]), "changed trust contract rejected");
        using var wrong = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await RejectAsync(() => BetaHistory.Read(Read, adoption with { PublicKeyPem = wrong.ExportSubjectPublicKeyInfoPem() }, contract), "wrong trusted public key rejected");
        var envelope = Json.Read<SignedEnvelope>(Path.Combine(web, "beta", "latest.json"));
        var index = System.Text.Json.JsonSerializer.Deserialize<ChannelIndex>(Signing.Verify(envelope, adoption.KeyId, key), Json.Options)!;
        Task<byte[]?> OverrideIndex(ChannelIndex replacement, string path, CancellationToken ct) => path == "beta/latest.json" ? Task.FromResult<byte[]?>(Json.Bytes(Signing.Sign(Json.Bytes(replacement), adoption.KeyId, key))) : Read(path, ct);
        await RejectAsync(() => BetaHistory.Read((p, ct) => OverrideIndex(index with { Channel = "stable" }, p, ct), adoption, contract), "signed wrong channel rejected");
        await RejectAsync(() => BetaHistory.Read((p, ct) => OverrideIndex(index with { Manifest = "/foreign/manifest.json" }, p, ct), adoption, contract), "signed foreign manifest route rejected");
        await RejectAsync(() => BetaHistory.Read((p, ct) => OverrideIndex(index with { ManifestSha256 = new('0', 64) }, p, ct), adoption, contract), "manifest digest mismatch rejected");
        await RejectAsync(() => BetaHistory.Read((p, ct) => p.EndsWith("manifest.signature.json") ? Task.FromResult<byte[]?>(null) : Read(p, ct), adoption, contract), "missing manifest signature never accepted");
        await RejectAsync(() => BetaHistory.Read((p, ct) => p.EndsWith("manifest.json") ? Task.FromResult<byte[]?>(null) : Read(p, ct), adoption, contract), "missing manifest never interpreted as empty history");
        return checks;
    }
}
