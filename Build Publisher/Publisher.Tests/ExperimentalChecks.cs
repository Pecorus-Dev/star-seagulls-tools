using System.Security.Cryptography;
using StarSeagulls.Publisher;

internal static class ExperimentalChecks
{
    internal static async Task<int> Run(BuildRequest request)
    {
        var checks = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
        void Reject(Action action, string name) { try { action(); } catch (Exception ex) when (ex is PublisherException or IOException) { Check(true, name); return; } throw new Exception("Expected rejection: " + name); }
        var builder = new Builder();
        request = request with { QualificationFile = Path.Combine(request.OutputRoot, "absent-proof.json") };
        Reject(() => builder.Analyze(request), "qualified route still requires real Steam proof");
        Reject(() => builder.AnalyzeExperimental(request, ""), "private experiment requires explicit reason");
        var analysis = builder.AnalyzeExperimental(request, "Synthetic private experiment consent");
        var measured = new List<(int Done, int Total)>();
        new GitSource(request.Repository).InspectMeasured(request.BaselineRef, null, (done, total) => measured.Add((done, total)));
        Check(measured[0].Done == 0 && measured[^1].Done == measured[^1].Total && measured[^1].Total == analysis.Baseline.Files.Count, "file progress measures verified files from zero to exact total");
        Check(measured.Select(m => m.Done).SequenceEqual(Enumerable.Range(0, measured.Count)), "measured file progress advances only after each completed file");
        Check(analysis.Report.Blockers.Count == 0 && analysis.Manifest.Steam == null && analysis.Manifest.Experiment?.Status == "unverified", "experiment uses truthful absence of Steam proof");
        Check(analysis.Manifest.Files.Count == 3 && analysis.Manifest.Files.Any(f => f.Usage == "solo") && analysis.Manifest.Files.All(f => SafePaths.Excluded(f.Path) == null), "experiment retains complete client/Solo selection and exclusions");
        var package = builder.Prepare(analysis, request.OutputRoot);
        var boundRules = ContentDecisions.Reconcile(analysis.Baseline, analysis.Candidate, []).Select(r => r with { Usage = r.Usage == "review" ? "shared" : r.Usage, Reason = "Fixture approval" }).ToList();
        var boundRuleFile = Path.Combine(request.OutputRoot, "bound-rules.json"); File.WriteAllBytes(boundRuleFile, Json.Bytes(boundRules));
        Check(builder.AnalyzeExperimental(request with { RulesFile = boundRuleFile }, "fixture").Report.Blockers.Count == 0, "exact content-bound decisions accepted by builder");
        var index = boundRules.FindIndex(r => r.Usage == "shared"); boundRules[index] = boundRules[index] with { CandidateSha256 = new string('0', 64) };
        File.WriteAllBytes(boundRuleFile, Json.Bytes(boundRules));
        var stale = builder.AnalyzeExperimental(request with { RulesFile = boundRuleFile }, "fixture");
        Check(stale.Report.Blockers.Any(b => b.Contains("Décision liée")), "builder detects stale decision independently of UI");
        Reject(() => builder.Prepare(stale, request.OutputRoot), "stale content decision prevents package preparation");
        var manifest = PackageVerifier.Verify(package.Directory);
        Check(manifest.Experiment?.Baseline.Identity == request.BaselineRef && manifest.CandidateCommit == request.CandidateRef, "reopened experiment retains pinned provenance");
        Reject(() => PackageVerifier.PublicFiles(manifest), "experiment has no public upload file set");
        Reject(() => PackageVerifier.Validate(manifest with { Experiment = null }), "stripping experiment metadata rejected");
        Reject(() => PackageVerifier.Validate(manifest with { Schema = "star-seagulls.publisher-draft/1", Experiment = null }), "renaming experiment as normal cannot replace missing Steam proof");
        Reject(() => PackageVerifier.Validate(manifest with { Experiment = manifest.Experiment! with { Status = "verified" } }), "relabeling experiment verified rejected");
        var transport = new NeverTransport(); using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        foreach (var channel in new[] { "beta", "stable" })
        {
            try { await new PublicationService().Publish(package.Directory, channel, 1, DateTimeOffset.UtcNow.AddHours(1), "unused", null!, null!, key, transport); throw new Exception("Experiment publication accepted."); }
            catch (PublisherException) { Check(transport.Calls == 0, "reopened experiment " + channel + " rejected before any transport"); }
        }
        var ruleFile = Path.Combine(request.OutputRoot, "unclassified-rules.json"); File.WriteAllBytes(ruleFile, Json.Bytes(new List<ContentRule>()));
        var unclassified = builder.AnalyzeExperimental(request with { RulesFile = ruleFile }, "fixture");
        Check(unclassified.Report.Blockers.Count > 0, "experiment still blocks unclassified differences");
        Reject(() => builder.Prepare(unclassified, request.OutputRoot), "unclassified experiment cannot prepare");
        var file = Path.Combine(package.Directory, manifest.Files[0].Download); File.AppendAllText(file, "altered");
        Reject(() => PackageVerifier.Verify(package.Directory), "experiment payload alteration detected");
        return checks;
    }
    private sealed class NeverTransport : IPublicationTransport
    {
        public int Calls { get; private set; }
        private Task Fail() { Calls++; throw new Exception("Transport must not be called."); }
        public Task<byte[]?> ReadIndex(string channel, CancellationToken ct) { Calls++; throw new Exception("Transport must not be called."); }
        public Task UploadImmutable(string relative, byte[] bytes, CancellationToken ct) => Fail();
        public Task UploadImmutableFile(string relative, string localFile, CancellationToken ct) => Fail();
        public Task VerifyRemote(string relative, string sha256, CancellationToken ct) => Fail();
        public Task ReplaceIndex(string channel, byte[] bytes, string? expectedOldHash, CancellationToken ct) => Fail();
    }
}
