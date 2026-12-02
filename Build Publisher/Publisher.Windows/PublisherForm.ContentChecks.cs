namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private void VerifyContentControls()
    {
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
        var saved = Rules();
        var hash = new string('a', 64); var other = new string('b', 64);
        SetRules([new("data/a.pak", "review", "", hash, other, true), new("cloud/server.xml", "review", "", null, other, true), new("data/old.lua", "review", "", hash, null, true), new("accounts/private.db", "exclude", "Protégé", null, other, true)]);
        pathFilter.Text = "data/"; Check(visibleRules.Count == 2, "Filtre de dossier incorrect.");
        changeFilter.SelectedIndex = 3; Check(visibleRules.Count == 1 && visibleRules[0].Path == "data/old.lua", "Filtres combinés incorrects.");
        rulesGrid.SelectAll(); DecideSelection("exclude").GetAwaiter().GetResult();
        Check(ruleRows.Single(r => r.Path == "data/old.lua").Usage == "exclude" && ruleRows.Single(r => r.Path == "data/a.pak").Usage == "review", "L'action groupée a touché une ligne masquée.");
        pathFilter.Clear(); changeFilter.SelectedIndex = 0; decisionFilter.SelectedIndex = 1;
        Check(visibleRules.Count == 2, "Filtre à examiner incorrect."); rulesGrid.SelectAll(); DecideSelection("shared").GetAwaiter().GetResult();
        Check(visibleRules.Count == 0 && ruleRows.Count(r => r.Usage == "shared") == 2, "Action groupée / actualisation de filtre incorrecte.");
        decisionFilter.SelectedIndex = 0; rulesGrid.SelectAll(); DecideSelection("review").GetAwaiter().GetResult();
        var protectedRow = ruleRows.Single(r => r.Protected); protectedRow.Usage = "shared"; protectedRow.Reason = "unsafe";
        Check(protectedRow.Usage == "exclude" && protectedRow.Reason == "Protégé", "Exclusion protégée modifiable.");
        ChangeDecisions(() => ApplyDecision(ruleRows, "shared")); SaveDecisionMemory();
        Check(Json.Read<List<ContentRule>>(DecisionMemoryPath).Count(r => r.Usage == "shared") == 3, "Mémorisation incomplète.");
        Check(!string.IsNullOrWhiteSpace(decisionFilter.Text) && !string.IsNullOrWhiteSpace(changeFilter.Text), "Les filtres doivent montrer leur choix courant.");
        using (var picture = new Bitmap(Width, Height)) { DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "content-bulk.png")); }
        SetRules(saved); ApplyDecision(ruleRows, "shared"); RefreshRuleFilter();
    }
}
