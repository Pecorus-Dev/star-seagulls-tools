namespace StarSeagulls.Publisher.Windows;

internal sealed class ForgejoSettingsForm : PublisherWindow
{
    private readonly TextBox address = new() { Dock = DockStyle.Fill, PlaceholderText = "Adresse du serveur ou du dépôt Forgejo" };
    private readonly TextBox username = new() { Dock = DockStyle.Fill, PlaceholderText = "Votre identifiant Forgejo" };
    private readonly TextBox password = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, PlaceholderText = "Vide pour conserver le mot de passe mémorisé" };
    private readonly TextBox owner = new() { Dock = DockStyle.Fill };
    private readonly TextBox repository = new() { Dock = DockStyle.Fill };
    private readonly CheckBox tokenMode = new() { Text = "Utiliser un jeton à la place du mot de passe", AutoSize = true };
    private readonly TextBox token = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, PlaceholderText = "Jeton de lecture du dépôt ; vide pour conserver le jeton mémorisé" };
    private readonly Label destination = new() { AutoSize = true, MaximumSize = new(700, 0) };
    private readonly Label result = new() { AutoSize = true, MaximumSize = new(700, 0) };
    private readonly ProgressBar connectionProgress = new() { Dock = DockStyle.Bottom, Height = 20, Style = ProgressBarStyle.Marquee, Visible = false, AccessibleName = "Connexion Forgejo en cours" };
    private readonly string settingsPath;
    internal bool AccessForgotten { get; private set; }
    internal bool ConnectionVerified { get; private set; }
    internal bool AccessUpdated { get; private set; }
    public ForgejoSettingsForm(string settingsPath, string? verifiedTarget = null)
    {
        this.settingsPath = settingsPath; Text = "Connexion Forgejo du jeu"; Width = 880; Height = 660; MinimumSize = new(780, 600); StartPosition = FormStartPosition.CenterParent;
        var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new(16) };
        table.ColumnStyles.Add(new(SizeType.Absolute, 160)); table.ColumnStyles.Add(new(SizeType.Percent, 100));
        void Row(TableLayoutPanel target, string label, Control input)
        {
            var row = target.RowCount++; target.RowStyles.Add(new(SizeType.AutoSize)); target.Controls.Add(new Label { Text = label, AutoSize = true, Padding = new(0, 4, 0, 6) }, 0, row); target.Controls.Add(input, 1, row);
        }
        void Span(Control control) { var row = table.RowCount++; table.Controls.Add(control, 0, row); table.SetColumnSpan(control, 2); }
        Row(table, "Adresse", address); Row(table, "Identifiant", username); Row(table, "Mot de passe", password);
        Span(destination);
        var advancedLink = new LinkLabel { Text = "Options avancées : dépôt et jeton", AutoSize = true, Padding = new(0, 12, 0, 8) }; Span(advancedLink);
        var advanced = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Visible = false };
        advanced.ColumnStyles.Add(new(SizeType.Absolute, 160)); advanced.ColumnStyles.Add(new(SizeType.Percent, 100));
        Row(advanced, "Propriétaire", owner); Row(advanced, "Dépôt du jeu", repository); Row(advanced, "Authentification", tokenMode); Row(advanced, "Jeton", token); Span(advanced);
        advancedLink.LinkClicked += (_, _) => advanced.Visible = !advanced.Visible;
        tokenMode.CheckedChanged += (_, _) => { username.Enabled = password.Enabled = !tokenMode.Checked; token.Enabled = tokenMode.Checked; };
        var hint = new Label { Text = "Votre accès reste mémorisé dans Windows. Si votre compte exige la double authentification, utilisez un jeton dans les options avancées.", AutoSize = true, MaximumSize = new(750, 0), Padding = new(0, 12, 0, 12) }; Span(hint);
        var preferencesPath = Path.Combine(Path.GetDirectoryName(settingsPath)!, "forgejo-preferences.json");
        var automatic = new CheckBox { Text = "Connexion automatique à l'ouverture de l'étape Connexion", AutoSize = true, Checked = ForgejoPreferences.Load(preferencesPath) };
        automatic.CheckedChanged += (_, _) => ForgejoPreferences.Save(preferencesPath, automatic.Checked); Span(automatic);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var connect = new Button { Text = "Se connecter", AutoSize = true }; var forget = new Button { Text = "Oublier l'accès", AutoSize = true }; var close = new Button { Text = "Fermer", AutoSize = true };
        connect.Click += async (_, _) =>
        {
            table.Enabled = false; ConnectionVerified = false; result.ForeColor = SystemColors.ControlText; result.Text = "Connexion en cours…";
            connectionProgress.Visible = true; await Task.Yield();
            try
            {
                var connection = Current(); var saved = WindowsCredentials.Read(connection.CredentialTarget); var remembered = saved == null ? null : ForgejoAuthorization.FromWindows(saved);
                ForgejoAuthorization authorization;
                if (tokenMode.Checked) authorization = token.Text.Length != 0 ? ForgejoAuthorization.Token(token.Text) : remembered is { IsPassword: false } ? remembered : throw new PublisherException("Renseignez le jeton dans les options avancées.");
                else authorization = password.Text.Length != 0 ? ForgejoAuthorization.Password(username.Text.Trim(), password.Text) : remembered is { IsPassword: true } && remembered.User == username.Text.Trim() ? remembered : throw new PublisherException("Renseignez votre identifiant et votre mot de passe.");
                using var client = new ForgejoClient(connection, authorization); var identity = await client.TestConnection(GitSource.GameOrigin);
                WindowsCredentials.Write(connection.CredentialTarget, authorization.ForWindows());
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!); File.WriteAllBytes(settingsPath, Json.Bytes(connection));
                password.Clear(); token.Clear(); ConnectionVerified = true; AccessUpdated = true; result.ForeColor = Color.DarkGreen; result.Text = "✓ Connecté à " + identity.FullName + " — vérifié à " + DateTime.Now.ToString("HH:mm:ss"); connect.Text = "Vérifier la connexion";
            }
            catch (Exception ex) { result.ForeColor = Color.Firebrick; result.Text = ex is PublisherException ? ex.Message : "Connexion impossible. Vérifiez l'adresse et les informations saisies."; }
            finally { if (!IsDisposed) { table.Enabled = true; connectionProgress.Visible = false; } }
        };
        forget.Click += (_, _) => { try { WindowsCredentials.Forget(Current().CredentialTarget); AccessForgotten = true; ConnectionVerified = false; password.Clear(); token.Clear(); result.ForeColor = SystemColors.ControlText; result.Text = "Accès oublié pour ce dépôt."; } catch (PublisherException ex) { result.Text = ex.Message; } };
        close.Click += (_, _) => Close(); buttons.Controls.AddRange([connect, forget, close]); Span(buttons); Span(result);
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true }; scroll.Controls.Add(table); Controls.Add(scroll); Controls.Add(connectionProgress); AcceptButton = connect; CancelButton = close;
        var originParts = new Uri(GitSource.GameOrigin).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        owner.Text = originParts[^2]; repository.Text = originParts[^1].Replace(".git", "", StringComparison.Ordinal);
        if (File.Exists(settingsPath))
        {
            var c = Json.Read<ForgejoConnection>(settingsPath).Validate(); address.Text = c.Server; owner.Text = c.Owner; repository.Text = c.Repository;
            var saved = WindowsCredentials.Read(c.CredentialTarget);
            if (saved != null) { var auth = ForgejoAuthorization.FromWindows(saved); username.Text = auth.User; tokenMode.Checked = !auth.IsPassword; advanced.Visible = tokenMode.Checked; result.Text = "Accès mémorisé sur ce poste. Cliquez sur Se connecter pour vérifier la connexion."; if (verifiedTarget == c.CredentialTarget) { ConnectionVerified = true; result.ForeColor = Color.DarkGreen; result.Text = "✓ Connecté — vérifié pendant cette session."; connect.Text = "Vérifier la connexion"; } }
        }
        token.Enabled = tokenMode.Checked;
        foreach (var box in new[] { address, owner, repository, username, password, token }) box.TextChanged += (_, _) => { if (ConnectionVerified) { ConnectionVerified = false; result.ForeColor = SystemColors.ControlText; result.Text = "Informations modifiées — connexion à vérifier."; } UpdateDestination(); }; UpdateDestination();
    }
    private ForgejoConnection Current() => ForgejoConnection.FromAddress(address.Text, owner.Text.Trim(), repository.Text.Trim());
    private void UpdateDestination()
    {
        try { var c = Current(); destination.Text = "Connexion à : " + c.Server + " — dépôt : " + c.Owner + "/" + c.Repository; }
        catch (PublisherException) { destination.Text = "Collez l'adresse du serveur ou celle du dépôt du jeu. Le protocole sera affiché ici."; }
    }
}
