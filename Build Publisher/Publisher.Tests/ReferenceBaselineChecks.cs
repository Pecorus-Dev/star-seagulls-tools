using System.Security.Cryptography;
using StarSeagulls.Publisher;

internal static class ReferenceBaselineChecks
{
    internal static async Task<int> Run(string root, BuildRequest first, BuildRequest retired)
    {
        var checks = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS reference: " + name); }
        void Reject(Action action, string name) { try { action(); } catch (Exception ex) when (ex is PublisherException or IOException) { Check(true, name); return; } throw new Exception("Expected rejection: " + name); }
        async Task RejectAsync(Func<Task> action, string name) { try { await action(); } catch (PublisherException) { Check(true, name); return; } catch (IOException) { Check(true, name); return; } throw new Exception("Expected rejection: " + name); }
        var engine = new Builder(); var output = Path.Combine(root, "reference-packages");
        var request = first with { QualificationFile = Path.Combine(root, "absent-steam-qualification.json"), Version = "reference-1", Build = 1, PreviousManifest = null, OutputRoot = output };
        Check(!File.Exists(request.QualificationFile), "no Steam attestation exists");
        File.WriteAllBytes(Path.Combine(root, "ui-reference-session.json"), Json.Bytes(request with { Version = "ui-reference-without-attestation", OutputRoot = Path.Combine(root, "ui-reference-packages") }));
        var analysis = engine.AnalyzeReference(request);
        Check(analysis.Report.Blockers.Count == 0 && analysis.Manifest.Steam == null && analysis.Manifest.Experiment == null && analysis.Manifest.Sources?.Baseline.Identity == request.BaselineRef, "selected baseline prepares normally without false Steam identity or experimental flag");
        var p1 = engine.Prepare(analysis, output); PackageVerifier.Verify(p1.Directory);
        Check(PackageVerifier.PublicationFormat(p1.Manifest) && PackageVerifier.PublicFiles(p1.Manifest).Contains("manifest.json"), "reference format has a normal publication file set");
        Reject(() => engine.Prepare(analysis, output), "reference version remains immutable");
        var next = retired with { QualificationFile = request.QualificationFile, Version = "reference-2", Build = 2, PreviousManifest = Path.Combine(p1.Directory, "manifest.json"), OutputRoot = output };
        var p2 = engine.Prepare(engine.AnalyzeReference(next), output);
        Check(p2.Manifest.Retirements.Count == 2 && p2.Manifest.PreviousManifestSha256 == p1.ManifestSha256, "history and restoration retained without Steam proof");
        Check(PackagePlanning.Compatible(p1.Manifest, analysis.Baseline.Commit, analysis.Baseline.InventorySha256, "publication"), "reference previous compatible with selected baseline");
        Reject(() => PackageVerifier.Validate(p1.Manifest with { Sources = null }), "missing source provenance rejected");
        Reject(() => PackageVerifier.Validate(p1.Manifest with { CandidateCommit = new('a', 40) }), "wrong candidate identity rejected");
        Reject(() => PackageVerifier.Validate(p1.Manifest with { Schema = "star-seagulls.publisher-draft/1" }), "reference cannot masquerade as legacy Steam-qualified format");
        var wrongBase = engine.AnalyzeReference(next with { BaselineRef = request.CandidateRef });
        Check(wrongBase.Report.Blockers.Any(b => b.Contains("Changement de base")), "changed baseline cannot silently reuse restoration history");
        var contract = Path.Combine(root, "reference-contract.fixture.txt"); File.WriteAllText(contract, "synthetic reference/1 contract adoption");
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var adoption = new Adoption("star-seagulls.publisher-adoption/1", Json.FileHash(contract), "fixture-launcher", "fixture-web", "fixture-trust", new('a', 64), "fixture-reference-key", key.ExportSubjectPublicKeyInfoPem(), "fixture-reviewer");
        var web = Path.Combine(root, "reference-web"); var transport = new SandboxTransport(web) { FailAfterUploads = 1 }; var service = new PublicationService();
        var approval = new PublicationApproval(p1.ManifestSha256, "beta", 1, "fixture-reviewer");
        await RejectAsync(() => service.Publish(p1.Directory, "beta", 1, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, approval, key, transport), "interrupted reference transfer rejected");
        Check(await transport.ReadIndex("beta", default) == null, "interrupted reference transfer never announces partial package");
        transport.FailAfterUploads = null;
        var receipt = await service.Publish(p1.Directory, "beta", 1, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, approval, key, transport);
        Check(receipt.ManifestSha256 == p1.ManifestSha256, "reference beta published only after exact package approval and contract adoption in sandbox");
        Task<byte[]?> Read(string path, CancellationToken ct) { ct.ThrowIfCancellationRequested(); var file = SafePaths.Under(web, path); return Task.FromResult(File.Exists(file) ? File.ReadAllBytes(file) : null); }
        Check((await BetaHistory.Read(Read, adoption, File.ReadAllBytes(contract)))?.Index.ManifestSha256 == p1.ManifestSha256, "signed reference history readable");
        await RejectAsync(() => service.Publish(p1.Directory, "stable", 1, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, approval with { Channel = "stable" }, key, transport), "reference stable still requires distributed beta acceptance");
        return checks;
    }
}
