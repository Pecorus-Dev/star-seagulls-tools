namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private Panel SourcesPage()
    {
        var panel = new Panel { AutoScroll = true }; var body = PageLayout(); body.Dock = DockStyle.Top; body.AutoSize = true; body.AutoSizeMode = AutoSizeMode.GrowAndShrink; body.RowStyles[2] = new(SizeType.Absolute, 130); body.MinimumSize = new(850, 600); panel.Controls.Add(body);
        var top = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
        top.Controls.Add(Hint("Mode dépôt Forgejo : choisissez la publication du jeu et sa baseline. Publisher recherche leur qualification dans les métadonnées du dépôt, puis prépare les fichiers du patch."));
        var connectionLine = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true }; connectionLine.Controls.Add(connectionStatus); connectionLine.Controls.Add(connectionSettingsLink); connectionSettingsLink.LinkClicked += async (_, _) => await Run(ConfigureForgejo); top.Controls.Add(connectionLine);
        top.Controls.Add(Hint("1. Publication Forgejo à préparer")); top.Controls.Add(releaseList); releasePreview.Height = 90; top.Controls.Add(releasePreview);
        releaseList.SelectedIndexChanged += (_, _) => { try { SelectRelease(); } catch (Exception ex) { refreshed = null; Edited(0); status.Text = "Sélection à vérifier : " + ex.Message; } };
        top.Controls.Add(inputState);
        top.Controls.Add(Hint("2. Baseline compatible de cette publication")); top.Controls.Add(baselineList); top.Controls.Add(baselineDetails); baselineList.SelectedIndexChanged += (_, _) => SelectBaseline();
        var advanced = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Visible = false };
        var technical = Table(); technical.Width = 1100;
        Field(technical, "repository", "Cache Git (réglages)", 0).ReadOnly = true;
        Field(technical, "baseline", "Commit de la baseline", 0).ReadOnly = true;
        Field(technical, "candidate", "Commit de la publication", 0).ReadOnly = true;
        Field(technical, "qualification", "Qualification retrouvée", 0).ReadOnly = true; fields["qualification"].TextChanged += (_, _) => UpdateBaselineDetails(); InternalField("input"); InternalField("proofMode");
        advanced.Controls.Add(technical); AddButton(advanced, "Importer une référence externe…", ImportPublisherInput); AddButton(advanced, "Importer un justificatif Steam externe…", ImportLegacyQualification); AddButton(advanced, "Utiliser la qualification du dépôt", UseRepositoryQualification); AddButton(advanced, "Revoir un tag de publication déplacé…", ReconfirmRelease);
        advanced.Controls.Add(Hint("La preuve est contrôlée contre l'inventaire effectif du commit original. Une ancienne préparation peut être reprise ; aucun dossier Steam local n'est requis. Configurez le cache Git dans Paramètres → Cache Git."));
        var details = new LinkLabel { Text = "Détails et justificatifs externes (optionnel)…", AutoSize = true }; details.LinkClicked += (_, _) => advanced.Visible = !advanced.Visible; top.Controls.Add(details); top.Controls.Add(advanced); body.Controls.Add(top, 0, 1);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true }; refreshPublications = AddButton(actions, "Actualiser les publications", RefreshForgejo);
        AddButton(actions, "Aide pour cette étape", () => { MessageBox.Show(this, "1. Utilisez le bouton de connexion du menu principal : il ouvre les identifiants si nécessaire, sinon il se connecte et charge les choix du dépôt.\r\n2. Choisissez une publication et sa baseline.\r\n3. Vérifier et continuer recherche la qualification versionnée, vérifie les tags et les fichiers Git LFS.\r\n\r\nGit Builder est un moyen de préparer le dépôt, pas une dépendance obligatoire de Publisher. Un justificatif externe peut compléter le dépôt dans les options avancées. Cet import JSON ne constitue pas un mode local autonome et requiert toujours les contenus Git.", "Publication et baseline", MessageBoxButtons.OK, MessageBoxIcon.Information); return Task.CompletedTask; });
        body.Controls.Add(actions, 0, 0); body.Controls.Add(sourceSummary, 0, 2); return panel;
    }
    private readonly Label inputState = new() { AutoSize = true, MaximumSize = new(1250, 0), Text = "Connectez-vous au dépôt pour charger les publications et les baselines disponibles." };
    private RepositoryProof? repositoryProof;
    private string? qualificationStamp;
    private TextBox InternalField(string name)
    {
        var field = new TextBox { ReadOnly = true }; fields[name] = field;
        field.TextChanged += (_, _) => { if (name == "repository") refreshed = null; Edited(0); };
        return field;
    }
    private string SourceSettingsFile => Path.Combine(store.Directory, "source-settings.json");
    private Task ConfigureSourceCache()
    {
        using var dialog = new SourceCacheForm(fields["repository"].Text);
        if (dialog.ShowDialog(this) != DialogResult.OK) return Task.CompletedTask;
        fields["repository"].Text = dialog.Repository;
        repositoryProof = null;
        store.Materialize("source-settings.json", Json.Bytes(new SourceCacheSettings(dialog.Repository)));
        sourceSummary.Text = "Cache Git configuré. Actualisez les publications. Aucun checkout, pull ou changement des fichiers du jeu effectué.";
        return Task.CompletedTask;
    }
    private Task ImportPublisherInput()
    {
        using var dialog = new OpenFileDialog { Title = "Référence qualifiée externe (Git Builder ou autre outil compatible)", Filter = "Référence qualifiée|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return Task.CompletedTask;
        StorePublisherInput(dialog.FileName); return Task.CompletedTask;
    }
    private void StorePublisherInput(string path)
    {
        var input = PublisherInputs.Read(path); var bytes = Json.Bytes(input); var hash = Json.Hash(bytes);
        var directory = Path.Combine(store.Directory, "inputs"); SafePaths.RejectLinks(directory); Directory.CreateDirectory(directory);
        var destination = SafePaths.Under(directory, hash + ".json");
        if (File.Exists(destination) && Json.FileHash(destination) != hash) throw new PublisherException("Une référence locale conservée a été altérée. Examen requis.");
        if (!File.Exists(destination)) File.WriteAllBytes(destination, bytes);
        fields["proofMode"].Text = "external";
        if (draft.Release?.Release.Tag == input.ReleaseTag) ApplyPublisherInput(destination, input); else TrySelectInput();
        inputState.Text = "Référence importée pour " + input.ReleaseTag + ". Choisissez cette publication ; les tags et contenus seront vérifiés avant préparation.";
    }
    private void TrySelectInput()
    {
        if (draft.Release == null) return;
        if (fields["proofMode"].Text != "external") { inputState.Text = "La qualification sera recherchée directement dans le dépôt. Aucun import externe n'est requis."; return; }
        var directory = Path.Combine(store.Directory, "inputs");
        if (!Directory.Exists(directory)) return;
        SafePaths.RejectLinks(directory);
        var paths = Directory.EnumerateFiles(directory, "*.json").Take(1001).ToList();
        if (paths.Count > 1000) throw new PublisherException("Trop de références locales. Archivez les références inutiles avant de continuer.");
        var matching = paths.Select(path =>
        {
            if (Path.GetFileNameWithoutExtension(path) != Json.FileHash(path)) throw new PublisherException("Une référence locale conservée a été altérée. Réimportez sa source contrôlée après examen.");
            return (Path: path, Input: PublisherInputs.Read(path));
        }).Where(x => x.Input.ReleaseTag == draft.Release.Release.Tag).ToList();
        if (matching.Count == 0) { inputState.Text = "Aucune référence externe pour ce tag. La qualification sera recherchée dans le dépôt lors de la vérification."; return; }
        var saved = matching.SingleOrDefault(x => x.Path == fields["input"].Text);
        if (saved.Input != null) { ApplyPublisherInput(saved.Path, saved.Input); return; }
        if (matching.Count > 1) { inputState.Text = "Plusieurs références pour cette publication. Importez explicitement celle à utiliser, ou choisissez une baseline puis chargez sa preuve dans les options avancées."; return; }
        ApplyPublisherInput(matching[0].Path, matching[0].Input);
    }
    private void ApplyPublisherInput(string path, PublisherInput input)
    {
        if (draft.Release?.Release.Tag != input.ReleaseTag) return;
        var wanted = PublisherInputs.Baseline(input);
        if (refreshed == null || !BaselineChoices.From(refreshed).Contains(wanted)) { inputState.Text = "Référence importée, mais baseline absente ou changée dans la liste actuelle. Actualisez Forgejo."; return; }
        var before = loading; loading = true;
        try
        {
            draft.Baseline = wanted; baselineList.SelectedItem = baselineList.Items.Cast<BaselineSelection>().SingleOrDefault(b => b == wanted);
            fields["baseline"].Text = wanted.Commit; fields["candidate"].Text = input.CandidateCommit; fields["input"].Text = path;
            fields["proofMode"].Text = "external"; repositoryProof = null;
            fields["qualification"].Text = store.Materialize("input-qualification-" + Json.Hash(Json.Bytes(input.Steam)) + ".json", Json.Bytes(input.Steam));
        }
        finally { loading = before; }
        Edited(0); UpdateBaselineDetails(); inputState.Text = $"Référence Git Builder : {input.ReleaseTag} → {input.BaselineTag}, Steam {input.Steam.BuildId}. Contrôles à effectuer.";
    }
    private Task ImportLegacyQualification()
    {
        var path = SelectFile("Ancienne preuve Steam qualifiée (option avancée)"); if (path == null) return Task.CompletedTask;
        var proof = Json.Read<SteamQualification>(path); PublisherInputs.RequireQualification(proof);
        repositoryProof = null; fields["proofMode"].Text = "external"; fields["input"].Clear(); fields["qualification"].Text = store.Materialize("imported-qualification-" + Json.Hash(Json.Bytes(proof)) + ".json", Json.Bytes(proof));
        UpdateBaselineDetails(); inputState.Text = "Ancienne preuve importée. Choisissez sa baseline et une publication Forgejo ; les contenus seront vérifiés."; return Task.CompletedTask;
    }
    private void VerifyInputBinding(RefreshedSources references, PinnedSources pins)
    {
        if (string.IsNullOrWhiteSpace(fields["input"].Text)) return; // Controlled migration of an existing qualified draft.
        var input = PublisherInputs.Read(fields["input"].Text);
        PublisherInputs.VerifyBinding(input, references, draft.Release ?? throw new PublisherException("Choisissez la publication liée à la référence."), pins);
        if (Json.Hash(Json.Bytes(input.Steam)) != Json.Hash(Json.Bytes(Json.Read<SteamQualification>(fields["qualification"].Text)))) throw new PublisherException("La preuve importée ne correspond plus à la référence Git Builder.");
    }
    private Task UseRepositoryQualification()
    {
        repositoryProof = null; fields["proofMode"].Text = "repository"; fields["input"].Clear(); fields["qualification"].Clear();
        inputState.Text = "Qualification du dépôt sélectionnée. Vérifiez la publication et la baseline pour continuer."; UpdateBaselineDetails(); return Task.CompletedTask;
    }
    private async Task LoadRepositoryQualification(GitSource source, PinnedSources pins, RefreshedSources references)
    {
        repositoryProof = null;
        var found = await Task.Run(() => RepositoryQualifications.Find(source, pins.BaselineCommit, pins.CandidateCommit, references));
        if (found == null) throw new PublisherException("Le tag de baseline existe, mais sa qualification Steam n'est pas disponible dans cette publication ou dans le catalogue publisher-metadata du dépôt. Un inventaire et un appmanifest seuls ne suffisent pas. Faites qualifier cette base et enregistrer son justificatif ; Git Builder reste facultatif. Un justificatif existant peut aussi être importé dans les options avancées.");
        var before = loading; loading = true;
        try { fields["qualification"].Text = store.Materialize("repository-qualification-" + Json.Hash(Json.Bytes(found.Qualification)) + ".json", Json.Bytes(found.Qualification)); }
        finally { loading = before; }
        repositoryProof = found; inputState.Text = "Qualification retrouvée dans le dépôt : Steam " + found.Qualification.BuildId + ". Inventaire à contrôler.";
        sourceSummary.AppendText($"\r\nQualification versionnée : {found.MetadataCommit}\r\n{found.Path}"); UpdateBaselineDetails();
    }
    private void RecheckRepositoryQualification(GitSource source, RefreshedSources references, PinnedSources pins)
    {
        if (repositoryProof == null) return;
        var current = RepositoryQualifications.Find(source, pins.BaselineCommit, pins.CandidateCommit, references);
        if (current?.Fingerprint != repositoryProof.Fingerprint) throw new PublisherException("La qualification du dépôt a changé depuis la vérification. Revenez aux sources pour l'examiner.");
    }
    private string QualificationStamp() => Json.Hash(Json.Bytes(new { proof = Json.FileHash(fields["qualification"].Text), input = string.IsNullOrWhiteSpace(fields["input"].Text) ? null : Json.FileHash(fields["input"].Text) }));
    private void CheckQualificationUnchanged()
    {
        if (qualificationStamp == null || !File.Exists(fields["qualification"].Text) || QualificationStamp() != qualificationStamp) throw new PublisherException("La référence qualifiée a changé ou n'a pas été vérifiée. Revenez à l'étape Publication et baseline.");
    }
}

