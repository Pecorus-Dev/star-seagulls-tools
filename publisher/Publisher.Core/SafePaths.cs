using System.Text.RegularExpressions;

namespace StarSeagulls.Publisher;

public static partial class SafePaths
{
    [GeneratedRegex("^[a-z0-9][a-z0-9.-]{0,79}$", RegexOptions.CultureInvariant)] private static partial Regex VersionPattern();
    [GeneratedRegex("^(con|prn|aux|nul|com[0-9]|lpt[0-9])($|\\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex DevicePattern();
    public static string Relative(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || path.StartsWith('/') || path.Length > 220)
            throw new PublisherException($"Chemin non portable : {path}");
        foreach (var part in path.Split('/'))
            if (part is "" or "." or ".." || part.EndsWith(' ') || part.EndsWith('.') || DevicePattern().IsMatch(part) ||
                part.Any(c => c < 32 || c > 126 || "<>:\"|?*".Contains(c)))
                throw new PublisherException($"Chemin Windows dangereux ou non ASCII : {path}");
        return path;
    }
    public static void Version(string version) { if (!VersionPattern().IsMatch(version) || version.Contains("..")) throw new PublisherException("Version invalide."); }
    public static string Under(string root, string relative)
    {
        Relative(relative);
        RejectLinks(root);
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        RejectLinks(full);
        return full;
    }
    public static void RejectLinks(string path)
    {
        var current = Path.GetFullPath(path);
        while (current != null)
        {
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new PublisherException($"Lien/jonction interdit : {current}");
            current = Path.GetDirectoryName(current);
        }
    }
    public static string? Excluded(string path)
    {
        var parts = path.Split('/'); var name = parts[^1];
        if (parts.Any(p => p.StartsWith('.') || new[] { "steamapps", "backups", "backup", "saves", "save", "accounts", "database", "databases", "logs", "personal", "node_modules" }.Contains(p, StringComparer.OrdinalIgnoreCase))) return "Métadonnées, données privées ou sauvegardes";
        if (name.Equals("AGENTS.md", StringComparison.OrdinalIgnoreCase) || name.StartsWith("README", StringComparison.OrdinalIgnoreCase) ||
            new[] { ".bak", ".backup", ".db", ".sqlite", ".log", ".pem", ".key", ".pfx", ".p12" }.Any(e => name.EndsWith(e, StringComparison.OrdinalIgnoreCase))) return "Administration, secret ou données personnelles";
        return null;
    }
    public static void Unique(IEnumerable<string> paths)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths) if (!set.Add(Relative(path))) throw new PublisherException($"Collision de chemins : {path}");
        foreach (var path in set)
        {
            var parent = path;
            while (parent.Contains('/')) { parent = parent[..parent.LastIndexOf('/')]; if (set.Contains(parent)) throw new PublisherException($"Collision fichier/dossier : {path}"); }
        }
    }
}
