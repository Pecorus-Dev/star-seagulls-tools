using System.ComponentModel;
using System.Text;

namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm : PublisherWindow
{
    private static readonly string[] StepNames = ["Origine des sources", "Connexion", "Sélection des sources", "Contenu du patch", "Version et notes", "Vérifier et préparer", "Publication et recette"];
    private readonly Dictionary<string, TextBox> fields = [];
    private readonly Panel[] pages = new Panel[7];
    private readonly Button[] crumbs = new Button[7];
    private readonly FlowLayoutPanel navigation = new() { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
    private readonly FlowLayoutPanel footer = new() { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
    private readonly Panel content = new() { Dock = DockStyle.Fill };
    private readonly MenuStrip settingsMenu = new() { Dock = DockStyle.Fill, AutoSize = true };
    private readonly Label heading = new() { AutoSize = true, Dock = DockStyle.Fill, Padding = new(0, 8, 0, 8) };
    private readonly Label status = new() { AutoSize = true, Dock = DockStyle.Fill, MaximumSize = new(1300, 0) };
    private readonly Label saveStatus = new() { AutoSize = true, Dock = DockStyle.Fill, Text = "Préparation enregistrée automatiquement sur ce poste." };
    private readonly TextBox sourceSummary = ReadOnlyBox();
    private readonly TextBox summary = ReadOnlyBox();
    private readonly TextBox packageSummary = ReadOnlyBox();
    private readonly Button previous = new() { Text = "Précédent", AutoSize = true };
    private readonly Button next = new() { Text = "Suivant", AutoSize = true };
    private readonly Button beta = new() { Text = "Publier en beta…", AutoSize = true, Enabled = false };
    private readonly Button stable = new() { Text = "Promouvoir en stable…", AutoSize = true, Enabled = false };
    private readonly BindingSource reportRows = new();
    private readonly BindingList<RuleRow> ruleRows = [];
    private readonly DataGridView rulesGrid = new() { Dock = DockStyle.Fill, AutoGenerateColumns = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false };
    private readonly System.Windows.Forms.Timer autosave = new() { Interval = 500 };
    private readonly CancellationTokenSource cancellation = new();
    private readonly Builder builder = new();
    private readonly DraftStore store;
    private readonly bool smokeTest;
    private readonly FileStream? profileLease;
    private PreparationDraft draft = new();
    private RefreshedSources? refreshed;
    private Builder.Analysis? analysis;
    private string? packageDirectory;
    private string? analysisStamp;
    private bool loading;
    private bool ready;
    private bool busy;
    private bool viewingSavedPackage;
    private bool packageRequiresSourceAdoption;
    private TextBox? ruleEditor;
    private Panel? welcome;

    public PublisherForm(bool smokeTest = false, string? draftDirectory = null)
    {
        this.smokeTest = smokeTest;
        store = new(draftDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSeagullsPublisher", "preparation"));
        if (!smokeTest) profileLease = store.AcquireOwner();
        Text = "Star Seagulls — Build Publisher"; Width = 1400; Height = 980; MinimumSize = new(1050, 760); AutoScaleMode = AutoScaleMode.Dpi;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = new(16) };
        foreach (var style in new[] { SizeType.AutoSize, SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize, SizeType.AutoSize, SizeType.AutoSize }) layout.RowStyles.Add(new(style, style == SizeType.Percent ? 100 : 0));
        var parameters = new ToolStripMenuItem("⚙ &Paramètres ▾") { BackColor = SystemColors.ControlLight, Padding = new(10, 5, 10, 5), ToolTipText = "Ouvrir les réglages de l'application" }; var connections = new ToolStripMenuItem("&Connexions");
        connections.DropDownItems.Add(forgejoSettingsItem); parameters.DropDownItems.Add(connections); settingsMenu.Items.Add(parameters);
        cacheSettingsItem.Click += async (_, _) => await Run(ConfigureSourceCache); parameters.DropDownItems.Add(cacheSettingsItem);
        var display = new ToolStripMenuItem("Affichage et lisibilité…"); display.Click += async (_, _) => await Run(() => { using var dialog = new InterfaceSettingsForm(); dialog.ShowDialog(this); return Task.CompletedTask; }); parameters.DropDownItems.Add(display);
        forgejoSettingsItem.Click += async (_, _) => await Run(ConfigureForgejo); MainMenuStrip = settingsMenu; layout.Controls.Add(settingsMenu, 0, 0);
        for (var i = 0; i < 7; i++)
        {
            var step = i; var button = new Button { Text = $"{i + 1}. {StepNames[i]}", AutoSize = true, Padding = new(4) };
            button.Click += (_, _) => NavigateWorkflow(step); crumbs[i] = button; navigation.Controls.Add(button);
        }
        layout.Controls.Add(navigation, 0, 1); layout.Controls.Add(heading, 0, 2); layout.Controls.Add(content, 0, 3);
        pages[0] = OriginsPage(); pages[1] = ConnectionPage(); pages[2] = SourcesPage(); pages[3] = ContentPage(); pages[4] = VersionPage(); pages[5] = ReportPage(); pages[6] = PackagePage();
        foreach (var page in pages) { page.Dock = DockStyle.Fill; content.Controls.Add(page); }
        previous.Click += (_, _) => PreviousWorkflow(); next.Click += async (_, _) => await Run(Advance);
        footer.Controls.Add(previous); footer.Controls.Add(next);
        var preparationMenu = new ToolStripMenuItem("&Préparation ▾") { BackColor = SystemColors.ControlLight, Padding = new(10, 5, 10, 5) };
        void PreparationAction(string text, Func<Task> action) { var item = new ToolStripMenuItem(text); item.Click += async (_, _) => await Run(action); preparationMenu.DropDownItems.Add(item); }
        PreparationAction("Nouvelle préparation…", () => { if (MessageBox.Show(this, "Commencer une nouvelle préparation ? Le brouillon précédent sera archivé et les paquets conservés.", "Nouvelle préparation", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) NewDraft(); return Task.CompletedTask; });
        PreparationAction("Importer une préparation enregistrée…", ImportSession);
        PreparationAction("Consulter un paquet déjà créé…", OpenPackage); settingsMenu.Items.Insert(0, preparationMenu);
        layout.Controls.Add(footer, 0, 4); layout.Controls.Add(status, 0, 5); layout.Controls.Add(saveStatus, 0, 6); Controls.Add(layout);
        autosave.Tick += (_, _) => { autosave.Stop(); SaveDraft(); autosave.Stop(); };
        ruleRows.ListChanged += (_, _) => Edited(1);
        rulesGrid.EditingControlShowing += (_, e) =>
        {
            if (ruleEditor != null) ruleEditor.TextChanged -= RuleEditorChanged;
            ruleEditor = e.Control as TextBox;
            if (ruleEditor != null) ruleEditor.TextChanged += RuleEditorChanged;
        };
        rulesGrid.CurrentCellDirtyStateChanged += (_, _) => { if (rulesGrid.IsCurrentCellDirty) rulesGrid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
        rulesGrid.DataError += (_, e) => { e.ThrowException = false; status.Text = "Choisissez un usage dans la liste du tableau."; };
        Shown += (_, _) => StartSession();
        FormClosing += (_, e) =>
        {
            if (busy) { cancellation.Cancel(); status.Text = "Arrêt demandé. Attendez la fin de l'opération en cours avant de fermer."; e.Cancel = true; return; }
            rulesGrid.EndEdit(); autosave.Stop(); if (ready) SaveDraft(); cancellation.Cancel();
        };
        FormClosed += (_, _) => { autosave.Dispose(); cancellation.Dispose(); reportRows.Dispose(); profileLease?.Dispose(); foreach (var field in fields.Values.Where(f => f.Parent == null)) field.Dispose(); };
        Defaults(); UpdateConnectionStatus(); UpdateBaselineDetails(); Render();
    }
    private static TextBox ReadOnlyBox() => new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = true };
    private static TableLayoutPanel Table() { var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3 }; t.ColumnStyles.Add(new(SizeType.Absolute, 230)); t.ColumnStyles.Add(new(SizeType.Percent, 100)); t.ColumnStyles.Add(new(SizeType.Absolute, 55)); return t; }
    private static TableLayoutPanel PageLayout() { var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 }; t.RowStyles.Add(new(SizeType.AutoSize)); t.RowStyles.Add(new(SizeType.AutoSize)); t.RowStyles.Add(new(SizeType.Percent, 100)); return t; }
    private static Label Hint(string text) => new() { Text = text, Dock = DockStyle.Top, AutoSize = true, MaximumSize = new(1250, 0), Padding = new(0, 4, 0, 8) };
    private Button AddButton(Control parent, string text, Func<Task> action)
    {
        var b = new Button { Text = text, AutoSize = true }; b.Click += async (_, _) => await Run(action); parent.Controls.Add(b); return b;
    }
    private TextBox Field(TableLayoutPanel table, string name, string label, int earliest, string? picker = null)
    {
        var row = table.RowCount++; var box = new TextBox { Dock = DockStyle.Fill, AccessibleName = label }; fields[name] = box;
        table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row); table.Controls.Add(box, 1, row);
        box.TextChanged += (_, _) => { if (name == "repository") refreshed = null; Edited(earliest); };
        if (picker != null)
        {
            var b = new Button { Text = "…", AccessibleName = "Parcourir : " + label, Dock = DockStyle.Fill };
            b.Click += (_, _) => { if (picker == "folder") { using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath; } else { var path = SelectFile(label); if (path != null) box.Text = path; } }; table.Controls.Add(b, 2, row);
        }
        return box;
    }
    private Panel ContentPage()
    {
        var panel = new Panel(); var body = PageLayout(); panel.Controls.Add(body);
        body.Controls.Add(Hint("Examinez les différences entre les sources figées et classez chaque fichier. Une différence à examiner bloque la suite."), 0, 0);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        AddButton(actions, "Importer un classement…", () => { var path = SelectFile("Classement existant"); if (path != null) SetRules(Json.Read<List<ContentRule>>(path)); Edited(1); return Task.CompletedTask; }); body.Controls.Add(actions, 0, 1);
        rulesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Path", HeaderText = "Fichier", ReadOnly = true, AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 45 });
        rulesGrid.Columns.Add(new DataGridViewComboBoxColumn { DataPropertyName = "Usage", HeaderText = "Usage", DataSource = new[] { new UsageChoice("review", "À examiner"), new("shared", "Client et Solo"), new("multiplayer", "Multijoueur"), new("solo", "Solo"), new("preserve", "Préserver (personnel)"), new("exclude", "Exclure") }, DisplayMember = "Label", ValueMember = "Value", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 25 });
        rulesGrid.Columns.Add(new DataGridViewTextBoxColumn { DataPropertyName = "Reason", HeaderText = "Motif", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill, FillWeight = 30 }); rulesGrid.DataSource = ruleRows; body.Controls.Add(rulesGrid, 0, 2); return panel;
    }

    private Panel VersionPage()
    {
        var panel = new Panel(); var body = PageLayout(); panel.Controls.Add(body);
        var table = Table(); Field(table, "version", "Version du patch", 2); Field(table, "previous", "Dernière publication (si présente)", 2, "file");
        fields["previous"].TextChanged += (_, _) => { if (!loading && File.Exists(fields["previous"].Text)) { try { fields["build"].Text = checked(PackageVerifier.ReadManifest(fields["previous"].Text).Build + 1).ToString(); } catch (Exception ex) { status.Text = "Publication précédente à vérifier : " + ex.Message; } } };
        var notes = Field(table, "notesText", "Notes de cette version", 2); notes.Multiline = true; notes.Height = 95; notes.ScrollBars = ScrollBars.Vertical;
        notes.TextChanged += (_, _) => UpdateNotesOrigin();
        var advanced = Table(); Field(advanced, "build", "Numéro de build du patch", 2); Field(advanced, "launcher", "Build minimal du launcher", 2); Field(advanced, "output", "Dossier privé des paquets", 2, "folder"); advanced.Visible = false;
        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
        top.Controls.Add(table); var link = new LinkLabel { Text = "Détails techniques et dossier des paquets", AutoSize = true }; link.LinkClicked += (_, _) => advanced.Visible = !advanced.Visible; top.Controls.Add(link); top.Controls.Add(advanced); body.Controls.Add(top, 0, 0);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        AddButton(actions, "Importer des notes…", () => { var path = SelectFile("Notes de version"); if (path != null) fields["notesText"].Text = File.ReadAllText(path); return Task.CompletedTask; });
        AddButton(actions, "Reprendre les notes Forgejo", ReuseReleaseNotes); actions.Controls.Add(notesOrigin); body.Controls.Add(actions, 0, 1); return panel;
    }

    private Panel ReportPage()
    {
        var panel = new Panel(); var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 }; body.RowStyles.Add(new(SizeType.AutoSize)); body.RowStyles.Add(new(SizeType.Percent, 55)); body.RowStyles.Add(new(SizeType.Percent, 45)); panel.Controls.Add(body);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        AddButton(actions, "Vérifier le contenu", Analyze); AddButton(actions, "Exporter le rapport…", ExportReport); body.Controls.Add(actions, 0, 0);
        body.Controls.Add(new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, DataSource = reportRows, AutoGenerateColumns = true, AllowUserToAddRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells, AccessibleName = "Rapport du patch complet" }, 0, 1);
        body.Controls.Add(summary, 0, 2); return panel;
    }
    private Panel PackagePage()
    {
        var panel = new Panel(); var body = PageLayout(); panel.Controls.Add(body);
        body.Controls.Add(Hint("Le paquet préparé conserve son contenu exact. Une publication beta exige sa propre validation, puis une recette via le launcher avant toute promotion stable."), 0, 0);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        beta.Click += async (_, _) => await Run(() => Publish("beta")); stable.Click += async (_, _) => await Run(() => Publish("stable")); actions.Controls.Add(beta); actions.Controls.Add(stable);
        AddButton(actions, "Ouvrir un paquet conservé…", OpenPackage); body.Controls.Add(actions, 0, 1); body.Controls.Add(packageSummary, 0, 2); return panel;
    }
    private void Defaults()
    {
        loading = true;
        var values = new Dictionary<string, string> { ["experimentMode"] = "", ["repository"] = @"W:\Codex_StarSeagulls_Game_Writable", ["candidate"] = "", ["baseline"] = "", ["qualification"] = "", ["input"] = "", ["proofMode"] = "repository", ["baselineMode"] = "forgejo", ["candidateMode"] = "forgejo", ["baselineLocal"] = "", ["candidateLocal"] = "", ["localQualification"] = "", ["snapshotStore"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSeagullsPublisher", "source-snapshots"), ["version"] = "", ["previous"] = "", ["notesText"] = "", ["build"] = "1", ["launcher"] = "1", ["output"] = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSeagullsPublisher", "packages") };
        if (File.Exists(SourceSettingsFile)) { try { values["repository"] = Json.Read<SourceCacheSettings>(SourceSettingsFile).Repository; } catch (Exception) { } }
        foreach (var field in values) fields[field.Key].Text = field.Value; qualificationStamp = null; preparedPair = null; localApproval.Checked = false; loading = false;
    }
    private void StartSession()
    {
        if (smokeTest) return;
        if (!store.Exists) { ready = true; return; }
        welcome = new Panel { Dock = DockStyle.Fill }; var box = new FlowLayoutPanel { Dock = DockStyle.Top, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Padding = new(16) };
        box.Controls.Add(Hint("Une préparation est enregistrée sur ce poste. Reprenez vos choix et votre étape ; les contrôles nécessaires seront revérifiés."));
        AddButton(box, "Reprendre ma préparation", async () => { RestoreDraft(store.Load()); DismissWelcome(); if (draft.Step == 0 && sourceStage == 1 && automaticConnection.Checked) await ConnectSourceStage(); });
        AddButton(box, "Nouvelle préparation", () => { NewDraft(); DismissWelcome(); return Task.CompletedTask; }); welcome.Controls.Add(box); content.Controls.Add(welcome); welcome.BringToFront(); Render();
    }
    private void DismissWelcome() { if (welcome != null) { content.Controls.Remove(welcome); welcome.Dispose(); welcome = null; } ready = true; Render(); }
    private void NewDraft() { if (ready) SaveDraft(); store.ArchiveCurrent(); sourceStage = 0; originsAccepted = false; loading = true; draft = new(); baselineList.Items.Clear(); releaseList.Items.Clear(); releasePreview.Text = "Actualisez les publications pour choisir une version du jeu."; viewingSavedPackage = false; refreshed = null; qualificationStamp = null; analysis = null; packageDirectory = null; analysisStamp = null; ruleRows.Clear(); Defaults(); UpdateBaselineDetails(); loading = false; ready = true; reportRows.DataSource = null; summary.Clear(); sourceSummary.Clear(); packageSummary.Clear(); SaveDraft(); Render(); }
    private void RestoreDraft(DraftData data)
    {
        experimentApprovalKey = null;
        loading = true; fields["experimentMode"].Clear(); loading = false;
        sourceStage = 0; originsAccepted = false;
        var restored = PreparationDraft.Restore(data);
        loading = true; draft = restored; viewingSavedPackage = false; refreshed = null; qualificationStamp = null; analysis = null; packageDirectory = null;
        preparedPair = null; localApproval.Checked = false; fields["baselineMode"].Text = fields["candidateMode"].Text = "forgejo";
        repositoryProof = null; fields["input"].Clear(); fields["proofMode"].Text = data.Fields.ContainsKey("proofMode") ? data.Fields["proofMode"] : data.Fields.TryGetValue("qualification", out var oldProof) && !string.IsNullOrWhiteSpace(oldProof) ? "external" : "repository"; foreach (var field in data.Fields) if (fields.TryGetValue(field.Key, out var box)) box.Text = field.Value;
        if (data.Sources != null) { if (NeedsRepository) fields["repository"].Text = data.Sources.Repository; fields["baseline"].Text = data.Sources.BaselineCommit; fields["candidate"].Text = data.Sources.CandidateCommit; }
        if (draft.Step == 0 && data.Fields.TryGetValue("sourceStage", out var savedStage) && int.TryParse(savedStage, out var visited) && visited is > 0 and <= 2)
        {
            originsAccepted = true; sourceStage = NeedsRepository ? 1 : visited;
        }
        SetRules(data.Rules); releaseList.Items.Clear(); releasePreview.Text = restored.Release == null ? "Ancienne préparation : associez explicitement une publication Forgejo. Notes et classement conservés." : ReleaseDescription(restored.Release.Release) + "\r\nSélection sauvegardée, à revérifier.";
        baselineList.Items.Clear(); UpdateBaselineDetails();
        UpdateNotesOrigin(); inputState.Text = HasLocalSource ? "Choix conservés. Confirmez à nouveau la capture des dossiers locaux pour poursuivre." : "Choix Forgejo conservés. Après connexion, confirmez la baseline et la publication."; loading = false; status.Text = "Préparation reprise. Les sources doivent être vérifiées à nouveau avant de poursuivre.";
        sourceSummary.Text = status.Text; packageSummary.Text = data.PackageDirectory == null ? "Aucun paquet préparé." : $"Paquet conservé : {data.PackageDirectory}\r\nIl reste distinct du brouillon. Ouvrez-le explicitement pour le vérifier et accéder à ses actions."; Render();
    }
    private void Edited(int earliest)
    {
        if (loading) return;
        if (earliest == 0) { qualificationStamp = null; repositoryProof = null; preparedPair = null; }
        draft.Changed(earliest); analysis = null; analysisStamp = null; packageDirectory = null;
        status.Text = "Choix modifiés : les vérifications concernées sont à refaire."; summary.Text = status.Text;
        if (draft.PackageDirectory != null) packageSummary.Text = $"Ancien paquet conservé : {draft.PackageDirectory}\r\nLe brouillon courant a changé. Aucune publication de cet ancien paquet n'est sélectionnée.";
        if (ready) { autosave.Stop(); autosave.Start(); saveStatus.Text = "Enregistrement des modifications…"; } Render();
    }
    private void SaveDraft()
    {
        if (!ready || loading) return;
        try { rulesGrid.CommitEdit(DataGridViewDataErrorContexts.Commit); foreach (var field in fields) draft.Fields[field.Key] = field.Value.Text; draft.Fields["sourceStage"] = sourceStage.ToString(); draft.Rules = Rules(); store.Save(draft.Capture()); saveStatus.Text = "Préparation enregistrée automatiquement sur ce poste."; }
        catch (Exception ex) { saveStatus.Text = "Sauvegarde impossible : " + ex.Message; }
    }
    private void RuleEditorChanged(object? sender, EventArgs e) => Edited(1);
    private void Navigate(int step)
    {
        if (busy || welcome != null) return;
        try { draft.Go(step); viewingSavedPackage = false; SaveDraft(); Render(); } catch (PublisherException ex) { status.Text = ex.Message; }
    }
    private void Render()
    {
        settingsMenu.Enabled = !busy;
        settingsMenu.Items[0].Enabled = welcome == null;
        footer.Enabled = !busy && welcome == null;
        var current = viewingSavedPackage ? 6 : WorkflowStep;
        var visibleSteps = Enumerable.Range(0, 7).Where(i => i != 1 || NeedsRepository).ToArray();
        foreach (var i in Enumerable.Range(0, 7))
        {
            pages[i].Visible = welcome == null && i == current;
            crumbs[i].Visible = i != 1 || NeedsRepository;
            crumbs[i].Enabled = !busy && welcome == null && (i == 0 || i == current || i == 1 && originsAccepted || i == 2 && originsAccepted && (!NeedsRepository || RepositoryChoicesAvailable) || i >= 3 && i - 2 <= draft.AvailableThrough);
            crumbs[i].Text = $"{Array.IndexOf(visibleSteps, i) + 1}. {StepNames[i]}" + (i == current ? " ●" : "");
        }
        heading.Text = viewingSavedPackage ? "Paquet conservé — indépendant de la préparation en cours" : $"Étape {Array.IndexOf(visibleSteps, current) + 1} sur {visibleSteps.Length} — {StepNames[current]}";
        next.Text = draft.Step switch { 0 => "Suivant", 1 => "Valider le contenu", 2 => "Valider la version et les notes", 3 => "Préparer le paquet", _ => "Paquet préparé" };
        next.Enabled = !busy && welcome == null && draft.Step < 4 && (draft.Step != 3 || draft.ReportVerified);
        next.Visible = !viewingSavedPackage; previous.Text = viewingSavedPackage ? "Revenir à la préparation" : WorkflowStep == 2 ? NeedsRepository ? "Précédent — Connexion" : "Précédent — Origine des sources" : "Précédent";
        previous.Enabled = !busy && welcome == null && (WorkflowStep > 0 || viewingSavedPackage); navigation.Enabled = !busy && welcome == null;
        beta.Enabled = stable.Enabled = !busy && packageDirectory != null && !packageRequiresSourceAdoption;
        RenderSourceModes(); RenderRepositoryChoices(); RenderConnectionStage(); RenderExperiment();
    }
    private async Task Run(Func<Task> action)
    {
        if (busy) return; busy = true; content.Enabled = false; UseWaitCursor = true; Render(); status.Text = "Opération en cours…";
        try { await action(); if (!status.Text.StartsWith("Bloqué :", StringComparison.Ordinal)) status.Text = "Opération terminée. Consultez le résultat de cette étape."; }
        catch (Exception ex) { status.Text = "Bloqué : " + ex.Message; if (!smokeTest) MessageBox.Show(this, ex.Message, "Publisher — étape à compléter", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { busy = false; content.Enabled = true; UseWaitCursor = false; SaveDraft(); Render(); }
    }
    private async Task Advance()
    {
        rulesGrid.EndEdit();
        switch (draft.Step)
        {
            case 0:
                if (!await AdvanceSourceStage()) break;
                if (!await EnsureInitialRepositoryChoices()) break;
                await ValidateSources(); draft.Go(1); break;
            case 1:
                if (draft.Sources == null || draft.AvailableThrough < 1) throw new PublisherException("Revérifiez les sources.");
                if (Rules().Any(r => r.Usage == "review" || string.IsNullOrWhiteSpace(r.Reason))) throw new PublisherException("Classez et justifiez chaque différence avant de continuer.");
                draft.ContentReady(); draft.Go(2); break;
            case 2:
                SafePaths.Version(fields["version"].Text); Request(); draft.VersionReady(); draft.Go(3); break;
            case 3: await Prepare(); break;
        }
    }
    private async Task RefreshForgejo()
    {
        refreshed = null; verifiedConnectionTarget = null; UpdateConnectionStatus(); Edited(0); sourceSummary.Text = "Actualisation des publications et références Git…";
        using var client = ConnectForgejo(out var connection);
        try
        {
            await client.TestConnection(GitSource.GameOrigin, cancellation.Token);
            verifiedConnectionTarget = connection.CredentialTarget; UpdateConnectionStatus();
            var releases = await client.Releases(cancellation.Token);
            var references = await new GitSource(fields["repository"].Text).Refresh(cancellation.Token);
            loading = true;
            try
            {
                PopulateBaselines(references);
                releaseList.Items.Clear(); releaseList.Items.AddRange(releases.Cast<object>().ToArray()); releaseList.SelectedIndex = -1;
                if (draft.Release is { } saved && saved.Connection == connection)
                    releaseList.SelectedItem = releases.SingleOrDefault(r => r.Id == saved.Release.Id && r.Fingerprint == saved.Release.Fingerprint);
            }
            finally { loading = false; }
            refreshed = references; TrySelectInput();
            sourceSummary.Text = $"Actualisation complète : {releases.Count} publications, {references.At.LocalDateTime:g}.\r\n" +
                (releaseList.SelectedItem == null ? "Choisissez explicitement une publication. La sélection sauvegardée éventuelle reste consultable ; une publication absente ou modifiée n'est pas revalidée." : "Sélection conservée. Vérifiez les sources pour continuer.");
        }
        catch { refreshed = null; verifiedConnectionTarget = null; UpdateConnectionStatus(); sourceSummary.Text = "Actualisation échouée : travail conservé, sources non vérifiées. Recommencez après avoir rétabli l'accès."; throw; }
    }
    private async Task ValidateSources()
    {
        if (HasLocalSource) { await ValidateMixedSources(); return; }
        if (refreshed == null) throw new PublisherException("Actualisez les publications Forgejo avant de continuer. Vérifiez la connexion Forgejo et l'accès Git SSH.");
        var source = new GitSource(fields["repository"].Text); var baseline = fields["baseline"].Text; var candidate = fields["candidate"].Text;
        PinnedSources pins;
        if (smokeTest) { pins = await Task.Run(() => source.Pin(refreshed, baseline, candidate)); if (draft.Release != null) draft.Release = draft.Release with { Commit = pins.CandidateCommit }; }
        else
        {
            var selection = draft.Release ?? throw new PublisherException("Choisissez une publication du jeu avant de continuer.");
            if (releaseList.SelectedItem is not ForgejoRelease chosen || chosen.Fingerprint != selection.Release.Fingerprint) throw new PublisherException("Sélection sauvegardée absente ou modifiée : choisissez explicitement une publication actualisée.");
            using var client = ConnectForgejo(out var connection);
            if (connection != selection.Connection) throw new PublisherException("La connexion a changé. Actualisez les publications de cette cible.");
            await client.TestConnection(GitSource.GameOrigin, cancellation.Token); await client.EnsureUnchanged(selection.Release, cancellation.Token);
            refreshed = await source.Refresh(cancellation.Token);
            baseline = BaselineChoices.Verify(refreshed, draft.Baseline);
            if (baselineList.SelectedItem is not BaselineSelection selectedBaseline || selectedBaseline != draft.Baseline) throw new PublisherException("Choisissez une référence originale dans la liste actualisée.");
            pins = await Task.Run(() => ReleaseBinding.Pin(source, refreshed, baseline, selection));
            await client.EnsureTagCommit(selection.Release, pins.CandidateCommit, cancellation.Token);
            draft.Release = selection with { Commit = pins.CandidateCommit };
        }
        if (!smokeTest) { sourceSummary.AppendText("\r\nRécupération des contenus LFS des deux commits…"); await source.FetchLfs(pins, cancellation.Token); }
        VerifyInputBinding(refreshed, pins);
        if (ExperimentSelected)
        {
            if (!ExperimentActive) throw new PublisherException("Confirmez l'essai privé pour ces sources.");
            await Task.Run(() => { source.Inspect(pins.BaselineCommit); source.Inspect(pins.CandidateCommit); });
            qualificationStamp = null; repositoryProof = null;
        }
        else
        {
            if (fields["proofMode"].Text != "external") await LoadRepositoryQualification(source, pins, refreshed);
            if (!File.Exists(fields["qualification"].Text)) throw new PublisherException("La qualification Steam de cette baseline est absente. Elle doit être disponible dans le dépôt ou importée depuis un justificatif contrôlé ; Git Builder n'est pas obligatoire.");
            var qualification = Json.Read<SteamQualification>(fields["qualification"].Text);
            PublisherInputs.VerifyInventory(qualification, await Task.Run(() => source.Inspect(pins.BaselineCommit)));
            qualificationStamp = QualificationStamp();
        }
        if (draft.Sources is { } existingPins && existingPins.Repository == pins.Repository && existingPins.BaselineCommit == pins.BaselineCommit && existingPins.CandidateCommit == pins.CandidateCommit && draft.AvailableThrough >= 1) return;
        var paths = await Task.Run(() => source.ChangedPaths(pins.BaselineCommit, pins.CandidateCommit)); var existing = Rules().ToDictionary(r => r.Path, StringComparer.Ordinal);
        var rules = paths.Union(existing.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(path => SafePaths.Excluded(path) is string reason ? new ContentRule(path, "exclude", reason) : existing.TryGetValue(path, out var rule) ? rule : new ContentRule(path, "review", "")).ToList();
        loading = true; fields["baseline"].Text = pins.BaselineCommit; fields["candidate"].Text = pins.CandidateCommit; SetRules(rules); loading = false;
        draft.Pin(pins); sourceSummary.AppendText($"\r\nCandidat figé : {pins.CandidateCommit}\r\nOriginal Git figé : {pins.BaselineCommit}\r\n{paths.Count} différences à examiner.");
    }
    private List<ContentRule> Rules() => ruleRows.Select(r => new ContentRule(r.Path, r.Usage, r.Reason)).ToList();
    private void SetRules(List<ContentRule> rules)
    {
        SafePaths.Unique(rules.Select(r => r.Path));
        if (rules.Any(r => r.Usage is not ("review" or "shared" or "multiplayer" or "solo" or "preserve" or "exclude"))) throw new PublisherException("Classement incompatible : usage inconnu.");
        var before = loading; loading = true;
        try { ruleRows.Clear(); foreach (var rule in rules) ruleRows.Add(new(rule.Path, rule.Usage, rule.Reason)); }
        finally { loading = before; }
    }
    private BuildRequest Request()
    {
        if (!long.TryParse(fields["build"].Text, out var build) || !long.TryParse(fields["launcher"].Text, out var launcher)) throw new PublisherException("Les numéros de build doivent être des entiers. Consultez les détails techniques.");
        var pins = draft.Sources ?? throw new PublisherException("Vérifiez les sources avant de continuer.");
        var rules = store.Materialize("draft-rules.json", Json.Bytes(Rules().Where(r => r.Usage != "review").ToList())); var notes = store.Materialize("draft-notes.fr.md", Encoding.UTF8.GetBytes(fields["notesText"].Text));
        return new(pins.Repository, pins.BaselineCommit, pins.CandidateCommit, fields["qualification"].Text, rules, string.IsNullOrWhiteSpace(fields["previous"].Text) ? null : fields["previous"].Text, fields["version"].Text, build, launcher, notes, fields["output"].Text);
    }
    private string InputStamp()
    {
        string? HashFile(string key) { var path = fields[key].Text; return File.Exists(path) ? Json.FileHash(path) : null; }
        return Json.Hash(Json.Bytes(new { fields = fields.ToDictionary(p => p.Key, p => p.Value.Text), rules = Rules(), qualification = HashFile("qualification"), previous = HashFile("previous"), reference = string.IsNullOrWhiteSpace(fields["input"].Text) ? null : HashFile("input") }));
    }
    private async Task Analyze()
    {
        analysis = null; analysisStamp = null; draft.Changed(3);
        if (HasLocalSource) await RecheckMixedSources(); else if (!smokeTest) { CheckQualificationUnchanged(); await RecheckRelease(); }
        if (draft.Sources == null || draft.AvailableThrough < 3) throw new PublisherException("Revérifiez les Sources puis la Version avant l'analyse.");
        CheckQualificationUnchanged();
        SteamQualification? qualification = ExperimentActive ? null : Json.Read<SteamQualification>(fields["qualification"].Text);
        if (qualification != null) PublisherInputs.RequireQualification(qualification, !BaselineFromRepository);
        var request = Request(); var stamp = InputStamp(); analysis = await Task.Run(() => ExperimentActive ? builder.AnalyzeExperimental(request, ExperimentReason) : preparedPair is { } pair ? builder.Analyze(request, pair.Baseline, pair.Candidate, pair.Qualification, pair.Provenance) : builder.Analyze(request)); analysisStamp = stamp; reportRows.DataSource = analysis.Report.Differences;
        summary.Text = $"Version {analysis.Manifest.Version} — patch complet client/Solo\r\n{analysis.Manifest.Files.Count} fichiers, {analysis.Report.DownloadBytes:N0} octets\r\nBase Steam : {qualification?.BuildId ?? "NON VÉRIFIÉE — ESSAI PRIVÉ NON PUBLIABLE"}\r\nCandidat : {analysis.Candidate.Commit}\r\n" + (analysis.Report.Blockers.Count == 0 ? "Vérifications réussies. Vous pouvez préparer le paquet." : "À résoudre :\r\n" + string.Join("\r\n", analysis.Report.Blockers));
        if (analysis.Report.Blockers.Count == 0) draft.Verified();
    }
    private async Task Prepare()
    {
        if (!smokeTest) { CheckQualificationUnchanged(); await RecheckRelease(); }
        var current = analysis ?? throw new PublisherException("Lancez les vérifications avant de préparer le paquet.");
        if (!draft.ReportVerified || analysisStamp != InputStamp()) { draft.Changed(2); throw new PublisherException("Les données ont changé. Relancez les vérifications avant préparation."); }
        var output = fields["output"].Text; var package = await Task.Run(() => builder.Prepare(current, output));
        if (draft.Release != null) store.Materialize("source-receipt-" + package.Manifest.Version + ".json", Json.Bytes(new { selection = draft.Release, baseline = draft.Baseline, repositoryProof, inputSha256 = string.IsNullOrWhiteSpace(fields["input"].Text) ? null : Json.FileHash(fields["input"].Text), qualificationSha256 = ExperimentActive ? null : Json.FileHash(fields["qualification"].Text), experiment = package.Manifest.Experiment, manifestSha256 = package.ManifestSha256, notesSha256 = Json.Hash(Encoding.UTF8.GetBytes(fields["notesText"].Text)) }));
        packageIsExperiment = package.Manifest.Experiment != null; packageRequiresSourceAdoption = package.Manifest.Schema != "star-seagulls.publisher-draft/1"; packageDirectory = package.Directory; draft.Prepared(package.Directory, package.ManifestSha256);
        packageSummary.Text = $"Paquet prêt : {package.Manifest.Version} / build {package.Manifest.Build}\r\n{package.Manifest.Files.Count} fichiers client/Solo, {package.Report.DownloadBytes:N0} octets\r\nDossier : {package.Directory}\r\nManifeste SHA-256 : {package.ManifestSha256}\r\nAucune publication effectuée. La publication beta exige une validation de ce paquet précis."; if (packageIsExperiment) packageSummary.AppendText("\r\n" + ExperimentReason); else if (packageRequiresSourceAdoption) packageSummary.AppendText("\r\nPaquet local/mixte : format de provenance à adopter et tester avec Launcher/Web avant publication.");
    }
    private Task ExportReport()
    {
        if (analysis == null) throw new PublisherException("Lancez une analyse pour exporter le rapport."); using var d = new SaveFileDialog { Filter = "JSON|*.json", FileName = "rapport-prive.json" }; if (d.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(d.FileName, Json.Bytes(analysis.Report)); return Task.CompletedTask;
    }
    private async Task OpenPackage()
    {
        using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) != DialogResult.OK) return;
        var m = await Task.Run(() => PackageVerifier.Verify(d.SelectedPath)); ShowSavedPackage(m, d.SelectedPath);
    }
    private void ShowSavedPackage(PatchManifest m, string directory)
    {
        packageIsExperiment = m.Experiment != null; packageRequiresSourceAdoption = m.Schema != "star-seagulls.publisher-draft/1"; packageDirectory = directory; viewingSavedPackage = true;
        packageSummary.Text = $"Paquet conservé ouvert explicitement : {m.Version} / build {m.Build}\r\n{packageDirectory}\r\nManifeste : {Json.FileHash(Path.Combine(packageDirectory, "manifest.json"))}\r\nCe paquet est indépendant du brouillon courant. Aucune publication effectuée.";
        if (packageIsExperiment) packageSummary.AppendText("\r\n" + ExperimentReason);
    }
    private string? SelectFile(string title) { using var d = new OpenFileDialog { Title = title, Filter = "Tous les fichiers|*.*" }; return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null; }
    private Task ImportSession()
    {
        var path = SelectFile("Préparation enregistrée ou ancienne session Publisher"); if (path == null) return Task.CompletedTask; using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
        if (doc.RootElement.TryGetProperty("schema", out _)) RestoreDraft(Json.Read<DraftData>(path)); else LoadRequest(Json.Read<BuildRequest>(path)); return Task.CompletedTask;
    }
    private void LoadRequest(BuildRequest r)
    {
        experimentApprovalKey = null; loading = true; fields["experimentMode"].Clear(); fields["baselineMode"].Text = fields["candidateMode"].Text = "forgejo"; loading = false;
        preparedPair = null; localApproval.Checked = false; fields["baselineMode"].Text = fields["candidateMode"].Text = "forgejo"; var importedRules = Json.Read<List<ContentRule>>(r.RulesFile); var importedNotes = File.ReadAllText(r.NotesFile); repositoryProof = null;
        SafePaths.Unique(importedRules.Select(rule => rule.Path));
        loading = true; draft = new(); fields["input"].Clear(); baselineList.Items.Clear(); releaseList.Items.Clear(); releasePreview.Text = "Associez cette session à une publication Forgejo."; viewingSavedPackage = false; refreshed = null; qualificationStamp = null; analysis = null; packageDirectory = null;
        var values = new Dictionary<string, string> { ["repository"] = r.Repository, ["baseline"] = r.BaselineRef, ["candidate"] = r.CandidateRef, ["qualification"] = r.QualificationFile, ["proofMode"] = "external", ["previous"] = r.PreviousManifest ?? "", ["version"] = r.Version, ["build"] = r.Build.ToString(), ["launcher"] = r.MinLauncherBuild.ToString(), ["notesText"] = importedNotes, ["output"] = r.OutputRoot };
        try { foreach (var value in values) fields[value.Key].Text = value.Value; SetRules(importedRules); }
        finally { loading = false; }
        sourceStage = 2; originsAccepted = true; Render();
    }
    internal async Task VerifyFixtureSession(string session)
    {
        if (releaseList.Enabled || baselineList.Enabled || !next.Enabled || refreshPublications!.Enabled || !quickConnection.Enabled) throw new Exception("Les choix du dépôt doivent être grisés avant connexion, mais Suivant doit permettre de se connecter.");
        await VerifySourcePreflight();
        await VerifyInitialRepositoryChoices();
        var routes = new List<string>(); hasStoredAccess = false; verifiedConnectionTarget = null;
        await QuickConnect(() => { routes.Add("credentials"); return Task.CompletedTask; }, () => { routes.Add("refresh"); return Task.CompletedTask; });
        if (!routes.SequenceEqual(new[] { "credentials" })) throw new Exception("La connexion sans identifiants doit ouvrir les réglages.");
        routes.Clear(); hasStoredAccess = true;
        await QuickConnect(() => throw new Exception("Réglages redemandés malgré accès mémorisé."), () => { routes.Add("refresh"); return Task.CompletedTask; });
        if (!routes.SequenceEqual(new[] { "refresh" })) throw new Exception("La connexion mémorisée doit actualiser directement.");
        hasStoredAccess = false;
        InterfaceScaleChecks.Run(this, store.Directory);
        if (baselineList.Bottom > baselineDetails.Top || releaseList.Bottom > releasePreview.Top) throw new Exception($"Sélecteurs superposés : baseline {baselineList.Bottom}/{baselineDetails.Top}, publication {releaseList.Bottom}/{releasePreview.Top}.");
        ready = true; VerifyForgejoControls(); WindowsCredentialChecks.Run(); var request = Json.Read<BuildRequest>(session); LoadRequest(request); var q = Json.Read<SteamQualification>(request.QualificationFile);
        // In-memory source receipts only in this smoke test. Fetch and Steam parsing have separate isolated tests.
        var fixtureSource = new GitSource(request.Repository); var baselineCommit = fixtureSource.Resolve(request.BaselineRef); var candidateCommit = fixtureSource.Resolve(request.CandidateRef);
        refreshed = new(request.Repository, DateTimeOffset.UtcNow, [new("refs/publisher/tags/fixture-release", candidateCommit), new("refs/publisher/tags/baseline/fixture-original", baselineCommit)]);
        loading = true; PopulateBaselines(refreshed); releaseList.Items.Add(new ForgejoRelease(100, "Publication de test", "fixture-release", "Notes synthétiques", DateTimeOffset.UtcNow, false)); loading = false; releaseList.SelectedIndex = 0;
        var inputFixture = Path.Combine(store.Directory, "source-input.fixture.json"); File.WriteAllBytes(inputFixture, Json.Bytes(new PublisherInput(PublisherInputs.Schema, GitSource.GameOrigin, "fixture-release", candidateCommit, "baseline/fixture-original", q)));
        StorePublisherInput(inputFixture);
        verifiedConnectionTarget = draft.Release!.Connection.CredentialTarget; Render();
        if (!releaseList.Enabled || !baselineList.Enabled || !next.Enabled) throw new Exception("Les choix chargés après connexion doivent être utilisables.");
        var loadedReferences = refreshed; refreshed = null; Render();
        if (releaseList.Enabled || baselineList.Enabled || !next.Enabled) throw new Exception("La perte d'accès doit griser les choix et laisser Suivant disponible pour se reconnecter.");
        refreshed = loadedReferences; Render();
        if (draft.Baseline?.Commit != baselineCommit || fields.ContainsKey("steamRoot") || string.IsNullOrWhiteSpace(fields["input"].Text)) throw new Exception("La référence n'a pas sélectionné la baseline sans dossier Steam.");
        if (typeof(PublisherForm).Assembly.GetType("StarSeagulls.Publisher.Windows.SteamMaintenanceForm") != null) throw new Exception("L'ancien assistant de maintenance est encore livré.");
        var storedReference = fields["input"].Text; var referenceBytes = File.ReadAllBytes(storedReference);
        File.AppendAllText(storedReference, " ");
        try { TrySelectInput(); throw new Exception("Catalogue de références altéré accepté."); } catch (PublisherException) { } finally { File.WriteAllBytes(storedReference, referenceBytes); }
        loading = true; fields["input"].Clear(); fields["qualification"].Clear(); loading = false; TrySelectInput();
        if (fields["input"].Text != storedReference || !File.Exists(fields["qualification"].Text)) throw new Exception("La référence déjà importée n'est pas retrouvée automatiquement.");
        PerformLayout(); using (var picture = new Bitmap(Width, Height)) { DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "publisher-input-selection.fixture.png")); }
        using (var cache = new SourceCacheForm(request.Repository)) { cache.Show(this); cache.PerformLayout(); using var picture = new Bitmap(cache.Width, cache.Height); cache.DrawToBitmap(picture, new(0, 0, cache.Width, cache.Height)); picture.Save(Path.Combine(store.Directory, "publisher-cache.fixture.png")); cache.Close(); }
        await Advance(); Render(); if (draft.Step != 1 || draft.Sources == null) throw new Exception("Sources non figées.");
        var qualificationBytes = File.ReadAllBytes(fields["qualification"].Text); File.AppendAllText(fields["qualification"].Text, " ");
        try { CheckQualificationUnchanged(); throw new Exception("Preuve altérée non détectée."); } catch (PublisherException) { } finally { File.WriteAllBytes(fields["qualification"].Text, qualificationBytes); }
        var editable = ruleRows.Select((row, index) => new { row, index }).First(r => r.row.Usage != "exclude");
        var originalReason = editable.row.Reason; rulesGrid.CurrentCell = rulesGrid.Rows[editable.index].Cells[2]; rulesGrid.BeginEdit(false);
        if (rulesGrid.EditingControl is not TextBox editing) throw new Exception("Éditeur de motif indisponible.");
        editing.Text = originalReason + " autosave edit"; SaveDraft();
        if (store.Load().Rules.Single(r => r.Path == editable.row.Path).Reason != editing.Text) throw new Exception("La cellule en cours d'édition n'est pas sauvegardée.");
        rulesGrid.EndEdit(); editable.row.Reason = originalReason;
        Navigate(0); Navigate(1); if (draft.Sources == null) throw new Exception("Consultation invalide les sources.");
        await Advance(); await Advance(); Render(); await Analyze(); Render(); if (!next.Enabled || !draft.ReportVerified || reportRows.Count == 0) throw new Exception("Rapport non lié ou préparation désactivée.");
        Navigate(0); await Advance(); await Advance(); await Advance(); Render(); if (!draft.ReportVerified || analysis == null) throw new Exception("Retour avec Suivant a invalidé les résultats sans modification.");
        SaveDraft(); var saved = store.Load(); var pinned = draft.Sources.CandidateCommit;
        RestoreDraft(saved); if (fields["candidate"].Text != pinned || draft.ReportVerified || beta.Enabled) throw new Exception("Reprise non sûre.");
        Navigate(0); refreshed = new(request.Repository, DateTimeOffset.UtcNow, [new("refs/publisher/tags/fixture-release", pinned), new("refs/publisher/tags/baseline/fixture-original", baselineCommit)]);
        loading = true; PopulateBaselines(refreshed); releaseList.Items.Add(draft.Release!.Release); releaseList.SelectedIndex = 0; loading = false;
        verifiedConnectionTarget = draft.Release.Connection.CredentialTarget; sourceStage = 2; originsAccepted = true;
        await Advance(); await Advance(); await Advance(); await Analyze(); await Advance(); Render();
        if (draft.Step != 4 || packageDirectory == null || !beta.Enabled || !stable.Enabled) throw new Exception("État paquet invalide."); PackageVerifier.Verify(packageDirectory);
        Navigate(1); fields["notesText"].Text += "\r\nChanged draft"; Render();
        if (draft.ReportVerified || packageDirectory != null || beta.Enabled || draft.PackageDirectory == null) throw new Exception("Ancien paquet encore sélectionné après modification.");
        var retainedPackage = draft.PackageDirectory; NewDraft();
        if (draft.Step != 0 || draft.Sources != null || packageDirectory != null || !File.Exists(Path.Combine(retainedPackage, "manifest.json"))) throw new Exception("Nouvelle préparation incorrecte.");
        var archived = Directory.GetFiles(store.Directory, "preparation.archived-*.json");
        if (archived.Length == 0 || !archived.Select(Json.Read<DraftData>).Any(d => d.Fields["notesText"].EndsWith("Changed draft", StringComparison.Ordinal))) throw new Exception("Le dernier brouillon n'a pas été archivé.");
        var repositoryFixture = Path.Combine(Path.GetDirectoryName(session)!, "ui-repository-session.json");
        if (File.Exists(repositoryFixture)) await VerifyRepositoryFixture(repositoryFixture);
        var choicesFixture = Path.Combine(Path.GetDirectoryName(session)!, "ui-source-choices.json");
        if (File.Exists(choicesFixture)) await VerifySourceChoices(choicesFixture);
        await VerifyExperimentalFixture(request);
    }
    private async Task VerifyRepositoryFixture(string session)
    {
        var request = Json.Read<BuildRequest>(session); LoadRequest(request); var source = new GitSource(request.Repository);
        var baseline = source.Resolve(request.BaselineRef); var candidate = source.Resolve(request.CandidateRef);
        refreshed = new(request.Repository, DateTimeOffset.UtcNow, [new("refs/publisher/tags/baseline/repository-fixture", baseline), new("refs/publisher/tags/repository-fixture", candidate)]);
        loading = true; PopulateBaselines(refreshed); releaseList.Items.Add(new ForgejoRelease(200, "Publication du dépôt", "repository-fixture", "Fixture sans export", DateTimeOffset.UtcNow, false)); loading = false;
        releaseList.SelectedIndex = 0; baselineList.SelectedIndex = 0; fields["candidate"].Text = candidate;
        verifiedConnectionTarget = draft.Release!.Connection.CredentialTarget;
        await UseRepositoryQualification(); Render();
        if (File.Exists(fields["qualification"].Text) || !string.IsNullOrEmpty(fields["input"].Text)) throw new Exception("Le test du dépôt ne doit pas commencer avec un justificatif importé.");
        await Advance(); Render();
        if (repositoryProof == null || draft.Step != 1 || !string.IsNullOrEmpty(fields["input"].Text)) throw new Exception("La qualification du dépôt doit suffire sans export Git Builder.");
        await Advance(); await Advance(); await Analyze(); await Advance(); Render();
        if (packageDirectory == null || !draft.PackageMatchesDraft) throw new Exception("Le dépôt qualifié doit permettre de préparer un paquet sans import externe.");
        PackageVerifier.Verify(packageDirectory);
        using var picture = new Bitmap(Width, Height); DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "repository-native-package.fixture.png"));
    }
}

public sealed record UsageChoice(string Value, string Label);
public sealed class RuleRow(string path, string usage, string reason) : INotifyPropertyChanged
{
    public string Path { get; } = path;
    private string usageValue = usage; private string reasonValue = reason;
    public string Usage { get => usageValue; set { if (usageValue != value) { usageValue = value; PropertyChanged?.Invoke(this, new(nameof(Usage))); } } }
    public string Reason { get => reasonValue; set { if (reasonValue != value) { reasonValue = value; PropertyChanged?.Invoke(this, new(nameof(Reason))); } } }
    public event PropertyChangedEventHandler? PropertyChanged;
}
