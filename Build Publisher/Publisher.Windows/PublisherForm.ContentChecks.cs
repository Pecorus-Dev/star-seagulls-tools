namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr SendGridMouse(IntPtr hwnd, uint message, IntPtr buttons, IntPtr point);
    private void ClickSelectionCell(int row)
    {
        var rect = rulesGrid.GetCellDisplayRectangle(0, row, true);
        var point = new IntPtr(((rect.Y + rect.Height / 2) << 16) | ((rect.X + rect.Width / 2) & 0xffff));
        SendGridMouse(rulesGrid.Handle, 0x0201, new IntPtr(1), point);
        SendGridMouse(rulesGrid.Handle, 0x0202, IntPtr.Zero, point);
    }
    private void VerifyContentControls()
    {
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        var saved = Rules();
        var hash = new string('a', 64); var other = new string('b', 64);
        var remembered = new ContentRule("data/a.pak", "shared", "Décision antérieure", hash, other, true, "Choix manuel");
        Check(new RuleRow(remembered).Reason == "Décision antérieure" && new RuleRow(ContentDecisions.Restored(remembered)).Reason == "Restauré (\"Choix manuel\")",
            "L'affichage doit distinguer une décision antérieure et un brouillon restauré, sans perdre le motif initial.");
        SetRules([new("data/a.pak", "review", "", hash, other, true), new("cloud/server.xml", "review", "", null, other, true), new("data/old.lua", "review", "", hash, null, true), new("accounts/private.db", "exclude", "Protégé", null, other, true)]);
        decisionFilter.SelectedIndex = 5;
        Check(visibleRules.Count == 3 && visibleRules.All(r => !r.Protected), "La vue de travail doit placer les fichiers utiles avant les exclusions, qui restent accessibles via la vue complète.");
        Check(rulesGrid.Columns.Count == 4 && rulesGrid.Columns[1].Width > rulesGrid.Columns[2].Width && rulesGrid.Columns[1].Width >= rulesGrid.Columns[3].Width, "Le fichier doit avoir la priorité de largeur, même avec la lecture agrandie.");
        Check(!rulesGrid.Columns[2].ReadOnly && rulesGrid.Columns[2] is DataGridViewComboBoxColumn, "La décision individuelle doit proposer un menu déroulant.");
        rulesGrid.CurrentCell = rulesGrid.Rows[0].Cells[2]; rulesGrid.BeginEdit(true);
        var decisionEditor = rulesGrid.EditingControl as DataGridViewComboBoxEditingControl;
        Check(decisionEditor != null, "Le menu individuel doit être éditable.");
        Check(decisionEditor!.DrawMode == DrawMode.OwnerDrawFixed, "Les couleurs doivent être propres à chaque option du menu.");
        foreach (var selected in new[] { false, true })
        {
            using var picture = new Bitmap(400, 40);
            using var graphics = Graphics.FromImage(picture);
            var expected = new[] { Color.DarkOrange, Color.DarkGreen, Color.Firebrick };
            for (var option = 0; option < 3; option++)
            {
                DrawDecisionOption(decisionEditor, new DrawItemEventArgs(graphics, decisionEditor.Font, new(0, 0, 400, 40), option, selected ? DrawItemState.Selected : DrawItemState.None));
                var found = false;
                for (var y = 0; y < picture.Height && !found; y++)
                    for (var x = 0; x < picture.Width && !found; x++) found = picture.GetPixel(x, y).ToArgb() == expected[option].ToArgb();
                Check(found, "Chaque option doit garder sa couleur propre, même sélectionnée : " + option);
            }
        }
        decisionEditor!.SelectedValue = "shared"; rulesGrid.CommitEdit(DataGridViewDataErrorContexts.Commit); rulesGrid.EndEdit();
        Check(ruleRows[0].Usage == "shared" && ruleRows[0].Reason == "Choix manuel", "Le menu individuel doit appliquer la décision et son motif sans redondance.");
        ruleRows[0].Reason = "";
        Check(Rules()[0].Reason == "Choix manuel", "Effacer le motif facultatif doit conserver son origine lors de la sauvegarde.");
        ruleRows[0].Decision = "review";
        Check(decisionActions.All(b => !b.Enabled), "Aucune action sans case cochée.");
        var glyph = SelectionGlyph.Bounds(new Rectangle(0, 0, 120, 120), SelectionGlyph.Side(rulesGrid));
        Check(glyph.Width == glyph.Height && glyph.Width >= 16 * InterfaceScale.CurrentPercent / 100 && rulesGrid.RowTemplate.MinimumHeight >= glyph.Height + 8, "Les cases carrées doivent suivre la taille de lecture.");
        Check(rulesGrid.Columns[0].Resizable == DataGridViewTriState.False && rulesGrid.Columns[0].Width == rulesGrid.ColumnHeadersHeight, "La colonne des cases doit rester carrée et non redimensionnable.");
        using (var help = Hint("Aide de test")) Check(help.Text == "?" && help.AccessibleDescription == "Aide de test", "L'aide doit être disponible à la demande et au clavier.");
        var first = ruleRows[0]; draft.ContentReady(); draft.VersionReady(); draft.Verified();
        rulesGrid.CurrentCell = rulesGrid.Rows[1].Cells[1];
        ClickSelectionCell(0);
        Check(first.Checked && first.Usage == "review" && draft.ReportVerified, "Cocher doit sélectionner sans changer la décision ni invalider le rapport.");
        ClickSelectionCell(0); Check(!first.Checked, "Le second clic doit décocher exactement une fois.");
        rulesGrid.CurrentCell = rulesGrid.Rows[1].Cells[1]; ClickSelectionCell(0);
        Check(first.Checked, "Une case non focalisée doit répondre au premier clic.");
        SendGridMouse(rulesGrid.Handle, 0x0100, new IntPtr(0x20), IntPtr.Zero); SendGridMouse(rulesGrid.Handle, 0x0101, new IntPtr(0x20), IntPtr.Zero);
        Check(!first.Checked, "Espace doit décocher la case sans entrer en édition.");
        SendGridMouse(rulesGrid.Handle, 0x0100, new IntPtr(0x20), IntPtr.Zero); SendGridMouse(rulesGrid.Handle, 0x0101, new IntPtr(0x20), IntPtr.Zero);
        Check(first.Checked, "Espace doit recocher la case exactement une fois.");
        Check(checkAllContent.CheckState == CheckState.Indeterminate && decisionActions.All(b => b.Enabled), "En-tête partiel et actions actives attendus.");
        pathFilter.Text = "cloud/";
        Check(!first.Checked && !ruleRows.Any(r => r.Checked) && decisionActions.All(b => !b.Enabled), "Le filtrage doit décocher les lignes masquées.");
        pathFilter.Text = "data/"; Check(visibleRules.Count == 2, "Filtre de dossier incorrect.");
        pathFilter.Text = "data/old.lua"; Check(visibleRules.Count == 1, "Filtre de fichier incorrect.");
        ToggleVisibleChecked(); Check(checkAllContent.CheckState == CheckState.Checked, "L'en-tête doit cocher les résultats affichés.");
        DecideSelection("exclude").GetAwaiter().GetResult();
        Check(ruleRows.Single(r => r.Path == "data/old.lua").Usage == "exclude" && first.Usage == "review" && !draft.ReportVerified, "L'action doit modifier uniquement les cases cochées et invalider le rapport.");
        pathFilter.Clear(); decisionFilter.SelectedIndex = 1;
        Check(visibleRules.Count == 2, "Filtre à examiner incorrect."); SetVisibleChecked(true); DecideSelection("shared").GetAwaiter().GetResult();
        Check(visibleRules.Count == 0 && ruleRows.Count(r => r.Usage == "shared") == 2, "Action groupée / actualisation de filtre incorrecte.");
        decisionFilter.SelectedIndex = 0; ToggleVisibleChecked();
        var protectedRow = ruleRows.Single(r => r.Protected); protectedRow.Checked = true; protectedRow.Usage = "shared"; protectedRow.Reason = "unsafe";
        Check(!protectedRow.Checked && protectedRow.Usage == "exclude" && protectedRow.Reason == "Protégé" && ruleRows.Count(r => r.Checked) == 3, "Une exclusion protégée ne doit pas être cochable.");
        ToggleVisibleChecked(); Check(!ruleRows.Any(r => r.Checked) && checkAllContent.CheckState == CheckState.Unchecked, "L'en-tête doit aussi tout décocher.");
        var protectedGridRow = rulesGrid.Rows.Cast<DataGridViewRow>().Single(r => r.DataBoundItem is RuleRow { Protected: true });
        Check(protectedGridRow.ReadOnly && protectedGridRow.Cells[2] is DataGridViewTextBoxCell && protectedGridRow.DefaultCellStyle.ForeColor == SystemColors.GrayText,
            "Les exclusions protégées doivent rester grisées et sans menu après rafraîchissement.");
        SetVisibleChecked(true); DecideSelection("review").GetAwaiter().GetResult();
        Check(ruleRows.Count(r => r.Usage == "review") == 3 && !ruleRows.Any(r => r.Checked), "L'action doit terminer en décochant les fichiers traités.");
        ChangeDecisions(() => ApplyDecision(ruleRows, "shared")); SaveDecisionMemory();
        Check(Json.Read<List<ContentRule>>(DecisionMemoryPath).Count(r => r.Usage == "shared") == 3, "Mémorisation incomplète.");
        var bound = Rules(); SetRules([new("data/unverified", "review", "")]); SetVisibleChecked(true);
        Check(contentSourceWarning.Visible && !ruleRows[0].Checked && !checkAllContent.Enabled && ruleRows[0].Change == "—", "Sources non vérifiées : avertissement global et sélection bloquée.");
        SetRules(bound); PerformLayout(); PositionContentHeader();
        Check(checkAllContent.Width > 0 && checkAllContent.Bounds.IntersectsWith(rulesGrid.GetCellDisplayRectangle(0, -1, true)), "La case globale doit être placée dans l'en-tête.");
        Check(!string.IsNullOrWhiteSpace(decisionFilter.Text), "Les filtres doivent montrer leur choix courant.");
        Check(ruleGridError == null, "Erreur d'affichage du tableau : " + ruleGridError);
        using (var picture = new Bitmap(Width, Height)) { DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "content-checkboxes.png")); }
        SetRules(Enumerable.Range(0, 200).Select(i => new ContentRule($"data/row{i:000}.lua", "review", "", hash, other, true)).ToList());
        rulesGrid.CurrentCell = rulesGrid.Rows[85].Cells[0]; rulesGrid.FirstDisplayedScrollingRowIndex = 80;
        SetVisibleChecked(true); if (rulesGrid.FirstDisplayedScrollingRowIndex != 80) throw new Exception("Tout cocher a déplacé le tableau.");
        SetVisibleChecked(false); if (rulesGrid.FirstDisplayedScrollingRowIndex != 80) throw new Exception("Tout décocher a déplacé le tableau.");
        SetRules(saved); ApplyDecision(ruleRows, "shared"); RefreshRuleFilter();
        pathFilter.Text = "no-match-for-counter-audit";
        Check(visibleRules.Count == 0 && contentEmptyState.Visible && contentEmptyMessage.Text == "Aucun fichier ne correspond aux filtres." && clearEmptyFilters.Visible, "Un résultat vide doit être explicite et permettre d'effacer les filtres.");
        clearEmptyFilters.PerformClick();
        Check(pathFilter.Text.Length == 0 && decisionFilter.SelectedIndex == 0 && visibleRules.Count == ruleRows.Count && !contentEmptyState.Visible, "Effacer les filtres doit rétablir les fichiers chargés.");
        Check(DecisionNotice(1, "review").StartsWith("1 fichier : à examiner") && DecisionNotice(1, "shared").StartsWith("1 fichier : inclus") && DecisionNotice(1, "exclude").StartsWith("1 fichier : exclu.") && DecisionNotice(2, "exclude").StartsWith("2 fichiers : exclus"), "Les notifications d'action doivent aussi s'accorder.");
    }
    private async Task VerifyLegacyContentRecovery(BuildRequest request)
    {
        void Check(bool valid, string message) { if (!valid) throw new Exception(message); }
        async Task Click(Button button) { button.PerformClick(); while (busy) await Task.Delay(10); }
        LoadRequest(request); var source = new GitSource(request.Repository);
        var pins = new PinnedSources(request.Repository, source.Resolve(request.BaselineRef), source.Resolve(request.CandidateRef), DateTimeOffset.UtcNow);
        draft.Pin(pins); draft.Go(1); SaveDraft();
        var legacy = draft.Capture() with { Rules = Rules().Select(r => r with { Bound = false, BaselineSha256 = null, CandidateSha256 = null }).ToList() };
        RestoreDraft(legacy); Render();
        Check(draft.Step == 0 && sourceStage == 2 && originsAccepted && draft.Sources == null, "Une ancienne préparation Contenu doit reprendre à la sélection des sources, sans écran bloqué.");
        Check(ruleRows.All(r => !r.Bound) && fields["notesText"].Text == legacy.Fields["notesText"], "La migration doit conserver notes et choix sans fabriquer d'empreintes.");
        // Also recover an already-open legacy screen without restarting the application.
        draft.Pin(pins); draft.Go(1); Render();
        Check(recoverContentSources is { Visible: true, Enabled: true }, "Une action de récupération doit accompagner le blocage.");
        await Click(recoverContentSources!);
        Check(draft.Step == 0 && sourceStage == 2 && draft.Sources == null && !busy, "Le bouton de récupération doit être réellement opérationnel.");
        ReconcileRules(source.Inspect(pins.BaselineCommit), source.Inspect(pins.CandidateCommit)); draft.Pin(pins); draft.Go(1); Render(); PerformLayout();
        Check(checkAllContent.Enabled && ruleRows.Where(r => !r.Protected).All(r => r.Bound), "La vérification effective doit rétablir les cases et la sélection.");
        checkAllContent.AccessibilityObject.DoDefaultAction();
        Check(ruleRows.Count(r => r.Checked) > 0 && decisionActions[0].Enabled && !busy, "Le bouton Cocher les résultats doit fonctionner via son événement réel.");
        await Click(decisionActions[0]);
        Check(ruleRows.Where(r => !r.Protected).All(r => r.Usage == "shared") && !ruleRows.Any(r => r.Checked) && !busy, "Le bouton Inclure doit fonctionner via son événement réel.");
        checkAllContent.AccessibilityObject.DoDefaultAction();
        Check(ruleRows.Count(r => r.Checked) > 0, "La case d'en-tête doit fonctionner via son action accessible.");
        await Click(decisionActions[1]);
        Check(ruleRows.Where(r => !r.Protected).All(r => r.Usage == "exclude"), "Le bouton Exclure doit fonctionner via son événement réel.");
        checkAllContent.AccessibilityObject.DoDefaultAction(); await Click(decisionActions[2]);
        Check(ruleRows.Where(r => !r.Protected).All(r => r.Usage == "review") && ruleRows.Where(r => r.Protected).All(r => !r.Checked && r.Usage == "exclude"), "Le bouton Remettre à examiner doit préserver les exclusions protégées.");
        var bar = contentActionBar!; var tableLocation = rulesGrid.PointToScreen(Point.Empty); var actionsLocation = bar.PointToScreen(Point.Empty);
        Check(actionsLocation.Y + bar.Height <= tableLocation.Y && decisionActions[0].Left < decisionActions[1].Left && decisionActions[1].Left < decisionActions[2].Left, "Les actions doivent être ordonnées et placées directement au-dessus du tableau.");
        Check(ruleGridError == null, "Erreur de tableau pendant la récupération : " + ruleGridError);
        Check(headingHelp.Parent == heading.Parent && headingHelp.Left >= heading.Right && headingHelp is HelpMarker, "L'aide doit suivre le titre, sans bouton isolé.");
        var counts = (Baseline: source.FileCount(pins.BaselineCommit), Candidate: source.FileCount(pins.CandidateCommit)); var combined = counts.Baseline + counts.Candidate;
        await InspectWithActivity(source, pins.BaselineCommit, "Baseline", 0, combined); var halfway = Volatile.Read(ref measuredPercent);
        Check(halfway < 99, "La baseline seule ne doit pas atteindre la fin de la progression.");
        await InspectWithActivity(source, pins.CandidateCommit, "Version modifiée", counts.Baseline, combined);
        Check(Volatile.Read(ref measuredPercent) == 99 && halfway <= Volatile.Read(ref measuredPercent), "La deuxième source doit continuer la progression cumulée, sans remise à zéro.");
        using var picture = new Bitmap(Width, Height); DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "content-legacy-recovered.png"));
    }
}
