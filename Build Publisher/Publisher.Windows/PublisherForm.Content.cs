using System.ComponentModel;

namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly TextBox pathFilter = new() { Width = 260, PlaceholderText = "Nom ou chemin…", AccessibleName = "Filtrer par chemin" };
    private readonly ComboBox decisionFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 215, AccessibleName = "Filtrer par décision" };
    private readonly ComboBox changeFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 215, AccessibleName = "Filtrer par changement" };
    private readonly Label decisionCount = new() { AutoSize = true, Padding = new(0, 6, 0, 0) };
    private readonly BindingList<RuleRow> visibleRules = [];
    private string DecisionMemoryPath => Path.Combine(store.Directory, "content-decisions.json");

    private Panel ContentPage()
    {
        var panel = new Panel(); var body = PageLayout(); panel.Controls.Add(body);
        body.Controls.Add(Hint("Un patch complet pour le client et son serveur local. Sélectionnez les fichiers à inclure ou à exclure ; les fichiers à examiner bloquent la suite. Vos décisions sont mémorisées pour ces contenus exacts."), 0, 0);
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var filters = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Top };
        decisionFilter.Items.AddRange(["Toutes les décisions", "À examiner", "Inclus", "Exclus", "Exclusions protégées"]); decisionFilter.SelectedIndex = 0;
        changeFilter.Items.AddRange(["Tous les changements", "Ajouts", "Modifications", "Retraits"]); changeFilter.SelectedIndex = 0;
        filters.Controls.AddRange([pathFilter, decisionFilter, changeFilter]);
        AddButton(filters, "Effacer les filtres", () => { pathFilter.Clear(); decisionFilter.SelectedIndex = changeFilter.SelectedIndex = 0; return Task.CompletedTask; }); tools.Controls.Add(filters);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        AddButton(actions, "Sélectionner les résultats", () => { rulesGrid.SelectAll(); UpdateDecisionCount(); return Task.CompletedTask; });
        AddButton(actions, "Inclure la sélection", () => DecideSelection("shared"));
        AddButton(actions, "Exclure la sélection", () => DecideSelection("exclude"));
        AddButton(actions, "Remettre à examiner", () => DecideSelection("review")); tools.Controls.Add(actions); tools.Controls.Add(decisionCount);
        var advanced = new FlowLayoutPanel { AutoSize = true, Visible = false };
        AddButton(advanced, "Importer des décisions…", ImportDecisions);
        AddButton(advanced, "Exporter les décisions…", ExportDecisions);
        var link = new LinkLabel { Text = "Options avancées : importer ou exporter les décisions…", AutoSize = true };
        link.LinkClicked += (_, _) => advanced.Visible = !advanced.Visible; tools.Controls.Add(link); tools.Controls.Add(advanced); body.Controls.Add(tools, 0, 1);
        rulesGrid.MultiSelect = true; rulesGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        rulesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Path", HeaderText = "Fichier", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 45 });
        rulesGrid.Columns.Add(new DataGridViewComboBoxColumn { DataPropertyName = "Decision", HeaderText = "Décision", DataSource = new[] { new UsageChoice("review", "À examiner"), new("shared", "Inclure"), new("exclude", "Exclure") }, DisplayMember = "Label", ValueMember = "Value", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 20 });
        rulesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Reason", HeaderText = "Motif (facultatif)", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 25 });
        rulesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Change", HeaderText = "Changement", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells });
        rulesGrid.DataSource = visibleRules; body.Controls.Add(rulesGrid, 0, 2);
        pathFilter.TextChanged += (_, _) => RefreshRuleFilter(); decisionFilter.SelectedIndexChanged += (_, _) => RefreshRuleFilter(); changeFilter.SelectedIndexChanged += (_, _) => RefreshRuleFilter();
        rulesGrid.SelectionChanged += (_, _) => UpdateDecisionCount();
        rulesGrid.CellBeginEdit += (_, e) => { if (rulesGrid.Rows[e.RowIndex].DataBoundItem is RuleRow row && row.Protected) e.Cancel = true; };
        rulesGrid.CellValueChanged += (_, _) => UpdateDecisionCount();
        return panel;
    }
    private void RefreshRuleFilter()
    {
        if (rulesGrid.Columns.Count == 0) return;
        rulesGrid.EndEdit(); visibleRules.RaiseListChangedEvents = false; visibleRules.Clear();
        foreach (var row in ruleRows.Where(r => r.Path.Contains(pathFilter.Text.Trim(), StringComparison.OrdinalIgnoreCase) &&
            (decisionFilter.SelectedIndex <= 0 || decisionFilter.SelectedIndex == 1 && r.Usage == "review" || decisionFilter.SelectedIndex == 2 && r.Usage == "shared" || decisionFilter.SelectedIndex == 3 && r.Decision == "exclude" || decisionFilter.SelectedIndex == 4 && r.Protected) &&
            (changeFilter.SelectedIndex <= 0 || changeFilter.SelectedIndex == 1 && r.Change == "Ajout" || changeFilter.SelectedIndex == 2 && r.Change == "Modification" || changeFilter.SelectedIndex == 3 && r.Change == "Retrait"))) visibleRules.Add(row);
        visibleRules.RaiseListChangedEvents = true; visibleRules.ResetBindings();
        foreach (DataGridViewRow gridRow in rulesGrid.Rows)
            if (gridRow.DataBoundItem is RuleRow row) { gridRow.ReadOnly = row.Protected; if (row.Protected) gridRow.DefaultCellStyle.ForeColor = SystemColors.GrayText; }
        rulesGrid.ClearSelection(); UpdateDecisionCount();
    }
    private void UpdateDecisionCount()
    {
        var selection = rulesGrid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.DataBoundItem).OfType<RuleRow>().ToList();
        decisionCount.Text = $"{visibleRules.Count}/{ruleRows.Count} affichés · {selection.Count} sélectionnés ({selection.Count(r => !r.Protected)} modifiables) · {ruleRows.Count(r => r.Usage == "review")} à examiner au total";
    }
    private Task DecideSelection(string usage)
    {
        rulesGrid.EndEdit();
        var rows = rulesGrid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.DataBoundItem).OfType<RuleRow>().Where(r => !r.Protected).ToList();
        if (rows.Count == 0) { status.Text = "Sélectionnez des lignes modifiables dans les résultats affichés."; return Task.CompletedTask; }
        ChangeDecisions(() => ApplyDecision(rows, usage));
        status.Text = $"{rows.Count} fichiers : {(usage == "shared" ? "inclus" : usage == "exclude" ? "exclus" : "à examiner")}. Le paquet complet reste à vérifier et à approuver.";
        return Task.CompletedTask;
    }
    private static void ApplyDecision(IEnumerable<RuleRow> rows, string usage)
    {
        foreach (var row in rows.Where(r => !r.Protected)) row.Decision = usage;
    }
    private void ChangeDecisions(Action change)
    {
        var before = loading; loading = true; ruleRows.RaiseListChangedEvents = visibleRules.RaiseListChangedEvents = false;
        try { change(); }
        finally { ruleRows.RaiseListChangedEvents = visibleRules.RaiseListChangedEvents = true; loading = before; RefreshRuleFilter(); }
        Edited(1);
    }
    private List<ContentRule> RememberedDecisions()
    {
        var saved = File.Exists(DecisionMemoryPath) ? Json.Read<List<ContentRule>>(DecisionMemoryPath) : [];
        return saved.Concat(Rules()).GroupBy(r => r.Path, StringComparer.Ordinal).Select(g => g.Last()).ToList();
    }
    private void SaveDecisionMemory()
    {
        var rules = RememberedDecisions().Where(r => r.Bound).ToList();
        SafePaths.RejectLinks(DecisionMemoryPath); Directory.CreateDirectory(store.Directory);
        var temporary = DecisionMemoryPath + ".pending"; SafePaths.RejectLinks(temporary);
        File.WriteAllBytes(temporary, Json.Bytes(rules)); File.Move(temporary, DecisionMemoryPath, true);
    }
    private void ReconcileRules(Snapshot original, Snapshot candidate) => SetRules(ContentDecisions.Reconcile(original, candidate, RememberedDecisions()));
    private Task ImportDecisions()
    {
        var path = SelectFile("Décisions de contenu"); if (path == null) return Task.CompletedTask;
        var imported = Json.Read<List<ContentRule>>(path); SafePaths.Unique(imported.Select(r => r.Path));
        if (imported.Any(r => r.Usage is not ("shared" or "solo" or "multiplayer" or "preserve" or "exclude" or "review"))) throw new PublisherException("Décision importée inconnue.");
        var map = imported.ToDictionary(r => r.Path, StringComparer.Ordinal); var count = 0;
        ChangeDecisions(() => { foreach (var row in ruleRows.Where(r => !r.Protected))
            if (map.TryGetValue(row.Path, out var r) && row.Bound && ContentDecisions.Matches(r, row.BaselineSha256, row.CandidateSha256))
            { row.Usage = r.Usage is "solo" or "multiplayer" ? "shared" : r.Usage; row.Reason = r.Reason; count++; } });
        status.Text = $"{count} décisions importées avec empreintes identiques. Les autres fichiers conservent leur état ; les anciens classements sans empreintes ne sont pas approuvés automatiquement.";
        return Task.CompletedTask;
    }
    private Task ExportDecisions()
    {
        rulesGrid.EndEdit(); using var dialog = new SaveFileDialog { Title = "Exporter les décisions", Filter = "Décisions JSON|*.json", FileName = "decisions-contenu.json" };
        if (dialog.ShowDialog(this) == DialogResult.OK) { SafePaths.RejectLinks(dialog.FileName); File.WriteAllBytes(dialog.FileName, Json.Bytes(Rules())); status.Text = "Décisions exportées avec les empreintes des contenus ; aucun fichier du jeu n'est exporté."; }
        return Task.CompletedTask;
    }
}

