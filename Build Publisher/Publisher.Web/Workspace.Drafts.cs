using System.Text.Json;
using System.Text;

namespace StarSeagulls.Publisher.Web;

public sealed record SavedPreparation(string Id, string Name, DateTimeOffset SavedAt, WebDraft Data, bool Archived = false);

public sealed partial class Workspace
{
    private List<SavedPreparation> preparations = [];
    private readonly Dictionary<string, (string Kind, string Reason)> resumeStatuses = [];
    private (string Kind, string Reason) ResumeStatus(SavedPreparation preparation)
    {
        if (resumeStatuses.TryGetValue(preparation.Id, out var cached)) return cached;
        var d = preparation.Data;
        var meaningful = d.Version.Length > 0 || d.Notes.Length > 0 || d.BaselineRef.Length > 0 || d.ReleaseId != 0 ||
            d.BaselineLocal.Length > 0 || d.CandidateLocal.Length > 0 || d.Rules.Count > 0 || d.Package != null || d.Previous.Length > 0 || d.First;
        var result = (Kind: meaningful ? "recover" : "empty", Reason: meaningful ? "Choix enregistrés récupérables ; sources à vérifier avant de poursuivre." : "Aucun choix de source, de contenu ou de version enregistré.");
        if (meaningful && File.Exists(CheckpointFile(preparation.Id)))
        {
            try
            {
                SafePaths.RejectLinks(CheckpointFile(preparation.Id));
                var point = Json.Read<DraftCheckpoint>(CheckpointFile(preparation.Id));
                if (point.Schema == "star-seagulls.publisher-checkpoint/1" && point.Fingerprint == Fingerprint(d) && CheckpointPresent(point.Baseline) && CheckpointPresent(point.Candidate)) result = ("resume", "Reprise à l’étape enregistrée après contrôle des sources figées.");
            }
            catch (Exception ex) when (ex is IOException or JsonException or PublisherException or UnauthorizedAccessException) { }
        }
        resumeStatuses[preparation.Id] = result; return result;
    }
    private static bool CheckpointPresent(SourceCheckpoint point)
    {
        if (!Directory.Exists(point.Repository)) return false;
        if (point.Kind != "local") return point.Kind == "forgejo";
        if (!point.Snapshot.Commit.StartsWith("local-sha256:", StringComparison.Ordinal)) return false;
        var identity = point.Snapshot.Commit[13..]; Builder.Hash(identity);
        return File.Exists(SafePaths.Under(point.Repository, "snapshots/" + identity + ".json"));
    }
    private string activePreparationId = "", activePreparationName = "";
    private (string Directory, string Hash)? resumePackage;
    private string DraftStore => Path.Combine(profile, "drafts");
    private string DraftPointer => Path.Combine(profile, "active-preparation.json");
    private static string DraftName(string name)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 80 || name.Any(char.IsControl)) throw new PublisherException("Le nom du brouillon doit contenir de 1 à 80 caractères.");
        return name;
    }
    private string DraftFile(string id)
    {
        if (!Guid.TryParseExact(id, "N", out _)) throw new PublisherException("Identité du brouillon invalide.");
        return Path.Combine(DraftStore, id + ".json");
    }
    private void WritePreparation(SavedPreparation preparation)
    {
        resumeStatuses.Remove(preparation.Id);
        var path = DraftFile(preparation.Id); SafePaths.RejectLinks(path);
        File.WriteAllBytes(path + ".pending", Json.Bytes(preparation)); File.Move(path + ".pending", path, true);
        lock (gate) preparations = preparations.Where(p => p.Id != preparation.Id).Append(preparation).OrderByDescending(p => p.SavedAt).ToList();
    }
    private void InitializeDrafts()
    {
        SafePaths.RejectLinks(DraftStore); Directory.CreateDirectory(DraftStore);
        foreach (var file in Directory.EnumerateFiles(DraftStore, "*.json"))
        {
            if (file.EndsWith(".checkpoint.json", StringComparison.Ordinal)) continue;
            try
            {
                SafePaths.RejectLinks(file); var saved = Json.Read<SavedPreparation>(file);
                if (saved == null || saved.Data == null || DraftFile(saved.Id) != file || saved.Data.Schema != "star-seagulls.publisher-web/1") throw new PublisherException("Brouillon incompatible.");
                _ = DraftName(saved.Name); preparations.Add(saved);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or PublisherException) { Log("Un brouillon illisible a été conservé sans modification"); }
        }
        var migration = Path.Combine(profile, "draft-migration.json");
        if (preparations.Count == 0 && savedDraft != null && !File.Exists(migration))
        {
            var imported = new SavedPreparation(Guid.NewGuid().ToString("N"), "Préparation existante — " + (savedDraft.Version.Length > 0 ? savedDraft.Version : "sans version"), savedAt ?? DateTimeOffset.UtcNow, savedDraft);
            WritePreparation(imported); File.WriteAllBytes(migration, Json.Bytes(imported.Id));
        }
        if (File.Exists(DraftPointer))
        { try { activePreparationId = Json.Read<string>(DraftPointer); } catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { } }
        var active = preparations.FirstOrDefault(p => p.Id == activePreparationId && !p.Archived) ?? preparations.Where(p => !p.Archived).OrderByDescending(p => p.SavedAt).FirstOrDefault();
        activePreparationId = active?.Id ?? ""; activePreparationName = active?.Name ?? ""; savedDraft = active?.Data; savedAt = active?.SavedAt;
        if (active != null) draft = active.Data;
        if (!sourcesConfigured && active != null) RememberSourceSettings(new(active.Data.BaselineMode, active.Data.CandidateMode));
    }
    private void SaveNamedDraft(WebDraft data)
    {
        if (activePreparationId.Length == 0) { activePreparationId = Guid.NewGuid().ToString("N"); activePreparationName = "Préparation du " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"); }
        WritePreparation(new(activePreparationId, activePreparationName, DateTimeOffset.UtcNow, data));
        File.WriteAllBytes(DraftPointer, Json.Bytes(activePreparationId));
    }
    private void RenameDraft(string id, string name)
    {
        var saved = preparations.SingleOrDefault(p => p.Id == id) ?? throw new PublisherException("Brouillon introuvable.");
        name = DraftName(name); WritePreparation(saved with { Name = name });
        lock (gate) { if (id == activePreparationId) activePreparationName = name; }
    }
    private void SetDraftArchived(string id, bool archived)
    {
        var saved = preparations.SingleOrDefault(p => p.Id == id) ?? throw new PublisherException("Brouillon introuvable.");
        WritePreparation(saved with { Archived = archived });
        if (archived && id == activePreparationId)
        {
            lock (gate) { home = true; activePreparationId = ""; activePreparationName = ""; savedDraft = null; savedAt = null; retainedPackage = null; }
            File.WriteAllBytes(DraftPointer, Json.Bytes(""));
        }
    }
    private bool TryRestorePreparedPackage(Snapshot original, Snapshot modified, List<ContentRule> rules)
    {
        var saved = resumePackage; resumePackage = null;
        if (saved == null) return false;
        try
        {
            Progress("Vérification de l'export local du brouillon", percentage);
            var path = Path.Combine(saved.Value.Directory, "manifest.json");
            if (!File.Exists(path) || Json.FileHash(path) != saved.Value.Hash) throw new PublisherException("L'export a été déplacé ou modifié.");
            var manifest = PackageVerifier.Verify(saved.Value.Directory);
            var origin = baselineSource is GitSource ? baselineSource.Origin : candidateSource is GitSource ? candidateSource.Origin : "";
            if (manifest.Version != draft.Version || manifest.CandidateCommit != modified.Commit || PackageVerifier.BaselineIdentity(manifest) != original.Commit ||
                PackageVerifier.BaselineInventory(manifest) != original.InventorySha256 || manifest.ForgejoRepository != origin || manifest.MinLauncherBuild != draft.MinLauncher || manifest.NotesSha256 != Json.Hash(Encoding.UTF8.GetBytes(draft.Notes)))
                throw new PublisherException("Les choix du brouillon diffèrent de l'export conservé.");
            var included = rules.Where(r => r.Usage is "shared" or "multiplayer" or "solo").ToList();
            if (included.Count != manifest.Files.Count || included.Any(r => !manifest.Files.Any(f => f.Path == r.Path && f.Usage == r.Usage && modified.Files.Any(s => s.Path == f.Path && s.Sha256 == f.Sha256))))
                throw new PublisherException("Les décisions de contenu ont changé.");
            lock (gate)
            {
                package = new(saved.Value.Directory, saved.Value.Hash, manifest, new(original.Commit, modified.Commit, manifest.Version, manifest.Files.Sum(f => f.Size), [], []));
                draft = draft with { Package = package.Directory, PackageHash = package.ManifestSha256, Step = 5 }; available = 5;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or PublisherException or System.Text.Json.JsonException)
        {
            Log("Brouillon repris ; export non réutilisé : " + ex.Message);
            lock (gate) { draft = draft with { Step = 3, Package = null, PackageHash = null }; available = 3; }
            return false;
        }
    }
}
