namespace StarSeagulls.Publisher;

public sealed class Builder
{
    public const long MaxCounter = 9007199254740991;
    public sealed record Analysis(IContentSource Source, Snapshot Baseline, Snapshot Candidate, SteamQualification? Qualification,
        PatchManifest Manifest, BuildReport Report, byte[] Notes, IContentSource BaselineSource);

    public static void RequireText(params string[] values)
    {
        if (values.Any(string.IsNullOrWhiteSpace)) throw new PublisherException("Preuve/identité obligatoire manquante.");
    }
    public static void Hash(string value)
    {
        if (value.Length != 64 || value.Any(c => !"0123456789abcdef".Contains(c))) throw new PublisherException("Empreinte SHA-256 invalide.");
    }
    public Analysis Analyze(BuildRequest request, Action<string>? progress = null)
    {
        var source = new GitSource(request.Repository);
        return Analyze(request, source, source, Json.Read<SteamQualification>(request.QualificationFile), null, progress);
    }
    public Analysis Analyze(BuildRequest request, IContentSource baselineSource, IContentSource source, SteamQualification qualification, SourceProvenance? provenance, Action<string>? progress = null)
        => AnalyzeCore(request, baselineSource, source, qualification, provenance, null, progress);

    // The operator selects the upstream original. Steam qualification belongs to the upstream tool.
    public Analysis AnalyzeReference(BuildRequest request, Action<string>? progress = null)
    {
        var source = new GitSource(request.Repository);
        return AnalyzeCore(request, source, source, null, null, null, progress, true);
    }
    public Analysis AnalyzeReference(BuildRequest request, IContentSource baseline, IContentSource candidate, Action<string>? progress = null)
        => AnalyzeCore(request, baseline, candidate, null, null, null, progress, true);

