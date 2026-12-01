namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly ComboBox baselineList = new() { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Tag de l'original Steam", DropDownWidth = 1000 };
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
        baselineDetails.Text = draft.Baseline == null ? "Choisissez un tag de l'original dans la liste ; aucune référence n'est validée par une saisie manuelle." :
            "Original : " + draft.Baseline + ".";
        if (fields.TryGetValue("qualification", out var proof)) baselineDetails.Text += File.Exists(proof.Text) ? " Qualification disponible, inventaire à contrôler." : " Qualification à rechercher dans le dépôt lors de la vérification.";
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
