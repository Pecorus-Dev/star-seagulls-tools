using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using StarSeagulls.Publisher;


// No game data, no network, no NuGet test dependency. Every fixture has its own private directory and Git repository.
var root = Path.GetFullPath(args.FirstOrDefault() ?? Path.Combine(Environment.CurrentDirectory, ".publisher", "tests-" + Guid.NewGuid().ToString("N")));
Directory.CreateDirectory(root);
var repo = Path.Combine(root, "game-fixture"); Directory.CreateDirectory(repo);
int checks = 0;
void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); checks++; Console.WriteLine("PASS " + name); }
void Throws(Action action, string name) { try { action(); } catch (Exception ex) when (ex is PublisherException or IOException or CryptographicException) { Check(true, name); return; } throw new Exception("FAIL expected rejection: " + name); }
async Task Reject(Func<Task> action, string name) { try { await action(); } catch (Exception ex) when (ex is PublisherException or IOException or CryptographicException) { Check(true, name); return; } throw new Exception("FAIL expected rejection: " + name); }
string Git(params string[] values)
{
    var info = new ProcessStartInfo("git") { WorkingDirectory = repo, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
    GitEnvironment.PreserveArguments(info);
    foreach (var value in values) info.ArgumentList.Add(value);
    using var p = Process.Start(info)!; var output = p.StandardOutput.ReadToEnd(); var error = p.StandardError.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) throw new Exception(error); return output.Trim();
}
void Write(string path, string text) { var full = SafePaths.Under(repo, path); Directory.CreateDirectory(Path.GetDirectoryName(full)!); File.WriteAllText(full, text, new UTF8Encoding(false)); }
string Commit(string name) { Git("add", "--", "."); Git("-c", "user.name=Publisher Fixture", "-c", "user.email=fixture@invalid", "-c", "core.hooksPath=NUL", "commit", "-qm", name); return Git("rev-parse", "HEAD"); }
string Save<T>(string name, T value) { var path = Path.Combine(root, name); File.WriteAllBytes(path, Json.Bytes(value)); return path; }
string Hash(string value) => Json.Hash(Encoding.UTF8.GetBytes(value));

Git("init", "--quiet");
Git("remote", "add", "origin", "ssh://git@10.0.0.7:222/forgejo/Star-Seagulls-Game.git"); // Metadata only; tests never contact the remote.
Write("data/a.pak", "original-a"); Write("data/b.pak", "original-b"); Write("cloud/server.xml", "original-solo"); Write("settings/player.ini", "base-settings");
var baseline = Commit("synthetic original");
var source = new GitSource(repo); var inventory = source.Inspect(baseline);
// The numbers below are fixture identifiers only; no file is ever sent to the real Web server.
var q = new SteamQualification(baseline, inventory.InventorySha256, "212070", "999999", new() { ["999999"] = "999999" }, "Synthetic isolated test evidence", "automated-fixture", DateTimeOffset.UtcNow.AddMinutes(-1));
var qualification = Save("qualification.json", q);
var rules = Save("rules.json", new List<ContentRule> {
    new("data/a.pak", "shared", "synthetic client archive"), new("data/b.pak", "multiplayer", "synthetic client archive"),
    new("cloud/server.xml", "solo", "synthetic localhost server"), new("data/added.lua", "solo", "synthetic addition"),
    new("settings/player.ini", "preserve", "player-specific configuration"), new("data/lfs.pak", "shared", "LFS fixture") });
