namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private async Task VerifyInitialRepositoryChoices()
    {
        var calls = 0;
        // Cancelled connection stays on Sources, with no validation or automatic choice.
        if (await EnsureInitialRepositoryChoices(() => { calls++; return Task.CompletedTask; }) || calls != 1 || draft.Step != 0 || draft.Sources != null)
            throw new Exception("Annuler la connexion doit conserver l'étape Sources.");
        // An unavailable server must not permit progress. A later click can retry.
        try
        {
            await EnsureInitialRepositoryChoices(() => throw new PublisherException("fixture indisponible"));
            throw new Exception("Une actualisation échouée ne doit pas être ignorée.");
        }
        catch (PublisherException ex) when (ex.Message == "fixture indisponible") { }
        if (RepositoryChoicesAvailable || draft.Step != 0) throw new Exception("Une erreur ne doit pas valider les sources.");
        if (await EnsureInitialRepositoryChoices(() =>
        {
            calls++;
            refreshed = new("fixture", DateTimeOffset.UtcNow, []);
            verifiedConnectionTarget = "fixture";
            return Task.CompletedTask;
        }) || calls != 2 || !RepositoryChoicesAvailable || draft.Sources != null)
            throw new Exception("Le premier chargement doit attendre la sélection explicite.");
        // Loaded lists are not fetched again just because no selection has been made yet.
        if (await EnsureInitialRepositoryChoices(() => throw new Exception("Actualisation initiale répétée.")))
            throw new Exception("Les listes vides ne doivent pas permettre de continuer.");
        refreshed = null; verifiedConnectionTarget = null;
        baselineModeChoice.SelectedIndex = candidateModeChoice.SelectedIndex = 1;
        if (!await EnsureInitialRepositoryChoices(() => throw new Exception("Connexion demandée en local.")))
            throw new Exception("Le parcours local doit rester indépendant de Forgejo.");
        baselineModeChoice.SelectedIndex = candidateModeChoice.SelectedIndex = 0;
        Render();
    }
    private sealed record SourceChoiceFixture(string Repository, string BaselineCommit, string CandidateCommit, string OriginalDirectory, string ModifiedDirectory, string LocalQualification, string RepositoryQualification, string RulesFile, string NotesFile, string SnapshotStore);
    private async Task VerifySourceChoices(string file)
    {
        var fixture = Json.Read<SourceChoiceFixture>(file);
        foreach (var localBaseline in new[] { false, true }) foreach (var localCandidate in new[] { false, true })
        {
            var version = $"ui-{(localBaseline ? "local" : "forgejo")}-{(localCandidate ? "local" : "forgejo")}";
            var outputRoot = Path.Combine(store.Directory, "source-choice-packages");
            LoadRequest(new(fixture.Repository, fixture.BaselineCommit, fixture.CandidateCommit, fixture.RepositoryQualification, fixture.RulesFile, null, version, 1, 1, fixture.NotesFile, outputRoot));
            baselineModeChoice.SelectedIndex = localBaseline ? 1 : 0; candidateModeChoice.SelectedIndex = localCandidate ? 1 : 0;
            fields["baselineLocal"].Text = fixture.OriginalDirectory; fields["candidateLocal"].Text = fixture.ModifiedDirectory; fields["localQualification"].Text = fixture.LocalQualification; fields["snapshotStore"].Text = fixture.SnapshotStore;
            refreshed = new(fixture.Repository, DateTimeOffset.UtcNow, [new("refs/publisher/tags/baseline/source-fixture", fixture.BaselineCommit), new("refs/publisher/tags/source-fixture", fixture.CandidateCommit)]);
            loading = true; PopulateBaselines(refreshed); releaseList.Items.Add(new ForgejoRelease(300, "Version modifiée de fixture", "source-fixture", "Fixture mixte", DateTimeOffset.UtcNow, false)); loading = false;
            if (!localCandidate) releaseList.SelectedIndex = 0;
            if (!localBaseline) baselineList.SelectedIndex = 0;
            fields["candidate"].Text = fixture.CandidateCommit;
            verifiedConnectionTarget = new ForgejoConnection("https://forgejo.invalid", "fixture", "game").CredentialTarget;
            if (localBaseline && localCandidate) { refreshed = null; verifiedConnectionTarget = null; }
            localApproval.Checked = localBaseline || localCandidate; Render();
            if (!baselineModeChoice.Text.Contains(localBaseline ? "Dossier local" : "Dépôt Forgejo") || !candidateModeChoice.Text.Contains(localCandidate ? "Dossier local" : "Dépôt Forgejo")) throw new Exception("Les modes sélectionnés doivent être lisibles : " + version);
            if (releaseList.Enabled == localCandidate || baselineList.Enabled == localBaseline || !next.Enabled) throw new Exception("Activation incorrecte des choix indépendants : " + version);
            if (localBaseline && localCandidate && quickConnection.Enabled) throw new Exception("Un parcours entièrement local ne doit pas nécessiter de connexion.");
            PerformLayout(); using (var picture = new Bitmap(Width, Height)) { DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, version + ".sources.png")); }
            await Advance(); Render();
            if (draft.Step != 1 || (preparedPair != null) != (localBaseline || localCandidate)) throw new Exception("Les sources sélectionnées ne sont pas figées correctement : " + version);
            await Advance(); await Advance(); await Analyze(); await Advance(); Render();
            if (draft.Step != 4 || packageDirectory == null) throw new Exception("Le parcours à cinq étapes doit préparer le paquet : " + version);
            var manifest = PackageVerifier.Verify(packageDirectory);
            if ((manifest.Sources != null) != (localBaseline || localCandidate) || (localBaseline || localCandidate) && (beta.Enabled || stable.Enabled)) throw new Exception("Le paquet doit conserver sa provenance et son verrou de publication : " + version);
            SaveDraft(); var saved = store.Load(); var retained = packageDirectory;
            candidateModeChoice.SelectedIndex = localCandidate ? 0 : 1;
            if (draft.Sources != null || draft.ReportVerified || packageDirectory != null || !File.Exists(Path.Combine(retained, "manifest.json"))) throw new Exception("Changer une origine doit invalider les calculs en conservant le paquet : " + version);
            RestoreDraft(saved); Render();
            if (draft.Step != 4 || draft.ReportVerified || preparedPair != null || localApproval.Checked || BaselineFromRepository == localBaseline || CandidateFromRepository == localCandidate || !File.Exists(Path.Combine(retained, "manifest.json"))) throw new Exception("Reprise locale/mixte non sûre : " + version);
        }
    }
}
