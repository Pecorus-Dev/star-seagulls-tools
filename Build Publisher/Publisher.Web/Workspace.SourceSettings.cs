using System.Text.Json;

namespace StarSeagulls.Publisher.Web;

public sealed record SourceOriginSettings(string BaselineMode, string CandidateMode);

public sealed partial class Workspace
{
    private SourceOriginSettings sourcePreferences = new("forgejo", "forgejo");
    private bool sourcesConfigured;
    private string SourceSettingsFile => Path.Combine(profile, "source-origins.json");
    private static void ValidateOrigins(SourceOriginSettings settings)
    {
        if (settings == null || settings.BaselineMode is not ("forgejo" or "local") || settings.CandidateMode is not ("forgejo" or "local")) throw new PublisherException("Choisissez Forgejo ou Dossier local pour chaque source.");
    }
    private void InitializeSourceSettings()
    {
        if (!File.Exists(SourceSettingsFile)) return;
        try { var settings = Json.Read<SourceOriginSettings>(SourceSettingsFile); ValidateOrigins(settings); sourcePreferences = settings; sourcesConfigured = true; }
        catch (Exception ex) when (ex is IOException or JsonException or PublisherException) { Log("Réglages d'origine des sources à vérifier dans Paramètres → Sources"); }
    }
    private void ApplySourceSettings(JsonElement data)
    {
        var settings = new SourceOriginSettings(Text(data, "baselineMode"), Text(data, "candidateMode")); ValidateOrigins(settings);
        if (!home && (draft.BaselineMode != settings.BaselineMode || draft.CandidateMode != settings.CandidateMode)) RequireSourceChange(data);
        if (home || Flag(data, "remember"))
            RememberSourceSettings(settings);
        if (!home && (draft.BaselineMode != settings.BaselineMode || draft.CandidateMode != settings.CandidateMode))
        {
            lock (gate)
            {
                Invalidate(1); resumeAt = 0; resumePackage = null;
                draft = draft with { BaselineMode = settings.BaselineMode, CandidateMode = settings.CandidateMode, Step = 1 };
                available = 1;
            }
            Log("Origines modifiées : retour à la sélection des sources ; calculs précédents invalidés");
        }
    }
    private void RememberSourceSettings(SourceOriginSettings settings)
    {
        ValidateOrigins(settings);
        File.WriteAllBytes(SourceSettingsFile + ".pending", Json.Bytes(settings)); File.Move(SourceSettingsFile + ".pending", SourceSettingsFile, true);
        lock (gate) { sourcePreferences = settings; sourcesConfigured = true; }
    }
}
