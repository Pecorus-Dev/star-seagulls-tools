using System.Text.RegularExpressions;

namespace StarSeagulls.Publisher;

// Private interchange data, never a payload for players. Git/API and effective LFS content remain authoritative.
public sealed record PublisherInput(string Schema, string ForgejoRepository, string ReleaseTag, string CandidateCommit,
    string BaselineTag, SteamQualification Steam);

public static class PublisherInputs
{
    public const string Schema = "star-seagulls.publisher-input/1";
    public static PublisherInput Read(string file)
    {
        SafePaths.RejectLinks(file);
        if (new FileInfo(file).Length > 1024 * 1024) throw new PublisherException("Référence Git Builder trop volumineuse.");
        var input = Json.Read<PublisherInput>(file); Validate(input); return input;
    }
    private static void Commit(string value) { if (value == null || !Regex.IsMatch(value, "^[0-9a-f]{40}([0-9a-f]{24})?$")) throw new PublisherException("Commit de référence invalide."); }
    private static void Tag(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Regex.IsMatch(value, "^[A-Za-z0-9][A-Za-z0-9._/-]{0,199}$") || value.Contains("..") || value.Contains("//") || value.EndsWith('/') || value.EndsWith('.') || value.Split('/').Any(p => p.StartsWith('.') || p.EndsWith(".lock", StringComparison.OrdinalIgnoreCase))) throw new PublisherException("Tag de référence invalide.");
    }
    public static void Validate(PublisherInput input)
    {
        if (input.Schema != Schema || input.ForgejoRepository != GitSource.GameOrigin) throw new PublisherException("Format ou dépôt de la référence Git Builder incompatible.");
        Tag(input.ReleaseTag); Tag(input.BaselineTag); Commit(input.CandidateCommit);
        if (!input.BaselineTag.StartsWith("baseline/", StringComparison.Ordinal)) throw new PublisherException("La référence originale doit être un tag baseline/.");
        RequireQualification(input.Steam);
    }
    public static void RequireQualification(SteamQualification qualification, bool allowLocal = false)
    {
        if (qualification == null) throw new PublisherException("Qualification Steam absente.");
        if (!(allowLocal && qualification.Commit == "local-sha256:" + qualification.InventorySha256)) Commit(qualification.Commit);
        if (qualification.InventorySha256 == null) throw new PublisherException("Inventaire de qualification absent."); Builder.Hash(qualification.InventorySha256);
        static bool Number(string? value) => value != null && Regex.IsMatch(value, "^[1-9][0-9]*$") && ulong.TryParse(value, out _);
        if (qualification.AppId != "212070" || !Number(qualification.BuildId) || qualification.DepotManifests == null || qualification.DepotManifests.Count == 0 || qualification.DepotManifests.Any(d => !Number(d.Key) || !Number(d.Value)) || qualification.QualifiedAt == default || qualification.QualifiedAt > DateTimeOffset.UtcNow)
            throw new PublisherException("Qualification Steam incomplète : identité, dépôts ou date invalides.");
        Builder.RequireText(qualification.Evidence, qualification.QualifiedBy);
    }
    public static BaselineSelection Baseline(PublisherInput input) => new(BaselineChoices.TagNamespace + input.BaselineTag, input.Steam.Commit);
    public static void VerifyBinding(PublisherInput input, RefreshedSources refreshed, ReleaseSelection release, PinnedSources pins)
    {
        Validate(input);
        if (input.ReleaseTag != release.Release.Tag || input.CandidateCommit != pins.CandidateCommit || input.Steam.Commit != pins.BaselineCommit || release.Commit != pins.CandidateCommit)
            throw new PublisherException("La référence Git Builder ne correspond pas à cette publication et à ses commits figés.");
        if (BaselineChoices.Verify(refreshed, Baseline(input)) != pins.BaselineCommit || refreshed.Candidates.SingleOrDefault(r => r.Reference == BaselineChoices.TagNamespace + input.ReleaseTag)?.Commit != pins.CandidateCommit)
            throw new PublisherException("Les tags Git Builder ne correspondent plus aux références annoncées par Forgejo.");
    }
    public static void VerifyInventory(SteamQualification qualification, Snapshot baseline, bool allowLocal = false)
    {
        RequireQualification(qualification, allowLocal);
        if (qualification.Commit != baseline.Commit || qualification.InventorySha256 != baseline.InventorySha256) throw new PublisherException("La preuve Steam ne correspond pas aux contenus effectifs de cette baseline. Faites vérifier la référence dans Git Builder.");
    }
}
