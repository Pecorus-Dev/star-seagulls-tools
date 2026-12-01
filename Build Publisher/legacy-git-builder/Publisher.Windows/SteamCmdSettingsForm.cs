namespace StarSeagulls.Publisher.Windows;

internal sealed class SteamCmdSettingsForm : PublisherWindow
{
    private readonly TextBox executable = new() { Dock = DockStyle.Fill };
    private readonly TextBox downloads = new() { Dock = DockStyle.Fill };
    private readonly TextBox account = new() { Dock = DockStyle.Fill };
    private readonly Label status = new() { AutoSize = true, MaximumSize = new(850, 0) };
    private readonly CancellationTokenSource cancellation = new();
    private bool busy;
    public SteamCmdSettings? Result { get; private set; }
    public SteamCmdSettingsForm(SteamCmdSettings settings)
    {
        Text = "Réglages SteamCMD"; Width = 980; Height = 550; MinimumSize = new(850, 440); StartPosition = FormStartPosition.CenterParent; Padding = new(18);
        executable.Text = settings.Executable; downloads.Text = settings.DownloadRoot; account.Text = settings.Account;
        var root = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true };
        root.Controls.Add(new Label { AutoSize = true, MaximumSize = new(850, 0), Text = "Choisissez SteamCMD et son espace de téléchargement privé. Ces réglages seront mémorisés sur ce poste. Publisher ne mémorise aucun mot de passe Steam." });
        var table = new TableLayoutPanel { AutoSize = true, MinimumSize = new(850, 0), ColumnCount = 3 }; table.ColumnStyles.Add(new(SizeType.Absolute, 190)); table.ColumnStyles.Add(new(SizeType.Percent, 100)); table.ColumnStyles.Add(new(SizeType.Absolute, 45));
        void Row(string label, TextBox field, Action? browse) { var row = table.RowCount++; table.Controls.Add(new Label { AutoSize = true, Text = label }, 0, row); table.Controls.Add(field, 1, row); if (browse != null) { var b = new Button { Text = "…", AutoSize = true }; b.Click += (_, _) => browse(); table.Controls.Add(b, 2, row); } }
        Row("Exécutable SteamCMD", executable, () => { using var d = new OpenFileDialog { Filter = "SteamCMD|steamcmd.exe|Exécutable Windows|*.exe" }; if (d.ShowDialog(this) == DialogResult.OK) executable.Text = d.FileName; });
        Row("Téléchargements privés", downloads, () => { using var d = new FolderBrowserDialog(); if (d.ShowDialog(this) == DialogResult.OK) downloads.Text = d.SelectedPath; });
        Row("Compte Steam", account, null); root.Controls.Add(table);
        root.Controls.Add(new Label { AutoSize = true, MaximumSize = new(850, 0), Text = "Essayez anonymous. Si Steam exige un compte possédant le jeu, indiquez son identifiant puis ouvrez la connexion SteamCMD : mot de passe et Steam Guard se saisissent dans sa fenêtre. SteamCMD gère sa propre session locale." });
        var buttons = new FlowLayoutPanel { AutoSize = true };
        var login = new Button { Text = "Ouvrir la connexion SteamCMD…", AutoSize = true };
        login.Click += async (_, _) => { try { busy = true; buttons.Enabled = table.Enabled = false; status.Text = "Terminez la connexion dans la fenêtre SteamCMD. Vous pouvez fermer cet écran pour demander l'arrêt."; await new SteamCmd().Connect(Read(), cancellation.Token); status.Text = "Fenêtre SteamCMD terminée. Vérifier Steam confirmera l'accès au jeu."; } catch (Exception ex) { status.Text = ex is OperationCanceledException ? "Connexion interrompue." : ex.Message; } finally { busy = false; buttons.Enabled = table.Enabled = true; } };
        var save = new Button { Text = "Enregistrer", AutoSize = true }; save.Click += (_, _) => { try { var value = Read(); SteamCmd.Validate(value); Result = value; DialogResult = DialogResult.OK; } catch (Exception ex) { status.Text = ex.Message; } };
        var close = new Button { Text = "Fermer", AutoSize = true }; close.Click += (_, _) => Close(); buttons.Controls.Add(login); buttons.Controls.Add(save); buttons.Controls.Add(close); root.Controls.Add(buttons); root.Controls.Add(status); Controls.Add(root);
        FormClosing += (_, e) => { if (busy) { cancellation.Cancel(); e.Cancel = true; status.Text = "Arrêt de la connexion demandé…"; } }; FormClosed += (_, _) => cancellation.Dispose();
    }
    private SteamCmdSettings Read() => new(executable.Text.Trim(), downloads.Text.Trim(), account.Text.Trim());
}
