namespace StarSeagulls.Publisher;

public interface IContentSource
{
    string Repository { get; }
    string Origin { get; }
    IReadOnlyList<string> ProtectedDirectories { get; }
    Snapshot Inspect(string reference, Action<string>? progress = null);
    void Export(SourceFile file, string destination);
}
public sealed record SourceIdentity(string Kind, string Identity, string InventorySha256);
public sealed record SourceProvenance(SourceIdentity Baseline, SourceIdentity Candidate);
public sealed record LocalSnapshotRecord(string Schema, string Identity, string InventorySha256, List<SourceFile> Files);

public sealed class FrozenDirectorySource : IContentSource
{
    public const string Schema = "star-seagulls.local-snapshot/1";
    private readonly LocalSnapshotRecord record;
    private readonly string original;
    public string Repository { get; }
    public string Origin => "local";
    public IReadOnlyList<string> ProtectedDirectories => [Repository, original];
    public string Identity => record.Identity;
    private FrozenDirectorySource(string store, string original, LocalSnapshotRecord record) { Repository = Path.GetFullPath(store); this.original = Path.GetFullPath(original); this.record = record; }
    public static FrozenDirectorySource Reopen(string store, string original, string identity)
    {
        if (!identity.StartsWith("local-sha256:", StringComparison.Ordinal)) throw new PublisherException("Identité d’instantané local invalide.");
        var hash = identity[13..]; Builder.Hash(hash); PrivateStore(store, original);
        var record = Json.Read<LocalSnapshotRecord>(SafePaths.Under(store, "snapshots/" + hash + ".json"));
        if (record.Schema != Schema || record.Identity != identity || record.InventorySha256 != hash || InventoryHash(record.Files) != hash) throw new PublisherException("Instantané local absent ou altéré.");
        return new(store, original, record);
    }
    public static string InventoryHash(IEnumerable<SourceFile> files) => Json.Hash(Json.Bytes(files.OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => new { f.Path, f.Size, f.Sha256 }).ToList()));
    public static List<SourceFile> Inventory(string root, List<string>? exclusions = null, CancellationToken ct = default)
    {
        root = Path.GetFullPath(root); SafePaths.RejectLinks(root);
        if (!Directory.Exists(root)) throw new PublisherException("Le dossier source local est introuvable.");
        var files = new List<SourceFile>(); var pending = new Stack<string>(); pending.Push(root);
        while (pending.TryPop(out var folder))
        {
            ct.ThrowIfCancellationRequested();
            foreach (var child in Directory.EnumerateDirectories(folder))
            {
                SafePaths.RejectLinks(child); var relative = Path.GetRelativePath(root, child).Replace('\\', '/');
                if (SafePaths.Excluded(relative + "/placeholder") != null) exclusions?.Add(relative + "/"); else pending.Push(child);
            }
            foreach (var path in Directory.EnumerateFiles(folder))
            {
                ct.ThrowIfCancellationRequested(); SafePaths.RejectLinks(path);
                var relative = SafePaths.Relative(Path.GetRelativePath(root, path).Replace('\\', '/'));
                if (SafePaths.Excluded(relative) != null) { exclusions?.Add(relative); continue; }
                var info = new FileInfo(path); var size = info.Length; var time = info.LastWriteTimeUtc;
                if (size < 1024 && File.ReadAllText(path).StartsWith("version https://git-lfs.github.com/spec/v1", StringComparison.Ordinal)) throw new PublisherException("Pointeur LFS local sans contenu effectif : " + relative);
                var hash = Json.FileHash(path); var after = new FileInfo(path);
                if (after.Length != size || after.LastWriteTimeUtc != time) throw new PublisherException("La source locale change pendant sa lecture : " + relative);
                files.Add(new(relative, size, hash, hash, null));
            }
        }
        SafePaths.Unique(files.Select(f => f.Path));
        if (!files.Any(f => f.Path == "win64/game.exe")) throw new PublisherException("Choisissez une arborescence complète contenant win64/game.exe, pas un dossier de quelques modifications.");
        return files.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
    }
    public static void PrivateStore(string store, params string[] sources)
    {
        if (!Path.IsPathFullyQualified(store)) throw new PublisherException("L'espace d'instantanés doit être un dossier privé absolu.");
        SafePaths.RejectLinks(store);
        foreach (var protectedRoot in new[] { @"W:\StarGameDev\ReadOnly_StarConflict", @"W:\Codex_StarSeagulls_Game_Writable", @"W:\Codex_StarSeagulls_Game_Worktrees" })
        { var relative = Path.GetRelativePath(protectedRoot, store); if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar)) throw new PublisherException("L'espace d'instantanés doit rester hors des installations et worktrees du jeu."); }
        foreach (var source in sources.Where(s => !string.IsNullOrWhiteSpace(s))) SteamOriginal.Separate(store, source);
        for (var directory = new DirectoryInfo(store); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, ".git")) || Directory.Exists(Path.Combine(directory.FullName, ".git"))) throw new PublisherException("Les instantanés du jeu doivent rester hors de tout dépôt Git, notamment Tools.");
    }
    public static FrozenDirectorySource Capture(string original, string store, bool explicitlyApproved, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!explicitlyApproved) throw new PublisherException("Confirmez explicitement la capture de cette source locale avant de continuer.");
        original = Path.GetFullPath(original); store = Path.GetFullPath(store); PrivateStore(store, original);
        var files = Inventory(original, ct: ct); var hash = InventoryHash(files); var identity = "local-sha256:" + hash;
        Directory.CreateDirectory(store);
        var needed = files.Where(f => !File.Exists(ObjectPath(store, f.Sha256))).GroupBy(f => f.Sha256).Sum(g => g.First().Size);
        if (new DriveInfo(Path.GetPathRoot(store)!).AvailableFreeSpace < needed + 64 * 1024 * 1024) throw new PublisherException("Espace disque insuffisant pour figer cette source locale.");
        foreach (var file in files)
        {
            ct.ThrowIfCancellationRequested(); progress?.Report("Capture locale : " + file.Path);
            var destination = ObjectPath(store, file.Sha256); SafePaths.RejectLinks(destination);
            if (!File.Exists(destination))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!); var temporary = destination + ".pending-" + Guid.NewGuid().ToString("N");
                using (var input = new FileStream(SafePaths.Under(original, file.Path), FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[128 * 1024]; int count;
                    while ((count = input.Read(buffer)) != 0) { ct.ThrowIfCancellationRequested(); output.Write(buffer, 0, count); }
                }
                VerifyObject(temporary, file);
                try { File.Move(temporary, destination, false); } catch (IOException) when (File.Exists(destination)) { VerifyObject(destination, file); }
            }
            VerifyObject(destination, file);
        }
        if (InventoryHash(Inventory(original, ct: ct)) != hash) throw new PublisherException("La source locale a changé pendant sa capture. Aucun instantané n'est validé ; recommencez le contrôle.");
        var record = new LocalSnapshotRecord(Schema, identity, hash, files); var receipt = SafePaths.Under(store, "snapshots/" + hash + ".json"); Directory.CreateDirectory(Path.GetDirectoryName(receipt)!);
        if (!File.Exists(receipt)) { var pending = receipt + ".pending-" + Guid.NewGuid().ToString("N"); File.WriteAllBytes(pending, Json.Bytes(record)); try { File.Move(pending, receipt, false); } catch (IOException) when (File.Exists(receipt)) { } }
        var saved = Json.Read<LocalSnapshotRecord>(receipt);
        if (saved.Schema != Schema || saved.Identity != identity || saved.InventorySha256 != hash || InventoryHash(saved.Files) != hash) throw new PublisherException("Le reçu de l'instantané privé a été altéré.");
        return new(store, original, saved);
    }
    private static string ObjectPath(string store, string hash) { Builder.Hash(hash); return SafePaths.Under(store, "objects/" + hash[..2] + "/" + hash); }
    private static void VerifyObject(string path, SourceFile file)
    {
        SafePaths.RejectLinks(path);
        if (!File.Exists(path) || new FileInfo(path).Length != file.Size || Json.FileHash(path) != file.Sha256) throw new PublisherException("Contenu de l'instantané absent ou altéré : " + file.Path);
    }
    public Snapshot Inspect(string reference, Action<string>? progress = null)
        => InspectMeasured(reference, progress, null);
    public int FileCount => record.Files.Count;
    public Snapshot InspectMeasured(string reference, Action<string>? progress, Action<int, int>? completed)
    {
        if (reference != record.Identity || record.Identity != "local-sha256:" + record.InventorySha256 || InventoryHash(record.Files) != record.InventorySha256) throw new PublisherException("Identité d'instantané local incompatible.");
        SafePaths.Unique(record.Files.Select(f => f.Path));
        var count = 0; completed?.Invoke(0, record.Files.Count);
        foreach (var file in record.Files) { if (SafePaths.Excluded(file.Path) != null || file.ObjectId != file.Sha256 || file.LfsObject != null) throw new PublisherException("Contenu d'instantané local non admis."); progress?.Invoke(file.Path); VerifyObject(ObjectPath(Repository, file.Sha256), file); completed?.Invoke(++count, record.Files.Count); }
        return new(record.Identity, record.InventorySha256, record.Files);
    }
    public void Export(SourceFile file, string destination)
    {
        if (!record.Files.Contains(file)) throw new PublisherException("Le fichier n'appartient pas à cet instantané.");
        var inputPath = ObjectPath(Repository, file.Sha256); VerifyObject(inputPath, file); Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using (var input = File.OpenRead(inputPath)) using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write)) input.CopyTo(output);
        VerifyObject(destination, file);
    }
}
