namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly Label packageHeadline = new() { AutoSize = true, Dock = DockStyle.Top, Padding = new(0, 6, 0, 8) };
    private bool compactingSteps;
    private static string MissingReleaseMessage(string schema, bool fromRepository = true) => !fromRepository ? "Source locale conservée. Confirmez à nouveau sa capture pour poursuivre." :
        schema == "star-seagulls.publisher-preparation/3" ? "Sélectionnez une publication Forgejo pour poursuivre cette préparation. Notes et décisions conservées." :
        "Ancienne préparation : associez explicitement une publication Forgejo. Notes et décisions conservées.";
    private sealed record PackageView(PatchManifest Manifest, string Directory, string ManifestSha256);
    private PackageView? draftPackageView;
    private void SelectPackageView(PackageView view, bool retained)
    {
        packageDirectory = view.Directory;
        packageIsExperiment = view.Manifest.Experiment != null;
        packageRequiresSourceAdoption = !PackageVerifier.PublicationFormat(view.Manifest);
        viewingSavedPackage = retained;
        PresentPackage(view.Manifest, view.Directory, view.ManifestSha256, retained);
    }
    private void ClearPackageView()
    {
        packageDirectory = null; packageIsExperiment = false; packageRequiresSourceAdoption = true;
        packageHeadline.Text = "Aucun paquet associé à cette préparation"; packageHeadline.ForeColor = SystemColors.ControlText;
        packageSummary.Text = "Vérifiez la préparation, puis préparez son paquet. Les paquets conservés restent consultables séparément.";
    }
    private string OperationCompletion(string operation) => status.Text.StartsWith("À compléter :", StringComparison.Ordinal) ? "Validation incomplète — " + status.Text["À compléter :".Length..].Trim() : status.Text.StartsWith("Bloqué :", StringComparison.Ordinal) ? "Opération interrompue : consultez le message d'erreur." : operation + " : terminé.";
    private async Task DialogAction(Func<Task> action)
    {
        if (busy) return;
        try { await action(); }
        catch (Exception ex) { status.Text = "Bloqué : " + ex.Message; if (!smokeTest) MessageBox.Show(this, ex.Message, "Publisher — étape à compléter", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { Render(); }
    }
    private Button AddDialogButton(Control parent, string text, Func<Task> action)
    {
        var button = new Button { Text = text, AutoSize = true };
        button.Click += async (_, _) => await DialogAction(action); parent.Controls.Add(button); return button;
    }
    private void ReturnToDraft()
    {
        viewingSavedPackage = false;
        if (draft.PackageMatchesDraft && draftPackageView is { } view && view.Directory == draft.PackageDirectory && view.ManifestSha256 == draft.PackageManifestSha256)
            SelectPackageView(view, false);
        else ClearPackageView();
        Render();
    }
    private void UpdateStepStrip()
    {
        if (compactingSteps || crumbs.Any(c => c == null)) return;
        compactingSteps = true;
        try
        {
            var ids = Enumerable.Range(0, 7).Where(i => i != 1).ToArray();
            var current = viewingSavedPackage ? 6 : WorkflowStep;
            string Full(int id) => $"{Array.IndexOf(ids, id) + 1}. {StepNames[id]}" + (id == current ? " ●" : "");
            var required = ids.Sum(id => TextRenderer.MeasureText(Full(id), crumbs[id].Font).Width + crumbs[id].Padding.Horizontal + crumbs[id].Margin.Horizontal + 16);
            var compact = required > navigation.ClientSize.Width;
            string[] shortNames = ["Origines", "", "Sources", "Contenu", "Version", "Vérifier", "Publication"];
            foreach (var id in ids)
            {
                crumbs[id].AccessibleName = Full(id);
                var text = compact ? $"{Array.IndexOf(ids, id) + 1}. {shortNames[id]}" + (id == current ? " ●" : "") : Full(id);
                if (crumbs[id].Text != text) crumbs[id].Text = text;
            }
        }
        finally { compactingSteps = false; }
    }
    private static string ResumeSummary(DraftData saved, DateTime modified)
    {
        string Field(string key, string fallback) => saved.Fields.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : fallback;
        var step = saved.Schema.EndsWith("/3", StringComparison.Ordinal) || saved.Step < 2 ? saved.Step : saved.Step + 1;
        var index = step == 0 ? Field("sourceStage", "0") == "0" ? 0 : 2 : Math.Clamp(step + 2, 0, 6);
        var source = saved.Release is { } release ? release.Connection.Owner + "/" + release.Connection.Repository + " — " + release.Release.Tag : Field("repository", "Source non renseignée");
        return $"Version : {Field("version", "non renseignée")}\r\nÉtape enregistrée : {StepNames[index]}\r\nSource : {source}\r\nEnregistrée le {modified:g}";
    }
    private void PresentPackage(PatchManifest manifest, string directory, string hash, bool retained)
    {
        var state = manifest.Experiment != null ? "Essai privé — publication indisponible" : packageRequiresSourceAdoption ? "Paquet local — distribution à adopter" : "Paquet préparé — publication bêta à valider";
        packageHeadline.Text = state;
        packageHeadline.ForeColor = manifest.Experiment != null || packageRequiresSourceAdoption ? Color.DarkOrange : Color.DarkGreen;
        var reason = manifest.Experiment != null ? "Ce paquet est réservé aux essais privés et ne peut pas être publié.\r\n" + manifest.Experiment.Reason : packageRequiresSourceAdoption ? "La distribution doit être adoptée et testée avec ses consommateurs avant publication." : "Bêta : validation de ce paquet précis et prérequis de publication requis.\r\nStable : recette du paquet bêta et accord humain requis.";
        packageSummary.Text = $"{manifest.Version} / build {manifest.Build}\r\n{reason}\r\n" +
            (retained ? "Paquet conservé, indépendant de la préparation en cours.\r\n" : "") +
            $"Aucune publication effectuée.\r\n\r\nDétails techniques\r\nDossier : {directory}\r\nManifeste SHA-256 : {hash}\r\n{manifest.Files.Count} fichiers";
    }
}