public sealed class RuleRow(ContentRule rule) : INotifyPropertyChanged
{
    public string Path { get; } = rule.Path;
    public string? BaselineSha256 { get; } = rule.BaselineSha256;
    public string? CandidateSha256 { get; } = rule.CandidateSha256;
    public bool Bound { get; } = rule.Bound;
    public bool Protected => SafePaths.Excluded(Path) != null;
    public string Change => !Bound ? "À vérifier" : BaselineSha256 == null ? "Ajout" : CandidateSha256 == null ? "Retrait" : "Modification";
    private string usageValue = SafePaths.Excluded(rule.Path) != null ? "exclude" : rule.Usage is "solo" or "multiplayer" ? "shared" : rule.Usage;
    private string reasonValue = rule.Reason;
    public string Usage { get => usageValue; set { if (Protected || usageValue == value) return; usageValue = value; PropertyChanged?.Invoke(this, new(nameof(Usage))); PropertyChanged?.Invoke(this, new(nameof(Decision))); } }
    public string Decision { get => Usage == "preserve" ? "exclude" : Usage; set => Usage = value == "exclude" && Usage == "preserve" ? "preserve" : value; }
    public string Reason { get => reasonValue; set { if (Protected || reasonValue == value) return; reasonValue = value; PropertyChanged?.Invoke(this, new(nameof(Reason))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
}
