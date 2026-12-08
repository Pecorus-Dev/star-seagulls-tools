namespace StarSeagulls.Publisher;

public sealed record SteamChange(string Path, string Action, long Bytes);
public sealed record SteamBaseline(string Commit, string? BuildId);
public sealed record SteamUpdatePlan(string Id, string Repository, string Original, string Workspace, string Upstream, string Main, OriginalInventory Inventory, List<SteamChange> Changes)
{
    [System.Text.Json.Serialization.JsonIgnore] public string Fingerprint => Json.Hash(Json.Bytes(this));
}
public sealed record SteamImportApproval(string PlanHash, string Operator, string Evidence, bool AcquisitionVerified);
public sealed record SteamMaintenanceReceipt(SteamUpdatePlan Plan, string ImportBranch, string ImportCommit, string QualificationFile, bool Published = false,
    string? AdaptationBranch = null, List<string>? Conflicts = null, string? AdaptationCommit = null, string? TestEvidence = null, bool AdaptationPublished = false, bool ConflictsResolved = false);

// Every mutating action targets an operation-owned branch/worktree. Never checkout or update main.
public sealed class SteamMaintenance(string expectedOrigin = GitSource.GameOrigin)
{
    private const string UpstreamRef = "refs/heads/upstream/steam";
    private static string ImportDirectory(SteamUpdatePlan p) => Path.Combine(p.Workspace, "steam-import-" + p.Id);
    public static string AdaptationDirectory(SteamUpdatePlan p) => Path.Combine(p.Workspace, "steam-adapt-" + p.Id);
    public static string ReceiptFile(SteamUpdatePlan p) => Path.Combine(p.Workspace, "steam-operation-" + p.Id + ".json");
    private static string Tag(SteamUpdatePlan p) => "baseline/steam-" + p.Inventory.Steam.BuildId;
    private void CheckOrigin(string repo) { if (new GitSource(repo).Origin != expectedOrigin) throw new PublisherException("Ce dépôt n'est pas le Forgejo privé attendu. Aucun import effectué."); }
    private async Task<string?> Remote(string repo, string reference, CancellationToken ct)
    {
        CheckOrigin(repo); var lines = await MaintenanceGit.Text(repo, ct, "ls-remote", "--refs", "origin", reference);
        if (lines.Length == 0) return null;
        var matches = lines.Split('\n').Select(l => l.TrimEnd('\r').Split('\t')).Where(p => p.Length == 2 && p[1] == reference).ToList();
        if (matches.Count != 1) throw new PublisherException("Référence distante ambiguë."); return matches[0][0];
    }
    private static void Save(SteamMaintenanceReceipt receipt)
    {
        var file = ReceiptFile(receipt.Plan); SafePaths.RejectLinks(file); var pending = file + ".pending";
        File.WriteAllBytes(pending, Json.Bytes(receipt)); File.Move(pending, file, true);
    }
    private static FileStream Lease(SteamUpdatePlan p)
    {
        Paths(p); Directory.CreateDirectory(p.Workspace); var path = Path.Combine(p.Workspace, "steam-operation-" + p.Id + ".lock"); SafePaths.RejectLinks(path);
        try { return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException) { throw new PublisherException("Cette opération est déjà ouverte par une autre action. Attendez sa fin."); }
    }
    private static void Paths(SteamUpdatePlan p)
    {
        if (!Guid.TryParseExact(p.Id, "N", out _)) throw new PublisherException("Identité d'opération invalide.");
        SteamOriginal.Separate(p.Repository, p.Original); SteamOriginal.Separate(p.Repository, p.Workspace); SteamOriginal.Separate(p.Original, p.Workspace);
        WorkspaceOutsideGit(p.Workspace);
    }
    private static void WorkspaceOutsideGit(string path)
    {
        for (var directory = new DirectoryInfo(Path.GetFullPath(path)); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, ".git")) || Directory.Exists(Path.Combine(directory.FullName, ".git")))
                throw new PublisherException("L'espace d'opérations ne doit pas être à l'intérieur d'un dépôt Git. Choisissez un dossier privé séparé pour éviter d'y placer une copie du jeu.");
    }
    private static void FreshSource(SteamUpdatePlan p, CancellationToken ct)
    {
        Paths(p); if (SteamOriginal.Read(p.Original, ct).Hash != p.Inventory.Hash) throw new PublisherException("L'original a changé après le contrôle. Relancez l'analyse ; aucun import n'est validé.");
    }
    public async Task<SteamBaseline> FetchBaseline(string repository, CancellationToken ct = default)
    {
        CheckOrigin(repository);
        var announced = await Remote(repository, UpstreamRef, ct) ?? throw new PublisherException("La branche upstream/steam doit être initialisée dans Forgejo.");
        await MaintenanceGit.Text(repository, ct, "fetch", "--no-tags", "--no-write-fetch-head", "origin", UpstreamRef + ":refs/publisher/steam-upstream");
        if (new GitSource(repository).Resolve("refs/publisher/steam-upstream") != announced) throw new PublisherException("La baseline a changé pendant le contrôle. Recommencez.");
        string? build = null;
        try { var metadata = new GitSource(repository).ReadSmallText(announced, SteamOriginal.Manifest); build = SteamDetection.Parse(metadata, Json.Hash(System.Text.Encoding.UTF8.GetBytes(metadata))).BuildId; }
        catch (PublisherException) { /* Legacy baseline: never infer a build from a tag/date or the active client. */ }
        return new(announced, build);
    }
    public async Task<bool> IsCurrentAcquisition(string repository, SteamAcquisition acquisition, CancellationToken ct = default)
    {
        var baseline = await FetchBaseline(repository, ct);
        if (baseline.BuildId != acquisition.Inventory.Steam.BuildId) return false;
        var snapshot = await Task.Run(() => new GitSource(repository).Inspect(baseline.Commit), ct);
        var before = snapshot.Files.Where(f => !SteamOriginal.Managed(f.Path) && f.Path != SteamOriginal.Manifest).Select(f => new OriginalFile(f.Path, f.Size, f.Sha256)).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        var after = acquisition.Inventory.Files.Where(f => f.Path != SteamOriginal.Manifest).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        if (Json.Hash(Json.Bytes(before)) != Json.Hash(Json.Bytes(after))) throw new PublisherException("Le même build Steam présente des contenus différents de la baseline. Examen requis ; aucun tag ni baseline remplacé.");
        return true;
    }
    public async Task<SteamUpdatePlan> Analyze(string repository, string original, string workspace, CancellationToken ct = default)
    {
        repository = Path.GetFullPath(repository); original = Path.GetFullPath(original); workspace = Path.GetFullPath(workspace);
        SteamOriginal.Separate(repository, original); SteamOriginal.Separate(repository, workspace); SteamOriginal.Separate(original, workspace); CheckOrigin(repository);
        WorkspaceOutsideGit(workspace);
        var upstream = await Remote(repository, UpstreamRef, ct) ?? throw new PublisherException("La branche upstream/steam doit être initialisée dans Forgejo.");
        var main = await Remote(repository, "refs/heads/main", ct) ?? throw new PublisherException("main distant introuvable.");
        await MaintenanceGit.Text(repository, ct, "fetch", "--no-tags", "--no-write-fetch-head", "origin", UpstreamRef + ":refs/publisher/steam-upstream", "refs/heads/main:refs/publisher/steam-main");
        if (new GitSource(repository).Resolve("refs/publisher/steam-upstream") != upstream || new GitSource(repository).Resolve("refs/publisher/steam-main") != main) throw new PublisherException("Forgejo a changé pendant le contrôle. Recommencez.");
        var inventory = await Task.Run(() => SteamOriginal.Read(original, ct), ct);
        var tag = "refs/tags/baseline/steam-" + inventory.Steam.BuildId;
        if (await Remote(repository, tag, ct) != null || (await MaintenanceGit.Run(repository, ct, ["show-ref", "--verify", "--quiet", tag], allowFailure: true)).Code == 0) throw new PublisherException("Une baseline porte déjà ce build. Les anciennes baselines sont immuables.");
        var previous = await Task.Run(() => new GitSource(repository).Inspect(upstream), ct);
        var old = previous.Files.Where(f => !SteamOriginal.Managed(f.Path)).ToDictionary(f => f.Path, StringComparer.Ordinal);
        var current = inventory.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var changes = current.Values.Where(f => !old.TryGetValue(f.Path, out var before) || before.Sha256 != f.Sha256)
            .Select(f => new SteamChange(f.Path, old.ContainsKey(f.Path) ? "remplacer" : "ajouter", f.Size)).ToList();
        changes.AddRange(old.Values.Where(f => !current.ContainsKey(f.Path)).Select(f => new SteamChange(f.Path, "retirer", 0)));
        return new(Guid.NewGuid().ToString("N"), repository, original, workspace, upstream, main, inventory, changes.OrderBy(c => c.Path, StringComparer.Ordinal).ToList());
    }
    private static async Task NewWorktree(SteamUpdatePlan p, string directory, string branch, string commit, bool sparse, CancellationToken ct)
    {
        Paths(p); if (Directory.Exists(directory) || File.Exists(directory)) throw new PublisherException("Cet espace existe déjà. Reprenez l'opération existante ; aucun dossier n'est réutilisé.");
        Directory.CreateDirectory(p.Workspace);
        if (sparse)
        {
            await MaintenanceGit.Text(p.Repository, ct, "worktree", "add", "--no-checkout", "-b", branch, directory, commit);
            await MaintenanceGit.Input(directory, ct, "/.gitattributes\n/.gitignore\n/AGENTS.md\n/.publisher/\n", "sparse-checkout", "set", "--no-cone", "--stdin");
            await MaintenanceGit.Text(directory, ct, "read-tree", "-mu", "HEAD");
        }
        else await MaintenanceGit.Text(p.Repository, ct, "worktree", "add", "-b", branch, directory, commit);
    }
    private async Task Owned(SteamMaintenanceReceipt r, bool adaptation, CancellationToken ct)
    {
        Paths(r.Plan); CheckOrigin(r.Plan.Repository);
        var directory = adaptation ? AdaptationDirectory(r.Plan) : ImportDirectory(r.Plan);
        SafePaths.RejectLinks(directory);
        if (Path.GetFullPath(r.QualificationFile) != Path.GetFullPath(Path.Combine(r.Plan.Workspace, "steam-qualification-" + r.Plan.Id + ".json"))) throw new PublisherException("Le chemin de qualification ne correspond pas à cette opération.");
        var branch = adaptation ? r.AdaptationBranch : r.ImportBranch;
        var prefix = adaptation ? "integration/steam-" : "publisher/import-steam-";
        if (branch != prefix + r.Plan.Inventory.Steam.BuildId + "-" + r.Plan.Id) throw new PublisherException("Branche d'opération incompatible.");
        if (await MaintenanceGit.Text(directory, ct, "branch", "--show-current") != branch) throw new PublisherException("L'espace a changé de branche. Intervention manuelle nécessaire.");
        var common = Path.GetFullPath(Path.Combine(directory, await MaintenanceGit.Text(directory, ct, "rev-parse", "--git-common-dir")));
        var expectedCommon = Path.GetFullPath(Path.Combine(r.Plan.Repository, await MaintenanceGit.Text(r.Plan.Repository, ct, "rev-parse", "--git-common-dir")));
        if (!common.Equals(expectedCommon, StringComparison.OrdinalIgnoreCase)) throw new PublisherException("Cet espace n'appartient plus au dépôt de l'opération.");
    }
    public async Task<SteamMaintenanceReceipt> Import(SteamUpdatePlan p, SteamImportApproval approval, CancellationToken ct = default)
    {
        CheckOrigin(p.Repository); await Task.Run(() => FreshSource(p, ct), ct);
        if (approval.PlanHash != p.Fingerprint || !approval.AcquisitionVerified || string.IsNullOrWhiteSpace(approval.Operator) || string.IsNullOrWhiteSpace(approval.Evidence)) throw new PublisherException("Confirmez l'acquisition Steam contrôlée et la revue de ce rapport précis, avec responsable et provenance.");
        using var lease = Lease(p);
        if (await Remote(p.Repository, UpstreamRef, ct) != p.Upstream) throw new PublisherException("upstream/steam a avancé. Recommencez l'analyse.");
        var directory = ImportDirectory(p); var branch = "publisher/import-steam-" + p.Inventory.Steam.BuildId + "-" + p.Id;
        await NewWorktree(p, directory, branch, p.Upstream, true, ct);
        var receipt = new SteamMaintenanceReceipt(p, branch, "", Path.Combine(p.Workspace, "steam-qualification-" + p.Id + ".json")); Save(receipt);
        var files = p.Inventory.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        foreach (var change in p.Changes)
        {
            ct.ThrowIfCancellationRequested();
            if (change.Action == "retirer") { await MaintenanceGit.Text(directory, ct, "update-index", "--force-remove", "--", change.Path); continue; }
            var inputPath = change.Path == SteamOriginal.Manifest ? p.Inventory.MetadataFile : SafePaths.Under(p.Original, change.Path);
            using var stream = File.OpenRead(inputPath);
            var oid = (await MaintenanceGit.Run(directory, ct, ["hash-object", "-w", "--path=" + change.Path, "--stdin"], stream)).Output;
            await MaintenanceGit.Text(directory, ct, "update-index", "--add", "--cacheinfo", "100644," + oid + "," + change.Path);
            await MaintenanceGit.Text(directory, ct, "update-index", "--skip-worktree", "--", change.Path);
        }
        await Task.Run(() => FreshSource(p, ct), ct);
        var evidenceFile = ".publisher/steam-imports/" + p.Inventory.Steam.BuildId + ".json";
        var evidencePath = SafePaths.Under(directory, evidenceFile); Directory.CreateDirectory(Path.GetDirectoryName(evidencePath)!);
        File.WriteAllBytes(evidencePath, Json.Bytes(new { schema = "star-seagulls.steam-acquisition/1", steam = p.Inventory.Steam, inventory = p.Inventory.Hash, previous = p.Upstream, approval.Operator, approval.Evidence, at = DateTimeOffset.UtcNow }));
        await MaintenanceGit.Text(directory, ct, "add", "--force", "--", evidenceFile);
        await MaintenanceGit.Text(directory, ct, "commit", "-m", "Import controlled Steam build " + p.Inventory.Steam.BuildId);
        var commit = new GitSource(directory).Resolve("HEAD");
        var snapshot = await Task.Run(() => new GitSource(directory).Inspect(commit), ct);
        var actual = snapshot.Files.Where(f => !SteamOriginal.Managed(f.Path)).Select(f => new OriginalFile(f.Path, f.Size, f.Sha256)).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        if (Json.Hash(Json.Bytes(actual)) != Json.Hash(Json.Bytes(p.Inventory.Files))) throw new PublisherException("Le commit importé diffère de l'inventaire approuvé. Il reste sur sa branche privée ; aucune baseline publiée.");
        var q = new SteamQualification(commit, snapshot.InventorySha256, p.Inventory.Steam.AppId, p.Inventory.Steam.BuildId, p.Inventory.Steam.DepotManifests, approval.Evidence, approval.Operator, DateTimeOffset.UtcNow);
        File.WriteAllBytes(receipt.QualificationFile, Json.Bytes(q));
        receipt = receipt with { ImportCommit = commit }; Save(receipt); return receipt;
    }
    public async Task<SteamMaintenanceReceipt> PublishBaseline(SteamMaintenanceReceipt r, string approvedCommit, CancellationToken ct = default)
    {
        using var lease = Lease(r.Plan);
        await Owned(r, false, ct);
        if (r.ImportCommit.Length == 0 || approvedCommit != r.ImportCommit || new GitSource(ImportDirectory(r.Plan)).Resolve("HEAD") != r.ImportCommit) throw new PublisherException("Validez le commit importé exact avant envoi.");
        var q = Json.Read<SteamQualification>(r.QualificationFile); var snapshot = await Task.Run(() => new GitSource(r.Plan.Repository).Inspect(r.ImportCommit), ct);
        if (q.Commit != r.ImportCommit || q.InventorySha256 != snapshot.InventorySha256 || q.BuildId != r.Plan.Inventory.Steam.BuildId) throw new PublisherException("La qualification ne correspond plus au commit importé.");
        var tagRef = "refs/tags/" + Tag(r.Plan); var remote = await Remote(r.Plan.Repository, UpstreamRef, ct);
        var tagged = await MaintenanceGit.Text(r.Plan.Repository, ct, "ls-remote", "origin", tagRef, tagRef + "^{}");
        if (remote == r.ImportCommit && tagged.Split('\n').Any(l => l.StartsWith(r.ImportCommit + "\t", StringComparison.Ordinal))) { r = r with { Published = true }; Save(r); return r; }
        if (remote != r.Plan.Upstream || tagged.Length != 0) throw new PublisherException("Les références distantes ont changé ou le tag existe. Aucun remplacement n'est autorisé.");
        if ((await MaintenanceGit.Text(r.Plan.Repository, ct, "worktree", "list", "--porcelain")).Split('\n').Any(l => l.TrimEnd('\r') == "branch " + UpstreamRef)) throw new PublisherException("upstream/steam est ouverte dans un autre worktree. Coordonnez sa fermeture avant publication.");
        if (new GitSource(r.Plan.Repository).Resolve(UpstreamRef) != r.Plan.Upstream) throw new PublisherException("La branche upstream locale a changé. Faites-la examiner avant publication.");
        var localTag = await MaintenanceGit.Run(r.Plan.Repository, ct, ["show-ref", "--verify", "--quiet", tagRef], allowFailure: true);
        if (localTag.Code == 0)
        { if (new GitSource(r.Plan.Repository).Resolve(tagRef) != r.ImportCommit) throw new PublisherException("Tag local déjà utilisé par un autre commit."); }
        else await MaintenanceGit.Text(r.Plan.Repository, ct, "tag", "-a", Tag(r.Plan), r.ImportCommit, "-m", "Qualified Steam build " + r.Plan.Inventory.Steam.BuildId);
        // Do not rely on a pre-push hook being installed: LFS content must exist before refs announce it.
        await MaintenanceGit.Text(r.Plan.Repository, ct, "lfs", "push", "origin", r.ImportCommit);
        await MaintenanceGit.Text(r.Plan.Repository, ct, "push", "--atomic", "origin", r.ImportCommit + ":" + UpstreamRef, tagRef + ":" + tagRef);
        if (await Remote(r.Plan.Repository, UpstreamRef, ct) != r.ImportCommit) throw new PublisherException("Envoi incertain. Reprenez et relisez les références avant toute nouvelle annonce.");
        r = r with { Published = true }; Save(r);
        await MaintenanceGit.Text(r.Plan.Repository, ct, "update-ref", UpstreamRef, r.ImportCommit, r.Plan.Upstream);
        return r;
    }
    public async Task<SteamMaintenanceReceipt> StartAdaptation(SteamMaintenanceReceipt r, CancellationToken ct = default)
    {
        using var lease = Lease(r.Plan);
        await Owned(r, false, ct);
        if (!r.Published || await Remote(r.Plan.Repository, UpstreamRef, ct) != r.ImportCommit) throw new PublisherException("Publiez et vérifiez la baseline avant adaptation.");
        if (r.AdaptationBranch != null) { await Owned(r, true, ct); return r with { Conflicts = await Conflicts(r, ct) }; }
        if (await Remote(r.Plan.Repository, "refs/heads/main", ct) != r.Plan.Main) throw new PublisherException("main a changé depuis l'analyse. La nouvelle version doit être intégrée avec son responsable.");
        var size = (await Task.Run(() => new GitSource(r.Plan.Repository).Inspect(r.Plan.Main), ct)).Files.Sum(f => f.Size); Directory.CreateDirectory(r.Plan.Workspace);
        if (new DriveInfo(Path.GetPathRoot(r.Plan.Workspace)!).AvailableFreeSpace < size + 64 * 1024 * 1024) throw new PublisherException("Espace disque insuffisant pour le dossier d'adaptation complet.");
        var branch = "integration/steam-" + r.Plan.Inventory.Steam.BuildId + "-" + r.Plan.Id;
        await NewWorktree(r.Plan, AdaptationDirectory(r.Plan), branch, r.Plan.Main, false, ct);
        r = r with { AdaptationBranch = branch }; Save(r);
        var merge = await MaintenanceGit.Run(AdaptationDirectory(r.Plan), ct, ["merge", "--no-ff", "--no-commit", r.ImportCommit], allowFailure: true);
        var conflicts = await Conflicts(r, ct);
        if (merge.Code != 0 && conflicts.Count == 0) throw new PublisherException("Fusion interrompue : " + merge.Error[..Math.Min(merge.Error.Length, 2000)]);
        r = r with { Conflicts = conflicts, ConflictsResolved = conflicts.Count == 0 }; Save(r); return r;
    }
    private static async Task<List<string>> Conflicts(SteamMaintenanceReceipt r, CancellationToken ct) => (await MaintenanceGit.Text(AdaptationDirectory(r.Plan), ct, "diff", "--name-only", "--diff-filter=U", "-z")).Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
    public async Task<SteamMaintenanceReceipt> StageResolutions(SteamMaintenanceReceipt r, CancellationToken ct = default)
    {
        using var lease = Lease(r.Plan);
        await Owned(r, true, ct);
        foreach (var path in r.Conflicts ?? [])
        {
            var file = SafePaths.Under(AdaptationDirectory(r.Plan), path);
            if (File.Exists(file) && new FileInfo(file).Length <= 4 * 1024 * 1024 && new[] { ".txt", ".lua", ".xml", ".cfg", ".json", ".md" }.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase) && File.ReadLines(file).Any(l => l.StartsWith("<<<<<<< ", StringComparison.Ordinal) || l.StartsWith(">>>>>>> ", StringComparison.Ordinal)))
                throw new PublisherException("Des marqueurs de conflit restent dans " + path + ". Résolvez le contenu avant de l'enregistrer.");
            await MaintenanceGit.Text(AdaptationDirectory(r.Plan), ct, "add", "--", path);
        }
        var unresolved = await Conflicts(r, ct); if (unresolved.Count != 0) throw new PublisherException("Des conflits restent non résolus.");
        // Keep the original conflict list in the journal. Nothing is chosen on the user's behalf.
        r = r with { ConflictsResolved = true }; Save(r); return r;
    }
    public async Task<string> AdaptationTree(SteamMaintenanceReceipt r, CancellationToken ct = default)
    {
        await Owned(r, true, ct); var directory = AdaptationDirectory(r.Plan);
        if (await MaintenanceGit.Text(directory, ct, "rev-parse", "HEAD") != r.Plan.Main || new GitSource(directory).Resolve("MERGE_HEAD") != r.ImportCommit) throw new PublisherException("La fusion ou sa branche ont changé. Faites examiner l'espace avant de continuer.");
        if ((await Conflicts(r, ct)).Count != 0 || (await MaintenanceGit.Text(directory, ct, "diff", "--name-only")).Length != 0) throw new PublisherException("Terminez et enregistrez les résolutions ; les autres modifications locales doivent être examinées.");
        return await MaintenanceGit.Text(directory, ct, "write-tree");
    }
    public async Task<SteamMaintenanceReceipt> RecordTests(SteamMaintenanceReceipt r, string approvedTree, string responsible, string evidence, bool client, bool multiplayer, bool solo, CancellationToken ct = default)
    {
        using var lease = Lease(r.Plan);
        if (!client || !multiplayer || !solo || string.IsNullOrWhiteSpace(responsible) || string.IsNullOrWhiteSpace(evidence) || approvedTree != await AdaptationTree(r, ct)) throw new PublisherException("La recette client, multijoueur et Solo doit être attestée pour cet état exact, avec responsable et observations.");
        var directory = AdaptationDirectory(r.Plan);
        await MaintenanceGit.Text(directory, ct, "commit", "-m", "Adapt mod to Steam build " + r.Plan.Inventory.Steam.BuildId);
        var commit = new GitSource(directory).Resolve("HEAD"); await Task.Run(() => new GitSource(directory).Inspect(commit), ct);
        r = r with { AdaptationCommit = commit, TestEvidence = responsible + "\n" + evidence + "\nTree: " + approvedTree }; Save(r); return r;
    }
    public async Task<SteamMaintenanceReceipt> PublishAdaptation(SteamMaintenanceReceipt r, string approvedCommit, CancellationToken ct = default)
    {
        using var lease = Lease(r.Plan);
        await Owned(r, true, ct);
        if (r.AdaptationCommit == null || approvedCommit != r.AdaptationCommit || new GitSource(AdaptationDirectory(r.Plan)).Resolve("HEAD") != approvedCommit || string.IsNullOrWhiteSpace(r.TestEvidence)) throw new PublisherException("Validez l'adaptation testée exacte avant envoi.");
        if (await Remote(r.Plan.Repository, "refs/heads/main", ct) != r.Plan.Main) throw new PublisherException("main a évolué. Une nouvelle intégration et une recette sont nécessaires.");
        var reference = "refs/heads/" + r.AdaptationBranch; var remote = await Remote(r.Plan.Repository, reference, ct);
        if (remote != null && remote != approvedCommit) throw new PublisherException("La branche distante d'adaptation a changé.");
        if (remote == null) { await MaintenanceGit.Text(r.Plan.Repository, ct, "lfs", "push", "origin", approvedCommit); await MaintenanceGit.Text(r.Plan.Repository, ct, "push", "origin", approvedCommit + ":" + reference); }
        if (await Remote(r.Plan.Repository, reference, ct) != approvedCommit) throw new PublisherException("Envoi de l'adaptation non confirmé.");
        r = r with { AdaptationPublished = true }; Save(r); return r;
    }
}
