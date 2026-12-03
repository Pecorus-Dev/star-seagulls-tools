namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    // Keep persisted logical screen ids for old drafts; connection (id 1) is now a dialog.
    private int sourceStage;
    private bool originsAccepted;
    private readonly ToolStripMenuItem cacheSettingsItem = new("Cache Git…");
    private bool ConnectionLocked => draft.Step > 0;
    private int WorkflowStep => draft.Step == 0 ? sourceStage == 0 ? 0 : 2 : draft.Step + 2;
    private ForgejoConnectionEditor connectionEditor = null!;
    private ForgejoConnection? sessionConnection;
    private ForgejoAuthorization? sessionAuthorization;
    private ForgejoConnection? choicesRepositoryTarget;
    private Control repositorySection = null!;
    private Button validateRepository = null!;
    private bool repositoryChoiceLocked;
    private string? targetGitOrigin;
    private string ExpectedGitOrigin => smokeTest ? GitSource.GameOrigin : targetGitOrigin ?? throw new PublisherException("Validez le dépôt cible pour établir son cache Git.");
    private Panel OriginsPage()
    {
        var panel = new Panel { AutoScroll = true }; var body = Vertical(); panel.Controls.Add(body);
        SetStepHelp(0, ""); AddOriginChoices(body); return panel;
    }
    private Panel ConnectionPage()
    {
        connectionEditor = new(ConnectionPath, (action, name) => Run(action, name), InvalidateRepositorySelection, Activity, cancellation.Token);
        // Its login panel is reparented only while the modal connection window is open.
        return new Panel();
    }
    private void AddRepositorySelection(Control body)
    {
        var section = Vertical(); section.AutoSizeMode = AutoSizeMode.GrowAndShrink; section.Margin = Padding.Empty; repositorySection = section;
        var repositoryPanel = connectionEditor.RepositoryPanel; repositoryPanel.MinimumSize = new(1170, 0); repositoryPanel.Width = 1170;
        section.Controls.Add(repositoryPanel);
        validateRepository = new Button { Text = "Valider", AutoSize = true, AccessibleName = "Valider le dépôt du jeu" };
        validateRepository.Click += async (_, _) => await Run(ValidateGameRepository, "Validation du dépôt et chargement des versions");
        connectionEditor.PlaceRepositoryValidation(validateRepository);
        var refreshLine = new FlowLayoutPanel { AutoSize = true };
        refreshPublications = AddButton(refreshLine, "Actualiser", RefreshForgejo); refreshLine.Controls.Add(sourceRefreshDate); section.Controls.Add(refreshLine);
        connectionEditor.RefreshRequested = RefreshRepositorySelection; connectionEditor.CompactRepository();
        body.Controls.Add(section);
    }
    private void InvalidateRepositorySelection()
    {
        sessionConnection = null; sessionAuthorization = null; refreshed = null; verifiedConnectionTarget = null;
        forgejoUnavailable = !connectionEditor.Connected;
        if (!ready || loading) return;
        var previousTarget = choicesRepositoryTarget ?? draft.Release?.Connection;
        if (connectionEditor.SelectedConnection is { } selected && previousTarget != null && selected != previousTarget)
        {
            var before = loading; loading = true;
            try
            {
                baselineList.Items.Clear(); releaseList.Items.Clear(); draft.Baseline = null; draft.Release = null;
                fields["baseline"].Clear(); fields["candidate"].Clear();
                releasePreview.Text = "Validez le dépôt du jeu pour charger ses publications.";
            }
            finally { loading = before; }
        }
        UpdateConnectionStatus(); Edited(0);
    }
    private async Task ValidateGameRepository()
    {
        if (ConnectionLocked) throw new PublisherException("Revenez à la sélection des sources pour modifier le dépôt.");
        refreshed = null; verifiedConnectionTarget = null;
        Edited(0);
        var accepted = await connectionEditor.ValidateSelection();
        var identity = connectionEditor.VerifiedIdentity ?? throw new PublisherException("Identité du dépôt sélectionné absente.");
        Activity("Préparation du cache Git correspondant à la cible…");
        var cache = await Task.Run(() => GitSource.TargetCache(Path.Combine(store.Directory, "repository-caches"), fields["repository"].Text, accepted.Connection, identity));
        var before = loading; loading = true; fields["repository"].Text = cache; loading = before;
        targetGitOrigin = await Task.Run(() => new GitSource(cache).Origin);
        sessionConnection = accepted.Connection; sessionAuthorization = accepted.Authorization; choicesRepositoryTarget = accepted.Connection;
        await RefreshForgejo();
        repositoryChoiceLocked = true;
    }
    private Task InitializeRepositorySelection() => LoadRepositorySelection(true);
    private Task RefreshRepositorySelection() => RefreshRepositorySelection(null);
    private async Task RefreshRepositorySelection(Func<Task>? refresh)
    {
        repositoryChoiceLocked = false; InvalidateRepositorySelection();
        if (refresh != null) await refresh(); else await LoadRepositorySelection(false);
        Render();
    }
    private async Task LoadRepositorySelection(bool autoValidate)
    {
        if (!NeedsRepository || smokeTest) return;
        try
        {
            if (!connectionEditor.HasAccess)
            {
                Activity("Informations de connexion Forgejo requises…");
                if (!connectionEditor.ShowLogin(this)) { status.Text = "Connexion annulée. Les sources locales restent utilisables."; return; }
            }
            else
            {
                Activity("Connexion Forgejo et lecture des dépôts accessibles…");
                try { await connectionEditor.RefreshRepositories(); }
                catch (PublisherException ex) when (ex.Message.StartsWith("Connexion refusée", StringComparison.Ordinal))
                {
                    Activity("Accès Forgejo refusé : informations à corriger.");
                    if (!connectionEditor.ShowLogin(this)) { status.Text = "Connexion annulée. Aucun dépôt validé."; return; }
                }
            }
            if (autoValidate && connectionEditor.CanAutoValidate) await ValidateGameRepository();
            else status.Text = "Choisissez le dépôt cible, puis cliquez sur Valider.";
        }
        catch (PublisherException ex) { forgejoUnavailable = true; UpdateConnectionStatus(); status.Text = "Connexion ou dépôt indisponible : " + ex.Message + " Réessayez depuis la sélection des sources."; }
    }
    private async Task<bool> AdvanceSourceStage()
    {
        if (sourceStage == 0)
        {
            await EnterSourceSelection(InitializeRepositorySelection); return false;
        }
        return true;
    }
    private async Task EnterSourceSelection(Func<Task> initialize)
    {
        originsAccepted = true; sourceStage = 2; Render();
        if (NeedsRepository) await initialize();
    }
    private void NavigateWorkflow(int screen)
    {
        if (busy || welcome != null || screen == 1) return;
        if (screen == 0)
        {
            draft.Go(0); sourceStage = 0; originsAccepted = false; viewingSavedPackage = false;
            Edited(0); localApproval.Checked = false; refreshed = null; verifiedConnectionTarget = null;
            UpdateConnectionStatus(); SaveDraft(); Render(); return;
        }
        if (screen == 2)
        {
            if (!originsAccepted && draft.AvailableThrough < 1) return;
            draft.Go(0); sourceStage = 2; viewingSavedPackage = false; SaveDraft(); Render(); return;
        }
        Navigate(screen - 2);
    }
    private void PreviousWorkflow()
    {
        if (viewingSavedPackage) { viewingSavedPackage = false; packageDirectory = null; Render(); return; }
        var target = WorkflowStep - 1; if (target == 1) target = 0;
        NavigateWorkflow(Math.Max(0, target));
    }
    private void RenderConnectionStage()
    {
        connectionEditor.RepositoryPanel.Enabled = !busy && !ConnectionLocked;
        connectionEditor.LockRepositoryChoice(repositoryChoiceLocked);
        repositorySection.Visible = NeedsRepository;
        forgejoSettingsItem.Enabled = cacheSettingsItem.Enabled = !busy && !ConnectionLocked && !repositoryChoiceLocked;
        forgejoSettingsItem.ToolTipText = cacheSettingsItem.ToolTipText = repositoryChoiceLocked ? "Changer de cible pour déverrouiller les réglages." : ConnectionLocked ? "Revenez à la sélection des sources pour modifier les réglages." : "Configurer l'accès Forgejo";
        validateRepository.Enabled = !busy && !ConnectionLocked && !repositoryChoiceLocked && NeedsRepository && connectionEditor.CanValidate;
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
    private readonly RadioButton forgejo = new() { Text = "Dépôt Forgejo", Appearance = Appearance.Button, TextAlign = ContentAlignment.MiddleCenter, Padding = new(12, 4, 12, 4), Margin = new(0, 0, 8, 0) };
    private readonly RadioButton local = new() { Text = "Dossier local", Appearance = Appearance.Button, TextAlign = ContentAlignment.MiddleCenter, Padding = new(12, 4, 12, 4), Margin = Padding.Empty };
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
    protected override void OnLayout(LayoutEventArgs e)
    {
        // Measure the current font and scaled padding, rather than multiplying the reading scale twice.
        // Both choices share a compact size; extra window width remains available to the page.
        if (forgejo != null && local != null)
        {
            var forgejoSize = forgejo.GetPreferredSize(Size.Empty);
            var localSize = local.GetPreferredSize(Size.Empty);
            var size = new Size(Math.Max(forgejoSize.Width, localSize.Width), Math.Max(forgejoSize.Height, localSize.Height));
            if (forgejo.Size != size) forgejo.Size = size;
            if (local.Size != size) local.Size = size;
        }
        base.OnLayout(e);
    }
}
