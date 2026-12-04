using System.ComponentModel;

namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly TextBox pathFilter = new() { Width = 260, PlaceholderText = "Nom ou chemin…", AccessibleName = "Filtrer par chemin" };
    private readonly ComboBox decisionFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 215, AccessibleName = "Filtrer par décision" };
    private readonly Label decisionCount = new() { AutoSize = true, Padding = new(0, 6, 0, 0) };
    private readonly Label contentSourceWarning = new() { AutoSize = true, ForeColor = Color.DarkOrange, MaximumSize = new(1150, 0), Visible = false };
    private readonly CheckBox checkAllContent = new ScaledSquareCheckBox { ThreeState = true, AutoCheck = false, CheckAlign = ContentAlignment.MiddleCenter, AccessibleName = "Cocher ou décocher tous les fichiers modifiables affichés", TabStop = true, BackColor = SystemColors.Control };
    private readonly List<Button> decisionActions = [];
    private readonly FlowLayoutPanel contentEmptyState = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new(8), Visible = false };
    private readonly Label contentEmptyMessage = new() { AutoSize = true, Padding = new(0, 3, 8, 0) };
    private readonly Button clearEmptyFilters = new() { AutoSize = true, Text = "Effacer les filtres" };
    private FlowLayoutPanel? contentActionBar;
    private Button? recoverContentSources;
    private bool filteringRules;
    private bool ContentSourcesReady => draft.Sources != null && draft.AvailableThrough >= 1;
    private readonly BindingList<RuleRow> visibleRules = [];
    private string DecisionMemoryPath => Path.Combine(store.Directory, "content-decisions.json");

    private Panel ContentPage()
    {
        var panel = new Panel(); var body = PageLayout(); panel.Controls.Add(body);
        SetStepHelp(3, "Cochez les fichiers, puis choisissez Inclure ou Exclure. Cocher ne change pas la décision. Tous les fichiers à examiner doivent être traités avant la suite.");
        var tools = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        var filters = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Dock = DockStyle.Top };
        decisionFilter.Items.AddRange(["Toutes les décisions", "À examiner", "Inclus", "Exclus", "Exclusions protégées", "À examiner et inclus"]); decisionFilter.SelectedIndex = 5;
        filters.Controls.AddRange([pathFilter, decisionFilter]);
        AddButton(filters, "Effacer les filtres", () => { pathFilter.Clear(); decisionFilter.SelectedIndex = 0; return Task.CompletedTask; }); tools.Controls.Add(filters);
        var actions = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        contentActionBar = actions;
        decisionActions.Add(AddButton(actions, "Inclure", () => DecideSelection("shared")));
        decisionActions.Add(AddButton(actions, "Exclure", () => DecideSelection("exclude")));
        decisionActions.Add(AddButton(actions, "Remettre à examiner", () => DecideSelection("review")));

        var recovery = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        recovery.Controls.Add(contentSourceWarning);
        recoverContentSources = AddButton(recovery, "Revérifier les sources…", () => { ReturnToSourceValidation(); SaveDraft(); Render(); return Task.CompletedTask; }); recoverContentSources.Visible = false;
        body.Controls.Add(tools, 0, 1);
        // Secondary settings precede the summary; file actions stay immediately above their table.
        tools.Controls.Add(recovery); tools.Controls.Add(decisionCount); tools.Controls.Add(actions);
        rulesGrid.MultiSelect = false; rulesGrid.AllowUserToResizeRows = false; rulesGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect; rulesGrid.EditMode = DataGridViewEditMode.EditOnEnter;
        rulesGrid.Columns.Add(new DataGridViewCheckBoxColumn { DataPropertyName = "Checked", ReadOnly = true, HeaderText = "", Width = 32, Resizable = DataGridViewTriState.False, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, SortMode = DataGridViewColumnSortMode.NotSortable, ToolTipText = "Cocher pour sélectionner ; la décision reste inchangée" });
        rulesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Path", HeaderText = "Fichier", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 70 });
        rulesGrid.Columns.Add(new DataGridViewComboBoxColumn { DataPropertyName = "Decision", HeaderText = "Décision", AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells,
            DataSource = new[] { new { Value = "review", Label = "À examiner" }, new { Value = "shared", Label = "Inclus" }, new { Value = "exclude", Label = "Exclu" } },
            ValueMember = "Value", DisplayMember = "Label", DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton });
        rulesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Reason", HeaderText = "Motif (facultatif)", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 30 });
        rulesGrid.DataSource = visibleRules;
        var gridHost = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        gridHost.ColumnStyles.Add(new(SizeType.Percent, 100)); gridHost.RowStyles.Add(new(SizeType.AutoSize)); gridHost.RowStyles.Add(new(SizeType.Percent, 100));
        contentEmptyState.Controls.AddRange([contentEmptyMessage, clearEmptyFilters]);
        clearEmptyFilters.Click += (_, _) => { pathFilter.Clear(); decisionFilter.SelectedIndex = 0; };
        gridHost.Controls.Add(contentEmptyState, 0, 0); gridHost.Controls.Add(rulesGrid, 0, 1); body.Controls.Add(gridHost, 0, 2);
        rulesGrid.Controls.Add(checkAllContent); checkAllContent.Click += (_, _) => ToggleVisibleChecked();
        rulesGrid.ColumnHeaderMouseClick += (_, e) => { if (e.ColumnIndex == 0) ToggleVisibleChecked(); };
        rulesGrid.Layout += (_, _) => PositionContentHeader(); rulesGrid.ColumnWidthChanged += (_, _) => PositionContentHeader(); rulesGrid.Scroll += (_, _) => PositionContentHeader();
        pathFilter.TextChanged += (_, _) => RefreshRuleFilter(); decisionFilter.SelectedIndexChanged += (_, _) => RefreshRuleFilter();
        rulesGrid.CellBeginEdit += (_, e) => { if (!ContentSourcesReady || rulesGrid.Rows[e.RowIndex].DataBoundItem is RuleRow row && !row.CanCheck) e.Cancel = true; };
        rulesGrid.CellMouseDown += (_, e) => { if (e.Button == MouseButtons.Left && e.ColumnIndex == 0 && e.RowIndex >= 0) ToggleContentRow(e.RowIndex); };
        rulesGrid.KeyDown += (_, e) => { if (e.KeyCode == Keys.Space && rulesGrid.CurrentCell?.ColumnIndex == 0) { ToggleContentRow(rulesGrid.CurrentCell.RowIndex); e.Handled = true; e.SuppressKeyPress = true; } };
        rulesGrid.CellValueChanged += (_, _) => UpdateDecisionCount();
        rulesGrid.DataBindingComplete += (_, _) => StyleContentRows();
        rulesGrid.EditingControlShowing += (_, e) =>
        {
            if (e.Control is not DataGridViewComboBoxEditingControl editor) return;
            editor.DrawMode = DrawMode.OwnerDrawFixed;
            editor.DrawItem -= DrawDecisionOption;
            editor.DrawItem += DrawDecisionOption;
        };
        rulesGrid.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == 2 && ContentSourcesReady && rulesGrid.Rows[e.RowIndex].DataBoundItem is RuleRow { CanCheck: true })
            {
                rulesGrid.BeginEdit(true);
                if (rulesGrid.EditingControl is DataGridViewComboBoxEditingControl editor) editor.DroppedDown = true;
            }
        };
        rulesGrid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || rulesGrid.Rows[e.RowIndex].DataBoundItem is not RuleRow row) return;
            if (row.Protected)
            {
                e.CellStyle!.ForeColor = e.CellStyle.SelectionForeColor = SystemColors.GrayText;
                e.CellStyle.SelectionBackColor = SystemColors.Control;
                if (e.ColumnIndex == 2) { e.Value = row.DecisionLabel; e.FormattingApplied = true; }
            }
            else if (e.ColumnIndex == 2)
            {
                e.CellStyle!.ForeColor = DecisionColor(row.Decision);
                e.CellStyle.SelectionForeColor = e.CellStyle.ForeColor;
                e.CellStyle.SelectionBackColor = SystemColors.ControlLight;
            }
        };
        rulesGrid.CellPainting += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == 0 && rulesGrid.Rows[e.RowIndex].DataBoundItem is RuleRow row)
            {
                e.Paint(e.ClipBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.Border);
                if (!row.Protected) SelectionGlyph.Draw(e.Graphics!, SelectionGlyph.Bounds(e.CellBounds, SelectionGlyph.Side(rulesGrid)), row.Checked ? CheckState.Checked : CheckState.Unchecked, row.CanCheck && ContentSourcesReady);
                e.Handled = true;
            }
        };
        rulesGrid.FontChanged += (_, _) => SizeSelectionControls(); Shown += (_, _) => SizeSelectionControls();
        return panel;
    }
    private static Color DecisionColor(string decision) => decision switch
    {
        "review" => Color.DarkOrange,
        "shared" => Color.DarkGreen,
        "exclude" => Color.Firebrick,
        _ => SystemColors.ControlText
    };
    private static void DrawDecisionOption(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox editor || e.Index < 0 || e.Index >= editor.Items.Count) return;
        var label = editor.GetItemText(editor.Items[e.Index]);
        var color = DecisionColor(label switch { "À examiner" => "review", "Inclus" => "shared", "Exclu" => "exclude", _ => "" });
        // A neutral highlight keeps each semantic color readable, including the selected option.
        using var background = new SolidBrush((e.State & DrawItemState.Selected) != 0 ? SystemColors.ControlLight : SystemColors.Window);
        e.Graphics.FillRectangle(background, e.Bounds);
        TextRenderer.DrawText(e.Graphics, label, e.Font, e.Bounds, SystemInformation.HighContrast ? SystemColors.WindowText : color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        e.DrawFocusRectangle();
    }
    private void StyleContentRows()
    {
        foreach (DataGridViewRow gridRow in rulesGrid.Rows)
            if (gridRow.DataBoundItem is RuleRow row)
            {
                gridRow.ReadOnly = !row.CanCheck || !ContentSourcesReady;
                if (row.Protected && gridRow.Cells[2] is not DataGridViewTextBoxCell)
                    gridRow.Cells[2] = new DataGridViewTextBoxCell();
                if (row.Protected) gridRow.DefaultCellStyle.ForeColor = SystemColors.GrayText;
            }
    }
    private void ToggleContentRow(int rowIndex)
    {
        if (ContentSourcesReady && rulesGrid.Rows[rowIndex].DataBoundItem is RuleRow row && row.CanCheck) { row.Checked = !row.Checked; rulesGrid.InvalidateCell(0, rowIndex); }
    }
    private void RefreshRuleFilter()
    {
        if (rulesGrid.Columns.Count == 0) return;
        filteringRules = true;
        try
        {
        rulesGrid.EndEdit(); visibleRules.RaiseListChangedEvents = false; visibleRules.Clear();
        var matches = ruleRows.Where(r => r.Path.Contains(pathFilter.Text.Trim(), StringComparison.OrdinalIgnoreCase) &&
            (decisionFilter.SelectedIndex <= 0 || decisionFilter.SelectedIndex == 1 && r.Usage == "review" || decisionFilter.SelectedIndex == 2 && r.Usage == "shared" || decisionFilter.SelectedIndex == 3 && r.Decision == "exclude" || decisionFilter.SelectedIndex == 4 && r.Protected || decisionFilter.SelectedIndex == 5 && r.Usage is "review" or "shared")).ToList();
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
        decisionCount.Text = ContentCountText(count, visibleRules.Count, ruleRows.Count, ruleRows.Count(r => r.Usage == "review"), ruleRows.Count(r => r.Protected));
        contentEmptyState.Visible = visibleRules.Count == 0;
        contentEmptyMessage.Text = ruleRows.Count > 0 ? "Aucun fichier ne correspond aux filtres." : ContentSourcesReady ? "Aucune différence à examiner." : "Aucun contenu chargé. Vérifiez les sources pour continuer.";
        clearEmptyFilters.Visible = ruleRows.Count > 0;
        checkAllContent.Enabled = candidates.Count > 0;
        checkAllContent.CheckState = count == 0 ? CheckState.Unchecked : count == candidates.Count ? CheckState.Checked : CheckState.Indeterminate;
        foreach (var button in decisionActions) button.Enabled = count > 0;
        contentSourceWarning.Visible = ruleRows.Count > 0 && (!ContentSourcesReady || ruleRows.Any(r => !r.Bound));
        if (recoverContentSources != null) recoverContentSources.Visible = contentSourceWarning.Visible;
        contentSourceWarning.Text = "Ces contenus n'ont pas encore été vérifiés. Revenez à la sélection des sources et cliquez sur Suivant pour établir leurs empreintes avant de décider.";
        foreach (DataGridViewRow gridRow in rulesGrid.Rows)
            if (gridRow.DataBoundItem is RuleRow row) gridRow.ReadOnly = !row.CanCheck || !ContentSourcesReady;
    }
    private static string ContentCountText(int count, int visible, int total, int review, int protectedCount) =>
        $"{count} fichier{(count > 1 ? "s cochés" : " coché")} · {visible}/{total} affiché{(visible > 1 ? "s" : "")} · {review} à examiner · {protectedCount} exclusion{(protectedCount > 1 ? "s protégées" : " protégée")}";
    private void ReturnToSourceValidation()
    {
        draft.Go(0); sourceStage = 2;
        originsAccepted = true; viewingSavedPackage = false; localApproval.Checked = false;
        draft.Changed(0); preparedPair = null; qualificationStamp = null;
    }
    private void PositionContentHeader()
    {
        if (rulesGrid.Columns.Count == 0) return;
        var rect = rulesGrid.GetCellDisplayRectangle(0, -1, true); var side = Math.Min(SelectionGlyph.Side(rulesGrid) + 4, Math.Min(rect.Width, rect.Height));
        checkAllContent.Bounds = new(rect.X + (rect.Width - side) / 2, rect.Y + (rect.Height - side) / 2, Math.Max(0, side), Math.Max(0, side)); checkAllContent.BringToFront();
    }
    private void SizeSelectionControls()
    {
        var minimum = SelectionGlyph.Side(rulesGrid) + 8;
        rulesGrid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        rulesGrid.ColumnHeadersHeight = Math.Max(minimum, rulesGrid.Font.Height + 8);
        rulesGrid.Columns[0].Width = rulesGrid.ColumnHeadersHeight; rulesGrid.RowTemplate.MinimumHeight = rulesGrid.ColumnHeadersHeight;
        foreach (DataGridViewRow row in rulesGrid.Rows) row.MinimumHeight = rulesGrid.ColumnHeadersHeight;
        PositionContentHeader();
    }
    private void ToggleVisibleChecked() => SetVisibleChecked(checkAllContent.CheckState != CheckState.Checked);
    private void SetVisibleChecked(bool value)
    {
        if (!ContentSourcesReady) return;
        var top = rulesGrid.FirstDisplayedScrollingRowIndex; var horizontal = rulesGrid.HorizontalScrollingOffset;
        var currentRow = rulesGrid.CurrentCell?.RowIndex ?? -1; var currentColumn = rulesGrid.CurrentCell?.ColumnIndex ?? -1;
        ruleRows.RaiseListChangedEvents = visibleRules.RaiseListChangedEvents = false;
        try { foreach (var row in visibleRules.Where(r => r.CanCheck)) row.Checked = value; }
        finally
        {
            ruleRows.RaiseListChangedEvents = visibleRules.RaiseListChangedEvents = true; visibleRules.ResetBindings();
            if (currentRow >= 0 && currentRow < rulesGrid.Rows.Count) rulesGrid.CurrentCell = rulesGrid.Rows[currentRow].Cells[currentColumn];
            if (top >= 0 && top < rulesGrid.Rows.Count) rulesGrid.FirstDisplayedScrollingRowIndex = top;
            rulesGrid.HorizontalScrollingOffset = horizontal; UpdateDecisionCount();
        }
    }
    private Task DecideSelection(string usage)
    {
        rulesGrid.EndEdit();
        var rows = visibleRules.Where(r => r.Checked && r.CanCheck && ContentSourcesReady).ToList();
        if (rows.Count == 0) { status.Text = "Sélectionnez des lignes modifiables dans les résultats affichés."; return Task.CompletedTask; }
        ChangeDecisions(() => { ApplyDecision(rows, usage); foreach (var row in rows) row.Checked = false; });
        status.Text = DecisionNotice(rows.Count, usage);
        return Task.CompletedTask;
    }
    private static string DecisionNotice(int count, string usage) => $"{count} fichier{(count > 1 ? "s" : "")} : {(usage == "shared" ? "inclus" : usage == "exclude" ? count > 1 ? "exclus" : "exclu" : "à examiner")}. Le paquet complet reste à vérifier et à approuver.";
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
    private void ReconcileRules(Snapshot original, Snapshot candidate)
    {
        baselineForPlanning = new(BaselineFromRepository ? "forgejo" : "local", original.Commit, original.InventorySha256); planningReady = false;
        var current = Rules().ToDictionary(r => r.Path, StringComparer.Ordinal);
        var reconciled = ContentDecisions.Reconcile(original, candidate, RememberedDecisions());
        SetRules(reconciled.Select(r => SafePaths.Excluded(r.Path) == null && current.TryGetValue(r.Path, out var previous) && ContentDecisions.Matches(previous, r.BaselineSha256, r.CandidateSha256) ? previous : r).ToList());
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
    private string reasonValue = rule.Reason is "Inclus dans le patch complet" or "Exclusion choisie" || string.IsNullOrWhiteSpace(rule.Reason) ? ContentDecisions.FirstReason(rule) : rule.Reason;
    public string? OriginalReason { get; private set; } = rule.OriginalReason;
    public string Usage { get => usageValue; set { if (Protected || usageValue == value) return; usageValue = value; PropertyChanged?.Invoke(this, new(nameof(Usage))); PropertyChanged?.Invoke(this, new(nameof(Decision))); PropertyChanged?.Invoke(this, new(nameof(DecisionLabel))); } }
    public string Decision { get => Usage == "preserve" ? "exclude" : Usage; set { if (Protected) return; Usage = value == "exclude" && Usage == "preserve" ? "preserve" : value; Reason = "Choix manuel"; } }
    public string Reason { get => reasonValue; set { if (Protected || reasonValue == value) return; reasonValue = value; if (!string.IsNullOrWhiteSpace(value)) OriginalReason = value; PropertyChanged?.Invoke(this, new(nameof(Reason))); } }
    public event PropertyChangedEventHandler? PropertyChanged;
}
