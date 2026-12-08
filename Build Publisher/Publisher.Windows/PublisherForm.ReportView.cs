namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly DataGridView reportGrid = new() { Dock = DockStyle.Fill, ReadOnly = true, AutoGenerateColumns = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, MultiSelect = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect, AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells, AccessibleName = "Rapport du patch complet" };
    private readonly Label reportState = new() { AutoSize = true, Dock = DockStyle.Top, Padding = new(0, 6, 0, 6) };
    private readonly Label reportOverview = new() { AutoSize = true, Dock = DockStyle.Top };
    private readonly CheckBox reportExclusions = new() { Text = "Afficher les exclusions", AutoSize = true };
    private readonly Label reportExcludedCount = new() { AutoSize = true, Padding = new(8, 4, 0, 0) };
    private bool reportChecking;
    private string? reportFailure;
    private ReportDisplay? CurrentReportRow => reportGrid.CurrentRow is { Index: >= 0 } row && row.Index < reportRows.Count ? reportRows[row.Index] as ReportDisplay : null;
    private sealed record ReportDisplay(Difference Source)
    {
        public string Path => Source.Path;
        public string Action => Source.Status switch { "replace" => "Remplacer", "add" => "Ajouter", "changed" => "Modifier", "retained" => "Conserver", "excluded" => "Exclu", "unclassified" => "À examiner", "blocked-delete-original" => "Retrait bloqué", "restore-original" => "Restaurer l’original", "remove-owned-addition" => "Retirer l’ajout géré", _ => Source.Status };
        public string Size => FormatBytes(Source.Size);
        public string Reason => Source.Reason;
    }
    private static string FormatBytes(long bytes) => bytes >= 1024 * 1024 ? $"{bytes / (1024d * 1024):N2} Mio" : bytes >= 1024 ? $"{bytes / 1024d:N1} Kio" : $"{bytes:N0} octets";
    private Panel BuildReportPage()
    {
        var page = new PublisherScrollPage(); var layout = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 2 };
        layout.ColumnStyles.Add(new(SizeType.Percent, 100)); layout.RowStyles.Add(new(SizeType.AutoSize)); layout.RowStyles.Add(new(SizeType.Percent, 100)); page.Controls.Add(layout);
        var top = Vertical(); var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        AddButton(actions, "Vérifier le contenu", Analyze); AddDialogButton(actions, "Exporter le rapport…", ExportReport);
        prepareAction.Click += async (_, _) => await Run(Prepare); actions.Controls.Add(prepareAction);
        var detail = new Button { Text = "Détails du fichier…", AutoSize = true };
        detail.Click += async (_, _) => await DialogAction(() => { ShowReportDetail(); return Task.CompletedTask; }); actions.Controls.Add(detail);
        reportGrid.SelectionChanged += (_, _) => detail.Enabled = CurrentReportRow != null;
        top.Controls.Add(actions); top.Controls.Add(reportState); top.Controls.Add(reportOverview);
        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true }; filters.Controls.AddRange([reportExclusions, reportExcludedCount]); top.Controls.Add(filters);
        reportExclusions.CheckedChanged += (_, _) => RefreshReportRows();
        top.SizeChanged += (_, _) => { reportState.MaximumSize = reportOverview.MaximumSize = new(Math.Max(100, top.ClientSize.Width - 12), 0); };
        layout.Controls.Add(top, 0, 0); layout.Controls.Add(reportGrid, 0, 1);
        void FitReport() => layout.Height = Math.Max(page.ClientSize.Height, top.Height + reportGrid.Font.Height * 4 + 16);
        page.SizeChanged += (_, _) => FitReport(); top.SizeChanged += (_, _) => FitReport(); reportGrid.FontChanged += (_, _) => FitReport(); FitReport();
        foreach (var column in new[] {
            new DataGridViewTextBoxColumn { DataPropertyName = "Path", HeaderText = "Fichier", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 55 },
            new DataGridViewTextBoxColumn { DataPropertyName = "Action", HeaderText = "Action", AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells },
            new DataGridViewTextBoxColumn { DataPropertyName = "Size", HeaderText = "Taille", AutoSizeMode = DataGridViewAutoSizeColumnMode.AllCells },
            new DataGridViewTextBoxColumn { DataPropertyName = "Reason", HeaderText = "Motif", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 45 } }) reportGrid.Columns.Add(column);
        reportGrid.DefaultCellStyle.WrapMode = DataGridViewTriState.True;
        reportGrid.DataSource = reportRows;
        reportGrid.CellToolTipTextNeeded += (_, e) => { if (e.RowIndex >= 0 && reportGrid.Rows[e.RowIndex].DataBoundItem is ReportDisplay row) e.ToolTipText = e.ColumnIndex == 2 ? $"{row.Source.Size:N0} octets" : e.ColumnIndex == 0 ? row.Path : row.Reason; };
        reportGrid.CellDoubleClick += async (_, e) => { if (e.RowIndex >= 0) await DialogAction(() => { ShowReportDetail(); return Task.CompletedTask; }); };
        return page;
    }
    private void RefreshReportRows()
    {
        reportRows.DataSource = analysis?.Report.Differences.Where(d => reportExclusions.Checked || d.Status != "excluded").Select(d => new ReportDisplay(d)).ToList();
        RenderReportState();
    }
    private void RenderReportState()
    {
        reportState.ForeColor = reportChecking ? SystemColors.ControlText : reportFailure != null || analysis?.Report.Blockers.Count > 0 ? Color.Firebrick : draft.ReportVerified ? Color.DarkGreen : SystemColors.ControlText;
        reportState.Text = reportChecking ? "Vérification en cours — le résultat sera disponible à la fin du contrôle." : reportFailure != null ? "Vérification bloquée : " + reportFailure : analysis == null ? "À vérifier — lancez Vérifier le contenu pour contrôler le paquet." : analysis.Report.Blockers.Count > 0 ? "À résoudre :\r\n" + string.Join("\r\n", analysis.Report.Blockers) : draft.ReportVerified ? "Vérification réussie — le paquet peut être préparé." : "Résultat obsolète — relancez les vérifications.";
        reportOverview.Text = analysis == null ? "" : $"Version {analysis.Manifest.Version} · {analysis.Manifest.Files.Count} fichier{(analysis.Manifest.Files.Count > 1 ? "s" : "")} · {FormatBytes(analysis.Report.DownloadBytes)} à télécharger";
        var excluded = analysis?.Report.Differences.Count(d => d.Status == "excluded") ?? 0;
        reportExcludedCount.Text = $"{excluded} exclusion{(excluded > 1 ? "s" : "")} — {(reportExclusions.Checked ? "vue complète" : "vue de travail")}";
        reportGrid.Enabled = !reportChecking && analysis != null;
    }
    private static string ReportDetailText(ReportDisplay row) => $"Fichier : {row.Path}\r\nAction : {row.Action}\r\nTaille exacte : {row.Source.Size:N0} octets\r\nSHA-256 : {row.Source.Sha256 ?? "sans objet"}\r\nMotif : {row.Reason}";
    private void ShowReportDetail()
    {
        if (CurrentReportRow is not { } row) return;
        using var dialog = new PublisherDetailWindow { Text = "Détails du fichier", Width = 850, Height = 430, MinimumSize = new(560, 300), StartPosition = FormStartPosition.CenterParent };
        var text = ReadOnlyBox(); text.Text = ReportDetailText(row); dialog.Controls.Add(text);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        void Copy(string label, string value) { var button = new Button { Text = label, AutoSize = true }; button.Click += async (_, _) => await DialogAction(() => { Clipboard.SetText(value); return Task.CompletedTask; }); actions.Controls.Add(button); }
        Copy("Copier le chemin", row.Path); if (row.Source.Sha256 != null) Copy("Copier l’empreinte", row.Source.Sha256);
        var close = new Button { Text = "Fermer", AutoSize = true, DialogResult = DialogResult.OK }; actions.Controls.Add(close); dialog.Controls.Add(actions); dialog.CancelButton = close; dialog.ShowDialog(this);
    }
}
internal sealed class PublisherDetailWindow : PublisherWindow { }
