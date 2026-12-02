namespace StarSeagulls.Publisher;

// Approval belongs to an exact pair of contents, not a mutable path or branch.
public static class ContentDecisions
{
    public static bool Matches(ContentRule rule, string? baseline, string? candidate) =>
        rule.Bound && rule.BaselineSha256 == baseline && rule.CandidateSha256 == candidate;

    public static List<ContentRule> Reconcile(Snapshot baseline, Snapshot candidate, IEnumerable<ContentRule> remembered)
    {
        var old = remembered.ToDictionary(r => r.Path, StringComparer.Ordinal);
        var originals = baseline.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var modified = candidate.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        return originals.Keys.Union(modified.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(path =>
        {
            var a = originals.GetValueOrDefault(path)?.Sha256; var b = modified.GetValueOrDefault(path)?.Sha256;
            if (a == b) return null;
            var exclusion = SafePaths.Excluded(path);
            if (exclusion != null) return new ContentRule(path, "exclude", exclusion, a, b, true);
            if (old.TryGetValue(path, out var rule) && Matches(rule, a, b))
                return rule with { Usage = rule.Usage is "solo" or "multiplayer" ? "shared" : rule.Usage };
            return new ContentRule(path, "review", "", a, b, true);
        }).Where(r => r != null).Select(r => r!).ToList();
    }
}
