using System.Security.Cryptography;
using System.Text.Json;

namespace StarSeagulls.Publisher;

public sealed record HistoryCandidate(string ManifestPath, string ManifestSha256, PatchManifest Manifest)
{
    public override string ToString() => $"{Manifest.Version} — build {Manifest.Build} — {ManifestSha256[..12]}";
}
public sealed record LocalHistory(List<HistoryCandidate> Tips, int Incompatible, List<string> Issues);
public static class PackagePlanning
{
    public static void RequireAvailableVersion(string outputRoot, string version)
    {
        SafePaths.Version(version);
        if (string.IsNullOrWhiteSpace(outputRoot)) throw new PublisherException("Choisissez le dossier privé des paquets.");
        var root = Path.GetFullPath(outputRoot); SafePaths.RejectLinks(root);
        var destination = SafePaths.Under(root, version);
        if (Directory.Exists(destination) || File.Exists(destination)) throw new PublisherException("Version déjà préparée : choisissez une nouvelle version ou consultez le paquet existant dans Paquets locaux.");
    }
    public static string VersionFromTag(string tag)
    {
        var value = tag.Trim(); if (value.Length > 1 && (value[0] is 'v' or 'V') && char.IsDigit(value[1])) value = value[1..];
        value = value.ToLowerInvariant(); SafePaths.Version(value); return value;
    }
    public static string SuggestVersion(string tag, bool experiment, string outputRoot)
    {
        var version = VersionFromTag(tag); if (!experiment) return version;
        SafePaths.RejectLinks(outputRoot); var prefix = version + "-test."; long highest = 0;
        if (Directory.Exists(outputRoot)) foreach (var entry in Directory.EnumerateFileSystemEntries(outputRoot))
        {
            var name = Path.GetFileName(entry);
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && long.TryParse(name[prefix.Length..], out var n) && n > highest) highest = n;
        }
        var result = prefix + checked(highest + 1); SafePaths.Version(result); return result;
    }
    public static bool Compatible(PatchManifest manifest, string baseline, string inventory, string mode)
    {
        var identity = PackageVerifier.BaselineIdentity(manifest);
        var digest = PackageVerifier.BaselineInventory(manifest);
        return identity == baseline && digest == inventory && (mode switch
        {
            "experiment" => manifest.Experiment != null,
            "local" => manifest.Sources != null && manifest.Experiment == null,
            "publication" => PackageVerifier.PublicationFormat(manifest) && manifest.Experiment == null,
            _ => false
        });
    }
    public static LocalHistory FindLocal(string root, string baseline, string inventory, string mode)
    {
        SafePaths.RejectLinks(root); var entries = new List<HistoryCandidate>(); var issues = new List<string>(); var incompatible = 0;
        if (!Directory.Exists(root)) return new([], 0, []);
        foreach (var folder in Directory.EnumerateDirectories(root).Order(StringComparer.Ordinal))
        {
            if (Path.GetFileName(folder).StartsWith('.')) continue;
            var path = Path.Combine(folder, "manifest.json"); if (!File.Exists(path)) continue;
            try
            {
                SafePaths.RejectLinks(path); var manifest = PackageVerifier.ReadManifest(path);
                if (!Compatible(manifest, baseline, inventory, mode)) { incompatible++; continue; }
                entries.Add(new(path, Json.FileHash(path), manifest));
            }
            catch (Exception ex) when (ex is PublisherException or IOException or JsonException or UnauthorizedAccessException) { issues.Add(Path.GetFileName(folder) + " : " + ex.Message); }
        }
        var unique = entries.GroupBy(e => e.ManifestSha256, StringComparer.Ordinal).Select(g => g.First()).ToList();
        var parents = unique.Select(e => e.Manifest.PreviousManifestSha256).Where(h => h != null).ToHashSet(StringComparer.Ordinal);
        return new(unique.Where(e => !parents.Contains(e.ManifestSha256)).OrderByDescending(e => e.Manifest.Build).ToList(), incompatible, issues);
    }
    public static HistoryCandidate VerifyLocal(HistoryCandidate candidate)
    {
        if (Json.FileHash(candidate.ManifestPath) != candidate.ManifestSha256) throw new PublisherException("Le manifeste précédent a changé. Actualisez l'historique.");
        var manifest = PackageVerifier.Verify(Path.GetDirectoryName(candidate.ManifestPath)!);
        if (Json.FileHash(candidate.ManifestPath) != candidate.ManifestSha256 || manifest.Version != candidate.Manifest.Version) throw new PublisherException("Paquet précédent modifié pendant sa vérification.");
        return candidate;
    }
}

