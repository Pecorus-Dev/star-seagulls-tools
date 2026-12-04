namespace StarSeagulls.Publisher.Windows;

internal sealed record PrivatePilotRequest(BuildRequest Request, string Reason, string? OriginalDirectory = null);

// Reproducible private preparation for an already reviewed request. The product remains a GUI.
internal static class PrivatePilot
{
    internal static int Run(string file)
    {
        var input = Json.Read<PrivatePilotRequest>(file);
        Console.WriteLine("Lecture des deux commits et contrôle des contenus Git/LFS…");
        var builder = new Builder();
        var analysis = builder.AnalyzeExperimental(input.Request, input.Reason);
        object? originalComparison = null;
        if (!string.IsNullOrWhiteSpace(input.OriginalDirectory))
        {
            Console.WriteLine("Comparaison en lecture seule avec l'original conservé…");
            var original = FrozenDirectorySource.Inventory(input.OriginalDirectory).ToDictionary(f => f.Path, StringComparer.Ordinal);
            var baseline = analysis.Baseline.Files.Where(f => SafePaths.Excluded(f.Path) == null).ToDictionary(f => f.Path, StringComparer.Ordinal);
            var differences = original.Keys.Union(baseline.Keys).Where(path => !original.TryGetValue(path, out var a) || !baseline.TryGetValue(path, out var b) || a.Size != b.Size || a.Sha256 != b.Sha256).Order(StringComparer.Ordinal).ToList();
            originalComparison = new { state = differences.Count == 0 ? "same-admitted-files" : "differences-found", originalFiles = original.Count, baselineFiles = baseline.Count, differences, steamQualification = false };
        }
        Console.WriteLine("Préparation du paquet expérimental privé…");
        var package = builder.Prepare(analysis, input.Request.OutputRoot);
        PackageVerifier.Verify(package.Directory);
        File.WriteAllBytes(Path.Combine(package.Directory, "private-pilot-receipt.json"), Json.Bytes(new
        {
            state = "experimental-private-verified", baseline = analysis.Baseline.Commit,
            candidate = analysis.Candidate.Commit, steamVerification = "unverified", publication = "forbidden",
            package.ManifestSha256, files = package.Manifest.Files.Count, bytes = package.Report.DownloadBytes,
            originalComparison, at = DateTimeOffset.UtcNow
        }));
        Console.WriteLine("Paquet privé vérifié : " + package.Directory);
        return 0;
    }
}
