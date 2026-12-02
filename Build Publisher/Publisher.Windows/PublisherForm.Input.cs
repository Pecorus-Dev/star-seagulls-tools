namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private Panel SourcesPage()
    {
        var panel = new Panel { AutoScroll = true }; var body = Vertical(); body.Padding = new(0, 0, 16, 0); panel.Controls.Add(body);
        body.Controls.Add(Hint("Sélectionnez la baseline et la version modifiée à comparer."));
        AddSourceChoices(body);
        AddExperimentalChoice(body);
        releaseList.SelectedIndexChanged += (_, _) => { try { SelectRelease(); } catch (Exception ex) { refreshed = null; Edited(0); status.Text = "Sélection à vérifier : " + ex.Message; } };
        baselineList.SelectedIndexChanged += (_, _) => SelectBaseline();
        body.Controls.Add(inputState);
        var advanced = Vertical(); advanced.Visible = false; var technical = Table(); technical.MinimumSize = new(1110, 0);
        Field(technical, "repository", "Cache Git (réglages)", 0).ReadOnly = true; Field(technical, "baseline", "Identité de la baseline", 0).ReadOnly = true; Field(technical, "candidate", "Identité de la version", 0).ReadOnly = true;
        Field(technical, "qualification", "Qualification retenue", 0).ReadOnly = true; fields["qualification"].TextChanged += (_, _) => UpdateBaselineDetails(); InternalField("input"); InternalField("proofMode");
        Field(technical, "snapshotStore", "Instantanés privés hors Git", 0, "folder"); fields["snapshotStore"].TextChanged += (_, _) => { if (!loading) localApproval.Checked = false; };
        advanced.Controls.Add(technical); AddButton(advanced, "Importer une référence externe…", ImportPublisherInput); AddButton(advanced, "Importer un justificatif Steam du dépôt…", ImportLegacyQualification); AddButton(advanced, "Utiliser la qualification du dépôt", UseRepositoryQualification); AddButton(advanced, "Revoir un tag de publication déplacé…", ReconfirmRelease);
        var details = new LinkLabel { Text = "Détails techniques et dépannage (facultatif)…", AutoSize = true }; details.LinkClicked += (_, _) => advanced.Visible = !advanced.Visible; body.Controls.Add(details); body.Controls.Add(advanced);
        var actions = new FlowLayoutPanel { AutoSize = true }; refreshPublications = AddButton(actions, "Actualiser les choix Forgejo", RefreshForgejo); body.Controls.Add(actions);
        sourceSummary.Dock = DockStyle.None; sourceSummary.Size = new(1110, 150); body.Controls.Add(sourceSummary); return panel;
    }
    private readonly Label inputState = new() { AutoSize = true, MaximumSize = new(1250, 0), Text = "Sélectionnez les sources à comparer. Suivant lance leurs vérifications." };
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
        if (ConnectionLocked) throw new PublisherException("Revenez à la connexion avant de modifier le cache Git.");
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
        fields["experimentMode"].Clear(); experimentApprovalKey = null;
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
        fields["experimentMode"].Clear(); experimentApprovalKey = null;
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
        fields["experimentMode"].Clear(); experimentApprovalKey = null;
        repositoryProof = null; fields["proofMode"].Text = "repository"; fields["input"].Clear(); fields["qualification"].Clear();
        inputState.Text = "Qualification du dépôt sélectionnée. Vérifiez la publication et la baseline pour continuer."; UpdateBaselineDetails(); return Task.CompletedTask;
    }
    private async Task LoadRepositoryQualification(GitSource source, PinnedSources pins, RefreshedSources references)
    {
        repositoryProof = null;
        var found = await Task.Run(() => RepositoryQualifications.Find(source, pins.BaselineCommit, pins.CandidateCommit, references));
        if (found == null) throw new PublisherException("Cette baseline est identifiée, mais sa référence Steam n'est pas encore vérifiée. Pour examiner un paquet local, choisissez « Préparer un essai privé… » à cette étape. La publication restera bloquée. Un justificatif contrôlé peut aussi être retrouvé dans le dépôt ou importé dans les détails techniques.");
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
        if (ExperimentSelected)
        {
            if (!ExperimentActive) throw new PublisherException("Confirmez à nouveau l'essai privé pour ces sources, à l'étape Sélection des sources.");
            return;
        }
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
