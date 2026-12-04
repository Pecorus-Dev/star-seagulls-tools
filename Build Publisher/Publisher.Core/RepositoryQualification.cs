using System.Text.Json;

namespace StarSeagulls.Publisher;

public sealed record RepositoryProof(string MetadataCommit, string Path, SteamQualification Qualification)
{
    [System.Text.Json.Serialization.JsonIgnore] public string Fingerprint => Json.Hash(Json.Bytes(this));
}
public static class RepositoryQualifications
{
    public const string MetadataReference = "refs/remotes/origin/publisher-metadata";
    public static string PathFor(string baselineCommit)
    {
        if (baselineCommit.Length is not (40 or 64) || baselineCommit.Any(c => !"0123456789abcdef".Contains(c))) throw new PublisherException("Commit original invalide pour la recherche de qualification.");
        return ".publisher/steam-qualifications/" + baselineCommit + ".json";
    }
    public static RepositoryProof? Find(GitSource source, string baselineCommit, string candidateCommit, RefreshedSources references)
    {
        if (Path.GetFullPath(references.Repository) != source.Repository) throw new PublisherException("Le catalogue de qualification ne correspond pas au cache Git.");
        var path = PathFor(baselineCommit); var commits = new List<string> { source.Resolve(candidateCommit) };
        var metadata = references.Candidates.SingleOrDefault(r => r.Reference == MetadataReference);
        if (metadata != null) { if (source.Resolve(MetadataReference) != metadata.Commit) throw new PublisherException("Le catalogue Git a changé après actualisation."); commits.Add(metadata.Commit); }
        var proofs = new List<RepositoryProof>();
        foreach (var commit in commits.Distinct(StringComparer.Ordinal))
        {
            if (!source.ContainsFile(commit, path)) continue;
            SteamQualification proof;
            try { proof = JsonSerializer.Deserialize<SteamQualification>(source.ReadSmallText(commit, path), Json.Options) ?? throw new PublisherException("Qualification vide."); }
            catch (JsonException) { throw new PublisherException("La qualification versionnée n'est pas un document SteamQualification JSON valide : " + path); }
            PublisherInputs.RequireQualification(proof);
            if (proof.Commit != baselineCommit) throw new PublisherException("La qualification versionnée désigne une autre baseline.");
            proofs.Add(new(commit, path, proof));
        }
        if (proofs.Select(p => Json.Hash(Json.Bytes(p.Qualification))).Distinct().Count() > 1) throw new PublisherException("La publication et le catalogue contiennent des qualifications différentes. Faites réconcilier ces métadonnées.");
        return proofs.FirstOrDefault();
    }
}
