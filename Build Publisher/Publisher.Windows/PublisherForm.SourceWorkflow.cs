namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    // The first three screens feed the existing source-validation state in PreparationDraft.
    // Only ValidateSources can unlock content; connection never counts as source validation.
    private int sourceStage;
    private bool originsAccepted;
    private readonly CheckBox automaticConnection = new() { Text = "Connexion automatique", AutoSize = true };
    private readonly Label connectionDestination = new() { AutoSize = true, MaximumSize = new(1050, 0), Padding = new(0, 12, 0, 12) };
    private readonly ToolStripMenuItem cacheSettingsItem = new("Cache Git…");
    private bool ConnectionLocked => draft.Step > 0 || sourceStage == 2;
    private int WorkflowStep => draft.Step == 0 ? sourceStage : draft.Step + 2;
    private string PreferencesPath => Path.Combine(store.Directory, "forgejo-preferences.json");
    private Panel OriginsPage()
    {
        var panel = new Panel { AutoScroll = true }; var body = Vertical(); body.Padding = new(8); panel.Controls.Add(body);
        SetStepHelp(0, "Choisissez l'origine de chaque source.");
        AddOriginChoices(body);
        return panel;
    }
    private ForgejoConnectionEditor connectionEditor = null!;
    private ForgejoConnection? sessionConnection;
    private ForgejoAuthorization? sessionAuthorization;
    private Panel ConnectionPage()
    {
        var panel = new Panel { AutoScroll = true }; var body = Vertical(); body.Padding = new(8); panel.Controls.Add(body);
        SetStepHelp(1, "Connectez-vous puis choisissez le dépôt du jeu. Suivant vérifie le dépôt et charge ses références.");
        connectionEditor = new(ConnectionPath, (action, name) => Run(action, name), () =>
        {
            sessionConnection = null; sessionAuthorization = null; refreshed = null; verifiedConnectionTarget = null;
            if (ready && !loading) { UpdateConnectionStatus(); Edited(0); }
        }, Activity, cancellation.Token);
        body.Controls.Add(connectionEditor);
        automaticConnection.Checked = ForgejoPreferences.Load(PreferencesPath);
        automaticConnection.CheckedChanged += (_, _) => { if (!loading) ForgejoPreferences.Save(PreferencesPath, automaticConnection.Checked); };
        body.Controls.Add(automaticConnection);
        return panel;
    }
    private async Task ConnectSourceStage(Func<Task>? connect = null)
    {
        if (ConnectionLocked) throw new PublisherException("Revenez à l'étape Connexion pour modifier ou revérifier l'accès.");
        await (connect ?? (() => QuickConnect()))();
        RenderConnectionStage();
        if (RepositoryChoicesAvailable) status.Text = "Connexion réussie et choix chargés. Cliquez sur Suivant pour sélectionner les sources.";
        else status.Text = "Bloqué : connexion non validée. Complétez les paramètres ou réessayez avant de poursuivre.";
    }
    private async Task EnterConnectionStage(Func<Task>? connect = null)
    {
        sourceStage = 1;
        Render();
        if (automaticConnection.Checked) await ConnectSourceStage(connect);
    }
    private async Task<bool> AdvanceSourceStage()
    {
        if (sourceStage == 0)
        {
            originsAccepted = true;
            if (NeedsRepository) await EnterConnectionStage(); else sourceStage = 2;
            return false;
        }
        if (sourceStage == 1)
        {
            if (!RepositoryChoicesAvailable) await ConnectSourceStage();
            if (!RepositoryChoicesAvailable) return false;
            sourceStage = 2;
            return false;
        }
        if (NeedsRepository && !RepositoryChoicesAvailable)
            throw new PublisherException("La connexion n'est plus validée. Revenez à l'étape Connexion pour la rétablir.");
        return true;
    }
    private void NavigateWorkflow(int screen)
    {
        if (busy || welcome != null) return;
        if (screen <= 1)
        {
            if (screen == 1 && (!NeedsRepository || !originsAccepted)) return;
            draft.Go(0); sourceStage = screen; viewingSavedPackage = false;
            Edited(0); localApproval.Checked = false; refreshed = null; verifiedConnectionTarget = null;
            if (screen == 0) originsAccepted = false;
            UpdateConnectionStatus(); SaveDraft(); Render();
            // Going back never initiates a network request. Suivant / Se connecter remains explicit.
            return;
        }
        if (screen == 2)
        {
            if (draft.AvailableThrough < 1 && (!originsAccepted || NeedsRepository && !RepositoryChoicesAvailable)) return;
            draft.Go(0); sourceStage = 2; viewingSavedPackage = false; SaveDraft(); Render(); return;
        }
        Navigate(screen - 2);
    }
    private void PreviousWorkflow()
    {
        if (viewingSavedPackage) { viewingSavedPackage = false; packageDirectory = null; Render(); return; }
        var target = WorkflowStep - 1;
        if (target == 1 && !NeedsRepository) target = 0;
        NavigateWorkflow(Math.Max(0, target));
    }
    private void RenderConnectionStage()
    {
        var text = "Renseignez votre accès dans cette étape.";
        try
        {
            if (File.Exists(ConnectionPath))
            {
                var c = Json.Read<ForgejoConnection>(ConnectionPath).Validate();
                var saved = WindowsCredentials.Read(c.CredentialTarget);
                var auth = saved == null ? null : ForgejoAuthorization.FromWindows(saved);
                text = $"Serveur : {c.Server}\r\nDépôt : {c.Owner}/{c.Repository}\r\n" + (auth == null ? "Accès à renseigner" : auth.IsPassword ? "Identifiant : " + auth.User + " — mot de passe mémorisé" : "Jeton mémorisé sur ce poste");
            }
        }
        catch { text = "Paramètres mémorisés à vérifier avant connexion."; }
        connectionDestination.Text = text;
        connectionEditor.Enabled = !busy && !ConnectionLocked;
        forgejoSettingsItem.Enabled = cacheSettingsItem.Enabled = !busy && !ConnectionLocked;
        forgejoSettingsItem.ToolTipText = cacheSettingsItem.ToolTipText = ConnectionLocked ? "Revenez à l'étape Connexion pour modifier les sources." : "Configurer l'accès avant validation";
        automaticConnection.Enabled = !busy && !ConnectionLocked;
        connectionSettingsLink.Enabled = !busy && !ConnectionLocked;
    }
}

