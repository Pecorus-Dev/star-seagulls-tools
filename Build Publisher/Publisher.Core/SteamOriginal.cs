using System.Text.RegularExpressions;

namespace StarSeagulls.Publisher;

public sealed record OriginalFile(string Path, long Size, string Sha256);
public sealed record OriginalInventory(SteamIdentity Steam, string MetadataFile, List<OriginalFile> Files, List<string> Excluded)
{
    [System.Text.Json.Serialization.JsonIgnore] public string Hash => Json.Hash(Json.Bytes(new { Steam, Files }));
}
public static class SteamOriginal
{
    public const string Manifest = "steamapps/appmanifest_212070.acf";
    public static bool Managed(string path) => path != Manifest && SafePaths.Excluded(path) != null;
    public static string MetadataPath(string root)
    {
        root = Path.GetFullPath(root); SafePaths.RejectLinks(root);
        var metadata = SafePaths.Under(root, Manifest);
        if (!File.Exists(metadata))
        {
            var common = Directory.GetParent(root);
            if (common?.Name.Equals("common", StringComparison.OrdinalIgnoreCase) != true || common.Parent == null) throw new PublisherException("Appmanifest Steam introuvable dans l'original ou sa bibliothèque Steam.");
            metadata = Path.Combine(common.Parent.FullName, "appmanifest_212070.acf"); SafePaths.RejectLinks(metadata);
            if (!File.Exists(metadata)) throw new PublisherException("Appmanifest Steam introuvable dans cette bibliothèque.");
            var directory = Regex.Match(File.ReadAllText(metadata), "\"installdir\"\\s+\"([^\"]+)\"");
            if (!directory.Success || !directory.Groups[1].Value.Equals(Path.GetFileName(root), StringComparison.OrdinalIgnoreCase)) throw new PublisherException("Les métadonnées Steam ne désignent pas le dossier choisi.");
        }
        return metadata;
    }
    public static OriginalInventory Read(string root, CancellationToken ct = default)
    {
        root = Path.GetFullPath(root); SafePaths.RejectLinks(root);
        if (!Directory.Exists(root) || !File.Exists(SafePaths.Under(root, "win64/game.exe"))) throw new PublisherException("Choisissez un original du jeu contenant win64/game.exe.");
        if (File.Exists(Path.Combine(root, ".git")) || Directory.Exists(Path.Combine(root, ".git"))) throw new PublisherException("Ce dossier est un clone ou un worktree de développement. Utilisez une acquisition Steam propre distincte.");
        var metadata = MetadataPath(root);
        if (new FileInfo(metadata).Length > 1024 * 1024) throw new PublisherException("Métadonnées Steam trop volumineuses.");
        var identity = SteamDetection.Parse(File.ReadAllText(metadata), Json.FileHash(metadata));
        var files = new List<OriginalFile>(); var excluded = new List<string>(); var pending = new Stack<string>(); pending.Push(root);
        while (pending.TryPop(out var folder))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var child in Directory.EnumerateDirectories(folder)) { SafePaths.RejectLinks(child); var relative = Path.GetRelativePath(root, child).Replace('\\', '/'); if (SafePaths.Excluded(relative + "/placeholder") != null) excluded.Add(relative + "/"); else pending.Push(child); }
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                ct.ThrowIfCancellationRequested(); SafePaths.RejectLinks(file);
                var path = SafePaths.Relative(Path.GetRelativePath(root, file).Replace('\\', '/'));
                if (path == Manifest) continue;
                if (Managed(path)) { excluded.Add(path); continue; }
                var before = new FileInfo(file); var size = before.Length; var time = before.LastWriteTimeUtc; var hash = Json.FileHash(file); var after = new FileInfo(file);
                if (size != after.Length || time != after.LastWriteTimeUtc) throw new PublisherException("L'original a changé pendant sa lecture. Recommencez le contrôle.");
                files.Add(new(path, size, hash));
            }
        }
        files.Add(new(Manifest, new FileInfo(metadata).Length, identity.MetadataSha256));
        SafePaths.Unique(files.Select(f => f.Path));
        return new(identity, metadata, files.OrderBy(f => f.Path, StringComparer.Ordinal).ToList(), excluded.Order(StringComparer.Ordinal).ToList());
    }
    public static void Separate(string first, string second)
    {
        first = Path.TrimEndingDirectorySeparator(Path.GetFullPath(first)); second = Path.TrimEndingDirectorySeparator(Path.GetFullPath(second));
        SafePaths.RejectLinks(first); SafePaths.RejectLinks(second);
        if (first.Equals(second, StringComparison.OrdinalIgnoreCase) || first.StartsWith(second + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || second.StartsWith(first + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new PublisherException("Les sources, le dépôt et l'espace de travail doivent être des dossiers distincts, sans imbrication.");
    }
}