public sealed record VerifiedBeta(ChannelIndex Index, byte[] ManifestBytes, string IndexSha256);
public static class BetaHistory
{
    // Only public metadata and the adopted public key are needed. Never load a private signing/SSH key.
    public static async Task<VerifiedBeta?> Read(Func<string, CancellationToken, Task<byte[]?>> read, Adoption adoption, byte[] contract, CancellationToken ct = default)
    {
        if (adoption.Schema != "star-seagulls.publisher-adoption/1" || Json.Hash(contract) != adoption.ContractSha256) throw new PublisherException("Accord de confiance absent ou contrat modifié.");
        Builder.RequireText(adoption.LauncherEvidence, adoption.WebEvidence, adoption.TrustEvidence, adoption.ApprovedBy, adoption.KeyId); Builder.Hash(adoption.CompatibilitySha256);
        using var key = ECDsa.Create(); key.ImportFromPem(adoption.PublicKeyPem);
        var bytes = await read("beta/latest.json", ct); if (bytes == null) return null;
        var envelope = JsonSerializer.Deserialize<SignedEnvelope>(bytes, Json.Options) ?? throw new PublisherException("Annonce bêta vide.");
        var index = JsonSerializer.Deserialize<ChannelIndex>(Signing.Verify(envelope, adoption.KeyId, key), Json.Options) ?? throw new PublisherException("Annonce bêta vide.");
        SafePaths.Version(index.Version); Builder.Hash(index.ManifestSha256);
        if (index.Schema != "star-seagulls.publisher-channel-draft/1" || index.Channel != "beta" || index.Product != "client" || index.Build < 1 || index.Build > Builder.MaxCounter || index.Revision < 1 || index.Revision > Builder.MaxCounter || index.CompatibilitySha256 != adoption.CompatibilitySha256 || index.Manifest != $"/updates/client/versions/{index.Version}/manifest.json") throw new PublisherException("Annonce bêta incompatible.");
        var prefix = "versions/" + index.Version + "/";
        var manifestBytes = await read(prefix + "manifest.json", ct) ?? throw new PublisherException("Manifeste bêta absent.");
        if (Json.Hash(manifestBytes) != index.ManifestSha256) throw new PublisherException("Empreinte du manifeste bêta incorrecte.");
        var signature = await read(prefix + "manifest.signature.json", ct) ?? throw new PublisherException("Signature du manifeste bêta absente.");
        var signed = JsonSerializer.Deserialize<SignedEnvelope>(signature, Json.Options) ?? throw new PublisherException("Signature bêta vide.");
        if (!Signing.Verify(signed, adoption.KeyId, key).SequenceEqual(manifestBytes)) throw new PublisherException("La signature bêta ne vise pas le manifeste reçu.");
        var manifest = JsonSerializer.Deserialize<PatchManifest>(manifestBytes, Json.Options) ?? throw new PublisherException("Manifeste bêta vide."); PackageVerifier.Validate(manifest);
        if (!PackageVerifier.PublicationFormat(manifest) || manifest.Version != index.Version || manifest.Build != index.Build) throw new PublisherException("Historique bêta incohérent.");
        return new(index, manifestBytes, Json.Hash(bytes));
    }
}
