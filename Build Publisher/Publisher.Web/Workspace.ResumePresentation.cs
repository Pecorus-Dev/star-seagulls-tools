using System.Text.Json;
namespace StarSeagulls.Publisher.Web;
public sealed record ResumePresentation(string Id, string Name, string Version, int Step, bool Edit, string Status, string Reason);
public sealed partial class Workspace
{
    private ResumePresentation? resumption;
    private void BeginResumePresentation(JsonElement data)
    {
        var saved = preparations.SingleOrDefault(p => p.Id == Text(data, "id", activePreparationId) && !p.Archived);
        if (saved == null || ResumeStatus(saved).Kind != "resume") return;
        resumption = new(saved.Id, saved.Name, saved.Data.Version, Flag(data,"edit") ? 3 : Math.Clamp(saved.Data.ResumeStep ?? saved.Data.Step,1,5), Flag(data,"edit"), "loading", "Contrôle des sources et restauration de l’étape enregistrée.");
    }
    private void ResumeAtSources()
    {
        var view = resumption ?? throw new PublisherException("Aucune reprise à compléter.");
        var saved = preparations.Single(p => p.Id == view.Id);
        Invalidate(1); draft = saved.Data with {Step=1, Package=null, PackageHash=null, Rules=saved.Data.Rules.Select(ContentDecisions.Restored).ToList()};
        activePreparationId=saved.Id; activePreparationName=saved.Name; connection=draft.Connection ?? connection;
        home=false; available=1; resumeAt=view.Step; resumePackage=null; resumption=null; resumeNotice="";
        sourcesEditing=targetEditing=versionEditing=referencesChanged=false;
    }
}
