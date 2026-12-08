using System.Text.Json;

namespace StarSeagulls.Publisher.Web;

public sealed record SourceCheckpoint(string Kind, string Repository, string Original, Snapshot Snapshot);
public sealed record DraftCheckpoint(string Schema, string Fingerprint, SourceCheckpoint Baseline, SourceCheckpoint Candidate,
    RefreshedSources? References, List<ForgejoRelease> Releases, List<BaselineSelection> Baselines,
    bool Analyzed, long Build, string? Previous, string? PreviousHash, string? Package, string? PackageHash, int Available = 0);

public sealed partial class Workspace
{
    private string? analysisPrevious;
    private string resumeNotice = "";
    private string CheckpointFile(string id) => Path.ChangeExtension(DraftFile(id), ".checkpoint.json");
    private static string Fingerprint(WebDraft d) => Json.Hash(Json.Bytes(new
    {
        d.BaselineMode, d.CandidateMode, d.BaselineLocal, d.CandidateLocal, d.BaselineRef, d.ReleaseId,
        d.Version, d.Notes, d.Output, d.Previous, d.First, d.MinLauncher, d.Connection,
        rules = d.Rules.Select(r => new { r.Path, r.Usage, r.BaselineSha256, r.CandidateSha256, r.Bound }).ToArray()
    }));
    private void SaveCheckpoint(WebDraft data)
    {
        if (baseline == null || candidate == null || baselineSource == null || candidateSource == null) return;
        SourceCheckpoint Point(IContentSource source, Snapshot snapshot, string original) => new(source is GitSource ? "forgejo" : "local", source.Repository, original, snapshot);
        var checkpoint = new DraftCheckpoint("star-seagulls.publisher-checkpoint/1", Fingerprint(data),
            Point(baselineSource, baseline, data.BaselineLocal), Point(candidateSource, candidate, data.CandidateLocal),
            refreshed, releases, baselines, analysis != null, analysis?.Manifest.Build ?? 0, analysisPrevious,
            analysisPrevious == null ? null : Json.FileHash(analysisPrevious), data.Package, data.PackageHash, available);
        resumeStatuses.Remove(activePreparationId);
        var path = CheckpointFile(activePreparationId); var bytes = Json.Bytes(checkpoint);
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return;
        File.WriteAllBytes(path + ".pending", bytes); File.Move(path + ".pending", path, true);
    }
    private IContentSource ReopenSource(SourceCheckpoint checkpoint, string mode, string original)
    {
        if (checkpoint.Kind != mode || checkpoint.Original != original) throw new PublisherException("Les sources enregistrées ne correspondent plus aux choix du brouillon.");
        if (mode == "local")
        {
            if (Path.GetFullPath(checkpoint.Repository) != Path.Combine(profile, "source-snapshots")) throw new PublisherException("Espace d’instantanés non reconnu.");
            return FrozenDirectorySource.Reopen(checkpoint.Repository, original, checkpoint.Snapshot.Commit);
        }
        if (!Within(Path.Combine(profile, "repository-caches-web"), checkpoint.Repository)) throw new PublisherException("Cache Git du brouillon non reconnu.");
        var authorization = new GitHttpAccess(connection!, access!);
        var source = new GitSource(checkpoint.Repository, authorization, OperationToken);
        if (source.Origin != authorization.Origin) throw new PublisherException("Le cache Git ne correspond plus au dépôt de ce brouillon.");
        return source;
    }
    private async Task<bool> TryResumeCheckpoint(SavedPreparation preparation, bool edit)
    {
        var path = CheckpointFile(preparation.Id); if (!File.Exists(path)) throw new PublisherException("L’état de reprise a disparu. Revenez aux sources pour récupérer les choix.");
        var saved = preparation.Data;
        lock (gate)
        {
            activePreparationId = preparation.Id; activePreparationName = preparation.Name; home = false; resumeNotice = ""; resumePackage = null;
            draft = saved with { Step = resumption?.Step ?? 1 }; resumeAt = Math.Max(1, saved.ResumeStep ?? saved.Step); available = 1;
            connection = saved.Connection ?? connection; baseline = null; candidate = null; baselineSource = null; candidateSource = null;
            analysis = null; analysisPrevious = null; package = null; targetValidated = false; refreshed = null;
        }
        try
        {
            SafePaths.RejectLinks(path); var checkpoint = Json.Read<DraftCheckpoint>(path);
            if (checkpoint.Schema != "star-seagulls.publisher-checkpoint/1" || checkpoint.Fingerprint != Fingerprint(saved)) throw new PublisherException("Les choix ont changé depuis le dernier contrôle des sources.");
            if (NeedsForgejo)
            {
                await EnsureSourceSession(connection ?? throw new PublisherException("Connexion source absente du brouillon."));
                using var client = Client(); await client.VerifyWebRepository(OperationToken);
                if (saved.BaselineMode == "forgejo")
                {
                    var tag = saved.BaselineRef.StartsWith(BaselineChoices.TagNamespace, StringComparison.Ordinal) ? saved.BaselineRef[BaselineChoices.TagNamespace.Length..] : throw new PublisherException("Tag de baseline enregistré invalide.");
                    await client.EnsureTagCommit(new(1, "", tag, "", DateTimeOffset.UtcNow, false), checkpoint.Baseline.Snapshot.Commit, OperationToken);
                }
                if (saved.CandidateMode == "forgejo")
                {
                    var release = checkpoint.Releases.SingleOrDefault(r => r.Id == saved.ReleaseId) ?? throw new PublisherException("Publication enregistrée introuvable.");
                    await client.EnsureUnchanged(release, OperationToken); await client.EnsureTagCommit(release, checkpoint.Candidate.Snapshot.Commit, OperationToken);
                }
            }
            var original = ReopenSource(checkpoint.Baseline, saved.BaselineMode, saved.BaselineLocal);
            var modified = ReopenSource(checkpoint.Candidate, saved.CandidateMode, saved.CandidateLocal);
            var totalA = Count(original, checkpoint.Baseline.Snapshot.Commit); var total = totalA + Count(modified, checkpoint.Candidate.Snapshot.Commit);
            var reanalyze = !edit && checkpoint.Analyzed;
            var range = reanalyze ? 70 : 95;
            var a = Read(original, checkpoint.Baseline.Snapshot.Commit, "Reprise : original de référence", 0, total, range);
            var b = Read(modified, checkpoint.Candidate.Snapshot.Commit, "Reprise : patch", totalA, total, range);
            if (a.InventorySha256 != checkpoint.Baseline.Snapshot.InventorySha256 || b.InventorySha256 != checkpoint.Candidate.Snapshot.InventorySha256) throw new PublisherException("Les contenus enregistrés ont changé.");
            var rules = ContentDecisions.Reconcile(a, b, saved.Rules).Select(ContentDecisions.Restored).ToList();
            var frontier = checkpoint.Available > 0 ? checkpoint.Available : checkpoint.Package != null ? 5 : checkpoint.Analyzed ? 4 : 3;
            var target = edit ? 3 : Math.Clamp(saved.ResumeStep ?? saved.Step, 1, 5);
            if (rules.Any(r => r.Usage == "review")) { target = Math.Min(target, 2); frontier = 2; }
            lock (gate)
            {
                baselineSource = original; candidateSource = modified; baseline = a; candidate = b;
                refreshed = checkpoint.References; releases = checkpoint.Releases; baselines = checkpoint.Baselines;
                targetValidated = !NeedsForgejo || refreshed != null; refreshedAt = refreshed?.At;
                draft = saved with { Rules = rules, Step = Math.Min(target, 4), ResumeStep = null };
                available = Math.Max(draft.Step, Math.Min(frontier, 4)); resumeAt = 0;
            }
            if (!edit && frontier == 5 && (saved.Package ?? checkpoint.Package) is { } packagePath && (saved.PackageHash ?? checkpoint.PackageHash) is { } packageHash)
            {
                resumePackage = (packagePath, packageHash);
                if (!TryRestorePreparedPackage(a, b, rules)) resumeNotice = "Le paquet conservé est indisponible ; les choix du brouillon ont été restaurés.";
            }
            if (!edit && frontier >= 4 && checkpoint.Analyzed)
            {
                if (checkpoint.Previous != null && (!File.Exists(checkpoint.Previous) || Json.FileHash(checkpoint.Previous) != checkpoint.PreviousHash))
                    throw new PublisherException("Le manifeste précédent a changé ; relancez la vérification du paquet.");
                Progress("Reconstitution du rapport de vérification", 70);
                var inputs = Path.Combine(profile, "resume-inputs", preparation.Id); Directory.CreateDirectory(inputs);
                var rulesFile = Path.Combine(inputs, "rules.json"); var notesFile = Path.Combine(inputs, "notes.md");
                File.WriteAllBytes(rulesFile, Json.Bytes(rules)); File.WriteAllText(notesFile, saved.Notes);
                var request = new BuildRequest(modified.Repository, a.Commit, b.Commit, "", rulesFile, checkpoint.Previous, saved.Version, checkpoint.Build, saved.MinLauncher, notesFile, saved.Output);
                var inspected = 0;
                var rebuilt = builder.AnalyzeReference(request, original, modified, p => Progress("Reprise : " + p, 70 + Math.Min(29, (int)(29L * inspected++ / Math.Max(1, total)))));
                if (rebuilt.Report.Blockers.Count > 0) throw new PublisherException(string.Join("\n", rebuilt.Report.Blockers));
                lock (gate) { analysis = rebuilt; analysisPrevious = checkpoint.Previous; }
            }
            lock (gate) { draft = draft with { Step = Math.Min(target, available) }; sourcesEditing = targetEditing = versionEditing = referencesChanged = false; }
            Progress("Reprise du brouillon terminée", 100);
            Log(resumeNotice.Length == 0 ? "Reprise à l’étape enregistrée après contrôle des sources figées." : resumeNotice); return true;
        }
        catch (Exception ex) when (ex is PublisherException or IOException or JsonException or UnauthorizedAccessException)
        {
            lock (gate)
            {
                resumeNotice = "Reprise à compléter : " + ex.Message;
                if (baseline == null || candidate == null)
                { draft = saved with { Step = 1 }; resumeAt = Math.Max(1, saved.ResumeStep ?? saved.Step); available = 1; baselineSource = null; candidateSource = null; }
                else { available = Math.Min(available, 3); draft = draft with { Step = Math.Min(draft.Step, 3), Package = null, PackageHash = null }; }
                analysis = null; package = null;
            }
            Log(resumeNotice);
            throw;
        }
    }
}
