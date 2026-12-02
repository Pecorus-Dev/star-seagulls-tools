using System.ComponentModel;

namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly TextBox pathFilter = new() { Width = 260, PlaceholderText = "Nom ou chemin…", AccessibleName = "Filtrer par chemin" };
    private readonly ComboBox decisionFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 215, AccessibleName = "Filtrer par décision" };
    private readonly ComboBox changeFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 215, AccessibleName = "Filtrer par changement" };
    private readonly Label decisionCount = new() { AutoSize = true, Padding = new(0, 6, 0, 0) };
    private readonly Label contentSourceWarning = new() { AutoSize = true, ForeColor = Color.DarkOrange, MaximumSize = new(1150, 0), Visible = false };
    private readonly CheckBox checkAllContent = new() { ThreeState = true, AutoCheck = false, CheckAlign = ContentAlignment.MiddleCenter, AccessibleName = "Cocher ou décocher tous les fichiers modifiables affichés", TabStop = true, BackColor = SystemColors.Control };
    private readonly List<Button> decisionActions = [];
    private FlowLayoutPanel? contentActionBar;
    private Button? checkDisplayedContent;
    private Button? recoverContentSources;
    private DataGridViewColumn? changeColumn;
    private bool filteringRules;
    private bool ContentSourcesReady => draft.Sources != null && draft.AvailableThrough >= 1;
    private readonly BindingList<RuleRow> visibleRules = [];
    private string DecisionMemoryPath => Path.Combine(store.Directory, "content-decisions.json");

    private Panel ContentPage()
    {
        var panel = new Panel(); var body = PageLayout(); panel.Controls.Add(body);
        body.Controls.Add(Hint("Cochez les fichiers, puis choisissez Inclure ou Exclure. Cocher ne change pas la décision. Tous les fichiers à examiner doivent être traités avant la suite."), 0, 0);
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var filters = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Top };
        decisionFilter.Items.AddRange(["Toutes les décisions", "À examiner", "Inclus", "Exclus", "Exclusions protégées"]); decisionFilter.SelectedIndex = 0;
        changeFilter.Items.AddRange(["Tous les changements", "Ajouts", "Modifications", "Retraits"]); changeFilter.SelectedIndex = 0;
        filters.Controls.AddRange([pathFilter, decisionFilter]);
        AddButton(filters, "Effacer les filtres", () => { pathFilter.Clear(); decisionFilter.SelectedIndex = changeFilter.SelectedIndex = 0; return Task.CompletedTask; }); tools.Controls.Add(filters);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        contentActionBar = actions;
        checkDisplayedContent = AddButton(actions, "Cocher les résultats", () => { SetVisibleChecked(true); return Task.CompletedTask; });
        decisionActions.Add(AddButton(actions, "Inclure", () => DecideSelection("shared")));
        decisionActions.Add(AddButton(actions, "Exclure", () => DecideSelection("exclude")));
        decisionActions.Add(AddButton(actions, "Remettre à examiner", () => DecideSelection("review")));
        decisionActions.Add(AddButton(actions, "Tout décocher", () => { SetVisibleChecked(false); return Task.CompletedTask; }));
        var recovery = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        recovery.Controls.Add(contentSourceWarning);
        recoverContentSources = AddButton(recovery, "Revérifier les sources…", () => { ReturnToSourceValidation(); SaveDraft(); Render(); return Task.CompletedTask; }); recoverContentSources.Visible = false;
        var advanced = new FlowLayoutPanel { AutoSize = true, Visible = false };
        advanced.Controls.Add(new Label { Text = "Type de changement :", AutoSize = true, Padding = new(0, 6, 0, 0) }); advanced.Controls.Add(changeFilter);
        AddButton(advanced, "Importer des décisions…", ImportDecisions);
        AddButton(advanced, "Exporter les décisions…", ExportDecisions);
        var link = new LinkLabel { Text = "Détails avancés : changements et import/export…", AutoSize = true };
        link.LinkClicked += (_, _) => { advanced.Visible = !advanced.Visible; changeColumn!.Visible = advanced.Visible; if (!advanced.Visible) changeFilter.SelectedIndex = 0; }; tools.Controls.Add(link); tools.Controls.Add(advanced); body.Controls.Add(tools, 0, 1);
        // Secondary settings precede the summary; file actions stay immediately above their table.
        tools.Controls.Add(recovery); tools.Controls.Add(decisionCount); tools.Controls.Add(actions);
        rulesGrid.MultiSelect = false; rulesGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; rulesGrid.EditMode = DataGridViewEditMode.EditOnEnter;
        rulesGrid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName = "Checked", HeaderText = "", Width = 48, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, SortMode = DataGridViewColumnSortMode.NotSortable, ToolTipText = "Cocher pour sélectionner ; la décision reste inchangée" });
        rulesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Path", HeaderText = "Fichier", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 45 });
        rulesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "DecisionLabel", HeaderText = "Décision", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 20 });
        rulesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Reason", HeaderText = "Motif (facultatif)", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 25 });
        changeColumn = new DataGridViewTextBoxColumn { DataPropertyName = "Change", HeaderText = "Changement", ReadOnly = true, Visible = false, AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells }; rulesGrid.Columns.Add(changeColumn);
        rulesGrid.DataSource = visibleRules; body.Controls.Add(rulesGrid, 0, 2);
        rulesGrid.Controls.Add(checkAllContent); checkAllContent.Click += (_, _) => ToggleVisibleChecked();
        rulesGrid.ColumnHeaderMouseClick += (_, e) => { if (e.ColumnIndex == 0) ToggleVisibleChecked(); };
        rulesGrid.Layout += (_, _) => PositionContentHeader(); rulesGrid.ColumnWidthChanged += (_, _) => PositionContentHeader(); rulesGrid.Scroll += (_, _) => PositionContentHeader();
        pathFilter.TextChanged += (_, _) => RefreshRuleFilter(); decisionFilter.SelectedIndexChanged += (_, _) => RefreshRuleFilter(); changeFilter.SelectedIndexChanged += (_, _) => RefreshRuleFilter();
        rulesGrid.CellBeginEdit += (_, e) => { if (!ContentSourcesReady || rulesGrid.Rows[e.RowIndex].DataBoundItem is RuleRow row && !row.CanCheck) e.Cancel = true; };
        rulesGrid.CellValueChanged += (_, _) => UpdateDecisionCount();
        rulesGrid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || rulesGrid.Rows[e.RowIndex].DataBoundItem is not RuleRow row) return;
            if (rulesGrid.Columns[e.ColumnIndex].DataPropertyName == "DecisionLabel" && !row.Protected)
                e.CellStyle!.ForeColor = row.Usage == "review" ? Color.DarkOrange : row.Usage == "shared" ? Color.DarkGreen : SystemColors.ControlText;
        };
        rulesGrid.CellPainting += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == 0 && rulesGrid.Rows[e.RowIndex].DataBoundItem is RuleRow row && row.Protected)
            { e.Paint(e.ClipBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.Border); e.Handled = true; }
        };
        return panel;
    }
    private void RefreshRuleFilter()
    {
        if (rulesGrid.Columns.Count == 0) return;
        filteringRules = true;
        try
        {
        rulesGrid.EndEdit(); visibleRules.RaiseListChangedEvents = false; visibleRules.Clear();
        var matches = ruleRows.Where(r => r.Path.Contains(pathFilter.Text.Trim(), StringComparison.OrdinalIgnoreCase) &&
            (decisionFilter.SelectedIndex <= 0 || decisionFilter.SelectedIndex == 1 && r.Usage == "review" || decisionFilter.SelectedIndex == 2 && r.Usage == "shared" || decisionFilter.SelectedIndex == 3 && r.Decision == "exclude" || decisionFilter.SelectedIndex == 4 && r.Protected) &&
            (changeFilter.SelectedIndex <= 0 || changeFilter.SelectedIndex == 1 && r.Change == "Ajout" || changeFilter.SelectedIndex == 2 && r.Change == "Modification" || changeFilter.SelectedIndex == 3 && r.Change == "Retrait")).ToList();
        // A hidden row must never remain selected for a later bulk action.
        foreach (var row in ruleRows.Except(matches).Where(r => r.Checked)) row.Checked = false;
        foreach (var row in matches) visibleRules.Add(row);
        visibleRules.RaiseListChangedEvents = true; visibleRules.ResetBindings();
        foreach (DataGridViewRow gridRow in rulesGrid.Rows)
            if (gridRow.DataBoundItem is RuleRow row) { gridRow.ReadOnly = !row.CanCheck; if (row.Protected) gridRow.DefaultCellStyle.ForeColor = SystemColors.GrayText; }
        rulesGrid.ClearSelection();
        }
        finally { filteringRules = false; }
        UpdateDecisionCount();
    }
    private void UpdateDecisionCount()
    {
        if (filteringRules) return;
        var candidates = visibleRules.Where(r => r.CanCheck && ContentSourcesReady).ToList(); var count = candidates.Count(r => r.Checked);
        decisionCount.Text = $"{count} fichiers cochés · {visibleRules.Count}/{ruleRows.Count} affichés · {ruleRows.Count(r => r.Usage == "review")} à examiner au total";
        checkAllContent.Enabled = candidates.Count > 0;
        if (checkDisplayedContent != null) checkDisplayedContent.Enabled = candidates.Count > 0;
        checkAllContent.CheckState = count == 0 ? CheckState.Unchecked : count == candidates.Count ? CheckState.Checked : CheckState.Indeterminate;
        foreach (var button in decisionActions) button.Enabled = count > 0;
        contentSourceWarning.Visible = ruleRows.Count > 0 && (!ContentSourcesReady || ruleRows.Any(r => !r.Bound));
        if (recoverContentSources != null) recoverContentSources.Visible = contentSourceWarning.Visible;
        contentSourceWarning.Text = "Ces contenus n'ont pas encore été vérifiés. Revenez à la sélection des sources et cliquez sur Suivant pour établir leurs empreintes avant de décider.";
        foreach (DataGridViewRow gridRow in rulesGrid.Rows)
            if (gridRow.DataBoundItem is RuleRow row) gridRow.ReadOnly = !row.CanCheck || !ContentSourcesReady;
    }
    private void ReturnToSourceValidation()
    {
        draft.Go(0); sourceStage = NeedsRepository && !RepositoryChoicesAvailable ? 1 : 2;
        originsAccepted = true; viewingSavedPackage = false; localApproval.Checked = false;
        draft.Changed(0); preparedPair = null; qualificationStamp = null;
    }
    private void PositionContentHeader()
    {
        if (rulesGrid.Columns.Count == 0) return;
        var rect = rulesGrid.GetCellDisplayRectangle(0, -1, true); var side = Math.Min(24 * DeviceDpi / 96, Math.Min(rect.Width, rect.Height));
        checkAllContent.Bounds = new(rect.X + (rect.Width - side) / 2, rect.Y + (rect.Height - side) / 2, Math.Max(0, side), Math.Max(0, side)); checkAllContent.BringToFront();
    }
    private void ToggleVisibleChecked() => SetVisibleChecked(checkAllContent.CheckState != CheckState.Checked);
    private void SetVisibleChecked(bool value)
    {
        if (!ContentSourcesReady) return;
        ruleRows.RaiseListChangedEvents = visibleRules.RaiseListChangedEvents = false;
        try { foreach (var row in visibleRules.Where(r => r.CanCheck)) row.Checked = value; }
        finally { ruleRows.RaiseListChangedEvents = visibleRules.RaiseListChangedEvents = true; visibleRules.ResetBindings(); UpdateDecisionCount(); }
    }
    private Task DecideSelection(string usage)
    {
        rulesGrid.EndEdit();
        var rows = visibleRules.Where(r => r.Checked && r.CanCheck && ContentSourcesReady).ToList();
        if (rows.Count == 0) { status.Text = "Sélectionnez des lignes modifiables dans les résultats affichés."; return Task.CompletedTask; }
        ChangeDecisions(() => { ApplyDecision(rows, usage); foreach (var row in rows) row.Checked = false; });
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
    public bool CanCheck => !Protected && Bound;
    public string Change => !Bound ? "—" : BaselineSha256 == null ? "Ajout" : CandidateSha256 == null ? "Retrait" : "Modification";
    private bool checkedValue;
    public bool Checked { get => checkedValue; set { if (!CanCheck || checkedValue == value) return; checkedValue = value; PropertyChanged?.Invoke(this, new(nameof(Checked))); } }
    public string DecisionLabel => Protected ? "Exclu — protégé" : Usage == "review" ? "À examiner" : Usage == "shared" ? "Inclus" : Usage == "preserve" ? "Exclu — personnel" : "Exclu";
    private string usageValue = SafePaths.Excluded(rule.Path) != null ? "exclude" : rule.Usage is "solo" or "multiplayer" ? "shared" : rule.Usage;
    private string reasonValue = rule.Reason;
    public string Usage { get => usageValue; set { if (Protected || usageValue == value) return; usageValue = value; PropertyChanged?.Invoke(this, new(nameof(Usage))); PropertyChanged?.Invoke(this, new(nameof(Decision))); PropertyChanged?.Invoke(this, new(nameof(DecisionLabel))); } }
    public string Decision { get => Usage == "preserve" ? "exclude" : Usage; set => Usage = value == "exclude" && Usage == "preserve" ? "preserve" : value; }
    public string Reason { get => reasonValue; set { if (Protected || reasonValue == value) return; reasonValue = value; PropertyChanged?.Invoke(this, new(nameof(Reason))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
}