    public Analysis AnalyzeExperimental(BuildRequest request, string reason, Action<string>? progress = null)
    {
        RequireText(reason);
        var source = new GitSource(request.Repository);
        return AnalyzeCore(request, source, source, null, null, reason, progress);
    }
    private Analysis AnalyzeCore(BuildRequest request, IContentSource baselineSource, IContentSource source, SteamQualification? qualification, SourceProvenance? provenance, string? experimentalReason, Action<string>? progress, bool reference = false)
    {
        SafePaths.Version(request.Version);
        if (request.Build < 1 || request.MinLauncherBuild < 1 || request.Build > MaxCounter || request.MinLauncherBuild > MaxCounter) throw new PublisherException("Les builds doivent être des entiers positifs exacts sur tous les clients (maximum 2^53-1).");
        var baseline = baselineSource.Inspect(request.BaselineRef, progress); var candidate = source.Inspect(request.CandidateRef, progress);
        if (reference) provenance = new(new(baselineSource is GitSource ? "forgejo" : "local", baseline.Commit, baseline.InventorySha256), new(source is GitSource ? "forgejo" : "local", candidate.Commit, candidate.InventorySha256));
        var rules = Json.Read<List<ContentRule>>(request.RulesFile); SafePaths.Unique(rules.Select(r => r.Path));
        foreach (var rule in rules)
        {
            RequireText(rule.Reason);
            if (rule.Usage is not ("multiplayer" or "solo" or "shared" or "preserve" or "exclude")) throw new PublisherException($"Usage inconnu : {rule.Path}");
        }
        var blockers = new List<string>(); var differences = new List<Difference>();
        var origin = source.Origin;
        var forgejoOrigin = baselineSource is GitSource ? baselineSource.Origin : source is GitSource ? source.Origin : "";
        if (provenance == null && (source is not GitSource || baselineSource is not GitSource || origin != GitSource.GameOrigin || baselineSource.Origin != GitSource.GameOrigin)) blockers.Add("Le dépôt source ne correspond pas au Forgejo privé attendu.");
        if (provenance != null)
        {
            void Endpoint(SourceIdentity endpoint, IContentSource content, Snapshot snapshot)
            {
                if (endpoint.Identity != snapshot.Commit || endpoint.InventorySha256 != snapshot.InventorySha256 ||
                    !(endpoint.Kind == "local" && content is FrozenDirectorySource && snapshot.Commit == "local-sha256:" + snapshot.InventorySha256 || endpoint.Kind == "forgejo" && content is GitSource && (reference ? PackageVerifier.RepositoryOrigin(content.Origin) && content.Origin == forgejoOrigin : content.Origin == GitSource.GameOrigin))) blockers.Add("La provenance ne correspond pas aux sources figées.");
            }
            Endpoint(provenance.Baseline, baselineSource, baseline); Endpoint(provenance.Candidate, source, candidate);
            if (!reference) PublisherInputs.VerifyInventory(qualification ?? throw new PublisherException("Qualification absente."), baseline, provenance.Baseline.Kind == "local");
            if (!reference && provenance.Baseline.Kind == "forgejo" && provenance.Candidate.Kind == "forgejo") blockers.Add("Utilisez le parcours Forgejo standard pour deux sources du dépôt.");
        }
        if (reference) { if (qualification != null || experimentalReason != null) throw new PublisherException("Une référence sélectionnée ne fabrique pas une qualification Steam."); }
        else if (experimentalReason == null)
        {
            if (qualification == null) throw new PublisherException("Qualification Steam absente.");
            if (qualification.Commit != baseline.Commit || qualification.InventorySha256 != baseline.InventorySha256) blockers.Add("La qualification Steam ne correspond pas au commit et à l'inventaire exacts.");
            if (!ulong.TryParse(qualification.AppId, out var appId) || appId == 0 || !ulong.TryParse(qualification.BuildId, out var steamBuild) || steamBuild == 0 || qualification.DepotManifests.Count == 0 ||
                qualification.DepotManifests.Any(d => !ulong.TryParse(d.Key, out var depot) || depot == 0 || !ulong.TryParse(d.Value, out var depotManifest) || depotManifest == 0) ||
                string.IsNullOrWhiteSpace(qualification.Evidence) || string.IsNullOrWhiteSpace(qualification.QualifiedBy) || qualification.QualifiedAt == default || qualification.QualifiedAt > DateTimeOffset.UtcNow)
                blockers.Add("Qualification Steam incomplète : build, dépôts, preuve indépendante et responsable requis.");
        }
        else if (qualification != null || provenance != null || source is not GitSource || baselineSource is not GitSource)
            throw new PublisherException("Un essai privé exige deux sources Git figées et aucune qualification fabriquée.");
        var baseMap = baseline.Files.ToDictionary(f => f.Path, StringComparer.Ordinal); var candidateMap = candidate.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        // Detect case-only renames across sources as well as within each tree.
        SafePaths.Unique(baseMap.Keys.Concat(candidateMap.Keys).Distinct(StringComparer.Ordinal));
        PatchManifest? previous = null;
        if (!string.IsNullOrWhiteSpace(request.PreviousManifest))
        {
            previous = PackageVerifier.ReadManifest(request.PreviousManifest);
            if (reference && previous.ForgejoRepository != forgejoOrigin) blockers.Add("La publication précédente appartient à un autre dépôt cible.");
            if (experimentalReason == null && previous.Experiment != null || PackageVerifier.BaselineIdentity(previous) != baseline.Commit || PackageVerifier.BaselineInventory(previous) != baseline.InventorySha256) blockers.Add("Changement de base Steam : migration/restauration à qualifier séparément.");
            if (request.Build <= previous.Build || request.Version == previous.Version) blockers.Add("Version immuable et build strictement croissant requis.");
        }
        var history = previous?.ManagedHistory.ToDictionary(h => h.Path, h => h with { KnownPatchHashes = [.. h.KnownPatchHashes] }, StringComparer.Ordinal) ?? new(StringComparer.Ordinal);
        foreach (var managed in history.Values)
        {
            baseMap.TryGetValue(managed.Path, out var original);
            if (managed.OriginalSha256 != original?.Sha256) blockers.Add($"Historique incompatible avec la base : {managed.Path}");
            if (rules.Any(r => r.Path == managed.Path && r.Usage == "preserve")) blockers.Add($"Un ancien fichier géré devient personnel : migration explicite requise pour {managed.Path}");
        }
        var files = new List<PatchFile>();
        foreach (var path in baseMap.Keys.Union(candidateMap.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            baseMap.TryGetValue(path, out var original); candidateMap.TryGetValue(path, out var changed);
            if (original?.Sha256 == changed?.Sha256) continue;
            var rule = rules.SingleOrDefault(r => r.Path == path); var excluded = SafePaths.Excluded(path);
            if (rule?.Bound == true && !ContentDecisions.Matches(rule, original?.Sha256, changed?.Sha256))
                blockers.Add($"Décision liée à un contenu différent : {path}");
            if (excluded != null || rule?.Usage is "exclude" or "preserve")
            {
                differences.Add(new(path, "excluded", rule?.Usage ?? "exclude", changed?.Size ?? 0, changed?.Sha256, excluded ?? rule!.Reason)); continue;
            }
            if (rule == null)
            {
                blockers.Add($"Différence non classée : {path}"); differences.Add(new(path, "unclassified", "review", changed?.Size ?? 0, changed?.Sha256, "Décision explicite requise")); continue;
            }
            if (changed == null) { blockers.Add($"Suppression d'un original non prise en charge en V1 : {path}"); differences.Add(new(path, "blocked-delete-original", rule.Usage, 0, null, rule.Reason)); continue; }
            var operation = original == null ? "add" : "replace";
            files.Add(new(path, rule.Usage, operation, changed.Size, changed.Sha256, original?.Sha256, "payload/" + path));
            var priorFile = previous?.Files.SingleOrDefault(f => f.Path == path);
            var status = priorFile?.Sha256 == changed.Sha256 ? "retained" : priorFile == null ? operation : "changed";
            differences.Add(new(path, status, rule.Usage, changed.Size, changed.Sha256, rule.Reason));
            if (!history.TryGetValue(path, out var managed)) managed = new(path, rule.Usage, original?.Sha256, []);
            if (managed.OriginalSha256 != original?.Sha256) blockers.Add($"Original historique incohérent : {path}");
            if (!managed.KnownPatchHashes.Contains(changed.Sha256)) managed.KnownPatchHashes.Add(changed.Sha256);
            history[path] = managed;
        }
        var retirements = history.Values.Where(h => files.All(f => f.Path != h.Path)).OrderBy(h => h.Path, StringComparer.Ordinal)
            .Select(h => new Retirement(h.Path, h.OriginalSha256 == null ? "remove-owned-addition" : "restore-original", h.OriginalSha256, h.KnownPatchHashes)).ToList();
        foreach (var retirement in retirements) differences.Add(new(retirement.Path, retirement.Operation, history[retirement.Path].Usage, 0, retirement.OriginalSha256,
            "Uniquement si empreinte locale connue ; sinon conflit. Original compatible depuis sauvegarde vérifiée."));
        var notes = File.ReadAllBytes(request.NotesFile);
        var manifest = new PatchManifest(reference ? PackageVerifier.ReferenceSchema : experimentalReason != null ? "star-seagulls.publisher-experiment/1" : provenance == null ? "star-seagulls.publisher-draft/1" : "star-seagulls.publisher-local-draft/1", "client", request.Version, request.Build, request.MinLauncherBuild,
            qualification, reference ? forgejoOrigin : provenance == null || provenance.Baseline.Kind == "forgejo" || provenance.Candidate.Kind == "forgejo" ? GitSource.GameOrigin : "", candidate.Commit, previous == null ? null : Json.FileHash(request.PreviousManifest!), files,
            history.Values.OrderBy(h => h.Path, StringComparer.Ordinal).ToList(), retirements, Json.Hash(notes), provenance, experimentalReason == null ? null : new ExperimentalReference("unverified", new("forgejo", baseline.Commit, baseline.InventorySha256), new("forgejo", candidate.Commit, candidate.InventorySha256), experimentalReason));
        var report = new BuildReport(baseline.Commit, candidate.Commit, request.Version, files.Sum(f => f.Size), differences, blockers);
        return new(source, baseline, candidate, qualification, manifest, report, notes, baselineSource);
    }
    public PreparedPackage Prepare(Analysis analysis, string outputRoot, Action<string, int>? progress = null)
    {
        if (analysis.Report.Blockers.Count > 0) throw new PublisherException(string.Join(Environment.NewLine, analysis.Report.Blockers));
        PackagePlanning.RequireAvailableVersion(outputRoot, analysis.Manifest.Version);
        var revalidate = analysis.Manifest.Sources != null || analysis.Manifest.Experiment != null;
        var total = (revalidate ? analysis.Baseline.Files.Count + analysis.Candidate.Files.Count : 0) + analysis.Manifest.Files.Count + 2;
        var done = 0;
        void Report(string label) => progress?.Invoke(label, (int)((long)done * 100 / total));
        void Inspect(IContentSource source, Snapshot snapshot, string label)
        {
            var seen = 0;
            source.Inspect(snapshot.Commit, path => { progress?.Invoke(label + " : " + path, (int)((long)(done + seen) * 100 / total)); seen++; });
            done += snapshot.Files.Count;
        }
        Report("Recontrôle des sources figées");
        if (revalidate)
        {
            // Revalidate complete frozen inputs, including unchanged files absent from the payload.
            Inspect(analysis.BaselineSource, analysis.Baseline, "Baseline"); Inspect(analysis.Source, analysis.Candidate, "Patch");
        }
        var output = Path.GetFullPath(outputRoot);
        foreach (var protectedRoot in analysis.Source.ProtectedDirectories.Concat(analysis.BaselineSource.ProtectedDirectories).Concat(new[] { @"W:\StarGameDev\ReadOnly_StarConflict", @"W:\Codex_StarSeagulls_Game_Writable", @"W:\Codex_StarSeagulls_Game_Worktrees" }))
        {
            var relative = Path.GetRelativePath(protectedRoot, output);
            if (relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar) && !Path.IsPathRooted(relative)) throw new PublisherException("Les sorties doivent rester hors des sources et installations du jeu.");
        }
        SafePaths.RejectLinks(outputRoot); Directory.CreateDirectory(outputRoot);
        var destination = SafePaths.Under(outputRoot, analysis.Manifest.Version);
        if (Directory.Exists(destination) || File.Exists(destination)) throw new PublisherException("Version déjà préparée : choisir une nouvelle version ou réutiliser le paquet existant.");
        var staging = SafePaths.Under(outputRoot, ".pending-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(staging);
        // An interrupted attempt remains private and unannounced, for inspection; never erase other work.
        foreach (var file in analysis.Manifest.Files)
        {
            Report("Export : " + file.Path);
            analysis.Source.Export(analysis.Candidate.Files.Single(f => f.Path == file.Path), SafePaths.Under(staging, file.Download));
            done++;
        }
        File.WriteAllBytes(SafePaths.Under(staging, "release-notes.fr.md"), analysis.Notes);
        File.WriteAllBytes(SafePaths.Under(staging, "manifest.json"), Json.Bytes(analysis.Manifest));
        // Report is private (contains excluded paths), deliberately outside the upload file set.
        File.WriteAllBytes(SafePaths.Under(staging, "private-report.json"), Json.Bytes(analysis.Report));
        Report("Contrôle du paquet exporté"); PackageVerifier.Verify(staging); done++;
        Report("Finalisation du paquet local");
        Directory.Move(staging, destination);
        var manifestHash = Json.FileHash(Path.Combine(destination, "manifest.json"));
        done++; Report("Paquet préparé");
        return new(destination, manifestHash, analysis.Manifest, analysis.Report);
    }
}

public static class PackageVerifier
{
    public const string ReferenceSchema = "star-seagulls.publisher-reference/1";
    public static string? BaselineIdentity(PatchManifest m) => m.Steam?.Commit ?? m.Sources?.Baseline.Identity ?? m.Experiment?.Baseline.Identity;
    public static string? BaselineInventory(PatchManifest m) => m.Steam?.InventorySha256 ?? m.Sources?.Baseline.InventorySha256 ?? m.Experiment?.Baseline.InventorySha256;
    public static bool PublicationFormat(PatchManifest m) => m.Schema == "star-seagulls.publisher-draft/1" || m.Schema == ReferenceSchema && (m.ForgejoRepository == GitSource.GameOrigin || m.ForgejoRepository == "http://10.0.0.7:3000/forgejo/Star-Seagulls-Game.git") && m.Sources?.Baseline.Kind == "forgejo" && m.Sources.Candidate.Kind == "forgejo";
    public static bool RepositoryOrigin(string origin)
    {
        if (Uri.TryCreate(origin, UriKind.Absolute, out var web) && web.Scheme is "http" or "https")
            return web.UserInfo.Length == 0 && web.Query.Length == 0 && web.Fragment.Length == 0 && web.AbsolutePath.EndsWith(".git", StringComparison.Ordinal) && web.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).Length >= 2;
        try { _ = SshRepositoryIdentity.Parse(origin); return true; } catch (PublisherException) { return false; }
    }
    public static PatchManifest ReadManifest(string path)
    {
        var m = Json.Read<PatchManifest>(path); Validate(m); return m;
    }
    public static void Validate(PatchManifest m)
    {
        if (m.Schema is not (ReferenceSchema or "star-seagulls.publisher-draft/1" or "star-seagulls.publisher-local-draft/1" or "star-seagulls.publisher-experiment/1") || m.Product != "client" || m.Build < 1 || m.MinLauncherBuild < 1 || m.Build > Builder.MaxCounter || m.MinLauncherBuild > Builder.MaxCounter) throw new PublisherException("Manifeste non pris en charge.");
        SafePaths.Version(m.Version); Builder.Hash(m.NotesSha256);
        if (m.Schema == ReferenceSchema)
        {
            if (m.Steam != null || m.Experiment != null || m.Sources == null) throw new PublisherException("Provenance de référence absente ou qualification fabriquée.");
            foreach (var endpoint in new[] { m.Sources.Baseline, m.Sources.Candidate })
            {
                Builder.Hash(endpoint.InventorySha256);
                if (!(endpoint.Kind == "local" && endpoint.Identity == "local-sha256:" + endpoint.InventorySha256 || endpoint.Kind == "forgejo" && System.Text.RegularExpressions.Regex.IsMatch(endpoint.Identity, "^[0-9a-f]{40}([0-9a-f]{24})?$"))) throw new PublisherException("Identité de référence invalide.");
            }
            if (m.Sources.Candidate.Identity != m.CandidateCommit || (m.Sources.Baseline.Kind == "forgejo" || m.Sources.Candidate.Kind == "forgejo" ? !RepositoryOrigin(m.ForgejoRepository) : m.ForgejoRepository != "")) throw new PublisherException("Références incompatibles avec le manifeste.");
        }
        else if (m.Schema == "star-seagulls.publisher-experiment/1")
        {
            var experiment = m.Experiment ?? throw new PublisherException("Provenance expérimentale absente.");
            if (m.Steam != null || m.Sources != null || experiment.Status != "unverified" || m.ForgejoRepository != GitSource.GameOrigin || experiment.Candidate.Identity != m.CandidateCommit)
                throw new PublisherException("Paquet expérimental incohérent.");
            Builder.RequireText(experiment.Reason);
            foreach (var endpoint in new[] { experiment.Baseline, experiment.Candidate })
            {
                Builder.Hash(endpoint.InventorySha256);
                if (endpoint.Kind != "forgejo" || !System.Text.RegularExpressions.Regex.IsMatch(endpoint.Identity, "^[0-9a-f]{40}([0-9a-f]{24})?$")) throw new PublisherException("Source expérimentale invalide.");
            }
        }
        else
        {
            if (m.Experiment != null || m.Steam == null) throw new PublisherException("Qualification Steam requise pour ce format.");
            PublisherInputs.RequireQualification(m.Steam, m.Schema == "star-seagulls.publisher-local-draft/1" && m.Sources?.Baseline.Kind == "local");
            Builder.Hash(m.Steam.InventorySha256);
            if (m.Schema == "star-seagulls.publisher-draft/1") { if (m.ForgejoRepository != GitSource.GameOrigin || m.Sources != null || !System.Text.RegularExpressions.Regex.IsMatch(m.CandidateCommit, "^[0-9a-f]{40}([0-9a-f]{24})?$") || !System.Text.RegularExpressions.Regex.IsMatch(m.Steam.Commit, "^[0-9a-f]{40}([0-9a-f]{24})?$")) throw new PublisherException("Provenance Forgejo invalide."); }
            else
            {
                var sources = m.Sources ?? throw new PublisherException("Provenance locale absente.");
                void Endpoint(SourceIdentity endpoint)
                {
                    Builder.Hash(endpoint.InventorySha256);
                    if (!(endpoint.Kind == "local" && endpoint.Identity == "local-sha256:" + endpoint.InventorySha256 || endpoint.Kind == "forgejo" && System.Text.RegularExpressions.Regex.IsMatch(endpoint.Identity, "^[0-9a-f]{40}([0-9a-f]{24})?$"))) throw new PublisherException("Identité de source invalide.");
                }
                Endpoint(sources.Baseline); Endpoint(sources.Candidate);
                if (sources.Baseline.Kind == "forgejo" && sources.Candidate.Kind == "forgejo" || sources.Baseline.Identity != m.Steam.Commit || sources.Baseline.InventorySha256 != m.Steam.InventorySha256 || sources.Candidate.Identity != m.CandidateCommit || m.ForgejoRepository != (sources.Baseline.Kind == "forgejo" || sources.Candidate.Kind == "forgejo" ? GitSource.GameOrigin : "")) throw new PublisherException("Manifeste local/mixte incohérent.");
            }
        }
        SafePaths.Unique(m.Files.Select(f => f.Path)); SafePaths.Unique(m.ManagedHistory.Select(f => f.Path)); SafePaths.Unique(m.Retirements.Select(f => f.Path));
        foreach (var h in m.ManagedHistory)
        {
            if (SafePaths.Excluded(h.Path) != null || h.Usage is not ("solo" or "multiplayer" or "shared") || h.KnownPatchHashes.Count == 0) throw new PublisherException("Historique géré invalide.");
            if (h.OriginalSha256 != null) Builder.Hash(h.OriginalSha256);
            foreach (var hash in h.KnownPatchHashes) Builder.Hash(hash);
        }
        foreach (var f in m.Files)
        {
            Builder.Hash(f.Sha256);
            var h = m.ManagedHistory.SingleOrDefault(h => h.Path == f.Path);
            if (f.Size < 0 || f.Download != "payload/" + f.Path || h == null || h.Usage != f.Usage || h.OriginalSha256 != f.OriginalSha256 || !h.KnownPatchHashes.Contains(f.Sha256) ||
                f.Operation != (f.OriginalSha256 == null ? "add" : "replace")) throw new PublisherException("Fichier/manifeste incohérent.");
        }
        foreach (var r in m.Retirements)
        {
            var h = m.ManagedHistory.SingleOrDefault(h => h.Path == r.Path);
            if (h == null || m.Files.Any(f => f.Path == r.Path) || h.OriginalSha256 != r.OriginalSha256 ||
                r.Operation != (r.OriginalSha256 == null ? "remove-owned-addition" : "restore-original") || !r.AllowedCurrentHashes.SequenceEqual(h.KnownPatchHashes)) throw new PublisherException("Retrait incohérent.");
        }
        if (m.ManagedHistory.Count != m.Files.Count + m.Retirements.Count) throw new PublisherException("Historique incomplet.");
    }
    public static PatchManifest Verify(string directory)
    {
        SafePaths.RejectLinks(directory);
        var m = ReadManifest(SafePaths.Under(directory, "manifest.json"));
        foreach (var f in m.Files)
        {
            var path = SafePaths.Under(directory, f.Download);
            if (!File.Exists(path) || new FileInfo(path).Length != f.Size || Json.FileHash(path) != f.Sha256) throw new PublisherException($"Paquet altéré/incomplet : {f.Path}");
        }
        if (Json.FileHash(SafePaths.Under(directory, "release-notes.fr.md")) != m.NotesSha256) throw new PublisherException("Notes altérées.");
        return m;
    }
    public static IReadOnlyList<string> PublicFiles(PatchManifest m)
    {
        Validate(m);
        if (m.Experiment != null) throw new PublisherException("Essai privé : aucun fichier public autorisé.");
        return m.Files.Select(f => f.Download).Concat(["release-notes.fr.md", "manifest.json"]).ToList();
    }
}

// Contract simulator only. The real launcher must journal installation and verify its installed-state record.
public static class RestorationPolicy
{
    public static string Decide(Retirement retirement, string? currentHash, string? backupHash, bool owned)
    {
        if (currentHash == null) return retirement.OriginalSha256 == null ? "already-absent" : "conflict";
        if (currentHash == retirement.OriginalSha256) return "already-original";
        if (!owned || !retirement.AllowedCurrentHashes.Contains(currentHash)) return "conflict";
        return retirement.OriginalSha256 == null ? "remove-owned-addition" : backupHash == retirement.OriginalSha256 ? "restore-original" : "missing-compatible-backup";
    }
}
