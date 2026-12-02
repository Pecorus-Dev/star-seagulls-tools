namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly Button experimentAction = new() { AutoSize = true };
    private readonly Label experimentState = new() { AutoSize = true, MaximumSize = new(1110, 0) };
    private string? experimentApprovalKey;
    private bool packageIsExperiment;
    private bool ExperimentSelected => fields.TryGetValue("experimentMode", out var mode) && mode.Text == "private";
    private string ExperimentKey() => Json.Hash(Json.Bytes(new { repository = fields["repository"].Text, baselineMode = BaselineFromRepository, candidateMode = CandidateFromRepository, baseline = draft.Baseline, release = draft.Release?.Release.Fingerprint, connection = draft.Release?.Connection }));
    private bool ExperimentActive => ExperimentSelected && !HasLocalSource && experimentApprovalKey == ExperimentKey();
    private const string ExperimentReason = "Référence Steam non vérifiée. Essai privé explicitement choisi ; aucune publication autorisée.";
    private void RequireExperimentConsent()
    {
        if (ExperimentSelected && !ExperimentActive) throw new PublisherException("Confirmez l'essai privé pour ces sources avant de lancer les vérifications.");
    }
    private async Task ValidateDistributionPrerequisites(GitSource source, PinnedSources pins)
    {
        RequireExperimentConsent();
        if (ExperimentSelected) return;
        Activity("Lecture de l'approbation de la baseline…");
        if (fields["proofMode"].Text != "external") await LoadRepositoryQualification(source, pins, refreshed!);
        if (!File.Exists(fields["qualification"].Text)) throw new PublisherException("Approbation de la baseline absente. Faites approuver la référence en amont, ou choisissez un essai privé dans Préparation → Sources avancées. Aucun contenu LFS n'a été récupéré.");
        PublisherInputs.RequireQualification(Json.Read<SteamQualification>(fields["qualification"].Text));
    }
    private void AddExperimentalChoice(Control parent)
    {
        InternalField("experimentMode");
        experimentAction.Click += async (_, _) => await Run(ChooseExperiment);
        parent.Controls.Add(experimentAction); parent.Controls.Add(experimentState);
    }
    private Task ChooseExperiment()
    {
        if (ExperimentActive) { fields["experimentMode"].Clear(); experimentApprovalKey = null; Edited(0); UpdateBaselineDetails(); return Task.CompletedTask; }
        if (HasLocalSource || draft.Baseline == null || draft.Release == null || !RepositoryChoicesAvailable)
            throw new PublisherException("Choisissez la baseline et la publication Forgejo avant de confirmer l'essai privé.");
        if (!smokeTest && MessageBox.Show(this, "Préparer un essai privé avec ces deux références Git ?\r\nLa référence Steam restera non vérifiée. Les empreintes, les fichiers LFS et le classement seront contrôlés.\r\nCe paquet ne pourra pas être publié et n'installera rien dans le jeu.", "Essai privé expérimental", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return Task.CompletedTask;
        fields["input"].Clear(); fields["qualification"].Clear(); fields["proofMode"].Text = "repository";
        experimentApprovalKey = ExperimentKey(); fields["experimentMode"].Text = "private"; Edited(0);
        UpdateBaselineDetails();
        sourceSummary.Text = ExperimentReason + "\r\nCliquez sur Suivant pour vérifier les fichiers de ces deux commits.";
        return Task.CompletedTask;
    }
    private void RenderExperiment()
    {
        experimentAction.Enabled = !busy && draft.Step == 0 && sourceStage == 2 && !HasLocalSource && RepositoryChoicesAvailable && draft.Baseline != null && draft.Release != null;
        privateTrialItem.Enabled = experimentAction.Enabled;
        sourceAdvancedMenu.Enabled = !busy && draft.Step == 0 && sourceStage == 2;
        privateTrialItem.Text = ExperimentActive ? "Désactiver l'essai privé" : "Préparer un essai privé…";
        experimentAction.Visible = baselineApprovalMissing || ExperimentSelected;
        experimentState.Visible = ExperimentSelected;
        experimentAction.Text = ExperimentActive ? "Désactiver l'essai privé" : "Préparer un essai privé…";
        experimentState.Text = ExperimentActive ? ExperimentReason : ExperimentSelected ? "Choix d'essai conservé : confirmez-le à nouveau pour ces sources." : "Si la référence Steam n'est pas encore vérifiée, un essai privé reste possible pour deux sources Forgejo.";
        experimentState.ForeColor = ExperimentSelected ? Color.DarkOrange : SystemColors.ControlText;
    }
    private async Task VerifyExperimentalFixture(BuildRequest original)
    {
        LoadRequest(original with { Version = "ui-private-experiment", QualificationFile = Path.Combine(store.Directory, "absent-proof.json") });
        var source = new GitSource(original.Repository); var baseline = source.Resolve(original.BaselineRef); var candidate = source.Resolve(original.CandidateRef);
        try { await ValidateDistributionPrerequisites(source, new(original.Repository, baseline, candidate, DateTimeOffset.UtcNow)); throw new Exception("Une qualification absente doit bloquer avant LFS."); } catch (PublisherException ex) when (ex.Message.Contains("Aucun contenu LFS")) { }
        fields["experimentMode"].Text = "private";
        try { await ValidateSources(); throw new Exception("Consentement absent accepté."); } catch (PublisherException ex) when (ex.Message.Contains("avant de lancer")) { }
        fields["experimentMode"].Clear();
        var references = new RefreshedSources(original.Repository, DateTimeOffset.UtcNow, [new("refs/publisher/tags/baseline/private-fixture", baseline), new("refs/publisher/tags/private-fixture", candidate)]);
        var release = new ForgejoRelease(400, "Essai privé de fixture", "private-fixture", "Notes synthétiques privées", DateTimeOffset.UtcNow, false);
        void Select()
        {
            refreshed = references; loading = true; PopulateBaselines(references); releaseList.Items.Clear(); releaseList.Items.Add(release); loading = false;
            baselineList.SelectedIndex = 0; releaseList.SelectedIndex = 0; fields["candidate"].Text = candidate;
            verifiedConnectionTarget = draft.Release!.Connection.CredentialTarget; sourceStage = 2; originsAccepted = true; Render();
        }
        Select(); await ChooseExperiment();
        if (!ExperimentActive || File.Exists(fields["qualification"].Text)) throw new Exception("L'essai doit être explicite sans fabriquer de preuve.");
        SaveDraft(); RestoreDraft(store.Load());
        if (ExperimentActive || !ExperimentSelected) throw new Exception("La reprise doit conserver le choix sans réutiliser son approbation.");
        Select(); await ChooseExperiment(); await Advance(); ApplyDecision(ruleRows, "shared"); await Advance();
        await VerifyPlanningDefaults(); await Advance(); await Analyze(); await Advance(); Render();
        if (draft.Step != 4 || packageDirectory == null || beta.Enabled || stable.Enabled || !packageIsExperiment || !packageSummary.Text.Contains("non vérifiée")) throw new Exception("Le paquet expérimental doit rester privé après préparation.");
        if (PackageVerifier.Verify(packageDirectory).Steam != null) throw new Exception("L'essai privé ne doit pas inventer d'identité Steam.");
        var savedPackage = packageDirectory; await VerifyPlanningContinuation(savedPackage); SaveDraft(); RestoreDraft(store.Load());
        ShowSavedPackage(PackageVerifier.Verify(savedPackage), savedPackage); Render();
        if (beta.Enabled || stable.Enabled || !packageIsExperiment || !packageSummary.Text.Contains("non vérifiée")) throw new Exception("Un essai rouvert doit rester bloqué à la publication.");
        try { await Publish("beta"); throw new Exception("Une action de publication d'essai doit être refusée avant le choix des accès."); } catch (PublisherException) { }
        using var picture = new Bitmap(Width, Height); DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "private-experiment-package.png"));
        NavigateWorkflow(0); candidateModeChoice.SelectedIndex = 1;
        if (ExperimentSelected || ExperimentActive) throw new Exception("Changer pour une source locale doit désactiver le choix expérimental Forgejo.");
    }
}
