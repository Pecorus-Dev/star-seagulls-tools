namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private async Task VerifySourcePreflight()
    {
        void Check(bool valid, string message) { if (!valid) throw new Exception(message); }
        verifiedConnectionTarget = "fixture"; forgejoUnavailable = false; UpdateConnectionStatus();
        Check(connectionStatus.Owner == settingsMenu && connectionStatus.Text == "Forgejo connecté" && connectionStatus.ForeColor == Color.DarkGreen,
            "L'état connecté doit rester dans la barre des menus, en vert.");
        forgejoUnavailable = true; UpdateConnectionStatus();
        Check(connectionStatus.Text == "Forgejo déconnecté" && connectionStatus.ForeColor == Color.Firebrick,
            "Une connexion en erreur doit être affichée en rouge.");
        verifiedConnectionTarget = null; forgejoUnavailable = false; UpdateConnectionStatus();
        void Capture(string name) { Render(); PerformLayout(); using var picture = new Bitmap(Width, Height); DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, name + ".png")); }
        sourceStage = 0; originsAccepted = false; Render();
        status.Text = "Choix modifiés : les vérifications concernées sont à refaire.";
        Check(!status.Visible, "Le message technique de modification ne doit pas encombrer les origines.");
        Check(!headingHelp.Visible, "L'ouverture des origines ne doit afficher aucune aide automatique.");
        foreach (var selector in new[] { baselineModeChoice, candidateModeChoice })
        {
            var choices = selector.Controls.OfType<RadioButton>().ToArray();
            Check(choices.Length == 2 && choices[0].Size == choices[1].Size && choices[0].Right < choices[1].Left,
                "Les deux choix de source doivent avoir la même taille et rester espacés.");
            Check(choices.All(choice => choice.Height >= choice.Font.Height && choice.Width >= TextRenderer.MeasureText(choice.Text, choice.Font).Width),
                "Les choix de source doivent rester lisibles à chaque taille d'interface.");
        }
        Check(WorkflowStep == 0 && !ConnectionLocked && pages[0].Visible && !pages[2].Visible, "L'origine doit être séparée des listes et des chemins."); Capture("workflow-origins");
        await EnterSourceSelection(() => Task.CompletedTask); Render();
        Check(sourceStage == 2 && !crumbs[1].Visible && !pages[1].Visible && pages[2].Visible && draft.Sources == null && !ConnectionLocked,
            "La sélection doit suivre directement les origines, sans étape Connexion.");
        Check(!baselineList.Enabled && !releaseList.Enabled && !next.Enabled && !RepositoryChoicesAvailable && forgejoSettingsItem.Enabled,
            "Sans dépôt validé, les versions doivent rester grisées et les paramètres accessibles.");
        try { await EnterSourceSelection(() => throw new PublisherException("fixture indisponible")); throw new Exception("Erreur ignorée."); }
        catch (PublisherException ex) when (ex.Message == "fixture indisponible") { }
        Check(sourceStage == 2 && !RepositoryChoicesAvailable && draft.Sources == null, "Une connexion annulée ou échouée conserve la sélection sans validation.");
        var calls = 0;
        await EnterSourceSelection(() => { calls++; refreshed = new("fixture", DateTimeOffset.UtcNow, []); verifiedConnectionTarget = "fixture"; return Task.CompletedTask; }); Render();
        Check(calls == 1 && sourceStage == 2 && draft.Sources == null && !ConnectionLocked && heading.Text.Contains("sur 6"),
            "Le chargement automatique doit rester sur la sélection sans figer les sources."); Capture("workflow-source-selection");
        Check(!headingHelp.Visible && originalSourceGroup is GroupBox && modifiedSourceGroup is GroupBox,
            "La sélection doit retirer ses aides redondantes et utiliser les mêmes titres de blocs.");
        Check(originalSourceGroup!.Padding == modifiedSourceGroup!.Padding && originalSourceGroup.Width == modifiedSourceGroup.Width && originalSourceGroup.Margin == modifiedSourceGroup.Margin,
            "Les deux sources doivent partager largeur, marges et espacement intérieur.");
        var originalTop = baselineList.PointToScreen(Point.Empty).Y - originalSourceGroup.PointToScreen(Point.Empty).Y;
        var candidateTop = releaseList.PointToScreen(Point.Empty).Y - modifiedSourceGroup.PointToScreen(Point.Empty).Y;
        Check(Math.Abs(originalTop - candidateTop) <= 1, "Les champs des deux sources doivent commencer au même décalage sous leur titre.");
        Check(Math.Abs(pages[2].Left - (content.ClientSize.Width - pages[2].Width) / 2) <= 1,
            "La page doit être centrée dans la zone de travail.");
        var initialSize = Size;
        try
        {
            Width = Math.Max(Width, 2800); PerformLayout(); content.PerformLayout();
            var maximum = (int)Math.Round(1240 * content.DeviceDpi / 96d * InterfaceScale.CurrentPercent / 100d);
            Check(pages.All(p => p.Width <= maximum && Math.Abs(p.Left - (content.ClientSize.Width - p.Width) / 2) <= 1),
                "Toutes les étapes doivent conserver une largeur de lecture centrée sur un écran large.");
            Size = MinimumSize; PerformLayout(); content.PerformLayout(); pages[2].PerformLayout();
            Check(originalSourceGroup.Right <= pages[2].ClientSize.Width && modifiedSourceGroup.Right <= pages[2].ClientSize.Width && connectionEditor.RepositoryPanel.Right <= repositorySection.ClientSize.Width,
                "Une réduction de fenêtre doit rétrécir les blocs sans les couper à droite.");
            Check(baselineList.Right <= baselineRemotePanel.ClientSize.Width && releaseList.Right <= candidateRemotePanel.ClientSize.Width,
                "Les listes doivent suivre la largeur réelle de leur bloc.");
            foreach (var button in crumbs.Where(c => c.Visible).Concat(new[] { previous, next, activityToggle }))
            {
                var location = PointToClient(button.PointToScreen(Point.Empty));
                Check(ClientRectangle.Contains(new Rectangle(location, button.Size)), "Une réduction de fenêtre ne doit masquer aucune action : " + button.Text);
            }
            Capture("workflow-source-selection-narrow");
            Check(connectionEditor.RepositoryControlsShareRow(validateRepository), "Le dépôt doit conserver une ligne alignée quand la fenêtre rétrécit.");
            ToggleJournal(); PerformLayout();
            var nextLocation = PointToClient(next.PointToScreen(Point.Empty));
            Check(ClientRectangle.Contains(new Rectangle(nextLocation, next.Size)), "Le journal ouvert ne doit pas masquer Suivant.");
            Capture("workflow-source-selection-narrow-journal"); ToggleJournal();
        }
        finally { Size = initialSize; PerformLayout(); }
        Check(CanReplaceReleaseNotes("identiques", null, "identiques") && CanReplaceReleaseNotes("ligne 1\r\nligne 2", null, "ligne 1\nligne 2") && CanReplaceReleaseNotes("anciennes", "anciennes", "nouvelles") && !CanReplaceReleaseNotes("personnalisées", "anciennes", "nouvelles"),
            "Seules des notes différentes doivent demander un arbitrage ; les notes identiques ou préremplies ne doivent pas déclencher de fausse alerte.");
        var actions = connectionEditor.RepositoryActions;
        Check(connectionEditor.RepositoryControlsShareRow(validateRepository), "Changer de cible, dépôt, Mémoriser et Valider doivent être alignés sur une seule ligne.");
        var lowestAction = actions.Controls.Cast<Control>().Max(c => c.Bottom + c.Margin.Bottom);
        var group = connectionEditor.RepositoryPanel;
        Check(group.Height <= group.Controls[0].Bottom + group.Padding.Bottom + group.Font.Height,
            "Le bloc dépôt doit suivre son contenu réel sans réserver une hauteur calculée pour une largeur nulle.");
        Check(actions.Height <= lowestAction + actions.Padding.Bottom + actions.Font.Height * 2,
            "La barre du dépôt ne doit pas conserver de hauteur vide après déplacement depuis la fenêtre de connexion.");
        repositoryChoiceLocked = true; Render();
        Check(!validateRepository.Enabled && !connectionEditor.RepositoryChoiceEnabled && !forgejoSettingsItem.Enabled && connectionEditor.RepositoryPanel.Enabled,
            "Un dépôt validé doit verrouiller les choix et la connexion tout en conservant Actualiser accessible.");
        calls = 0; await RefreshRepositorySelection(() => { calls++; return Task.CompletedTask; }); Render();
        Check(calls == 1 && !repositoryChoiceLocked && !RepositoryChoicesAvailable && forgejoSettingsItem.Enabled,
            "Actualiser doit déverrouiller et invalider les versions sans revalidation automatique.");
        var savedChoices = draft.Capture(); savedChoices.Fields["sourceStage"] = "1";
        RestoreDraft(savedChoices); Render();
        Check(sourceStage == 2 && originsAccepted && !RepositoryChoicesAvailable && !ConnectionLocked, "Un ancien brouillon Connexion doit migrer vers Sélection sans réutiliser sa validation.");
        foreach (var modes in new[] { (1, 1), (0, 1), (1, 0) })
        {
            NavigateWorkflow(0); baselineModeChoice.SelectedIndex = modes.Item1; candidateModeChoice.SelectedIndex = modes.Item2;
            calls = 0; await EnterSourceSelection(() => { calls++; return Task.CompletedTask; }); Render();
            Check(sourceStage == 2 && calls == (modes == (1, 1) ? 0 : 1), "Connexion conditionnelle incorrecte.");
            Check(!crumbs[1].Visible && repositorySection.Visible == NeedsRepository, "Le dépôt doit être absent en local/local ; aucune étape Connexion.");
        }
        NavigateWorkflow(0); baselineModeChoice.SelectedIndex = candidateModeChoice.SelectedIndex = 0; Render();
    }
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
        await Run(async () => { if (await EnsureInitialRepositoryChoices()) throw new Exception("Sélection vide acceptée."); }, "Validation des sources de fixture");
        if (!status.Text.StartsWith("À compléter :", StringComparison.Ordinal) || !operationLog.Text.Contains("Validation incomplète") || incompleteSourceFocus != null)
            throw new Exception("Un choix manquant doit expliquer le blocage, sans faux succès, puis rétablir le focus après le traitement.");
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
            if (!localBaseline && !localCandidate && baselineList.Width != releaseList.Width) throw new Exception("Les deux champs de sélection doivent avoir la même largeur.");
            if (previous.Text != "Précédent") throw new Exception("Le bouton Précédent doit annoncer sa destination : " + version);
            foreach (var list in new[] { baselineList, releaseList }.Where(list => list.Enabled))
            {
                list.DroppedDown = true;
                if (list.DropDownWidth != list.Width) throw new Exception("La liste ouverte doit garder la largeur du champ : " + version);
                list.DroppedDown = false;
            }
            if (!baselineModeChoice.Text.Contains(localBaseline ? "Dossier local" : "Dépôt Forgejo") || !candidateModeChoice.Text.Contains(localCandidate ? "Dossier local" : "Dépôt Forgejo")) throw new Exception("Les modes sélectionnés doivent être lisibles : " + version);
            if (releaseList.Enabled == localCandidate || baselineList.Enabled == localBaseline || !next.Enabled) throw new Exception("Activation incorrecte des choix indépendants : " + version);
            if (localBaseline && localCandidate && repositorySection.Visible) throw new Exception("Un parcours entièrement local ne doit pas nécessiter de connexion.");
            PerformLayout(); using (var picture = new Bitmap(Width, Height)) { DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, version + ".sources.png")); }
            await Advance(); Render();
            if (draft.Step != 1 || (preparedPair != null) != (localBaseline || localCandidate)) throw new Exception("Les sources sélectionnées ne sont pas figées correctement : " + version);
            ApplyDecision(ruleRows, "shared"); await Advance(); await Advance(); await Analyze(); await Advance(); Render();
            if (draft.Step != 4 || packageDirectory == null) throw new Exception("Le parcours à cinq étapes doit préparer le paquet : " + version);
            var manifest = PackageVerifier.Verify(packageDirectory);
            if (manifest.Sources == null || (localBaseline || localCandidate) && (beta.Enabled || stable.Enabled)) throw new Exception("Le paquet doit conserver sa provenance et son verrou de publication : " + version);
            SaveDraft(); var saved = store.Load(); var retained = packageDirectory;
            NavigateWorkflow(0);
            if (draft.Sources != null || draft.ReportVerified || packageDirectory != null || ConnectionLocked || !File.Exists(Path.Combine(retained, "manifest.json"))) throw new Exception("Le retour aux origines doit invalider les contrôles sans supprimer le paquet : " + version);
            candidateModeChoice.SelectedIndex = localCandidate ? 0 : 1;
            if (draft.Sources != null || draft.ReportVerified || packageDirectory != null || !File.Exists(Path.Combine(retained, "manifest.json"))) throw new Exception("Changer une origine doit invalider les calculs en conservant le paquet : " + version);
            RestoreDraft(saved); Render();
            if (draft.Step != 4 || draft.ReportVerified || preparedPair != null || localApproval.Checked || BaselineFromRepository == localBaseline || CandidateFromRepository == localCandidate || !File.Exists(Path.Combine(retained, "manifest.json"))) throw new Exception("Reprise locale/mixte non sûre : " + version);
        }
    }
}
