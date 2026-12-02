namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly SourceList baselineList = new() { AccessibleName = "Tag de l'original Steam" };
    private readonly Label baselineDetails = new() { AutoSize = true, MaximumSize = new(1250, 0), Text = "Actualisez les choix pour sélectionner un tag baseline/." };
    private void SelectBaseline()
    {
        if (loading || baselineList.SelectedItem is not BaselineSelection selected) return;
        if (draft.Baseline == selected) return;
        draft.Baseline = selected; loading = true; fields["baseline"].Text = selected.Commit; loading = false;
        if (fields["proofMode"].Text != "external") { loading = true; fields["qualification"].Clear(); loading = false; }
        Edited(0); UpdateBaselineDetails(); SaveDraft();
    }
    private void UpdateBaselineDetails()
    {
        baselineDetails.ForeColor = SystemColors.ControlText;
        if (draft.Baseline == null) { baselineDetails.Text = "Choisissez la baseline à utiliser."; return; }
        if (ExperimentSelected) { baselineDetails.Text = "Essai privé — approbation Steam non utilisée."; baselineDetails.ForeColor = Color.DarkOrange; return; }
        if (repositoryProof is { } receipt && receipt.Qualification.Commit == draft.Baseline.Commit)
        {
            baselineDetails.Text = $"Baseline approuvée — Steam {receipt.Qualification.BuildId} — {receipt.Qualification.QualifiedBy}.";
            baselineDetails.ForeColor = Color.DarkGreen; return;
        }
        if (baselineApprovalMissing) { baselineDetails.Text = "Approbation absente : faites approuver cette baseline en amont, ou préparez un essai privé."; baselineDetails.ForeColor = Color.DarkOrange; return; }
        baselineDetails.Text = qualificationStamp != null ? "Référence approuvée importée — intégrité des sources contrôlée." : "L'approbation enregistrée sera lue automatiquement avec Suivant.";
    }
    private void PopulateBaselines(RefreshedSources references)
    {
        baselineList.Items.Clear(); baselineList.Items.AddRange(BaselineChoices.From(references).Cast<object>().ToArray()); baselineList.SelectedIndex = -1;
        if (draft.Baseline is { } saved) baselineList.SelectedItem = baselineList.Items.Cast<BaselineSelection>().SingleOrDefault(b => b == saved);
        UpdateBaselineDetails();
        if (baselineList.Items.Count == 0) baselineDetails.Text = "Aucun tag baseline/ annoncé par Forgejo. Faites identifier une référence originale avant de continuer.";
        else if (draft.Baseline != null && baselineList.SelectedItem == null) baselineDetails.Text = "Le tag sauvegardé a disparu ou changé. Revoyez explicitement la référence dans la liste ; le brouillon reste conservé.";
    }
}
