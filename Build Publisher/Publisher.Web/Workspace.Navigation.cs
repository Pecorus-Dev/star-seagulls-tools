using System.Text.Json;

namespace StarSeagulls.Publisher.Web;

public sealed partial class Workspace
{
    private bool sourcesEditing, targetEditing, versionEditing, referencesChanged;
    private bool HasFrozenSources => baseline != null && candidate != null;
    private bool HasCalculatedPackage => analysis != null || package != null;
    private bool SameSources(JsonElement data) => HasFrozenSources && !referencesChanged &&
        Text(data, "baselineRef", draft.BaselineRef) == draft.BaselineRef && Number(data, "releaseId", draft.ReleaseId) == draft.ReleaseId &&
        Text(data, "baselineLocal", draft.BaselineLocal) == draft.BaselineLocal && Text(data, "candidateLocal", draft.CandidateLocal) == draft.CandidateLocal;
    private WebDraft VersionInputs(JsonElement data) => draft with
    {
        Version = Text(data, "version", draft.Version), Notes = Text(data, "notes", draft.Notes), Output = Text(data, "output", draft.Output),
        Previous = Text(data, "previous", draft.Previous), First = data.TryGetProperty("first", out _) ? Flag(data, "first") : draft.First,
        MinLauncher = Number(data, "minLauncher", draft.MinLauncher)
    };
    private void RequireSourceChange(JsonElement data)
    {
        if (HasFrozenSources && !sourcesEditing && !Flag(data, "confirmChange")) throw new PublisherException("Confirmez la modification des sources avant de refaire les calculs. Le travail existant est conservé.");
    }
    private void RequireVersionChange(JsonElement data)
    {
        if (HasCalculatedPackage && !versionEditing && !Flag(data, "confirmChange")) throw new PublisherException("Confirmez la modification de la version ou des notes avant d’invalider le rapport. Le travail existant est conservé.");
    }
    public object CheckVersionForDraft(VersionCheck request)
    {
        lock (gate)
        {
            if (package != null && package.Manifest.Version == request.Version && string.Equals(package.Directory, Path.Combine(request.Output ?? "", request.Version ?? ""), StringComparison.OrdinalIgnoreCase))
            {
                try { if (Json.FileHash(Path.Combine(package.Directory, "manifest.json")) == package.ManifestSha256) return new { available = true, occupied = false, reuse = true, message = "Paquet déjà préparé pour ce brouillon ; vous pouvez le retrouver sans le recréer." }; }
                catch (IOException) { }
            }
        }
        return CheckVersion(request);
    }
}
