namespace StarSeagulls.Publisher;

public sealed record BaselineSelection(string Reference, string Commit)
{
    public override string ToString() => Reference.Replace(BaselineChoices.TagNamespace, "", StringComparison.Ordinal) + " — " + Commit[..Math.Min(12, Commit.Length)];
}
public static class BaselineChoices
{
    public const string TagNamespace = "refs/publisher/tags/";
    public const string OriginalPrefix = TagNamespace + "baseline/";
    public static List<BaselineSelection> From(RefreshedSources sources) => sources.Candidates
        .Where(c => c.Reference.StartsWith(OriginalPrefix, StringComparison.Ordinal))
        .Select(c => new BaselineSelection(c.Reference, c.Commit)).OrderBy(c => c.Reference, StringComparer.Ordinal).ToList();
    public static string Verify(RefreshedSources sources, BaselineSelection? selection)
    {
        if (selection == null) throw new PublisherException("Choisissez le tag de l'original Steam dans la liste des références originales.");
        if (!selection.Reference.StartsWith(OriginalPrefix, StringComparison.Ordinal)) throw new PublisherException("La référence originale doit être un tag baseline/ récupéré depuis Forgejo.");
        var current = sources.Candidates.SingleOrDefault(c => c.Reference == selection.Reference);
        if (current == null || current.Commit != selection.Commit) throw new PublisherException("Le tag de l'original a disparu ou changé. Actualisez les choix et sélectionnez explicitement la référence à utiliser.");
        return selection.Commit;
    }
}
