namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly ToolStripMenuItem forgejoSettingsItem = new("&Forgejo…");
    private readonly Label connectionStatus = new() { AutoSize = true, Padding = new(0, 3, 8, 3) };
    private readonly LinkLabel connectionSettingsLink = new() { Text = "Configurer…", AutoSize = true, Padding = new(0, 3, 0, 3), AccessibleName = "Ouvrir les paramètres de connexion Forgejo" };
    private string? verifiedConnectionTarget;
    private bool hasStoredAccess;
    private readonly Button quickConnection = new() { Text = "Se connecter à Forgejo", AutoSize = true, AccessibleName = "Connexion rapide Forgejo" };
    private Button? refreshPublications;
    private bool RepositoryChoicesAvailable => refreshed != null && verifiedConnectionTarget != null;
    private async Task<bool> EnsureInitialRepositoryChoices(Func<Task>? connect = null)
    {
        if (!NeedsRepository) return true;
        if (!RepositoryChoicesAvailable)
        {
            await (connect ?? (() => QuickConnect()))();
            if (!RepositoryChoicesAvailable)
            {
                status.Text = "Bloqué : connexion non validée. Vos choix sont conservés ; cliquez sur Suivant pour réessayer.";
                return false;
            }
        }
        if ((BaselineFromRepository && baselineList.SelectedItem == null) || (CandidateFromRepository && releaseList.SelectedItem == null))
        {
            sourceSummary.Text = "Choix Forgejo chargés. Sélectionnez " +
                (BaselineFromRepository && CandidateFromRepository ? "la baseline et la publication" : BaselineFromRepository ? "la baseline" : "la publication") +
                ", puis cliquez sur Suivant. Aucun choix n'est fait automatiquement.";
            return false;
        }
        return true;
    }
    private async Task QuickConnect(Func<Task>? configure = null, Func<Task>? refresh = null)
    {
        if (configure == null && refresh == null) UpdateConnectionStatus();
        if (!hasStoredAccess)
        {
            await (configure ?? ConfigureForgejo)();
            if (verifiedConnectionTarget == null) return;
        }
        await (refresh ?? RefreshForgejo)();
    }
    private void RenderRepositoryChoices()
    {
        var available = RepositoryChoicesAvailable;
        releaseList.Enabled = !busy && CandidateFromRepository && available && releaseList.Items.Count > 0;
        baselineList.Enabled = !busy && BaselineFromRepository && available && baselineList.Items.Count > 0;
        quickConnection.Enabled = !busy && NeedsRepository && !ConnectionLocked;
        quickConnection.Text = !NeedsRepository ? "Connexion non requise (local)" : available ? "Reconnecter / actualiser Forgejo" : hasStoredAccess ? "Se connecter à Forgejo" : "Configurer la connexion…";
        if (refreshPublications != null) refreshPublications.Enabled = !busy && NeedsRepository && verifiedConnectionTarget != null;
    }
    private readonly ComboBox releaseList = new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Top, AccessibleName = "Publication Forgejo du jeu", DropDownWidth = 1000 };
    private readonly TextBox releasePreview = new() { Multiline = true, ReadOnly = true, Dock = DockStyle.Top, Height = 130, ScrollBars = ScrollBars.Vertical, Text = "Configurez la connexion Forgejo puis actualisez les publications du jeu." };
    private readonly Label notesOrigin = new() { AutoSize = true, MaximumSize = new(900, 0) };
    private string ConnectionPath => Path.Combine(store.Directory, "forgejo-connection.json");
    private Task ConfigureForgejo()
    {
        if (ConnectionLocked) throw new PublisherException("Revenez à l'étape Connexion pour modifier les paramètres Forgejo.");
        using var dialog = new ForgejoSettingsForm(ConnectionPath, verifiedConnectionTarget);
        dialog.ShowDialog(this);
        if (dialog.AccessUpdated || dialog.AccessForgotten) { refreshed = null; Edited(0); verifiedConnectionTarget = dialog.ConnectionVerified ? Json.Read<ForgejoConnection>(ConnectionPath).Validate().CredentialTarget : null; sourceSummary.Text = dialog.ConnectionVerified ? "Connexion réussie. Cliquez sur Suivant pour charger les choix du dépôt." : "Accès modifié ou oublié. Cliquez sur Suivant pour vous connecter avant de poursuivre."; }
        UpdateConnectionStatus();
        var previousLoading = loading; loading = true; automaticConnection.Checked = ForgejoPreferences.Load(PreferencesPath); loading = previousLoading;
        return Task.CompletedTask;
    }
    private void UpdateConnectionStatus()
    {
        hasStoredAccess = false;
        connectionStatus.Text = "Connexion à configurer"; connectionStatus.ForeColor = SystemColors.ControlText; connectionSettingsLink.Text = "Configurer…";
        try
        {
            if (!File.Exists(ConnectionPath)) { verifiedConnectionTarget = null; return; }
            var connection = Json.Read<ForgejoConnection>(ConnectionPath).Validate();
            if (WindowsCredentials.Read(connection.CredentialTarget) == null) { verifiedConnectionTarget = null; return; }
            hasStoredAccess = true;
            if (verifiedConnectionTarget != connection.CredentialTarget) verifiedConnectionTarget = null;
            connectionStatus.Text = verifiedConnectionTarget == connection.CredentialTarget ? "Forgejo connecté" : "Forgejo : accès mémorisé — à vérifier";
            connectionStatus.ForeColor = verifiedConnectionTarget == connection.CredentialTarget ? Color.DarkGreen : SystemColors.ControlText;
            connectionSettingsLink.Text = "Paramètres…";
        }
        catch { verifiedConnectionTarget = null; connectionStatus.Text = "Connexion à vérifier dans les paramètres"; }
    }
    private ForgejoClient ConnectForgejo(out ForgejoConnection connection)
    {
        if (!File.Exists(ConnectionPath)) throw new PublisherException("Ouvrez Paramètres → Connexions → Forgejo pour configurer l'accès aux publications du jeu.");
        connection = Json.Read<ForgejoConnection>(ConnectionPath).Validate();
        var token = WindowsCredentials.Read(connection.CredentialTarget) ?? throw new PublisherException("L'accès mémorisé est absent. Configurez de nouveau la connexion Forgejo.");
        return new(connection, ForgejoAuthorization.FromWindows(token));
    }
    private static string ReleaseDescription(ForgejoRelease release) => $"{release.Title}\r\nTag : {release.Tag} — {release.PublishedAt.LocalDateTime:g}" +
        (release.Prerelease ? " — préversion Forgejo (canal du paquet indépendant)" : "") + "\r\n\r\n" + release.Notes;
    private void SelectRelease()
    {
        if (releaseList.SelectedItem is not ForgejoRelease release) return;
        releasePreview.Text = ReleaseDescription(release);
        if (loading) return;
        var connection = Json.Read<ForgejoConnection>(ConnectionPath).Validate();
        if (draft.Release is { } same && same.Connection == connection && same.Release.Fingerprint == release.Fingerprint) return;
        var notes = fields["notesText"].Text; var replace = string.IsNullOrWhiteSpace(notes) || notes == draft.Release?.Release.Notes;
        if (!replace)
        {
            var answer = smokeTest ? DialogResult.No : MessageBox.Show(this, "Des notes personnalisées sont présentes.\r\nOui : reprendre les notes de la publication choisie.\r\nNon : conserver vos notes.\r\nAnnuler : garder la sélection précédente.", "Notes du paquet", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel)
            {
                loading = true; releaseList.SelectedItem = releaseList.Items.Cast<ForgejoRelease>().FirstOrDefault(r => r.Fingerprint == draft.Release?.Release.Fingerprint); loading = false;
                releasePreview.Text = draft.Release == null ? "Aucune publication confirmée." : ReleaseDescription(draft.Release.Release); return;
            }
            replace = answer == DialogResult.Yes;
        }
        draft.Release = new(connection, release, null, DateTimeOffset.UtcNow);
        loading = true; fields["candidate"].Clear(); if (replace) fields["notesText"].Text = release.Notes; loading = false;
        if (!string.IsNullOrWhiteSpace(fields["input"].Text)) { loading = true; fields["input"].Clear(); fields["qualification"].Clear(); loading = false; }
        if (fields["proofMode"].Text != "external") { loading = true; fields["qualification"].Clear(); loading = false; inputState.Text = "La qualification de cette baseline sera recherchée dans le dépôt lors de la vérification."; }
        UpdateNotesOrigin(); Edited(0); TrySelectInput(); SaveDraft();
    }
    private void UpdateNotesOrigin() => notesOrigin.Text = !CandidateFromRepository ? "Notes de la version locale ; aucun texte Forgejo imposé." : draft.Release == null ? "Notes conservées ; associez une publication à l'étape Sources." :
        "Source des notes : " + draft.Release.Release.Tag + (fields["notesText"].Text == draft.Release.Release.Notes ? " — texte Forgejo" : " — notes du paquet personnalisées/conservées");
    private async Task ReconfirmRelease()
    {
        if (releaseList.SelectedItem is not ForgejoRelease chosen || draft.Release is not { } previousSelection || previousSelection.Release.Fingerprint != chosen.Fingerprint)
            throw new PublisherException("Actualisez et choisissez d'abord une publication à revoir.");
        using var client = ConnectForgejo(out var connection);
        if (connection != previousSelection.Connection) throw new PublisherException("La connexion a changé. Actualisez les publications.");
        await client.TestConnection(GitSource.GameOrigin, cancellation.Token); await client.EnsureUnchanged(chosen, cancellation.Token);
        var source = new GitSource(fields["repository"].Text); var fresh = await source.Refresh(cancellation.Token);
        var reviewed = previousSelection with { Commit = null, SelectedAt = DateTimeOffset.UtcNow };
        var pins = ReleaseBinding.Pin(source, fresh, BaselineChoices.Verify(fresh, draft.Baseline), reviewed);
        await client.EnsureTagCommit(chosen, pins.CandidateCommit, cancellation.Token);
        if (MessageBox.Show(this, $"Confirmer de nouveau {chosen.Tag} ?\r\nAncien commit : {previousSelection.Commit ?? "non confirmé"}\r\nCommit actuel : {pins.CandidateCommit}\r\nLes vérifications seront à refaire. Vos notes sont conservées.", "Revue de la sélection", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        draft.Release = reviewed with { Commit = pins.CandidateCommit }; refreshed = fresh;
        loading = true; fields["candidate"].Text = pins.CandidateCommit; loading = false; Edited(0);
    }
    private Task ReuseReleaseNotes()
    {
        var release = draft.Release?.Release ?? throw new PublisherException("Choisissez d'abord une publication dans Sources.");
        if (fields["notesText"].Text != release.Notes && MessageBox.Show(this, "Remplacer les notes du paquet par les notes Forgejo de " + release.Tag + " ?", "Reprendre les notes", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return Task.CompletedTask;
        fields["notesText"].Text = release.Notes; UpdateNotesOrigin(); return Task.CompletedTask;
    }
    private async Task RecheckRelease()
    {
        var selection = draft.Release ?? throw new PublisherException("Associez une publication Forgejo avant de préparer ce brouillon.");
        var pins = draft.Sources ?? throw new PublisherException("Vérifiez les sources.");
        try
        {
            using var client = ConnectForgejo(out var connection);
            if (selection.Connection != connection || selection.Commit != pins.CandidateCommit) throw new PublisherException("La provenance a changé. Revérifiez les sources.");
            await client.TestConnection(GitSource.GameOrigin, cancellation.Token); await client.EnsureUnchanged(selection.Release, cancellation.Token);
            var source = new GitSource(pins.Repository); var fresh = await source.Refresh(cancellation.Token);
            ReleaseBinding.Pin(source, fresh, pins.BaselineCommit, selection);
            if (BaselineChoices.Verify(fresh, draft.Baseline) != pins.BaselineCommit) throw new PublisherException("La référence originale a changé. Revérifiez les sources.");
            VerifyInputBinding(fresh, pins);
            await Task.Run(() => RecheckRepositoryQualification(source, fresh, pins));
            await client.EnsureTagCommit(selection.Release, pins.CandidateCommit, cancellation.Token);
        }
        catch { refreshed = null; verifiedConnectionTarget = null; UpdateConnectionStatus(); Edited(0); throw; }
    }
    private void VerifyForgejoControls()
    {
        // Synthetic settings only, in the isolated smoke profile. No API calls, no production authorization.
        var c = new ForgejoConnection("https://forgejo.invalid", "fixture", "game");
        Directory.CreateDirectory(store.Directory); File.WriteAllBytes(ConnectionPath, Json.Bytes(c));
        loading = true; PopulateBaselines(new(store.Directory, DateTimeOffset.UtcNow, [new("refs/publisher/tags/baseline/fixture-original", new('a', 40))])); loading = false;
        baselineList.SelectedIndex = 0;
        if (draft.Baseline == null || !fields["baseline"].ReadOnly || fields["baseline"].Text != draft.Baseline.Commit) throw new Exception("Choix de la baseline incorrect ou éditable.");
        fields["notesText"].Clear();
        var first = new ForgejoRelease(1, "Première fixture", "v1", "Notes source", DateTimeOffset.UtcNow, false);
        var second = first with { Id = 2, Tag = "v2-beta", Notes = "Autres notes", Prerelease = true };
        releaseList.Items.AddRange([first, second]); releaseList.SelectedItem = first;
        if (draft.Release?.Release != first || fields["notesText"].Text != first.Notes || !releasePreview.Text.Contains(first.Tag) || !releaseList.Text.Contains(first.Tag)) throw new Exception("Sélection et préremplissage Forgejo incorrects.");
        PerformLayout(); using (var picture = new Bitmap(Width, Height)) { DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "forgejo-selection.fixture.png")); }
        using (var dialog = new ForgejoSettingsForm(ConnectionPath))
        {
            dialog.Show(this); dialog.PerformLayout(); dialog.Refresh(); using var picture = new Bitmap(dialog.Width, dialog.Height); dialog.DrawToBitmap(picture, new(0, 0, dialog.Width, dialog.Height)); picture.Save(Path.Combine(store.Directory, "forgejo-settings.fixture.png")); dialog.Close();
        }
        fields["notesText"].Text = "Mes corrections"; releaseList.SelectedItem = second;
        if (fields["notesText"].Text != "Mes corrections" || draft.Release?.Release != second || !notesOrigin.Text.Contains("personnalisées")) throw new Exception("Notes locales écrasées ou provenance absente.");
        SaveDraft(); var saved = store.Load(); RestoreDraft(saved);
        if (draft.Release?.Release != second || fields["notesText"].Text != "Mes corrections" || draft.AvailableThrough != 0 || !releasePreview.Text.Contains("revérifier")) throw new Exception("Reprise Forgejo non sûre.");
        RestoreDraft(saved with { Schema = "star-seagulls.publisher-preparation/1", Release = null });
        if (fields["notesText"].Text != "Mes corrections" || !releasePreview.Text.Contains("Ancienne préparation")) throw new Exception("Migration de l'ancien brouillon incorrecte.");
    }
}
