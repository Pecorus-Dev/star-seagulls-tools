namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private SourceIdentity? baselineForPlanning;
    private bool planningReady;
    private readonly Label planningSummary = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly ComboBox historyChoices = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Visible = false };
    private string? betaIndexHash;
    private string? localHistoryStamp;
    private string HistorySettingsFile => Path.Combine(store.Directory, "history-settings.json");
    private sealed record HistorySettings(string Contract, string Adoption);
    private string PlanningMode => ExperimentActive ? "experiment" : HasLocalSource ? "local" : "publication";
    private string PlanningContext()
    {
        string? Digest(string field) => File.Exists(fields[field].Text) ? Json.FileHash(fields[field].Text) : null;
        return Json.Hash(Json.Bytes(new { baselineForPlanning, candidate = draft.Sources?.CandidateCommit, mode = PlanningMode, output = Path.GetFullPath(fields["output"].Text), trust = fields["historyTrust"].Text, trustHash = Digest("historyTrust"), contract = fields["historyContract"].Text, contractHash = Digest("historyContract") }));
    }
    private void AddPlanningSummary(TableLayoutPanel table)
    {
        foreach (var name in new[] { "autoVersion", "autoVersionContext", "historyMode", "historyContext", "historyHash", "historyOrigin" }) fields[name] = new TextBox();
        var row = table.RowCount++; table.Controls.Add(planningSummary, 0, row); table.SetColumnSpan(planningSummary, 3);
        table.SizeChanged += (_, _) => planningSummary.MaximumSize = new(Math.Max(100, table.ClientSize.Width - 12), 0);
        row = table.RowCount++; table.Controls.Add(historyChoices, 0, row); table.SetColumnSpan(historyChoices, 3);
        historyChoices.SelectionChangeCommitted += async (_, _) => await Run(async () =>
        {
            if (historyChoices.SelectedItem is not HistoryCandidate choice) return;
            var verified = await Task.Run(() => PackagePlanning.VerifyLocal(choice));
            Edited(2); BindPrevious(verified, "local-choice");
        });
    }
    private void AddPlanningAdvanced(TableLayoutPanel table)
    {
        var manual = Field(table, "previous", "Manifeste précédent (manuel)", 2, "file");
        manual.TextChanged += (_, _) => { if (!loading) { fields["historyMode"].Text = "manual"; planningReady = false; } };
        foreach (var pair in new[] { ("historyContract", "Contrat public adopté"), ("historyTrust", "Accord de confiance (clé publique)") })
        {
            var box = Field(table, pair.Item1, pair.Item2, 2, "file"); box.TextChanged += (_, _) => { if (!loading) planningReady = false; };
        }
        var actions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        AddButton(actions, "Revenir au choix automatique", async () => { Edited(2); fields["historyMode"].Text = "auto"; await ResolveVersionDefaults(); });
        AddButton(actions, "Déclarer un premier paquet…", () =>
        {
            if (MessageBox.Show(this, "Déclarer explicitement un premier paquet sans reprise d'historique ? Cette déclaration ne prouve pas l'absence de bêta sur le site. Une publication réelle vérifiera encore la chaîne publiée.", "Premier paquet déclaré", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            {
                Edited(2); fields["historyMode"].Text = "first"; fields["historyContext"].Text = PlanningContext(); BindFirst("first-declared");
            }
            return Task.CompletedTask;
        });
        var row = table.RowCount++; table.Controls.Add(actions, 0, row); table.SetColumnSpan(actions, 3);
    }
    private void ResetPlanningChoice()
    {
        baselineApprovalMissing = false; baselineForPlanning = null; planningReady = false; betaIndexHash = localHistoryStamp = null;
        foreach (var name in new[] { "autoVersion", "autoVersionContext", "historyContext", "historyHash", "historyOrigin" }) fields[name].Clear();
        fields["historyMode"].Text = "auto"; historyChoices.Items.Clear(); historyChoices.Visible = false;
        planningSummary.Text = "Paquet précédent : à rechercher après validation des sources.";
    }
    private void LoadHistorySettings()
    {
        fields["historyTrust"].Clear(); fields["historyContract"].Clear();
        if (!File.Exists(HistorySettingsFile)) return;
        try { var settings = Json.Read<HistorySettings>(HistorySettingsFile); fields["historyTrust"].Text = settings.Adoption; fields["historyContract"].Text = settings.Contract; }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException) { planningSummary.Text = "Réglages d'historique à renseigner à nouveau."; }
    }
    private void RememberHistorySettings() => store.Materialize("history-settings.json", Json.Bytes(new HistorySettings(fields["historyContract"].Text, fields["historyTrust"].Text)));
    private void SuggestPatchVersion()
    {
        var tag = CandidateFromRepository ? draft.Release?.Release.Tag : null; if (string.IsNullOrWhiteSpace(tag)) return;
        var context = Json.Hash(Json.Bytes(new { tag, mode = PlanningMode, output = Path.GetFullPath(fields["output"].Text) }));
        var current = fields["version"].Text;
        if (current.Length > 0 && current != fields["autoVersion"].Text) return;
        if (current.Length > 0 && fields["autoVersionContext"].Text == context && !Directory.Exists(Path.Combine(fields["output"].Text, current)) && !File.Exists(Path.Combine(fields["output"].Text, current))) return;
        fields["version"].Text = PackagePlanning.SuggestVersion(tag, ExperimentActive, fields["output"].Text);
        fields["autoVersion"].Text = fields["version"].Text; fields["autoVersionContext"].Text = context;
    }
    private async Task ResolveVersionDefaults()
    {
        planningReady = false; historyChoices.Visible = false; historyChoices.Items.Clear();
        var before = loading; loading = true; var initial = InputStamp();
        try
        {
            SuggestPatchVersion();
            if (baselineForPlanning == null) { planningSummary.Text = "Paquet précédent : revérifiez d'abord les sources."; return; }
            var context = PlanningContext(); var mode = fields["historyMode"].Text;
            if (mode == "first" && fields["historyContext"].Text == context) { BindFirst("first-declared"); return; }
            if (mode == "manual")
            {
                if (string.IsNullOrWhiteSpace(fields["previous"].Text)) { planningSummary.Text = "Choisissez un manifeste précédent ou revenez au choix automatique."; return; }
                var path = fields["previous"].Text; var candidate = new HistoryCandidate(path, Json.FileHash(path), PackageVerifier.ReadManifest(path));
                await Task.Run(() => PackagePlanning.VerifyLocal(candidate)); BindPrevious(candidate, "manual"); return;
            }
            fields["historyMode"].Text = "auto";
            if (PlanningMode == "publication")
            {
                planningSummary.Text = "Recherche de la dernière bêta publiée…"; Activity(planningSummary.Text);
                if (!File.Exists(fields["historyTrust"].Text) || !File.Exists(fields["historyContract"].Text))
                {
                    planningSummary.Text = "Historique bêta non vérifié : renseignez le contrat et l'accord de confiance dans les détails techniques, ou choisissez explicitement un manifeste / premier paquet."; return;
                }
                var head = await ReadBetaHistory(); betaIndexHash = head?.IndexSha256;
                RememberHistorySettings();
                if (head == null) { BindFirst("beta-empty"); return; }
                var cached = store.Materialize("history/beta-" + head.Index.ManifestSha256 + ".json", head.ManifestBytes);
                BindPrevious(new(cached, head.Index.ManifestSha256, PackageVerifier.ReadManifest(cached)), "beta");
            }
            else
            {
                Activity("Recherche des paquets locaux compatibles…");
                var root = fields["output"].Text; var baseline = baselineForPlanning; var kind = PlanningMode;
                var found = await Task.Run(() => PackagePlanning.FindLocal(root, baseline.Identity, baseline.InventorySha256, kind));
                localHistoryStamp = HistoryStamp(found);
                if (found.Issues.Count > 0) throw new PublisherException("Historique local illisible : " + string.Join(" ; ", found.Issues));
                if (found.Tips.Count == 0)
                {
                    if (found.Incompatible > 0) { planningSummary.Text = "Aucun paquet compatible avec cette base. Déclarez explicitement un premier paquet pour cette nouvelle chaîne."; return; }
                    BindFirst("local-empty"); return;
                }
                if (found.Tips.Count > 1)
                {
                    var savedChoice = fields["historyContext"].Text == context && fields["historyOrigin"].Text == "local-choice" ? found.Tips.SingleOrDefault(t => t.ManifestSha256 == fields["historyHash"].Text) : null;
                    if (savedChoice != null) { BindPrevious(await Task.Run(() => PackagePlanning.VerifyLocal(savedChoice)), "local-choice"); return; }
                    historyChoices.Items.AddRange(found.Tips.Cast<object>().ToArray()); historyChoices.Visible = true;
                    planningSummary.Text = "Plusieurs historiques compatibles : choisissez le paquet précédent."; return;
                }
                var selected = await Task.Run(() => PackagePlanning.VerifyLocal(found.Tips[0])); BindPrevious(selected, "local");
            }
        }
        catch { planningReady = false; planningSummary.Text = "Historique non vérifié. Réessayez ou utilisez un choix explicite dans les détails techniques."; throw; }
        finally { loading = before; if (!before && initial != InputStamp()) Edited(2); }
    }
    private async Task<VerifiedBeta?> ReadBetaHistory()
    {
        var adoption = Json.Read<Adoption>(fields["historyTrust"].Text); var contract = File.ReadAllBytes(fields["historyContract"].Text);
        using var http = new BetaHistoryHttp(); return await BetaHistory.Read(http.Read, adoption, contract, cancellation.Token);
    }
    private static string HistoryStamp(LocalHistory history) => Json.Hash(Json.Bytes(new { tips = history.Tips.Select(t => t.ManifestSha256).Order(StringComparer.Ordinal), history.Incompatible, history.Issues }));
    private void BindFirst(string origin)
    {
        var before = loading; loading = true;
        try { fields["previous"].Clear(); fields["build"].Text = "1"; fields["historyHash"].Clear(); fields["historyOrigin"].Text = origin; fields["historyContext"].Text = PlanningContext(); planningSummary.Text = origin == "first-declared" ? "Paquet précédent : aucun — premier paquet déclaré manuellement." : "Paquet précédent : aucun — premier paquet."; planningReady = baselineForPlanning != null; }
        finally { loading = before; }
    }
    private void BindPrevious(HistoryCandidate choice, string origin)
    {
        var baseline = baselineForPlanning ?? throw new PublisherException("Revérifiez les sources.");
        if (!PackagePlanning.Compatible(choice.Manifest, baseline.Identity, baseline.InventorySha256, PlanningMode)) throw new PublisherException("Le paquet précédent utilise une autre base ou un autre mode. Une nouvelle chaîne doit être choisie explicitement.");
        if (choice.Manifest.Build >= Builder.MaxCounter) throw new PublisherException("Compteur de build épuisé.");
        var before = loading; loading = true;
        try { fields["previous"].Text = choice.ManifestPath; fields["build"].Text = (choice.Manifest.Build + 1).ToString(); fields["historyHash"].Text = choice.ManifestSha256; fields["historyOrigin"].Text = origin; fields["historyContext"].Text = PlanningContext(); planningSummary.Text = $"Paquet précédent : {choice.Manifest.Version} / build {choice.Manifest.Build}" + (origin == "beta" ? " — bêta publiée et signatures vérifiées." : origin == "manual" ? " — choix manuel vérifié localement." : " — paquet privé vérifié."); planningReady = true; }
        finally { loading = before; }
    }
    private void RequirePlanningReady()
    {
        if (!planningReady || fields["historyContext"].Text != PlanningContext()) throw new PublisherException("Choisissez un historique précédent vérifié ou déclarez explicitement un premier paquet dans les détails techniques.");
    }
    private async Task CheckPlanningUnchanged()
    {
        RequirePlanningReady();
        var origin = fields["historyOrigin"].Text;
        if (origin is "beta" or "beta-empty")
        {
            Activity("Revérification de l'annonce bêta…");
            if ((await ReadBetaHistory())?.IndexSha256 != betaIndexHash) throw new PublisherException("L'annonce bêta a changé. Revenez à Version et notes puis actualisez le paquet précédent.");
        }
        if (origin.StartsWith("local", StringComparison.Ordinal))
        {
            var baseline = baselineForPlanning!; var root = fields["output"].Text; var mode = PlanningMode;
            if (HistoryStamp(await Task.Run(() => PackagePlanning.FindLocal(root, baseline.Identity, baseline.InventorySha256, mode))) != localHistoryStamp) throw new PublisherException("L'historique privé a changé. Actualisez le paquet précédent et relancez les vérifications.");
        }
        if (fields["previous"].Text.Length > 0 && Json.FileHash(fields["previous"].Text) != fields["historyHash"].Text) throw new PublisherException("Le manifeste précédent a changé. Actualisez l'historique.");
        SafePaths.Version(fields["version"].Text);
        var destination = Path.Combine(fields["output"].Text, fields["version"].Text);
        if (Directory.Exists(destination) || File.Exists(destination)) throw new PublisherException("Cette version existe déjà. Choisissez une nouvelle version ; aucun paquet ne sera écrasé.");
    }
    private async Task VerifyPlanningDefaults()
    {
        fields["output"].Text = Path.Combine(store.Directory, "planning-fixture-" + Guid.NewGuid().ToString("N"));
        fields["version"].Clear();
        await ResolveVersionDefaults(); RequirePlanningReady();
        if (fields["version"].Text != "private-fixture-test.1" || fields["previous"].Text.Length > 0 || fields["build"].Text != "1") throw new Exception("Premier essai automatique incorrect.");
        await ResolveVersionDefaults();
        if (fields["version"].Text != "private-fixture-test.1") throw new Exception("Une retouche ne doit pas consommer une itération.");
        fields["version"].Text = "custom-private-name"; await ResolveVersionDefaults();
        if (fields["version"].Text != "custom-private-name") throw new Exception("Version manuelle écrasée.");
        fields["version"].Text = fields["autoVersion"].Text; await ResolveVersionDefaults(); await CheckPlanningUnchanged();
        Render(); PerformLayout(); using var picture = new Bitmap(Width, Height); DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "automatic-package-version.png"));
    }
    private async Task VerifyPlanningContinuation(string package)
    {
        Navigate(2); Render();
        await ResolveVersionDefaults(); RequirePlanningReady();
        if (fields["version"].Text != "private-fixture-test.2" || fields["previous"].Text != Path.Combine(package, "manifest.json") || fields["build"].Text != "2") throw new Exception("Itération suivante ou historique privé incorrect.");
        await CheckPlanningUnchanged();
        var previousPath = fields["previous"].Text; var bytes = File.ReadAllBytes(previousPath);
        File.AppendAllText(previousPath, " ");
        try { await CheckPlanningUnchanged(); throw new Exception("Historique modifié accepté."); } catch (PublisherException) { } finally { File.WriteAllBytes(previousPath, bytes); }
        // A parallel valid manifest is sufficient to make automatic chain selection ambiguous.
        var parallel = Path.Combine(fields["output"].Text, "parallel"); Directory.CreateDirectory(parallel);
        var sourceManifest = PackageVerifier.ReadManifest(previousPath);
        File.WriteAllBytes(Path.Combine(parallel, "manifest.json"), Json.Bytes(sourceManifest with { Version = "parallel" }));
        await ResolveVersionDefaults();
        if (planningReady || !historyChoices.Visible || historyChoices.Items.Count != 2) throw new Exception("Ambiguïté d'historique masquée.");
        var chosen = (HistoryCandidate)historyChoices.Items.Cast<object>().Single(o => ((HistoryCandidate)o).ManifestPath == previousPath);
        await Task.Run(() => PackagePlanning.VerifyLocal(chosen)); BindPrevious(chosen, "local-choice");
        await ResolveVersionDefaults(); RequirePlanningReady();
        if (fields["previous"].Text != previousPath) throw new Exception("Choix explicite d'historique perdu au clic Suivant.");
    }
}
