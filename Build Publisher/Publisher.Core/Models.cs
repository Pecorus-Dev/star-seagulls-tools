using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StarSeagulls.Publisher;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    public static byte[] Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Options);
    public static T Read<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllBytes(path), Options) ?? throw new InvalidDataException("Document JSON vide.");
    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public static string FileHash(string path) { using var s = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant(); }
}

public sealed record SourceFile(string Path, long Size, string Sha256, string ObjectId, string? LfsObject);
public sealed record Snapshot(string Commit, string InventorySha256, List<SourceFile> Files);
public sealed record SteamQualification(string Commit, string InventorySha256, string AppId, string BuildId,
    Dictionary<string, string> DepotManifests, string Evidence, string QualifiedBy, DateTimeOffset QualifiedAt);
// Exact paths only. No broad directory allowlist can silently admit a new file.
public sealed record ContentRule(string Path, string Usage, string Reason, string? BaselineSha256 = null, string? CandidateSha256 = null, bool Bound = false, string? OriginalReason = null);
public sealed record BuildRequest(string Repository, string BaselineRef, string CandidateRef, string QualificationFile,
    string RulesFile, string? PreviousManifest, string Version, long Build, long MinLauncherBuild, string NotesFile, string OutputRoot);
public sealed record PatchFile(string Path, string Usage, string Operation, long Size, string Sha256, string? OriginalSha256, string Download);
public sealed record ManagedPath(string Path, string Usage, string? OriginalSha256, List<string> KnownPatchHashes);
public sealed record Retirement(string Path, string Operation, string? OriginalSha256, List<string> AllowedCurrentHashes);
public sealed record PatchManifest(string Schema, string Product, string Version, long Build, long MinLauncherBuild,
    SteamQualification? Steam, string ForgejoRepository, string CandidateCommit, string? PreviousManifestSha256, List<PatchFile> Files,
    List<ManagedPath> ManagedHistory, List<Retirement> Retirements, string NotesSha256,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SourceProvenance? Sources = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ExperimentalReference? Experiment = null);
public sealed record ExperimentalReference(string Status, SourceIdentity Baseline, SourceIdentity Candidate, string Reason);
public sealed record Difference(string Path, string Status, string Usage, long Size, string? Sha256, string Reason);
public sealed record BuildReport(string BaselineCommit, string CandidateCommit, string Version, long DownloadBytes,
    List<Difference> Differences, List<string> Blockers);
public sealed record PreparedPackage(string Directory, string ManifestSha256, PatchManifest Manifest, BuildReport Report);
public sealed record SignedEnvelope(string Algorithm, string KeyId, string Payload, string Signature);
public sealed record ChannelIndex(string Schema, string Product, string Channel, long Revision, DateTimeOffset ExpiresAt,
    string Version, long Build, string Manifest, string ManifestSha256, string CompatibilitySha256);
public sealed record Adoption(string Schema, string ContractSha256, string LauncherEvidence, string WebEvidence,
    string TrustEvidence, string CompatibilitySha256, string KeyId, string PublicKeyPem, string ApprovedBy);
public sealed record Acceptance(string ManifestSha256, string DistributedBetaIndexSha256, string LauncherEvidence,
    string Multiplayer, string Solo, string InitialInstall, string SkipUpdate, string Restoration, string ApprovedBy);
public sealed record PublicationApproval(string ManifestSha256, string Channel, long Revision, string ApprovedBy);
public sealed record PublicationReceipt(string Channel, string ManifestSha256, string IndexSha256, DateTimeOffset At, string ApprovedBy);

public class PublisherException(string message) : Exception(message);
public sealed class AccessFailure(string kind, string message) : PublisherException(message)
{
    public string Kind { get; } = kind;
}
