namespace StarSeagulls.Publisher.Windows;

internal sealed partial class SteamMaintenanceForm
{
    private readonly SteamCmd steamCmd = new();
    private SteamCmdSettings steamSettings = null!;
    private SteamPublicBuild? publicBuild;
    private SteamBaseline? steamBaseline;
    private Button? checkSteamButton, downloadSteamButton, steamSettingsButton;
    private readonly Label steamState = new() { AutoSize = true, MaximumSize = new(1180, 0), Text = "Steam non vérifié. Configurez SteamCMD puis cliquez sur Vérifier Steam." };
    private string settingsFile = "";
    private void AddSteamCmdControls(FlowLayoutPanel input, string settingsDirectory)
    {
        settingsFile = Path.Combine(settingsDirectory, "steamcmd-settings.json");
        steamSettings = new("", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSeagullsPublisher", "steam-downloads"));
        if (File.Exists(settingsFile)) { try { steamSettings = Json.Read<SteamCmdSettings>(settingsFile); } catch (Exception) { steamState.Text = "Réglages SteamCMD illisibles. Ouvrez Réglages SteamCMD pour les remplacer."; } }
        input.Controls.Add(Hint("Récupérez le dernier client Windows de la branche publique Steam dans un dossier privé. Publisher compare ensuite ses fichiers à la baseline ; aucun jeu n'est lancé."));
        var buttons = new FlowLayoutPanel { AutoSize = true };
        steamSettingsButton = Add(buttons, "Réglages SteamCMD…", () => { using var form = new SteamCmdSettingsForm(steamSettings); if (form.ShowDialog(this) == DialogResult.OK && form.Result != null) { steamSettings = form.Result; SafePaths.RejectLinks(settingsFile); Directory.CreateDirectory(Path.GetDirectoryName(settingsFile)!); File.WriteAllBytes(settingsFile, Json.Bytes(steamSettings)); InvalidateSteam(); } return Task.CompletedTask; });
        checkSteamButton = Add(buttons, "Vérifier Steam", async () =>
        {
            publicBuild = null; steamBaseline = null;
            steamState.Text = "Recherche du build public Steam et lecture de la baseline Forgejo…";
            var found = await steamCmd.Latest(steamSettings, cancellation.Token);
            var baseline = await service.FetchBaseline(repository.Text, cancellation.Token); publicBuild = found; steamBaseline = baseline;
            steamState.Text = baseline.BuildId == found.BuildId ? $"Build {found.BuildId} déjà référencé par la baseline. Vous pouvez recontrôler les fichiers par téléchargement." : $"Steam public : {found.BuildId} — baseline : {baseline.BuildId ?? "build non qualifié"}. Téléchargement disponible.";
            report.Text = $"Steam public vérifié le {found.CheckedAt.LocalDateTime:g}\r\nBuild : {found.BuildId}\r\nBaseline Forgejo : {baseline.Commit}\r\nBuild de baseline : {baseline.BuildId ?? "inconnu (ancienne référence)"}\r\nLe numéro seul ne prouve pas l'égalité des fichiers. Aucun téléchargement ni import effectué.";
        });
        downloadSteamButton = Add(buttons, "Télécharger et comparer…", async () =>
        {
            var requested = publicBuild ?? throw new PublisherException("Vérifiez Steam avant téléchargement.");
            if (!Confirm($"Télécharger et vérifier le client Windows Steam, build public annoncé {requested.BuildId} ?\r\nUn dossier neuf sera créé sous : {steamSettings.DownloadRoot}\r\nLe jeu complet reste privé. Aucun commit ni envoi Forgejo à cette étape.")) return;
            // Stale selection never survives a failed or interrupted acquisition.
            publicBuild = null;
            var progress = new Progress<string>(message => { steamState.Text = message; status.Text = message; });
            var acquired = await steamCmd.Download(steamSettings, requested, repository.Text, workspace.Text, progress, cancellation.Token);
            original.Text = acquired.Directory;
            if (await service.IsCurrentAcquisition(repository.Text, acquired, cancellation.Token)) { steamState.Text = "Base Steam déjà à jour : build et fichiers identiques. Aucune nouvelle baseline créée."; report.Text = steamState.Text + "\r\nOriginal vérifié : " + acquired.Directory; return; }
            plan = await service.Analyze(repository.Text, acquired.Directory, workspace.Text, cancellation.Token);
            if (plan.Inventory.Hash != acquired.Inventory.Hash) { plan = null; throw new PublisherException("Les fichiers acquis ont changé avant l'analyse. Recommencez le contrôle."); }
            evidence.Text = $"Acquisition SteamCMD app_update 212070 validate, branche publique Windows ; build {requested.BuildId}, vérification terminée le {acquired.ValidatedAt:O}. Inventaire SHA-256 : {acquired.Inventory.Hash}.";
            acquisition.Checked = false; page = 1; ShowPlan(); steamState.Text = "Acquisition vérifiée. Examinez les différences et validez l'import de cette baseline.";
        });
        input.Controls.Add(buttons); input.Controls.Add(steamState);
        repository.TextChanged += (_, _) => InvalidateSteam(); workspace.TextChanged += (_, _) => InvalidateSteam();
    }
    private void InvalidateSteam() { publicBuild = null; steamBaseline = null; steamState.Text = "Réglages modifiés. Vérifiez Steam à nouveau."; }
    private void RenderSteamCmd()
    {
        if (steamSettingsButton != null) steamSettingsButton.Enabled = !busy && plan == null && receipt == null;
        if (checkSteamButton != null) checkSteamButton.Enabled = !busy && plan == null && receipt == null;
        if (downloadSteamButton != null) downloadSteamButton.Enabled = !busy && plan == null && receipt == null && publicBuild != null;
    }
}
