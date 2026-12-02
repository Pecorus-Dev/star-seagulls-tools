namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly SourceModeSelector baselineModeChoice = new() { AccessibleName = "Origine de la baseline" };
    private readonly SourceModeSelector candidateModeChoice = new() { AccessibleName = "Origine de la version modifiée" };
    private readonly CheckBox localApproval = new() { AutoSize = true, MaximumSize = new(1150, 0), Text = "Je confirme la capture de ces dossiers locaux prêts à être utilisés, y compris leurs modifications non committées s'il s'agit de dossiers de travail." };
    private Panel baselineRemotePanel = null!, baselineLocalPanel = null!, candidateRemotePanel = null!, candidateLocalPanel = null!;
    private PreparedSourcePair? preparedPair;
    private bool BaselineFromRepository => !fields.TryGetValue("baselineMode", out var mode) || mode.Text != "local";
    private bool CandidateFromRepository => !fields.TryGetValue("candidateMode", out var mode) || mode.Text != "local";
    private bool NeedsRepository => BaselineFromRepository || CandidateFromRepository;
    private bool HasLocalSource => !BaselineFromRepository || !CandidateFromRepository;
    private sealed record PreparedSourcePair(IContentSource Baseline, IContentSource Candidate, Snapshot Original, Snapshot Modified, SteamQualification Qualification, SourceProvenance Provenance);
    private static FlowLayoutPanel Vertical() => new() { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
    private static Control SourceGroup(string title, params Control[] children)
    {
        var box = new GroupBox { Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new(1170, 0), Padding = new(12, 16, 12, 24) };
        var body = Vertical(); box.Controls.Add(body); body.Controls.AddRange(children); return box;
    }
    private void AddOriginChoices(Control parent)
    {
        var original = SourceGroup("Original de référence — baseline", baselineModeChoice); original.MinimumSize = new(850, 0);
        var modified = SourceGroup("Version modifiée à distribuer", candidateModeChoice); modified.MinimumSize = new(850, 0);
        parent.Controls.Add(original); parent.Controls.Add(modified);
    }
    private void AddSourceChoices(Control parent)
    {
        InternalField("baselineMode"); InternalField("candidateMode");
        baselineRemotePanel = Vertical(); baselineRemotePanel.Controls.Add(baselineList); baselineList.MinimumSize = new(1110, 0); baselineRemotePanel.Controls.Add(baselineDetails);
        candidateRemotePanel = Vertical(); candidateRemotePanel.Controls.Add(releaseList); releaseList.MinimumSize = new(1110, 0); releasePreview.Width = 1110; releasePreview.Height = 90; candidateRemotePanel.Controls.Add(releasePreview);
        baselineLocalPanel = Vertical(); var originalTable = Table(); originalTable.MinimumSize = new(1110, 0); Field(originalTable, "baselineLocal", "Dossier original local", 0, "folder"); Field(originalTable, "localQualification", "Qualification locale", 0, "file"); baselineLocalPanel.Controls.Add(originalTable);
        AddButton(baselineLocalPanel, "Exporter l'inventaire pour qualification…", ExportLocalInventory);
        baselineLocalPanel.Controls.Add(Hint("Un dossier complet et une qualification liée à ses empreintes sont requis. Exporter un inventaire ne certifie pas l'origine Steam."));
        candidateLocalPanel = Vertical(); var candidateTable = Table(); candidateTable.MinimumSize = new(1110, 0); Field(candidateTable, "candidateLocal", "Version modifiée locale", 0, "folder"); candidateLocalPanel.Controls.Add(candidateTable);
        candidateLocalPanel.Controls.Add(Hint("Publisher fige une copie privée contrôlée avant les calculs. Le dossier de travail reste intact ; les pointeurs LFS sans contenu sont refusés."));
        parent.Controls.Add(SourceGroup("Original de référence — baseline", baselineRemotePanel, baselineLocalPanel));
        parent.Controls.Add(SourceGroup("Version modifiée à distribuer", candidateRemotePanel, candidateLocalPanel));
        parent.Controls.Add(localApproval);
        void Change(bool original)
        {
            if (loading) return;
            fields[original ? "baselineMode" : "candidateMode"].Text = (original ? baselineModeChoice : candidateModeChoice).SelectedIndex == 1 ? "local" : "forgejo";
            if (fields.TryGetValue("experimentMode", out var experiment)) experiment.Clear();
            experimentApprovalKey = null;
            originsAccepted = false; refreshed = null; verifiedConnectionTarget = null;
            localApproval.Checked = false; if (!original && !CandidateFromRepository) { draft.Release = null; UpdateNotesOrigin(); }
            if (HasLocalSource) { fields["input"].Clear(); }
            inputState.Text = HasLocalSource ? "Choisissez les sources et confirmez la capture des dossiers locaux." : "Choisissez la baseline et la publication à comparer.";
            Edited(0);
        }
        baselineModeChoice.SelectedIndexChanged += (_, _) => Change(true); candidateModeChoice.SelectedIndexChanged += (_, _) => Change(false);
        foreach (var name in new[] { "baselineLocal", "candidateLocal", "localQualification" }) fields[name].TextChanged += (_, _) => { if (!loading) localApproval.Checked = false; };
        localApproval.CheckedChanged += (_, _) => { if (!loading) Edited(0); };
    }
    private void RenderSourceModes()
    {
        if (baselineRemotePanel == null) return;
        var previous = loading; loading = true;
        baselineModeChoice.SelectedIndex = BaselineFromRepository ? 0 : 1; candidateModeChoice.SelectedIndex = CandidateFromRepository ? 0 : 1; loading = previous;
        baselineRemotePanel.Visible = BaselineFromRepository; baselineLocalPanel.Visible = !BaselineFromRepository; candidateRemotePanel.Visible = CandidateFromRepository; candidateLocalPanel.Visible = !CandidateFromRepository; localApproval.Visible = HasLocalSource;
        baselineModeChoice.Enabled = candidateModeChoice.Enabled = !busy && draft.Step == 0 && sourceStage == 0;
        if (fields.TryGetValue("snapshotStore", out var field)) field.ReadOnly = busy || draft.Step != 0 || sourceStage != 2;
    }
    private async Task ExportLocalInventory()
    {
        var localRoot = fields["baselineLocal"].Text;
        var files = await Task.Run(() => FrozenDirectorySource.Inventory(localRoot, ct: cancellation.Token)); var hash = FrozenDirectorySource.InventoryHash(files);
        using var dialog = new SaveFileDialog { Filter = "Inventaire privé|*.json", FileName = "local-baseline-inventory.private.json", InitialDirectory = store.Directory };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        foreach (var root in new[] { fields["baselineLocal"].Text, fields["candidateLocal"].Text }.Where(p => !string.IsNullOrWhiteSpace(p)))
        { var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(dialog.FileName)); if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar)) throw new PublisherException("L'inventaire doit être enregistré hors des dossiers sources."); }
        SafePaths.RejectLinks(dialog.FileName); File.WriteAllBytes(dialog.FileName, Json.Bytes(new { schema = "star-seagulls.local-inventory/1", identity = "local-sha256:" + hash, inventorySha256 = hash, files = files.Select(f => new { f.Path, f.Size, f.Sha256 }), qualification = "NON QUALIFIÉ : inventaire technique uniquement" }));
        sourceSummary.Text = "Inventaire exporté. Il reste à qualifier l'acquisition Steam ; aucun justificatif n'a été fabriqué.";
    }
    private async Task<(GitSource? Source, RefreshedSources? References, string? Baseline, string? Candidate)> CheckSelectedRepositorySources()
    {
        if (!NeedsRepository) return (null, null, null, null);
        if (refreshed == null || verifiedConnectionTarget == null) throw new PublisherException("Connectez-vous pour charger les sources Forgejo sélectionnées.");
        var source = new GitSource(fields["repository"].Text); var references = smokeTest ? refreshed : await source.Refresh(cancellation.Token); refreshed = references;
        var original = BaselineFromRepository ? BaselineChoices.Verify(references, draft.Baseline) : null;
        string? modified = null;
        if (CandidateFromRepository)
        {
            var selection = draft.Release ?? throw new PublisherException("Choisissez la publication Forgejo de la version modifiée.");
            if (releaseList.SelectedItem is not ForgejoRelease selected || selected.Fingerprint != selection.Release.Fingerprint) throw new PublisherException("Confirmez une publication actualisée.");
            modified = references.Candidates.SingleOrDefault(r => r.Reference == BaselineChoices.TagNamespace + selection.Release.Tag)?.Commit ?? throw new PublisherException("Tag de publication absent.");
            if (selection.Commit != null && selection.Commit != modified) throw new PublisherException("Le tag de la publication a changé. Revoyez la sélection.");
            if (!smokeTest) { using var client = ConnectForgejo(out var connection); if (connection != selection.Connection) throw new PublisherException("La connexion a changé."); await client.TestConnection(GitSource.GameOrigin, cancellation.Token); await client.EnsureUnchanged(selection.Release, cancellation.Token); await client.EnsureTagCommit(selection.Release, modified, cancellation.Token); }
            draft.Release = selection with { Commit = modified };
        }
        return (source, references, original, modified);
    }
    private async Task ValidateMixedSources()
    {
        preparedPair = null; qualificationStamp = null; repositoryProof = null; analysis = null; analysisStamp = null; packageDirectory = null; draft.Changed(0);
        if (!localApproval.Checked) throw new PublisherException("Confirmez explicitement la capture des dossiers locaux prêts à être utilisés.");
        if (!BaselineFromRepository && !File.Exists(fields["localQualification"].Text)) throw new PublisherException("Choisissez la qualification de la baseline locale ; un inventaire seul ne suffit pas.");
        var root = fields["snapshotStore"].Text; var originalDirectory = fields["baselineLocal"].Text; var candidateDirectory = fields["candidateLocal"].Text;
        SteamQualification? localProof = null;
        if (!BaselineFromRepository)
        {
            var proofFile = fields["localQualification"].Text;
            if (new FileInfo(proofFile).Length > 1024 * 1024) throw new PublisherException("Qualification locale trop volumineuse.");
            var relative = Path.GetRelativePath(Path.GetFullPath(originalDirectory), Path.GetFullPath(proofFile));
            if (!Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar) && SafePaths.Excluded(relative.Replace('\\','/')) == null) throw new PublisherException("Placez la qualification hors du dossier original ou sous .publisher : elle ne doit pas faire partie de l'inventaire qu'elle qualifie.");
            try { localProof = Json.Read<SteamQualification>(proofFile); }
            catch (System.Text.Json.JsonException) { throw new PublisherException("Ce fichier n'est pas une qualification locale valide. L'inventaire exporté est un rapport technique ; il ne remplace pas une preuve d'acquisition Steam qualifiée."); }
            PublisherInputs.RequireQualification(localProof, true);
            if (localProof.Commit != "local-sha256:" + localProof.InventorySha256) throw new PublisherException("La qualification locale doit identifier les empreintes locales (local-sha256). Exportez l'inventaire pour établir cette référence.");
        }
        FrozenDirectorySource.PrivateStore(root, BaselineFromRepository ? "" : originalDirectory, CandidateFromRepository ? "" : candidateDirectory, NeedsRepository ? fields["repository"].Text : "");
        var remote = await CheckSelectedRepositorySources();
        if (!smokeTest && remote.Source != null) await remote.Source.FetchLfsCommits(new[] { remote.Baseline, remote.Candidate }.Where(s => s != null).Select(s => s!), cancellation.Token);
        var progress = new Progress<string>(message => status.Text = message);
        IContentSource originalSource = BaselineFromRepository ? remote.Source! : await Task.Run(() => FrozenDirectorySource.Capture(originalDirectory, root, true, progress, cancellation.Token));
        IContentSource candidateSource = CandidateFromRepository ? remote.Source! : await Task.Run(() => FrozenDirectorySource.Capture(candidateDirectory, root, true, progress, cancellation.Token));
        var baselineId = remote.Baseline ?? ((FrozenDirectorySource)originalSource).Identity; var candidateId = remote.Candidate ?? ((FrozenDirectorySource)candidateSource).Identity;
        var original = await Task.Run(() => originalSource.Inspect(baselineId)); var modified = await Task.Run(() => candidateSource.Inspect(candidateId));
        SteamQualification qualification;
        if (!BaselineFromRepository) qualification = localProof!;
        else
        {
            if (fields["proofMode"].Text != "external") await LoadRepositoryQualification(remote.Source!, new(remote.Source!.Repository, baselineId, baselineId, remote.References!.At), remote.References!);
            if (!File.Exists(fields["qualification"].Text)) throw new PublisherException("La baseline Forgejo doit disposer d'une qualification dans le dépôt ou d'un justificatif externe.");
            qualification = Json.Read<SteamQualification>(fields["qualification"].Text);
        }
        PublisherInputs.VerifyInventory(qualification, original, !BaselineFromRepository);
        var provenance = new SourceProvenance(new(BaselineFromRepository ? "forgejo" : "local", original.Commit, original.InventorySha256), new(CandidateFromRepository ? "forgejo" : "local", modified.Commit, modified.InventorySha256));
        var previous = loading; loading = true;
        fields["baseline"].Text = baselineId; fields["candidate"].Text = candidateId; fields["qualification"].Text = store.Materialize("source-qualification-" + Json.Hash(Json.Bytes(qualification)) + ".json", Json.Bytes(qualification)); loading = previous;
        var existing = Rules().ToDictionary(r => r.Path, StringComparer.Ordinal); var originalFiles = original.Files.ToDictionary(f => f.Path, StringComparer.Ordinal); var candidateFiles = modified.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var differences = originalFiles.Keys.Union(candidateFiles.Keys).Where(p => !originalFiles.TryGetValue(p, out var a) || !candidateFiles.TryGetValue(p, out var b) || a.Sha256 != b.Sha256).Order(StringComparer.Ordinal);
        SetRules(differences.Union(existing.Keys).Select(p => SafePaths.Excluded(p) is string reason ? new ContentRule(p, "exclude", reason) : existing.TryGetValue(p, out var rule) ? rule : new ContentRule(p, "review", "")).ToList());
        preparedPair = new(originalSource, candidateSource, original, modified, qualification, provenance); qualificationStamp = QualificationStamp();
        draft.Pin(new(NeedsRepository ? remote.Source!.Repository : root, baselineId, candidateId, DateTimeOffset.UtcNow));
        sourceSummary.Text = $"Sources figées :\r\nBaseline {provenance.Baseline.Kind} : {baselineId}\r\nVersion modifiée {provenance.Candidate.Kind} : {candidateId}\r\nInstantanés privés : {root}\r\nLes changements ultérieurs des dossiers de travail ne modifient pas ces instantanés. Revenir aux sources pour les capturer à nouveau.";
    }
    private async Task RecheckMixedSources()
    {
        var pair = preparedPair ?? throw new PublisherException("Revérifiez les sources locales ou mixtes après réouverture."); CheckQualificationUnchanged();
        var remote = await CheckSelectedRepositorySources();
        if (remote.Baseline != null && remote.Baseline != pair.Original.Commit || remote.Candidate != null && remote.Candidate != pair.Modified.Commit) throw new PublisherException("Une source du dépôt a changé depuis sa sélection.");
        if (repositoryProof != null && remote.Source != null && remote.References != null) { var proof = RepositoryQualifications.Find(remote.Source, pair.Original.Commit, pair.Original.Commit, remote.References); if (proof?.Fingerprint != repositoryProof.Fingerprint) throw new PublisherException("La qualification du dépôt a changé. Revérifiez les sources."); }
    }
}
