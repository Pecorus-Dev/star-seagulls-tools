namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly SourceModeSelector baselineModeChoice = new() { AccessibleName = "Origine de la baseline" };
    private readonly SourceModeSelector candidateModeChoice = new() { AccessibleName = "Origine de la version modifiée" };
    private readonly CheckBox localApproval = new() { AutoSize = true, MaximumSize = new(1150, 0), Text = "Je confirme la capture de ces dossiers locaux prêts à être utilisés, y compris leurs modifications non committées s'il s'agit de dossiers de travail." };
    private Panel baselineRemotePanel = null!, baselineLocalPanel = null!, candidateRemotePanel = null!, candidateLocalPanel = null!;
    private readonly Label originalChoicePrompt = new() { AutoSize = true, Dock = DockStyle.Top, ForeColor = Color.DarkOrange };
    private readonly Label modifiedChoicePrompt = new() { AutoSize = true, Dock = DockStyle.Top, ForeColor = Color.DarkOrange };
    private Control? incompleteSourceFocus;
    private PreparedSourcePair? preparedPair;
    private bool BaselineFromRepository => !fields.TryGetValue("baselineMode", out var mode) || mode.Text != "local";
    private bool CandidateFromRepository => !fields.TryGetValue("candidateMode", out var mode) || mode.Text != "local";
    private bool NeedsRepository => BaselineFromRepository || CandidateFromRepository;
    private bool HasLocalSource => !BaselineFromRepository || !CandidateFromRepository;
    private sealed record PreparedSourcePair(IContentSource Baseline, IContentSource Candidate, Snapshot Original, Snapshot Modified, SteamQualification? Qualification, SourceProvenance Provenance);
    private static TableLayoutPanel Vertical() => new PublisherStack();
    private static Control SourceGroup(string title, params Control[] children)
    {
        var box = new GroupBox { Text = title, Dock = DockStyle.Top, Padding = new(12), Margin = new(0, 0, 0, 12) };
        var body = Vertical(); box.Controls.Add(body); body.Controls.AddRange(children);
        void Fit() { var height = body.Bottom + box.Padding.Bottom; if (box.Height != height) box.Height = height; }
        body.SizeChanged += (_, _) => Fit(); body.LocationChanged += (_, _) => Fit(); box.Layout += (_, _) => Fit(); Fit(); return box;
    }
    private void AddOriginChoices(Control parent)
    {
        var original = SourceGroup("Original de référence", baselineModeChoice);
        var modified = SourceGroup("Version à distribuer", candidateModeChoice);
        parent.Controls.Add(original); parent.Controls.Add(modified);
    }
    private void AddSourceChoices(Control parent)
    {
        InternalField("baselineMode"); InternalField("candidateMode");
        baselineRemotePanel = Vertical(); baselineRemotePanel.Controls.Add(baselineList); baselineRemotePanel.Controls.Add(originalChoicePrompt);
        candidateRemotePanel = Vertical(); candidateRemotePanel.Controls.Add(releaseList); candidateRemotePanel.Controls.Add(modifiedChoicePrompt); releasePreview.Height = 90; candidateRemotePanel.Controls.Add(releasePreview);
        baselineLocalPanel = Vertical(); var originalTable = Table(); Field(originalTable, "baselineLocal", "Dossier original local", 0, "folder"); InternalField("localQualification"); baselineLocalPanel.Controls.Add(originalTable);
        baselineLocalPanel.Controls.Add(HelpCaption("Original local", "Choisissez votre référence originale. Sa validation relève de votre gestion des baselines ; Publisher fige les contenus sans demander une attestation Steam."));
        candidateLocalPanel = Vertical(); var candidateTable = Table(); Field(candidateTable, "candidateLocal", "Version modifiée locale", 0, "folder"); candidateLocalPanel.Controls.Add(candidateTable);
        candidateLocalPanel.Controls.Add(HelpCaption("Version locale", "Publisher fige une copie privée contrôlée avant les calculs. Le dossier de travail reste intact ; les pointeurs LFS sans contenu sont refusés."));
        originalSourceGroup = SourceGroup("Original de référence", baselineRemotePanel, baselineLocalPanel); parent.Controls.Add(originalSourceGroup);
        modifiedSourceGroup = SourceGroup("Version à distribuer", candidateRemotePanel, candidateLocalPanel); parent.Controls.Add(modifiedSourceGroup);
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
    private void UpdateSourceSelectionPrompt()
    {
        originalChoicePrompt.Text = RepositoryChoicesAvailable && BaselineFromRepository && baselineList.SelectedItem == null ? "Sélectionnez une référence originale pour continuer." : "";
        modifiedChoicePrompt.Text = RepositoryChoicesAvailable && CandidateFromRepository && releaseList.SelectedItem == null ? "Sélectionnez une publication pour continuer." : "";
        originalChoicePrompt.Visible = originalChoicePrompt.Text.Length > 0; modifiedChoicePrompt.Visible = modifiedChoicePrompt.Text.Length > 0;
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
        var source = new GitSource(fields["repository"].Text); var references = smokeTest ? refreshed : await source.Refresh(cancellation.Token, ExpectedGitOrigin); refreshed = references;
        var original = BaselineFromRepository ? BaselineChoices.Verify(references, draft.Baseline) : null;
        string? modified = null;
        if (CandidateFromRepository)
        {
            var selection = draft.Release ?? throw new PublisherException("Choisissez la publication Forgejo de la version modifiée.");
            if (releaseList.SelectedItem is not ForgejoRelease selected || selected.Fingerprint != selection.Release.Fingerprint) throw new PublisherException("Confirmez une publication actualisée.");
            modified = references.Candidates.SingleOrDefault(r => r.Reference == BaselineChoices.TagNamespace + selection.Release.Tag)?.Commit ?? throw new PublisherException("Tag de publication absent.");
            if (selection.Commit != null && selection.Commit != modified) throw new PublisherException("Le tag de la publication a changé. Revoyez la sélection.");
            if (!smokeTest) { using var client = ConnectForgejo(out var connection); if (connection != selection.Connection) throw new PublisherException("La connexion a changé."); await client.TestConnection(ExpectedGitOrigin, cancellation.Token); await client.EnsureUnchanged(selection.Release, cancellation.Token); await client.EnsureTagCommit(selection.Release, modified, cancellation.Token); }
            draft.Release = selection with { Commit = modified };
        }
        return (source, references, original, modified);
    }
    private async Task ValidateMixedSources()
    {
        preparedPair = null; qualificationStamp = null; repositoryProof = null; analysis = null; analysisStamp = null; packageDirectory = null; draft.Changed(0);
        if (!localApproval.Checked) throw new PublisherException("Confirmez explicitement la capture des dossiers locaux prêts à être utilisés.");
        var root = fields["snapshotStore"].Text; var originalDirectory = fields["baselineLocal"].Text; var candidateDirectory = fields["candidateLocal"].Text;
        FrozenDirectorySource.PrivateStore(root, BaselineFromRepository ? "" : originalDirectory, CandidateFromRepository ? "" : candidateDirectory, NeedsRepository ? fields["repository"].Text : "");
        var remote = await CheckSelectedRepositorySources();
        if (!smokeTest && remote.Source != null) await Task.Run(() => remote.Source.FetchLfsCommits(new[] { remote.Baseline, remote.Candidate }.Where(s => s != null).Select(s => s!), cancellation.Token, ExpectedGitOrigin));
        var progress = new ActivityProgress(Activity); Activity("Capture des sources locales…");
        IContentSource originalSource = BaselineFromRepository ? remote.Source! : await Task.Run(() => FrozenDirectorySource.Capture(originalDirectory, root, true, progress, cancellation.Token));
        IContentSource candidateSource = CandidateFromRepository ? remote.Source! : await Task.Run(() => FrozenDirectorySource.Capture(candidateDirectory, root, true, progress, cancellation.Token));
        var baselineId = remote.Baseline ?? ((FrozenDirectorySource)originalSource).Identity; var candidateId = remote.Candidate ?? ((FrozenDirectorySource)candidateSource).Identity;
        var counts = await Task.Run(() => (Baseline: SourceFileCount(originalSource, baselineId), Candidate: SourceFileCount(candidateSource, candidateId)));
        var totalFiles = counts.Baseline + counts.Candidate;
        var original = await InspectWithActivity(originalSource, baselineId, "Baseline", 0, totalFiles); var modified = await InspectWithActivity(candidateSource, candidateId, PatchActivityName, counts.Baseline, totalFiles);

        var provenance = new SourceProvenance(new(BaselineFromRepository ? "forgejo" : "local", original.Commit, original.InventorySha256), new(CandidateFromRepository ? "forgejo" : "local", modified.Commit, modified.InventorySha256));
        var previous = loading; loading = true;
        fields["baseline"].Text = baselineId; fields["candidate"].Text = candidateId; fields["qualification"].Clear(); loading = previous;
        ReconcileRules(original, modified); Volatile.Write(ref measuredPercent, 100);
        preparedPair = new(originalSource, candidateSource, original, modified, null, provenance); qualificationStamp = null;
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
