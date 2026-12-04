namespace StarSeagulls.Publisher;

public sealed record PinnedSources(string Repository, string BaselineCommit, string CandidateCommit, DateTimeOffset RefreshedAt);
public sealed record DraftData(string Schema, Dictionary<string, string> Fields, List<ContentRule> Rules,
    PinnedSources? Sources, int Step, string? PackageDirectory, string? PackageManifestSha256, ReleaseSelection? Release = null, BaselineSelection? Baseline = null);

// UI-independent progression. Derived verification is intentionally never trusted across a restart.
public sealed class PreparationDraft
{
    public Dictionary<string, string> Fields { get; } = new(StringComparer.Ordinal);
    public List<ContentRule> Rules { get; set; } = [];
    public PinnedSources? Sources { get; private set; }
    public int Step { get; private set; }
    public int AvailableThrough { get; private set; }
    public bool ReportVerified { get; private set; }
    public string? PackageDirectory { get; private set; }
    public string? PackageManifestSha256 { get; private set; }
    public bool PackageMatchesDraft { get; private set; }
    public ReleaseSelection? Release { get; set; }
    public BaselineSelection? Baseline { get; set; }

    public void Changed(int earliestStep)
    {
        AvailableThrough = Math.Min(AvailableThrough, earliestStep);
        ReportVerified = false; PackageMatchesDraft = false;
        if (earliestStep == 0) Sources = null;
        // Keep the current screen usable while the user edits it; forward navigation is now restricted.
    }
    public void Pin(PinnedSources sources) { Sources = sources; AvailableThrough = 1; ReportVerified = false; PackageMatchesDraft = false; }
    public void ContentReady() { if (Sources == null || AvailableThrough < 1) throw new PublisherException("Vérifiez d'abord les sources."); AvailableThrough = Math.Max(AvailableThrough, 2); }
    public void VersionReady() { if (Sources == null || AvailableThrough < 2) throw new PublisherException("Validez d'abord le contenu."); AvailableThrough = Math.Max(AvailableThrough, 3); }
    public void Verified() { if (Sources == null || AvailableThrough < 3) throw new PublisherException("Validez d'abord la version et le contenu."); ReportVerified = true; }
    public void Prepared(string directory, string hash)
    {
        if (!ReportVerified) throw new PublisherException("Le rapport doit être vérifié avant préparation.");
        Builder.Hash(hash); PackageDirectory = directory; PackageManifestSha256 = hash; PackageMatchesDraft = true; AvailableThrough = 4; Step = 4;
    }
    public void Go(int step) { if (step < 0 || step > AvailableThrough) throw new PublisherException("Terminez les contrôles précédents pour accéder à cette étape."); Step = step; }
    public DraftData Capture() => new("star-seagulls.publisher-preparation/3", new(Fields), [.. Rules], Sources, Step, PackageDirectory, PackageManifestSha256, Release, Baseline);
    public static PreparationDraft Restore(DraftData data)
    {
        if (data.Schema is not ("star-seagulls.publisher-preparation/1" or "star-seagulls.publisher-preparation/2" or "star-seagulls.publisher-preparation/3") || data.Step < 0 || data.Step > (data.Schema.EndsWith("/3") ? 4 : 3)) throw new PublisherException("Sauvegarde de préparation incompatible.");
        var draft = new PreparationDraft(); foreach (var field in data.Fields) draft.Fields.Add(field.Key, field.Value);
        SafePaths.Unique(data.Rules.Select(r => r.Path));
        if (data.Rules.Any(r => r.Usage is not ("review" or "shared" or "multiplayer" or "solo" or "preserve" or "exclude"))) throw new PublisherException("Classement de préparation incompatible.");
        draft.Rules = data.Rules;
        draft.Sources = data.Sources; draft.Step = data.Schema.EndsWith("/3") ? data.Step : data.Step >= 2 ? data.Step + 1 : data.Step; draft.Release = data.Release; draft.Baseline = data.Baseline;
        draft.PackageDirectory = data.PackageDirectory; draft.PackageManifestSha256 = data.PackageManifestSha256;
        // Retain the visited screen, but require fresh source checks before advancing/reusing a report.
        draft.AvailableThrough = 0; draft.ReportVerified = false; draft.PackageMatchesDraft = false;
        return draft;
    }
}

public sealed class DraftStore
{
    public string Directory { get; }
    public string PathName => Path.Combine(Directory, "preparation.json");
    public DraftStore(string directory) { SafePaths.RejectLinks(directory); Directory = Path.GetFullPath(directory); }
    public bool Exists => File.Exists(PathName);
    public FileStream AcquireOwner()
    {
        System.IO.Directory.CreateDirectory(Directory);
        return new FileStream(SafePaths.Under(Directory, "application.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }
    public void ArchiveCurrent()
    {
        if (!Exists) return;
        SafePaths.RejectLinks(PathName);
        File.Copy(PathName, SafePaths.Under(Directory, "preparation.archived-" + Guid.NewGuid().ToString("N") + ".json"), false);
    }
    public DraftData Load() { SafePaths.RejectLinks(PathName); return Json.Read<DraftData>(PathName); }
    public void Save(DraftData data)
    {
        SafePaths.RejectLinks(PathName); System.IO.Directory.CreateDirectory(Directory);
        using var lease = new FileStream(SafePaths.Under(Directory, "preparation.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var temporary = SafePaths.Under(Directory, "preparation.pending-" + Guid.NewGuid().ToString("N") + ".json");
        using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { stream.Write(Json.Bytes(data)); stream.Flush(true); }
        if (File.Exists(PathName)) File.Copy(PathName, SafePaths.Under(Directory, "preparation.previous.json"), true);
        File.Move(temporary, PathName, true);
    }
    public string Materialize(string relative, byte[] bytes)
    {
        var path = SafePaths.Under(Directory, relative); System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!); File.WriteAllBytes(path, bytes); return path;
    }
}