var notes = Path.Combine(root, "notes.md"); File.WriteAllText(notes, "Synthetic fixture only.");
Write("data/a.pak", "patch-a-1"); Write("cloud/server.xml", "patch-solo"); Write("data/added.lua", "owned-addition");
Write("AGENTS.md", "must never distribute"); Write(".publisher/secret.json", "private"); Write("README.md", "administration"); Write(".gitkeep", "");
Write("saves/save.dat", "private-save"); Write("accounts/user.txt", "private-account"); Write("settings/player.ini", "personal");
var v1 = Commit("synthetic patch 1");
Write("data/a.pak", "DIRTY ACTIVE FILE MUST NOT SHIP");
var builder = new Builder();
BuildRequest Request(string candidate, string version, long build, string? previous = null) => new(repo, baseline, candidate, qualification, rules, previous, version, build, 1, notes, Path.Combine(root, "packages"));
var a1 = builder.Analyze(Request(v1, "fixture-1", 1));
Check(a1.Report.Blockers.Count == 0, "qualified fixture can prepare");
Check(a1.Manifest.Files.Count == 3 && a1.Manifest.Files.Any(f => f.Usage == "solo"), "complete client and Solo selection");
Check(a1.Report.Differences.Count(d => d.Status == "excluded") == 7, "administration saves accounts and player variables excluded");
var p1 = builder.Prepare(a1, Path.Combine(root, "packages"));
Check(File.ReadAllText(Path.Combine(p1.Directory, "payload", "data", "a.pak")) == "patch-a-1", "dirty active worktree ignored");
Check(p1.Report.DownloadBytes == p1.Manifest.Files.Sum(f => f.Size), "download size is complete target");
Throws(() => builder.Prepare(a1, Path.Combine(root, "packages")), "local version immutable");
var wrongQ = Save("wrong-qualification.json", q with { BuildId = "", InventorySha256 = new('0', 64) });
Check(builder.Analyze(Request(v1, "bad-base", 2) with { QualificationFile = wrongQ }).Report.Blockers.Count == 2, "unqualified or wrong Steam build blocked");
Write("data/a.pak", "patch-a-2"); Write("data/b.pak", "patch-b-2"); var v2 = Commit("synthetic patch 2");
var p2 = builder.Prepare(builder.Analyze(Request(v2, "fixture-2", 2, Path.Combine(p1.Directory, "manifest.json"))), Path.Combine(root, "packages"));
Check(p2.Manifest.Files.Count == 4 && p2.Report.Differences.Any(d => d.Path == "cloud/server.xml" && d.Status == "retained"), "unchanged required files retained for fresh install and version skip");
Write("data/a.pak", "original-a"); File.Delete(Path.Combine(repo, "data", "added.lua")); var v3 = Commit("synthetic patch 3 retires earlier content");
var p3 = builder.Prepare(builder.Analyze(Request(v3, "fixture-3", 3, Path.Combine(p2.Directory, "manifest.json"))), Path.Combine(root, "packages"));
Check(p3.Manifest.Retirements.Count == 2, "replacement restore and owned addition removal explicit");
var restore = p3.Manifest.Retirements.Single(r => r.Path == "data/a.pak"); var remove = p3.Manifest.Retirements.Single(r => r.Path == "data/added.lua");
Check(restore.AllowedCurrentHashes.Contains(Hash("patch-a-1")) && restore.AllowedCurrentHashes.Contains(Hash("patch-a-2")), "cumulative history covers skipped versions");
Check(RestorationPolicy.Decide(restore, Hash("patch-a-1"), Hash("original-a"), true) == "restore-original", "compatible backup restores replacement");
Check(RestorationPolicy.Decide(restore, Hash("patch-a-1"), Hash("wrong-backup"), true) == "missing-compatible-backup", "wrong backup rejected");
Check(RestorationPolicy.Decide(remove, Hash("unknown-local"), null, true) == "conflict", "unknown local file never deleted");
Check(RestorationPolicy.Decide(remove, Hash("owned-addition"), null, false) == "conflict", "hash alone never establishes ownership");
Check(RestorationPolicy.Decide(remove, Hash("owned-addition"), null, true) == "remove-owned-addition", "known owned addition can retire");
Check(RestorationPolicy.Decide(remove, null, null, true) == "already-absent", "retiring absent addition is idempotent");
Check(RestorationPolicy.Decide(restore, Hash("original-a"), null, true) == "already-original", "restoring original is idempotent");
Throws(() => builder.Analyze(Request(v1, "counter-overflow", long.MaxValue)), "cross-client counter overflow rejected");
Throws(() => builder.Prepare(a1, Path.Combine(repo, "output")), "source game cannot be used for output");
Write("unclassified.bin", "review me"); var unclassified = Commit("unclassified");
var blocked = builder.Analyze(Request(unclassified, "unclassified", 4)); Check(blocked.Report.Blockers.Any(b => b.Contains("non classée")), "unclassified difference blocks package");
Throws(() => builder.Prepare(blocked, Path.Combine(root, "packages")), "blocked analysis cannot prepare");
File.Delete(Path.Combine(repo, "unclassified.bin")); File.Delete(Path.Combine(repo, "data", "b.pak")); var deleted = Commit("delete original");
Check(builder.Analyze(Request(deleted, "deleted", 5)).Report.Blockers.Any(b => b.Contains("Suppression")), "original deletion not silently included");
Write("data/b.pak", "patch-b-2");
foreach (var path in new[] { "../escape", "C:/escape", "data\\escape", "data/CON.txt", "data/end.", "data/a:stream", "data//x", "data/é.pak" }) Throws(() => SafePaths.Relative(path), "unsafe path " + path);
Throws(() => SafePaths.Unique(["data/a.pak", "data/A.pak"]), "case collision");
Throws(() => SafePaths.Unique(["data", "data/file"]), "file directory collision");
var lfsBytes = Encoding.UTF8.GetBytes("real synthetic LFS payload"); var lfsHash = Json.Hash(lfsBytes);
Write("data/lfs.pak", $"version https://git-lfs.github.com/spec/v1\noid sha256:{lfsHash}\nsize {lfsBytes.Length}\n");
var lfsCommit = Commit("pointer fixture"); Throws(() => source.Inspect(lfsCommit), "missing LFS content rejected");
var lfsPath = Path.Combine(repo, ".git", "lfs", "objects", lfsHash[..2], lfsHash.Substring(2, 2), lfsHash); Directory.CreateDirectory(Path.GetDirectoryName(lfsPath)!); File.WriteAllBytes(lfsPath, lfsBytes);
Check(source.Inspect(lfsCommit).Files.Single(f => f.Path == "data/lfs.pak").Sha256 == lfsHash, "LFS effective bytes verified");
File.WriteAllBytes(lfsPath, new byte[lfsBytes.Length]); Throws(() => source.Inspect(lfsCommit), "corrupt LFS content rejected");
File.WriteAllBytes(lfsPath, lfsBytes);
var largeContent = new string('x', 270000); Write("data/large.pak", largeContent); var largeCommit = Commit("streamed blob fixture");
var largeFile = source.Inspect(largeCommit).Files.Single(f => f.Path == "data/large.pak");
Check(largeFile.Size == largeContent.Length && largeFile.Sha256 == Hash(largeContent), "large Git blob streamed with exact size and hash");
var largeExport = Path.Combine(root, "large-export.pak"); source.Export(largeFile, largeExport);
Check(Json.FileHash(largeExport) == largeFile.Sha256, "large whole archive export verified");
using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256); using var otherKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
var payload = Encoding.UTF8.GetBytes("exact signed UTF8 bytes"); var envelope = Signing.Sign(payload, "fixture-key", key);
Check(Signing.Verify(envelope, "fixture-key", key).SequenceEqual(payload), "P256 signature valid");
Throws(() => Signing.Verify(envelope with { Payload = Convert.ToBase64String(Encoding.UTF8.GetBytes("altered")) }, "fixture-key", key), "altered signed document rejected");
Throws(() => Signing.Verify(envelope, "fixture-key", otherKey), "wrong public key rejected");
Throws(() => Signing.Verify(envelope, "wrong-key-id", key), "wrong key identity rejected");
var vectorRoot = new DirectoryInfo(AppContext.BaseDirectory);
while (vectorRoot != null && !Directory.Exists(Path.Combine(vectorRoot.FullName, "docs", "publisher-vectors"))) vectorRoot = vectorRoot.Parent;
if (vectorRoot == null) throw new Exception("Versioned signature vectors missing.");
var vectors = Path.Combine(vectorRoot.FullName, "docs", "publisher-vectors");
using var vectorKey = ECDsa.Create(); vectorKey.ImportFromPem(File.ReadAllText(Path.Combine(vectors, "public.pem")));
Check(Signing.Verify(Json.Read<SignedEnvelope>(Path.Combine(vectors, "valid.json")), "fixture-key", vectorKey).SequenceEqual(File.ReadAllBytes(Path.Combine(vectors, "payload.txt"))), "versioned public signature vector accepted");
Throws(() => Signing.Verify(Json.Read<SignedEnvelope>(Path.Combine(vectors, "tampered.json")), "fixture-key", vectorKey), "versioned tampered vector rejected");
Throws(() => Signing.Verify(Json.Read<SignedEnvelope>(Path.Combine(vectors, "wrong-key-id.json")), "fixture-key", vectorKey), "versioned wrong-key-id vector rejected");
// Public vectors contain no private key. They can be consumed by Launcher during contract adoption.
Save("signature-vector.valid.json", envelope); File.WriteAllText(Path.Combine(root, "signature-vector.public.pem"), key.ExportSubjectPublicKeyInfoPem()); File.WriteAllBytes(Path.Combine(root, "signature-vector.payload.txt"), payload);
var contract = Path.Combine(root, "contract.fixture.txt"); File.WriteAllText(contract, "synthetic proposed contract");
var adoption = new Adoption("star-seagulls.publisher-adoption/1", Json.FileHash(contract), "fixture-launcher-test", "fixture-web-test", "fixture-trust-test", new('a', 64), "fixture-key", key.ExportSubjectPublicKeyInfoPem(), "fixture-human");
PublicationApproval Approval(PreparedPackage p, string channel, long revision = 1) => new(p.ManifestSha256, channel, revision, "fixture-human");
var service = new PublicationService(); var transport = new SandboxTransport(Path.Combine(root, "isolated-web")) { FailAfterUploads = 1 };
await Reject(() => service.Publish(p1.Directory, "beta", 1, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p1, "beta"), key, transport), "interrupted transfer rejected");
Check(await transport.ReadIndex("beta", default) == null, "interrupted transfer never announces incomplete version");
transport.FailAfterUploads = null;
var betaReceipt = await service.Publish(p1.Directory, "beta", 1, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p1, "beta"), key, transport);
Check(betaReceipt.ManifestSha256 == p1.ManifestSha256, "beta exact package announcement verified");
var disconnected = builder.Prepare(builder.Analyze(Request(v2, "missing-history", 2)), Path.Combine(root, "packages"));
await Reject(() => service.Publish(disconnected.Directory, "beta", 2, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(disconnected, "beta", 2), key, transport), "new beta cannot discard currently announced managed history");
var wrongChannelTransport = new SandboxTransport(Path.Combine(root, "wrong-channel-web"));
var badIndex = new ChannelIndex("star-seagulls.publisher-channel-draft/1", "client", "stable", 1, DateTimeOffset.UtcNow.AddHours(1), p1.Manifest.Version, 1, "/updates/client/versions/fixture-1/manifest.json", p1.ManifestSha256, new('a', 64));
await wrongChannelTransport.UploadImmutable("beta/latest.json", Json.Bytes(Signing.Sign(Json.Bytes(badIndex), "fixture-key", key)), default);
await Reject(() => service.Publish(p1.Directory, "beta", 2, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p1, "beta", 2), key, wrongChannelTransport), "signed metadata for wrong channel rejected");
Check(!File.Exists(Path.Combine(root, "isolated-web", "versions", p1.Manifest.Version, "private-report.json")), "private report never uploaded");
await Reject(() => service.Publish(p1.Directory, "stable", 1, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p1, "stable"), key, transport), "stable blocked without distributed beta acceptance");
var acceptance = new Acceptance(p1.ManifestSha256, betaReceipt.IndexSha256, "fixture-launcher", "fixture-multiplayer", "fixture-solo", "fixture-first", "fixture-skip", "fixture-restore", "fixture-human");
var immutableDir = Path.Combine(root, "isolated-web", "versions", p1.Manifest.Version);
var before = Directory.GetFiles(immutableDir, "*", SearchOption.AllDirectories).ToDictionary(f => f, Json.FileHash);
var stableReceipt = await service.Publish(p1.Directory, "stable", 1, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p1, "stable"), key, transport, acceptance, betaReceipt);
Check(stableReceipt.ManifestSha256 == betaReceipt.ManifestSha256 && before.All(f => Json.FileHash(f.Key) == f.Value), "stable promotion leaves beta content and signatures byte-identical");
var index = System.Text.Json.JsonSerializer.Deserialize<SignedEnvelope>((await transport.ReadIndex("stable", default))!, Json.Options)!;
var stableIndex = System.Text.Json.JsonSerializer.Deserialize<ChannelIndex>(Signing.Verify(index, "fixture-key", key), Json.Options)!;
Check(stableIndex.Channel == "stable", "promotion signs stable-specific metadata");
await Reject(() => service.Publish(p1.Directory, "beta", 1, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p1, "beta"), key, transport), "metadata revision replay blocked");
await Reject(() => service.Publish(p2.Directory, "beta", 2, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p1, "beta", 2), key, transport), "approval for different package rejected");
await Reject(() => service.Publish(p2.Directory, "beta", 2, DateTimeOffset.UtcNow.AddHours(1), contract, adoption with { LauncherEvidence = "" }, Approval(p2, "beta", 2), key, transport), "unproven contract adoption rejected");
await Reject(() => service.Publish(p2.Directory, "beta", 2, DateTimeOffset.UtcNow.AddHours(-1), contract, adoption, Approval(p2, "beta", 2), key, transport), "expired announcement rejected");
transport.FailAfterUploads = transport.UploadCount + 1;
await Reject(() => service.Publish(p2.Directory, "beta", 2, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p2, "beta", 2), key, transport), "interrupted update rejected");
Check(Json.Hash((await transport.ReadIndex("beta", default))!) == betaReceipt.IndexSha256, "interrupted update preserves earlier beta index");
transport.FailAfterUploads = null;
await service.Publish(p2.Directory, "beta", 2, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p2, "beta", 2), key, transport);
await Reject(() => service.Publish(p1.Directory, "beta", 3, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p1, "beta", 3), key, transport), "build downgrade blocked");
await Reject(() => service.Publish(p1.Directory, "stable", 2, DateTimeOffset.UtcNow.AddHours(1), contract, adoption, Approval(p1, "stable", 2), key, transport, acceptance, betaReceipt), "acceptance for beta no longer announced rejected");
await Reject(() => transport.ReplaceIndex("beta", Encoding.UTF8.GetBytes("race"), new('0', 64), default), "concurrent index change rejected");
checks += await PackagePlanningChecks.Run(root, p1, p2, adoption, File.ReadAllBytes(contract), key, Path.Combine(root, "isolated-web"));
var payloadFile = Path.Combine(p3.Directory, "payload", "data", "b.pak"); File.AppendAllText(payloadFile, "corrupt"); Throws(() => PackageVerifier.Verify(p3.Directory), "tampered package rejected");
var remoteFile = Path.Combine(immutableDir, "payload", "data", "a.pak"); File.AppendAllText(remoteFile, "corrupt");
await Reject(() => transport.VerifyRemote("versions/fixture-1/payload/data/a.pak", Hash("patch-a-1"), default), "remote content alteration rejected");
Save("ui-session.json", Request(v1, "ui-fixture", 1) with { OutputRoot = Path.Combine(root, "gui-packages") });
checks += await ReferenceBaselineChecks.Run(root, Request(v1, "reference-source", 1), Request(v3, "reference-retired", 2));
checks += ContentDecisionChecks.Run();
checks += await GuidedWorkflowChecks.Run(root, repo, baseline, v1);
checks += ExternalToolChecks.Run(root, repo, v1);
checks += await ForgejoChecks.Run(root, repo, baseline, v1);
checks += await TargetRepositoryChecks.Run(root, Request(v1, "target-source", 1));
checks += PublisherInputChecks.Run(root, repo, baseline, v1, q);
checks += RepositoryQualificationChecks.Run(root);
checks += await LocalSourceChecks.Run(root);
checks += await ExperimentalChecks.Run(Request(v1, "private-experiment-fixture", 100));
Console.WriteLine($"\n{checks} checks passed. Private fixtures: {root}");