internal sealed class SourceList : ComboBox
{
    public SourceList() { Dock = DockStyle.Top; DropDownStyle = ComboBoxStyle.DropDownList; }
    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); DropDownWidth = Math.Max(1, Width); }
    // Reading scale and DPI can change native popup dimensions independently from layout.
    // Align after those transformations, just before Windows displays the list.
    protected override void OnDropDown(EventArgs e) { DropDownWidth = Math.Max(1, Width); base.OnDropDown(e); }
}

internal static class ForgejoPreferences
{
    private sealed record Preferences(bool AutomaticConnection);
    internal static bool Load(string path) { try { return File.Exists(path) && Json.Read<Preferences>(path).AutomaticConnection; } catch { return false; } }
    internal static void Save(string path, bool enabled)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var pending = path + ".pending"; File.WriteAllBytes(pending, Json.Bytes(new Preferences(enabled))); File.Move(pending, path, true);
    }
}

// Mutually exclusive, keyboard-accessible native radio buttons presented as visible choice buttons.
internal sealed class SourceModeSelector : FlowLayoutPanel
{
    private readonly RadioButton forgejo = new() { Text = "Dépôt Forgejo", Appearance = Appearance.Button, AutoSize = true, Padding = new(16, 8, 16, 8) };
    private readonly RadioButton local = new() { Text = "Dossier local", Appearance = Appearance.Button, AutoSize = true, Padding = new(16, 8, 16, 8) };
    public event EventHandler? SelectedIndexChanged;
    public int SelectedIndex { get => local.Checked ? 1 : 0; set { if (value == 1) local.Checked = true; else forgejo.Checked = true; } }
    public new string Text { get => SelectedIndex == 1 ? local.Text : forgejo.Text; set => base.Text = value; }
    public SourceModeSelector()
    {
        AutoSize = true; WrapContents = false; forgejo.Checked = true; Controls.AddRange([forgejo, local]);
        foreach (var choice in new[] { forgejo, local }) choice.CheckedChanged += (_, _) =>
        {
            choice.BackColor = choice.Checked ? SystemColors.Highlight : SystemColors.Control;
            choice.ForeColor = choice.Checked ? SystemColors.HighlightText : SystemColors.ControlText;
            if (choice.Checked) SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        };
        forgejo.BackColor = SystemColors.Highlight; forgejo.ForeColor = SystemColors.HighlightText;
    }
}
