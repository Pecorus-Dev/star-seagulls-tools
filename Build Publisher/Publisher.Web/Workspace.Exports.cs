using System.Text.Json;

namespace StarSeagulls.Publisher.Web;

public sealed record ArchivedExport(string Id, string Version, DateTimeOffset At);

public sealed partial class Workspace
{
    private List<ArchivedExport> exportArchives = [];
    private IEnumerable<string> ProtectedExportSources() => new[] { draft.BaselineLocal, draft.CandidateLocal, @"W:\StarGameDev\ReadOnly_StarConflict", @"W:\Codex_StarSeagulls_Game_Writable", @"W:\Codex_StarSeagulls_Game_Worktrees", DraftStore, Path.Combine(profile, "repository-caches-web"), Path.Combine(profile, "source-snapshots") }
        .Concat(baselineSource?.ProtectedDirectories ?? Array.Empty<string>()).Concat(candidateSource?.ProtectedDirectories ?? Array.Empty<string>()).Where(p => !string.IsNullOrWhiteSpace(p));
    private static bool Within(string root, string path)
    {
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar) && !Path.IsPathRooted(relative);
    }
    private void RejectSourceTarget(string target)
    {
        if (ProtectedExportSources().Any(source => Within(source, target) || Within(target, source))) throw new PublisherException("Un dossier source ou une installation du jeu ne peut pas être déplacé par la gestion des exports.");
    }
    private string ExportRoot()
    {
        var root = Path.GetFullPath(draft.Output); SafePaths.RejectLinks(root);
        foreach (var source in ProtectedExportSources())
        {
            var relative = Path.GetRelativePath(Path.GetFullPath(source), root);
            if (relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar) && !Path.IsPathRooted(relative)) throw new PublisherException("La gestion des exports doit rester hors des sources et installations du jeu.");
        }
        return root;
    }
    private string ExportArchiveRoot(string root)
    {
        var result = SafePaths.Under(root, ".publisher-archives"); SafePaths.RejectLinks(result); return result;
    }
    private void LoadExportArchives()
    {
        var root = ExportRoot(); var archive = ExportArchiveRoot(root); var entries = new List<ArchivedExport>();
        if (Directory.Exists(archive)) foreach (var file in Directory.EnumerateFiles(archive, "*.json"))
        {
            try
            {
                SafePaths.RejectLinks(file); var item = Json.Read<ArchivedExport>(file);
                if (!Guid.TryParseExact(item.Id, "N", out _) || Path.GetFileNameWithoutExtension(file) != item.Id) continue;
                SafePaths.Version(item.Version);
                if (Directory.Exists(SafePaths.Under(archive, item.Id))) entries.Add(item);
            }
            catch (Exception ex) when (ex is IOException or JsonException or PublisherException) { Log("Une archive locale illisible a été conservée"); }
        }
        lock (gate) exportArchives = entries.OrderByDescending(e => e.At).ToList();
    }
    private void ArchiveExport(JsonElement data)
    {
        var root = ExportRoot();
        var version = Text(data, "version");
        if (version.Length == 0)
        {
            var selected = catalog.SingleOrDefault(p => Path.GetDirectoryName(p.ManifestPath) == Text(data, "directory")) ?? throw new PublisherException("Actualisez la liste des paquets locaux.");
            version = selected.Manifest.Version;
            if (!Path.GetFullPath(Path.GetDirectoryName(selected.ManifestPath)!).Equals(SafePaths.Under(root, version), StringComparison.OrdinalIgnoreCase)) throw new PublisherException("Le dossier de sortie a changé : actualisez les exports avant de continuer.");
        }
        SafePaths.Version(version);
        var source = SafePaths.Under(root, version); SafePaths.RejectLinks(source);
        RejectSourceTarget(source);
        var expectedOutput = Text(data, "output");
        if (expectedOutput.Length > 0 && !Path.GetFullPath(expectedOutput).Equals(root, StringComparison.OrdinalIgnoreCase)) throw new PublisherException("Le dossier de sortie a changé : recommencez depuis le brouillon concerné.");
        if (!Directory.Exists(source)) throw new PublisherException("Cet export local n'existe plus.");
        var manifestFile = Path.Combine(source, "manifest.json");
        if (!File.Exists(manifestFile) || PackageVerifier.ReadManifest(manifestFile).Version != version) throw new PublisherException("Ce dossier n'est pas un export Publisher reconnu. Choisissez une autre version ou un autre dossier ; aucun déplacement automatique n'est autorisé.");
        var archiveRoot = ExportArchiveRoot(root); Directory.CreateDirectory(archiveRoot);
        var record = new ArchivedExport(Guid.NewGuid().ToString("N"), version, DateTimeOffset.UtcNow);
        var destination = SafePaths.Under(archiveRoot, record.Id);
        // Both absolute paths have been checked under the selected output root. Never overwrite or delete content.
        if (!source.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            !destination.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new PublisherException("Chemin d'archive hors du dossier des exports.");
        File.WriteAllBytes(Path.Combine(archiveRoot, record.Id + ".json"), Json.Bytes(record));
        Directory.Move(source, destination);
        foreach (var saved in preparations.Where(p => p.Data.Package != null && Path.GetFullPath(p.Data.Package).Equals(source, StringComparison.OrdinalIgnoreCase)).ToList())
            WritePreparation(saved with { Data = saved.Data with { Package = null, PackageHash = null, Step = Math.Min(3, saved.Data.Step), ResumeStep = null } });
        lock (gate)
        {
            if (package?.Directory == source || draft.Package == source) { package = null; analysis = null; draft = draft with { Package = null, PackageHash = null, Step = 3 }; available = 3; }
            if (retainedPackage?.Directory == source) { retainedPackage = null; home = retainedHome; }
            catalog = catalog.Where(p => Path.GetDirectoryName(p.ManifestPath) != source).ToList();
        }
        LoadExportArchives(); Log("Export local archivé : " + version + ". Aucune publication distante modifiée.");
    }
    private void RestoreExport(string id)
    {
        LoadExportArchives(); var item = exportArchives.SingleOrDefault(e => e.Id == id) ?? throw new PublisherException("Archive locale introuvable.");
        var root = ExportRoot(); var archiveRoot = ExportArchiveRoot(root);
        var source = SafePaths.Under(archiveRoot, item.Id); var destination = SafePaths.Under(root, item.Version);
        SafePaths.RejectLinks(source); SafePaths.RejectLinks(destination);
        RejectSourceTarget(destination);
        PackagePlanning.RequireAvailableVersion(root, item.Version);
        if (!source.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            !destination.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new PublisherException("Chemin de restauration hors des exports.");
        Directory.Move(source, destination); LoadExportArchives(); Log("Export local restauré : " + item.Version);
    }
}
