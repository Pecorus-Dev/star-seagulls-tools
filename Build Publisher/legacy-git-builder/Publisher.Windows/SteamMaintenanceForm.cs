using System.Diagnostics;

namespace StarSeagulls.Publisher.Windows;

internal sealed partial class SteamMaintenanceForm : PublisherWindow
{
    private readonly SteamMaintenance service = new();
    private readonly TextBox repository = new() { Dock = DockStyle.Fill };
    private readonly TextBox original = new() { Dock = DockStyle.Fill };
    private readonly TextBox workspace = new() { Dock = DockStyle.Fill };
    private readonly TextBox responsible = new() { Dock = DockStyle.Fill, Text = Environment.UserName };
    private readonly TextBox evidence = new() { Dock = DockStyle.Fill, Multiline = true, Height = 65, ScrollBars = ScrollBars.Vertical };
    private readonly CheckBox acquisition = new() { AutoSize = true, Text = "J'ai acquis/vérifié cet original via Steam et relu tous les écarts du rapport." };
    private readonly CheckBox clientTest = new() { AutoSize = true, Text = "Démarrage et fonctionnement du client vérifiés" };
    private readonly CheckBox multiplayer = new() { AutoSize = true, Text = "Multijoueur vérifié sur l'installation de test attribuée" };
    private readonly CheckBox solo = new() { AutoSize = true, Text = "Solo localhost vérifié sur l'installation de test attribuée" };
    private readonly Label heading = new() { AutoSize = true, Dock = DockStyle.Top, Font = new(SystemFonts.MessageBoxFont!.FontFamily, 12, FontStyle.Bold) };
    private readonly Label status = new() { AutoSize = true, Dock = DockStyle.Bottom, Padding = new(8) };
    private readonly TextBox report = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Both, WordWrap = false };
    private readonly FlowLayoutPanel steps = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new(0, 0, 0, 8) };
    private readonly Panel[] pages = new Panel[4];
    private readonly Button[] navigation = new Button[4];
    private readonly List<Button> actions = [];
    private readonly List<Button> folderPickers = [];
    private readonly CancellationTokenSource cancellation = new();
    private SteamUpdatePlan? plan;
    private SteamMaintenanceReceipt? receipt;
    private string? testedTree;
    private Button? analyzeButton, modifyButton, importButton, baselineButton, adaptationButton, resolutionButton, reviewButton, recipeButton, sendButton;
    private bool busy;
    private int page;
    internal SteamMaintenanceForm(string repositoryPath, string operationRoot, string? settingsDirectory = null)
    {
        Text = "Publisher — Mettre à jour la base Steam"; Width = 1360; Height = 950; MinimumSize = new(1050, 760); Padding = new(16); StartPosition = FormStartPosition.CenterParent;
        repository.Text = repositoryPath; workspace.Text = operationRoot;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 }; root.RowStyles.Add(new(SizeType.AutoSize)); root.RowStyles.Add(new(SizeType.AutoSize)); root.RowStyles.Add(new(SizeType.Percent, 48)); root.RowStyles.Add(new(SizeType.Percent, 52));
        for (var i = 0; i < 4; i++) { var selected = i; var button = new Button { AutoSize = true, Text = new[] { "1. Original Steam", "2. Baseline", "3. Adaptation", "4. Recette et envoi" }[i] }; button.Click += (_, _) => { page = selected; Render(); }; navigation[i] = button; steps.Controls.Add(button); }
        var resume = new Button { Text = "Reprendre une opération…", AutoSize = true }; resume.Click += async (_, _) => await Run(Resume); actions.Add(resume); steps.Controls.Add(resume); root.Controls.Add(steps, 0, 0); root.Controls.Add(heading, 0, 1);
        var container = new Panel { Dock = DockStyle.Fill };
        for (var i = 0; i < 4; i++) { pages[i] = new Panel { Dock = DockStyle.Fill, AutoScroll = true }; container.Controls.Add(pages[i]); }
        var source = Table(); Folder(source, "Dépôt privé du jeu", repository); Folder(source, "Nouvel original Steam propre", original); Folder(source, "Espace privé des opérations", workspace);
        var input = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        AddSteamCmdControls(input, settingsDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSeagullsPublisher"));
        var advanced = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Visible = false }; advanced.Controls.Add(Hint("Options avancées : modifier les chemins ou utiliser un original déjà acquis. Le dossier de téléchargement SteamCMD se règle dans Réglages SteamCMD.")); advanced.Controls.Add(source);
        Add(input, "Options avancées / original déjà téléchargé…", () => { advanced.Visible = !advanced.Visible; return Task.CompletedTask; }); input.Controls.Add(advanced);
        analyzeButton = Add(advanced, "Contrôler cet original existant", async () => { if (receipt != null) throw new PublisherException("Cette opération possède déjà un import. Ouvrez un nouvel assistant pour un autre original."); if (plan != null) throw new PublisherException("Utilisez Modifier les sources pour invalider le rapport avant un nouveau contrôle."); plan = await service.Analyze(repository.Text, original.Text, workspace.Text, cancellation.Token); page = 1; ShowPlan(); }); pages[0].Controls.Add(input);
        var approve = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        approve.Controls.Add(Hint("Les chemins sont figés après analyse. Pour les changer, cliquez « Modifier les sources ». La détection d'un build ne prouve pas sa propreté : indiquez comment l'acquisition a été obtenue/vérifiée et examinez notamment les suppressions."));
        var review = Table(); Row(review, "Responsable", responsible); Row(review, "Provenance / vérification Steam", evidence); approve.Controls.Add(review); approve.Controls.Add(acquisition);
        modifyButton = Add(approve, "Modifier les sources", () => { if (receipt != null) throw new PublisherException("Un import existe déjà. Reprenez-le ou ouvrez une nouvelle opération, sans changer ses sources."); plan = null; page = 0; report.Clear(); return Task.CompletedTask; });
        importButton = Add(approve, "Enregistrer l'import local…", async () =>
        {
            var p = plan ?? throw new PublisherException("Contrôlez d'abord l'original.");
            if (receipt != null) throw new PublisherException("L'import est déjà enregistré.");
            if (!Confirm($"Enregistrer l'import du build {p.Inventory.Steam.BuildId} ?\r\n{p.Changes.Count} changements examinés.\r\nRapport : {p.Fingerprint}\r\nUne branche privée et un espace documentaire seront créés. Aucun envoi à Forgejo à cette étape.")) return;
            receipt = await service.Import(p, new(p.Fingerprint, responsible.Text, evidence.Text, acquisition.Checked), cancellation.Token); ShowReceipt();
        });
        baselineButton = Add(approve, "Publier la baseline sur Forgejo privé…", async () =>
        {
            var r = Receipt(); if (!Confirm($"Faire avancer upstream/steam et créer baseline/steam-{r.Plan.Inventory.Steam.BuildId} sur Forgejo privé ?\r\nCommit : {r.ImportCommit}\r\nmain et les anciennes baselines seront conservés.")) return;
            receipt = await service.PublishBaseline(r, r.ImportCommit, cancellation.Token); ShowReceipt(); page = 2;
        }); pages[1].Controls.Add(approve);
        var adapt = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        adapt.Controls.Add(Hint("L'adaptation crée un dossier complet de test isolé et une branche d'intégration. Les conflits doivent être résolus avec les outils du jeu. Aucun choix automatique entre vos archives et les nouvelles archives Steam."));
        adaptationButton = Add(adapt, "Préparer l'adaptation isolée…", async () => { if (!Confirm("Créer le dossier complet d'adaptation et y fusionner l'original ? Aucun fichier du client actif ne sera modifié.")) return; receipt = await service.StartAdaptation(Receipt(), cancellation.Token); ShowReceipt(); });
        Add(adapt, "Ouvrir le dossier d'adaptation", () => { var r = Receipt(); if (r.AdaptationBranch == null) throw new PublisherException("Préparez d'abord l'adaptation."); Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { SteamMaintenance.AdaptationDirectory(r.Plan) }, UseShellExecute = true }); return Task.CompletedTask; });
        resolutionButton = Add(adapt, "Enregistrer les résolutions et contrôler l'état", async () => { var r = Receipt(); if ((r.Conflicts?.Count ?? 0) != 0 && !Confirm("Avez-vous résolu les fichiers signalés ? Cette action enregistre uniquement ces chemins, sans choisir leur contenu à votre place.")) return; receipt = await service.StageResolutions(r, cancellation.Token); testedTree = await service.AdaptationTree(receipt, cancellation.Token); ResetTests(); ShowReceipt(); page = 3; report.AppendText("\r\nÉtat à tester : " + testedTree); }); pages[2].Controls.Add(adapt);
        var recipe = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        recipe.Controls.Add(Hint("Contrôlez l'état exact, réalisez les essais dans le dossier d'adaptation attribué, puis attestez les résultats. Ces cases ne lancent aucun jeu. Le retour après une interruption exige de contrôler l'état à nouveau."));
        reviewButton = Add(recipe, "Contrôler l'état à tester", async () => { testedTree = await service.AdaptationTree(Receipt(), cancellation.Token); ResetTests(); ShowReceipt(); report.AppendText("\r\nÉtat à tester : " + testedTree); });
        recipe.Controls.Add(clientTest); recipe.Controls.Add(multiplayer); recipe.Controls.Add(solo);
        var observations = new TextBox { Multiline = true, Height = 60, Width = 1000, ScrollBars = ScrollBars.Vertical, PlaceholderText = "Observations de recette et responsable des essais" }; recipe.Controls.Add(observations);
        recipeButton = Add(recipe, "Valider la recette et enregistrer l'adaptation…", async () => { if (testedTree == null) throw new PublisherException("Contrôlez l'état avant de lancer et attester les essais."); if (!Confirm("Attester ces essais et créer le commit d'adaptation pour l'état contrôlé ?")) return; receipt = await service.RecordTests(Receipt(), testedTree, responsible.Text, observations.Text, clientTest.Checked, multiplayer.Checked, solo.Checked, cancellation.Token); ShowReceipt(); });
        sendButton = Add(recipe, "Envoyer l'adaptation pour intégration…", async () => { var r = Receipt(); if (!Confirm($"Envoyer le commit {r.AdaptationCommit} sur sa branche d'intégration privée ?\r\nLe responsable pourra ensuite l'intégrer à main. Aucun paquet joueur n'est publié.")) return; receipt = await service.PublishAdaptation(r, r.AdaptationCommit ?? "", cancellation.Token); ShowReceipt(); }); pages[3].Controls.Add(recipe);
        root.Controls.Add(container, 0, 2); root.Controls.Add(report, 0, 3); Controls.Add(root); Controls.Add(status);
        FormClosing += (_, e) => { if (busy) { cancellation.Cancel(); e.Cancel = true; status.Text = "Arrêt demandé. Attendez la fin de l'opération ; les travaux partiels restent conservés."; } };
        FormClosed += (_, _) => cancellation.Dispose(); Render();
    }
    private static TableLayoutPanel Table() { var t = new TableLayoutPanel { AutoSize = true, MinimumSize = new(1180, 0), ColumnCount = 3 }; t.ColumnStyles.Add(new(SizeType.Absolute, 245)); t.ColumnStyles.Add(new(SizeType.Percent, 100)); t.ColumnStyles.Add(new(SizeType.Absolute, 50)); return t; }
    private static void Row(TableLayoutPanel table, string label, Control box) { var row = table.RowCount++; table.Controls.Add(new Label { Text = label, AutoSize = true }, 0, row); table.Controls.Add(box, 1, row); }
    private void Folder(TableLayoutPanel table, string label, TextBox box) { Row(table, label, box); var button = new Button { Text = "…", AutoSize = true }; button.Click += (_, _) => { using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) == DialogResult.OK) box.Text = d.SelectedPath; }; folderPickers.Add(button); table.Controls.Add(button, 2, table.RowCount - 1); }
    private static Label Hint(string text) => new() { Text = text, AutoSize = true, MaximumSize = new(1180, 0), Padding = new(0, 4, 0, 10) };
    private Button Add(Control parent, string text, Func<Task> action) { var b = new Button { Text = text, AutoSize = true }; b.Click += async (_, _) => await Run(action); actions.Add(b); parent.Controls.Add(b); return b; }
    private bool Confirm(string message) => MessageBox.Show(this, message, "Validation de l'opération précise", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
    private SteamMaintenanceReceipt Receipt() => receipt ?? throw new PublisherException("Enregistrez ou reprenez d'abord un import.");
    private void ResetTests() { clientTest.Checked = multiplayer.Checked = solo.Checked = false; }
    private async Task Run(Func<Task> action)
    {
        if (busy) return; busy = true; Render(); status.Text = "Opération en cours…";
        try { await action(); status.Text = "Étape terminée. Consultez le rapport avant de poursuivre."; }
        catch (Exception ex) { status.Text = ex is OperationCanceledException ? "Opération interrompue ; dossier et journal conservés." : "Bloqué : " + ex.Message; }
        finally { busy = false; Render(); }
    }
    private Task Resume()
    {
        using var d = new OpenFileDialog { Filter = "Opération Steam|steam-operation-*.json" }; if (d.ShowDialog(this) != DialogResult.OK) return Task.CompletedTask;
        var r = Json.Read<SteamMaintenanceReceipt>(d.FileName);
        if (Path.GetFullPath(d.FileName) != Path.GetFullPath(SteamMaintenance.ReceiptFile(r.Plan))) throw new PublisherException("Reprenez le journal depuis son emplacement d'origine.");
        receipt = r; plan = r.Plan; repository.Text = plan.Repository; original.Text = plan.Original; workspace.Text = plan.Workspace; testedTree = null; ResetTests(); page = r.AdaptationBranch != null ? 3 : r.Published ? 2 : 1; ShowReceipt(); return Task.CompletedTask;
    }
    private void ShowPlan()
    {
        var p = plan!; report.Text = $"Steam {p.Inventory.Steam.BuildId} — AppID {p.Inventory.Steam.AppId}\r\nOriginal précédent : {p.Upstream}\r\nmain retenu : {p.Main}\r\n{p.Inventory.Files.Count} fichiers contrôlés, {p.Changes.Count} différences. Rapport : {p.Fingerprint}\r\n\r\n" + string.Join("\r\n", p.Changes.Select(c => $"{c.Action}: {c.Path} ({c.Bytes:N0} octets)")) + "\r\n\r\nExclus de l'acquisition :\r\n" + string.Join("\r\n", p.Inventory.Excluded);
    }
    private void ShowReceipt()
    {
        var r = Receipt(); ShowPlan(); report.AppendText($"\r\n\r\nImport : {r.ImportCommit}\r\nQualification générée : {r.QualificationFile}\r\nJournal : {SteamMaintenance.ReceiptFile(r.Plan)}\r\nBaseline envoyée : {r.Published}\r\nAdaptation : {r.AdaptationBranch ?? "non préparée"}\r\n" + string.Join("\r\n", (r.Conflicts ?? []).Select(c => (r.ConflictsResolved ? "Résolution enregistrée : " : "Conflit à examiner : ") + c)) + $"\r\nCommit d'adaptation : {r.AdaptationCommit}\r\nAdaptation envoyée : {r.AdaptationPublished}\r\nmain n'est jamais modifié par cet assistant. L'intégration et la publication du patch restent distinctes.");
    }
    private void Render()
    {
        for (var i = 0; i < 4; i++) { pages[i].Visible = i == page; pages[i].Enabled = !busy; navigation[i].Enabled = !busy && (i == 0 || i == 1 && plan != null || i == 2 && receipt?.Published == true || i == 3 && receipt?.AdaptationBranch != null); }
        foreach (var b in actions) b.Enabled = !busy;
        repository.ReadOnly = original.ReadOnly = workspace.ReadOnly = plan != null;
        foreach (var picker in folderPickers) picker.Enabled = !busy && plan == null;
        if (analyzeButton != null) analyzeButton.Enabled = !busy && plan == null && receipt == null;
        if (modifyButton != null) modifyButton.Enabled = !busy && plan != null && receipt == null;
        if (importButton != null) importButton.Enabled = !busy && plan != null && receipt == null;
        if (baselineButton != null) baselineButton.Enabled = !busy && receipt is { ImportCommit.Length: > 0, Published: false };
        if (adaptationButton != null) adaptationButton.Enabled = !busy && receipt is { Published: true, AdaptationBranch: null };
        if (resolutionButton != null) resolutionButton.Enabled = !busy && receipt?.AdaptationBranch != null && receipt.AdaptationCommit == null;
        if (reviewButton != null) reviewButton.Enabled = !busy && receipt?.AdaptationBranch != null && receipt.AdaptationCommit == null;
        if (recipeButton != null) recipeButton.Enabled = !busy && testedTree != null && receipt?.AdaptationCommit == null;
        if (sendButton != null) sendButton.Enabled = !busy && receipt is { AdaptationCommit: not null, AdaptationPublished: false };
        RenderSteamCmd();
        heading.Text = new[] { "Examiner un original Steam contrôlé", "Valider l'import et publier la baseline privée", "Résoudre les conflits dans l'espace isolé", "Attester la recette et envoyer pour intégration" }[page];
    }
    internal void VerifyLayout(string directory)
    {
        PerformLayout(); if (navigation.Length != 4 || !repository.Enabled) throw new Exception("Assistant Steam indisponible.");
        if (downloadSteamButton!.Enabled || !checkSteamButton!.Enabled || publicBuild != null) throw new Exception("Le téléchargement exige une recherche Steam préalable.");
        using var bitmap = new Bitmap(Width, Height); DrawToBitmap(bitmap, new(0, 0, Width, Height)); bitmap.Save(Path.Combine(directory, "steam-maintenance.fixture.png"));
        using (var settings = new SteamCmdSettingsForm(steamSettings)) { settings.Show(this); settings.PerformLayout(); using var view = new Bitmap(settings.Width, settings.Height); settings.DrawToBitmap(view, new(0, 0, settings.Width, settings.Height)); view.Save(Path.Combine(directory, "steamcmd-settings.fixture.png")); settings.Close(); }
        var fixture = Path.Combine(Path.GetDirectoryName(directory)!, "steam-maintenance-ui-receipt.json");
        if (!File.Exists(fixture)) throw new Exception("Fixture de reprise Steam absente.");
        receipt = Json.Read<SteamMaintenanceReceipt>(fixture); plan = receipt.Plan; repository.Text = plan.Repository; original.Text = plan.Original; workspace.Text = plan.Workspace;
        page = 1; Render(); ShowReceipt(); PerformLayout();
        if (!repository.ReadOnly || folderPickers.Any(p => p.Enabled) || !navigation[2].Enabled || checkSteamButton.Enabled || steamSettingsButton!.Enabled) throw new Exception("Sources de l'opération non figées après reprise.");
        using var baselineView = new Bitmap(Width, Height); DrawToBitmap(baselineView, new(0, 0, Width, Height)); baselineView.Save(Path.Combine(directory, "steam-maintenance-baseline.fixture.png"));
        page = 3; Render(); PerformLayout();
        using var recipeView = new Bitmap(Width, Height); DrawToBitmap(recipeView, new(0, 0, Width, Height)); recipeView.Save(Path.Combine(directory, "steam-maintenance-recipe.fixture.png"));
        if (clientTest.Checked || multiplayer.Checked || solo.Checked || testedTree != null) throw new Exception("La reprise ne doit pas attester de nouveaux essais.");
    }
}
