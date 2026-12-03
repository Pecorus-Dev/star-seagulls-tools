namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly SourceList baselineList = new() { AccessibleName = "Tag de l'original Steam" };
    private readonly Label baselineDetails = new() { AutoSize = true, MaximumSize = new(1250, 0), Text = "Actualisez les choix pour sélectionner un tag baseline/." };
    private readonly Label baselineHelp = Hint("La baseline sélectionnée sera utilisée comme référence originale.");
    private readonly Label baselineCount = new() { Text = "— ·", AutoSize = true, Margin = new(0, 8, 3, 0), AccessibleName = "Nombre de baselines trouvées" };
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
        baselineDetails.Text = "Référence originale choisie en amont — intégrité des contenus Git/LFS contrôlée par Publisher.";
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
