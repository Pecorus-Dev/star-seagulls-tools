using System.Security.Cryptography;

namespace StarSeagulls.Publisher.Windows;

public sealed class PublisherForm : Form
{
    private readonly Dictionary<string, TextBox> fields = [];
    private readonly BindingSource rows = new();
    private readonly TableLayoutPanel inputs = new() { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3 };
    private readonly TextBox summary = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill };
    private readonly FlowLayoutPanel actions = new() { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true };
    private readonly Button prepare = new() { Text = "Préparer le paquet", AutoSize = true, Enabled = false };
    private readonly Button beta = new() { Text = "Publier beta…", AutoSize = true, Enabled = false };
    private readonly Button stable = new() { Text = "Promouvoir stable…", AutoSize = true, Enabled = false };
    private readonly Label status = new() { Text = "Sélectionnez des commits figés. Aucune modification du jeu actif.", Dock = DockStyle.Fill, AutoSize = true };
    private Builder.Analysis? analysis;
    private string? packageDirectory;
    private readonly Builder builder = new();
    private readonly CancellationTokenSource cancellation = new();

    public PublisherForm()
    {
        Text = "Star Seagulls — Build Publisher"; Width = 1200; Height = 920; MinimumSize = new(900, 700); AutoScaleMode = AutoScaleMode.Dpi;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new(12) };
        layout.RowStyles.Add(new(SizeType.AutoSize)); layout.RowStyles.Add(new(SizeType.Percent, 100)); layout.RowStyles.Add(new(SizeType.AutoSize)); layout.RowStyles.Add(new(SizeType.AutoSize));
        var title = new Label { Text = "Préparer → vérifier → beta → recette Launcher → stable", AutoSize = true, Font = new(Font, FontStyle.Bold), Margin = new(0, 0, 0, 12) }; layout.Controls.Add(title);
        inputs.ColumnStyles.Add(new(SizeType.Absolute, 190)); inputs.ColumnStyles.Add(new(SizeType.Percent, 100)); inputs.ColumnStyles.Add(new(SizeType.Absolute, 45));
        AddField(inputs, "repository", "Dépôt privé Git", "", "folder");
        AddField(inputs, "baseline", "Référence Steam Git", "baseline/original-2026-11-24");
        AddField(inputs, "candidate", "Commit/tag candidat", "");
        AddField(inputs, "qualification", "Qualification Steam", "", "file");
        AddField(inputs, "rules", "Classement des fichiers", "", "file");
        AddField(inputs, "previous", "Manifeste précédent", "", "file");
        AddField(inputs, "version", "Version cible", "");
        AddField(inputs, "build", "Build client croissant", "1");
        AddField(inputs, "launcher", "Build minimal du launcher", "1");
        AddField(inputs, "notes", "Notes françaises", "", "file");
        AddField(inputs, "output", "Dossier privé des paquets", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSeagullsPublisher", "packages"), "folder");
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        body.ColumnStyles.Add(new(SizeType.Percent, 48)); body.ColumnStyles.Add(new(SizeType.Percent, 52));
        var sourcePanel = new Panel { Dock = DockStyle.Fill, AutoScroll = true }; sourcePanel.Controls.Add(inputs); body.Controls.Add(sourcePanel, 0, 0);
        var results = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        results.RowStyles.Add(new(SizeType.Percent, 60)); results.RowStyles.Add(new(SizeType.Percent, 40)); body.Controls.Add(results, 1, 0); layout.Controls.Add(body, 0, 1);
        var grid = new DataGridView { Dock = DockStyle.Fill, ReadOnly = true, AutoGenerateColumns = true, DataSource = rows, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, RowHeadersVisible = false, AccessibleName = "Rapport des différences" };
        results.Controls.Add(grid, 0, 0); results.Controls.Add(summary, 0, 1);
        Button Button(string text, Func<Task> action) { var button = new Button { Text = text, AutoSize = true }; button.Click += async (_, _) => await Run(action); actions.Controls.Add(button); return button; }
        Button("Charger une session…", () => { var file = SelectFile(); if (file != null) LoadRequest(Json.Read<BuildRequest>(file)); return Task.CompletedTask; });
        Button("Enregistrer la session…", () => { using var dialog = new SaveFileDialog { Filter = "JSON|*.json", FileName = "publisher-session.json" }; if (dialog.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(dialog.FileName, Json.Bytes(Request())); return Task.CompletedTask; });
        Button("Inventorier la base…", Inventory);
        Button("Analyser", Analyze);
        prepare.Click += async (_, _) => await Run(Prepare); actions.Controls.Add(prepare);
        Button("Ouvrir/vérifier un paquet…", OpenPackage);
        Button("Exporter le rapport…", () => { if (analysis == null) throw new PublisherException("Analyse requise."); using var dialog = new SaveFileDialog { Filter = "JSON|*.json", FileName = "rapport-prive.json" }; if (dialog.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(dialog.FileName, Json.Bytes(analysis.Report)); return Task.CompletedTask; });
        beta.Click += async (_, _) => await Run(() => Publish("beta")); stable.Click += async (_, _) => await Run(() => Publish("stable")); actions.Controls.Add(beta); actions.Controls.Add(stable);
        layout.Controls.Add(actions, 0, 2); layout.Controls.Add(status, 0, 3); Controls.Add(layout);
        FormClosing += (_, _) => cancellation.Cancel();
    }
    private void AddField(TableLayoutPanel panel, string name, string label, string initial, string? picker = null)
    {
        var row = panel.RowCount++; var box = new TextBox { Text = initial, Dock = DockStyle.Fill, AccessibleName = label }; fields[name] = box;
        panel.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row); panel.Controls.Add(box, 1, row);
        box.TextChanged += (_, _) => { analysis = null; prepare.Enabled = false; };
        if (picker == null) return;
        var button = new Button { Text = "…", AccessibleName = "Parcourir : " + label, Dock = DockStyle.Fill }; button.Click += (_, _) =>
        {
            if (picker == "file") { var path = SelectFile(); if (path != null) box.Text = path; }
            else { using var dialog = new FolderBrowserDialog(); if (dialog.ShowDialog(this) == DialogResult.OK) box.Text = dialog.SelectedPath; }
        }; panel.Controls.Add(button, 2, row);
    }
    private string? SelectFile(string title = "Sélectionner un fichier") { using var d = new OpenFileDialog { Title = title, Filter = "Tous les fichiers|*.*" }; return d.ShowDialog(this) == DialogResult.OK ? d.FileName : null; }
    private BuildRequest Request() => new(fields["repository"].Text, fields["baseline"].Text, fields["candidate"].Text, fields["qualification"].Text, fields["rules"].Text,
        string.IsNullOrWhiteSpace(fields["previous"].Text) ? null : fields["previous"].Text, fields["version"].Text, long.Parse(fields["build"].Text), long.Parse(fields["launcher"].Text), fields["notes"].Text, fields["output"].Text);
    private void LoadRequest(BuildRequest r)
    {
        var values = new[] { r.Repository, r.BaselineRef, r.CandidateRef, r.QualificationFile, r.RulesFile, r.PreviousManifest ?? "", r.Version, r.Build.ToString(), r.MinLauncherBuild.ToString(), r.NotesFile, r.OutputRoot };
        foreach (var pair in fields.Keys.Zip(values)) fields[pair.First].Text = pair.Second;
    }
    // Automated UI workflow check: no publication, uses the same form actions and bindings as the buttons.
    internal async Task VerifyFixtureSession(string session)
    {
        LoadRequest(Json.Read<BuildRequest>(session)); await Analyze();
        if (!prepare.Enabled || rows.Count == 0 || analysis == null) throw new PublisherException("Rapport ou état de préparation invalide.");
        await Prepare();
        if (packageDirectory == null || !beta.Enabled || !stable.Enabled || prepare.Enabled || string.IsNullOrWhiteSpace(summary.Text)) throw new PublisherException("État d'interface après préparation invalide.");
        PackageVerifier.Verify(packageDirectory);
    }
    private async Task Run(Func<Task> action)
    {
        actions.Enabled = false; inputs.Enabled = false; UseWaitCursor = true; status.Text = "Opération en cours…";
        try { await action(); status.Text = "Opération terminée. Consultez le rapport et les prérequis."; }
        catch (Exception ex) { status.Text = "Bloqué : " + ex.Message; MessageBox.Show(this, ex.Message, "Publisher — action bloquée", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        finally { if (!IsDisposed) { actions.Enabled = true; inputs.Enabled = true; UseWaitCursor = false; } }
    }
    private async Task Inventory()
    {
        var source = new GitSource(fields["repository"].Text); var reference = fields["baseline"].Text;
        var snapshot = await Task.Run(() => source.Inspect(reference));
        summary.Text = $"Base : {snapshot.Commit}\r\nInventaire SHA-256 : {snapshot.InventorySha256}\r\n{snapshot.Files.Count} fichiers\r\nNON QUALIFIÉ : l'inventaire seul ne prouve ni le build Steam ni la propreté de la base. Fournir preuves indépendantes et identifiants réels de dépôts.";
        using var dialog = new SaveFileDialog { Filter = "JSON|*.json", FileName = "baseline-inventory.private.json" };
        if (dialog.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(dialog.FileName, Json.Bytes(snapshot));
    }
    private async Task Analyze()
    {
        analysis = null; prepare.Enabled = false;
        var request = Request(); analysis = await Task.Run(() => builder.Analyze(request)); rows.DataSource = analysis.Report.Differences;
        summary.Text = $"Base : {analysis.Baseline.Commit}\r\nCandidat : {analysis.Candidate.Commit}\r\nPatch complet : {analysis.Manifest.Files.Count} fichiers, {analysis.Report.DownloadBytes:N0} octets\r\n" +
            (analysis.Report.Blockers.Count == 0 ? "Préparation locale possible. Publication : contrat commun, confiance, compatibilité et validation du paquet encore requis." : string.Join("\r\n", analysis.Report.Blockers));
        prepare.Enabled = analysis.Report.Blockers.Count == 0;
    }
    private async Task Prepare()
    {
        var current = analysis ?? throw new PublisherException("Nouvelle analyse requise."); var output = fields["output"].Text;
        var package = await Task.Run(() => builder.Prepare(current, output)); packageDirectory = package.Directory; beta.Enabled = stable.Enabled = true;
        summary.AppendText($"\r\nPaquet préparé : {package.Directory}\r\nManifeste SHA-256 : {package.ManifestSha256}\r\nAucune publication effectuée."); prepare.Enabled = false;
    }
    private async Task OpenPackage()
    {
        using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) != DialogResult.OK) return;
        var manifest = await Task.Run(() => PackageVerifier.Verify(d.SelectedPath)); packageDirectory = d.SelectedPath; beta.Enabled = stable.Enabled = true;
        summary.Text = $"Paquet vérifié : {manifest.Version} / build {manifest.Build}\r\n{Json.FileHash(Path.Combine(packageDirectory, "manifest.json"))}\r\nLa vérification locale ne vaut pas recette Launcher ni publication."; rows.DataSource = manifest.Files;
    }
    private async Task Publish(string channel)
    {
        var directory = packageDirectory ?? throw new PublisherException("Ouvrir un paquet vérifié.");
        var configPath = SelectFile("Prérequis adoptés et accès privés (PublicationSettings JSON)"); if (configPath == null) return;
        var config = Json.Read<PublicationSettings>(configPath);
        var adoption = Json.Read<Adoption>(config.AdoptionFile); var approval = Json.Read<PublicationApproval>(config.ApprovalFile);
        var acceptance = config.AcceptanceFile == null ? null : Json.Read<Acceptance>(config.AcceptanceFile);
        var receipt = config.BetaReceiptFile == null ? null : Json.Read<PublicationReceipt>(config.BetaReceiptFile);
        ProtectKey(config.SigningKeyFile, directory); ProtectKey(config.SshKeyFile, directory);
        ProtectKey(config.SigningKeyFile, fields["output"].Text); ProtectKey(config.SshKeyFile, fields["output"].Text);
        var manifest = await Task.Run(() => PackageVerifier.Verify(directory)); var hash = Json.FileHash(Path.Combine(directory, "manifest.json"));
        if (approval.ManifestSha256 != hash || approval.Channel != channel) throw new PublisherException("Le fichier d'approbation ne vise pas ce paquet/canal.");
        if (MessageBox.Show(this, $"Publier réellement sur le site Star Seagulls ?\r\nCanal : {channel}\r\nVersion : {manifest.Version} / build {manifest.Build}\r\nManifeste : {hash}\r\nValidation : {approval.ApprovedBy}\r\nLes prérequis documentés doivent être adoptés et prouvés.", "Validation du paquet précis", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        using var key = ECDsa.Create(); key.ImportFromPem(File.ReadAllText(config.SigningKeyFile));
        using var transport = new SshHttpsTransport(config.SshKeyFile);
        var result = await new PublicationService().Publish(directory, channel, approval.Revision, DateTimeOffset.UtcNow.AddHours(12), config.ContractFile, adoption, approval, key, transport, acceptance, receipt, cancellation.Token);
        summary.AppendText($"\r\nAnnonce {result.Channel} confirmée : {result.IndexSha256}");
    }
    private static void ProtectKey(string key, string directory)
    {
        var full = Path.GetFullPath(key); SafePaths.RejectLinks(full);
        var current = Path.GetDirectoryName(full);
        while (current != null) { if (Directory.Exists(Path.Combine(current, ".git")) || File.Exists(Path.Combine(current, ".git"))) throw new PublisherException("Les clés doivent rester hors de tout dépôt Git."); current = Path.GetDirectoryName(current); }
        if (Path.GetRelativePath(directory, full) is var relative && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar) && !Path.IsPathRooted(relative)) throw new PublisherException("Clé interdite dans le paquet.");
    }
}

public sealed record PublicationSettings(string ContractFile, string AdoptionFile, string ApprovalFile, string SigningKeyFile, string SshKeyFile, string? AcceptanceFile, string? BetaReceiptFile);