internal sealed record SourceCacheSettings(string Repository);
internal sealed class SourceCacheForm : PublisherWindow
{
    private readonly TextBox repository = new() { Width = 850 };
    public string Repository => repository.Text.Trim();
    internal SourceCacheForm(string current)
    {
        Text = "Cache Git de Publisher"; Width = 980; Height = 350; MinimumSize = new(850, 330); StartPosition = FormStartPosition.CenterParent; repository.Text = current;
        var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, AutoScroll = true, WrapContents = false, Padding = new(18) };
        body.Controls.Add(new Label { AutoSize = true, MaximumSize = new(850, 0), Text = "Dépôt local utilisé pour récupérer et lire les commits Forgejo et les contenus Git LFS. Publisher ne publie jamais les modifications non committées de ce dossier. Le jeu Steam original se gère dans Git Builder." }); body.Controls.Add(repository);
        var browse = new Button { Text = "Choisir le dépôt/cache Git…", AutoSize = true }; browse.Click += (_, _) => { using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) == DialogResult.OK) repository.Text = d.SelectedPath; }; body.Controls.Add(browse);
        var status = new Label { AutoSize = true, MaximumSize = new(850, 0) }; var save = new Button { Text = "Enregistrer", AutoSize = true };
        save.Click += (_, _) => { try { if (new GitSource(Repository).Origin != GitSource.GameOrigin) throw new PublisherException("Ce dépôt ne correspond pas au Forgejo privé du jeu."); DialogResult = DialogResult.OK; } catch (Exception ex) { status.Text = ex.Message; } }; body.Controls.Add(save); body.Controls.Add(status); Controls.Add(body);
    }
}
