namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private void VerifyContentControls()
    {
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        var saved = Rules();
        var hash = new string('a', 64); var other = new string('b', 64);
        SetRules([new("data/a.pak", "review", "", hash, other, true), new("cloud/server.xml", "review", "", null, other, true), new("data/old.lua", "review", "", hash, null, true), new("accounts/private.db", "exclude", "Protégé", null, other, true)]);
        Check(changeColumn is { Visible: false } && !changeFilter.Visible, "Les changements doivent être avancés et masqués initialement.");
        Check(rulesGrid.Columns[2].ReadOnly && rulesGrid.Columns[2] is DataGridViewTextBoxColumn, "La décision doit être un état lisible.");
        Check(decisionActions.All(b => !b.Enabled), "Aucune action sans case cochée.");
        var first = ruleRows[0]; draft.ContentReady(); draft.VersionReady(); draft.Verified();
        rulesGrid.CurrentCell = rulesGrid.Rows[0].Cells[0]; rulesGrid.BeginEdit(false);
        rulesGrid.CurrentCell.Value = true; rulesGrid.NotifyCurrentCellDirty(true); rulesGrid.CommitEdit(DataGridViewDataErrorContexts.Commit); rulesGrid.EndEdit();
        Check(first.Checked && first.Usage == "review" && draft.ReportVerified, "Cocher doit sélectionner sans changer la décision ni invalider le rapport.");
        Check(checkAllContent.CheckState == CheckState.Indeterminate && decisionActions.All(b => b.Enabled), "En-tête partiel et actions actives attendus.");
        pathFilter.Text = "cloud/";
        Check(!first.Checked && !ruleRows.Any(r => r.Checked) && decisionActions.All(b => !b.Enabled), "Le filtrage doit décocher les lignes masquées.");
        pathFilter.Text = "data/"; Check(visibleRules.Count == 2, "Filtre de dossier incorrect.");
        changeFilter.SelectedIndex = 3; Check(visibleRules.Count == 1 && visibleRules[0].Path == "data/old.lua", "Filtres combinés incorrects.");
        ToggleVisibleChecked(); Check(checkAllContent.CheckState == CheckState.Checked, "L'en-tête doit cocher les résultats affichés.");
        DecideSelection("exclude").GetAwaiter().GetResult();
        Check(ruleRows.Single(r => r.Path == "data/old.lua").Usage == "exclude" && first.Usage == "review" && !draft.ReportVerified, "L'action doit modifier uniquement les cases cochées et invalider le rapport.");
        pathFilter.Clear(); changeFilter.SelectedIndex = 0; decisionFilter.SelectedIndex = 1;
        Check(visibleRules.Count == 2, "Filtre à examiner incorrect."); SetVisibleChecked(true); DecideSelection("shared").GetAwaiter().GetResult();
        Check(visibleRules.Count == 0 && ruleRows.Count(r => r.Usage == "shared") == 2, "Action groupée / actualisation de filtre incorrecte.");
        decisionFilter.SelectedIndex = 0; ToggleVisibleChecked();
        var protectedRow = ruleRows.Single(r => r.Protected); protectedRow.Checked = true; protectedRow.Usage = "shared"; protectedRow.Reason = "unsafe";
        Check(!protectedRow.Checked && protectedRow.Usage == "exclude" && protectedRow.Reason == "Protégé" && ruleRows.Count(r => r.Checked) == 3, "Une exclusion protégée ne doit pas être cochable.");
        ToggleVisibleChecked(); Check(!ruleRows.Any(r => r.Checked) && checkAllContent.CheckState == CheckState.Unchecked, "L'en-tête doit aussi tout décocher.");
        SetVisibleChecked(true); DecideSelection("review").GetAwaiter().GetResult();
        Check(ruleRows.Count(r => r.Usage == "review") == 3 && !ruleRows.Any(r => r.Checked), "L'action doit terminer en décochant les fichiers traités.");
        ChangeDecisions(() => ApplyDecision(ruleRows, "shared")); SaveDecisionMemory();
        Check(Json.Read<List<ContentRule>>(DecisionMemoryPath).Count(r => r.Usage == "shared") == 3, "Mémorisation incomplète.");
        var bound = Rules(); SetRules([new("data/unverified", "review", "")]); SetVisibleChecked(true);
        Check(contentSourceWarning.Visible && !ruleRows[0].Checked && !checkAllContent.Enabled && ruleRows[0].Change == "—", "Sources non vérifiées : avertissement global et sélection bloquée.");
        SetRules(bound); PerformLayout(); PositionContentHeader();
        Check(checkAllContent.Width > 0 && checkAllContent.Bounds.IntersectsWith(rulesGrid.GetCellDisplayRectangle(0, -1, true)), "La case globale doit être placée dans l'en-tête.");
        Check(!string.IsNullOrWhiteSpace(decisionFilter.Text) && !string.IsNullOrWhiteSpace(changeFilter.Text), "Les filtres doivent montrer leur choix courant.");
        Check(ruleGridError == null, "Erreur d'affichage du tableau : " + ruleGridError);
        using (var picture = new Bitmap(Width, Height)) { DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "content-checkboxes.png")); }
        SetRules(saved); ApplyDecision(ruleRows, "shared"); RefreshRuleFilter();
    }
}
