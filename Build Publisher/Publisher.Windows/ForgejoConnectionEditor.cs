namespace StarSeagulls.Publisher.Windows;

internal sealed class ForgejoConnectionEditor : UserControl
{
    private readonly TextBox server = new() { Dock = DockStyle.Fill, PlaceholderText = "Adresse Forgejo" };
    private readonly TextBox user = new() { Dock = DockStyle.Fill };
    private readonly TextBox password = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, PlaceholderText = "Vide pour conserver l'accès de cette session ou mémorisé" };
    private readonly CheckBox useToken = new() { Text = "Utiliser un jeton", AutoSize = true };
    private readonly TextBox token = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly ComboBox repositories = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Dépôt du jeu", Enabled = false };
    private readonly TextBox owner = new() { Dock = DockStyle.Fill, ReadOnly = true };
    private readonly CheckBox remember = new() { AutoSize = true, Text = "Mémoriser", AccessibleName = "Mémoriser ce dépôt par défaut" };
    private readonly CheckBox rememberAccess = new() { AutoSize = true, Text = "Mémoriser cet accès sur ce poste" };
    private readonly Label result = new() { AutoSize = true, MaximumSize = new(1000, 0) };
    private readonly string path;
    private readonly Action changed;
    private readonly Func<Func<Task>, string, Task> run;
    private readonly Action<string> log;
    private readonly CancellationToken cancellation;
    private ForgejoAuthorization? access;
    private string? accessServer;
    private string? preferredRepository;
    private bool filling;
    private Control loginPanel = null!;
    internal Control RepositoryPanel { get; private set; } = null!;
    internal FlowLayoutPanel RepositoryActions { get; } = new() { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = true };
    private Form? loginWindow;
    private ConnectionWindow? persistentLoginWindow;
    private bool loginBusy;
    private Button loginConnect = null!;
    private readonly Label loginResult = new() { AutoSize = true, MaximumSize = new(700, 0) };
    private readonly ProgressBar loginProgress = new() { Dock = DockStyle.Top, Height = 12, Style = ProgressBarStyle.Marquee, Visible = false };
    private string RepositoryPreferencePath => path + ".repository-preference.json";
    public bool HasAccess { get { try { _ = Access(Host()); return true; } catch (PublisherException) { return false; } } }
    public bool HasDefaultRepository => remember.Checked && preferredRepository != null;
    public bool CanAutoValidate => HasDefaultRepository && (repositories.SelectedItem as ForgejoRepository)?.FullName == preferredRepository;
    public bool Connected { get; private set; }
    public ForgejoConnection? SelectedConnection
    {
        get { try { return repositories.SelectedItem is ForgejoRepository r ? new ForgejoConnection(Host().Server, r.Owner, r.Name).Validate() : null; } catch (PublisherException) { return null; } }
    }
    private readonly Func<ForgejoConnection, ForgejoAuthorization, ForgejoClient> clientFactory;
    public ForgejoConnection? VerifiedConnection { get; private set; }
    public ForgejoAuthorization? VerifiedAccess { get; private set; }
    public ForgejoIdentity? VerifiedIdentity { get; private set; }
    public bool CanValidate => repositories.SelectedItem is ForgejoRepository;

    internal ForgejoConnectionEditor(string path, Func<Func<Task>, string, Task> run, Action changed, Action<string> log, CancellationToken cancellation,
        Func<ForgejoConnection, ForgejoAuthorization, ForgejoClient>? clientFactory = null)
    {
        this.path = path; this.run = run; this.changed = changed; this.log = log; this.cancellation = cancellation;
        this.clientFactory = clientFactory ?? ((connection, authorization) => new(connection, authorization));
        Dock = DockStyle.Top; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Width = 1100; MinimumSize = new(1000, 0);
        var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 1 };
        root.ColumnStyles.Add(new(SizeType.Percent, 50)); root.ColumnStyles.Add(new(SizeType.Percent, 50)); Controls.Add(root);
        TableLayoutPanel Group(string title)
        {
            var group = new GroupBox { Text = title, Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new(12), Margin = new(0, 0, 0, 12) };
            var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
            table.ColumnStyles.Add(new(SizeType.Absolute, 150)); table.ColumnStyles.Add(new(SizeType.Percent, 100)); group.Controls.Add(table); root.Controls.Add(group, root.Controls.Count, 0); return table;
        }
        void Row(TableLayoutPanel table, string title, Control control)
        {
            var row = table.RowCount++; table.Controls.Add(new Label { Text = title, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row); table.Controls.Add(control, 1, row);
        }
        void Span(TableLayoutPanel table, Control control) { var row = table.RowCount++; table.Controls.Add(control, 0, row); table.SetColumnSpan(control, 2); }
        var login = Group("Identifiants de connexion"); loginPanel = login.Parent!; Row(login, "Adresse", server); Row(login, "Identifiant", user); Row(login, "Mot de passe", password); Span(login, useToken); Row(login, "Jeton", token); Span(login, rememberAccess);
        var connect = new Button { Text = "Se connecter", AutoSize = true }; loginConnect = connect;
        connect.Click += async (_, _) =>
        {
            if (loginWindow == null) { await run(RefreshRepositories, "Connexion et lecture des dépôts Forgejo"); return; }
            if (loginBusy) return;
            loginBusy = true; loginPanel.Enabled = false; loginProgress.Visible = true; loginResult.Text = "Connexion à Forgejo…";
            try { await RefreshRepositories(); loginBusy = false; loginWindow.DialogResult = DialogResult.OK; }
            catch (Exception ex) { loginResult.ForeColor = Color.Firebrick; loginResult.Text = ex is PublisherException ? ex.Message : "Connexion impossible. Vérifiez le réseau et votre accès."; }
            finally { loginBusy = false; loginPanel.Enabled = true; loginProgress.Visible = false; }
        }; Span(login, connect); Span(login, loginResult); Span(login, loginProgress);
        var selection = Group("Dépôt cible"); RepositoryPanel = selection.Parent!;
        selection.ColumnCount = 3; selection.ColumnStyles.Clear();
        selection.ColumnStyles.Add(new(SizeType.AutoSize)); selection.ColumnStyles.Add(new(SizeType.Percent, 100)); selection.ColumnStyles.Add(new(SizeType.AutoSize));
        var targetLine = new CenteredControlRow { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = Padding.Empty };
        targetLine.ColumnStyles.Add(new(SizeType.Percent, 100)); targetLine.ColumnStyles.Add(new(SizeType.AutoSize));
        repositories.Dock = DockStyle.None; repositories.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        remember.Anchor = AnchorStyles.Left; remember.Margin = new(6, 3, 3, 3);
        targetLine.Controls.Add(repositories, 0, 0); targetLine.Controls.Add(remember, 1, 0); selection.Controls.Add(targetLine, 1, 0);
        var refresh = new Button { Text = "Changer de cible", AutoSize = true, AccessibleName = "Changer et déverrouiller le dépôt cible" };
        refresh.Click += async (_, _) => await run(RefreshRequested ?? RefreshRepositories, "Actualisation des dépôts Forgejo");
        RepositoryActions.Margin = Padding.Empty; RepositoryActions.Anchor = AnchorStyles.Left;
        RepositoryActions.Controls.Add(refresh); selection.Controls.Add(RepositoryActions, 0, 0); selection.Controls.Add(result, 0, 1); selection.SetColumnSpan(result, 3);
        selection.SizeChanged += (_, _) => result.MaximumSize = new(Math.Max(100, selection.ClientSize.Width - 12), 0);
        foreach (var box in new[] { server, user, password, token }) box.TextChanged += (_, _) => InvalidateSelection(true);
        server.TextChanged += (_, _) => { if (!filling) preferredRepository = null; };
        useToken.CheckedChanged += (_, _) => { user.Enabled = password.Enabled = !useToken.Checked; token.Enabled = useToken.Checked; InvalidateSelection(true); };
        repositories.SelectedIndexChanged += (_, _) => { owner.Text = (repositories.SelectedItem as ForgejoRepository)?.Owner ?? ""; InvalidateSelection(false); };
        remember.CheckedChanged += (_, _) => InvalidateSelection(false);
        rememberAccess.CheckedChanged += (_, _) => InvalidateSelection(false);
        filling = true;
        try
        {
            var parts = new Uri(GitSource.GameOrigin).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var connection = File.Exists(path) ? Json.Read<ForgejoConnection>(path).Validate() : new ForgejoConnection("http://10.0.0.7:3000", parts[^2], parts[^1].Replace(".git", ""));
            server.Text = connection.Server;
            remember.Checked = File.Exists(path) && (!File.Exists(RepositoryPreferencePath) || Json.Read<bool>(RepositoryPreferencePath));
            preferredRepository = remember.Checked ? connection.Owner + "/" + connection.Repository : null;
            var saved = File.Exists(path) ? WindowsCredentials.Read(connection.CredentialTarget) : null;
            if (saved != null) { access = ForgejoAuthorization.FromWindows(saved); accessServer = connection.Server; user.Text = access.User; useToken.Checked = !access.IsPassword; rememberAccess.Checked = true; }
        }
        catch (Exception ex) when (ex is IOException or PublisherException or System.Text.Json.JsonException) { result.Text = "Accès enregistré à renseigner à nouveau."; }
        finally { filling = false; }
        user.Enabled = password.Enabled = !useToken.Checked; token.Enabled = useToken.Checked;
        if (result.Text.Length == 0) result.Text = "Choisissez le dépôt du jeu, puis cliquez sur Valider le dépôt.";
        Disposed += (_, _) => { persistentLoginWindow?.Dispose(); owner.Dispose(); if (!loginPanel.IsDisposed) loginPanel.Dispose(); };
    }
    internal Func<Task>? RefreshRequested { get; set; }
    internal void PlaceRepositoryValidation(Button button)
    {
        var table = (TableLayoutPanel)RepositoryPanel.Controls[0];
        table.Controls.Add(button, 2, 0); button.Anchor = AnchorStyles.Right;
    }
    internal bool RepositoryControlsShareRow(Button validate)
    {
        int Center(Control control) => control.PointToScreen(new(0, control.Height / 2)).Y;
        var refresh = RepositoryActions.Controls[0];
        // Native checkbox and combo heights round independently at fractional reading scales.
        var tolerance = (int)Math.Ceiling(2 * repositories.DeviceDpi / 96d * InterfaceScale.CurrentPercent / 100d);
        return Math.Abs(Center(refresh) - Center(repositories)) <= tolerance && Math.Abs(Center(validate) - Center(repositories)) <= tolerance && Math.Abs(Center(remember) - Center(repositories)) <= tolerance;
    }
    internal void LockRepositoryChoice(bool locked)
    {
        repositories.Enabled = !locked && Connected && repositories.Items.Count > 0;
        remember.Enabled = !locked;
    }
    internal bool RepositoryChoiceEnabled => repositories.Enabled;
    internal void CompactRepository()
    {
        result.Visible = false;
        var group = (GroupBox)RepositoryPanel; var table = group.Controls[0];
        // A percent-width table can overestimate preferred height at zero proposed width.
        // Use the table's actual laid-out height, including wrapped actions at the current DPI.
        group.AutoSize = false;
        void Fit() { var height = table.Bottom + group.Padding.Bottom; if (group.Height != height) group.Height = height; }
        table.SizeChanged += (_, _) => Fit(); table.LocationChanged += (_, _) => Fit(); group.Layout += (_, _) => Fit(); Fit();
    }
    internal bool ShowLogin(Form parent)
    {
        if (persistentLoginWindow == null)
        {
            // Reuse the window so reading scale is applied once to these retained controls.
            persistentLoginWindow = new ConnectionWindow { Text = "Connexion Forgejo", Width = 820, Height = 570, MinimumSize = new(700, 520), StartPosition = FormStartPosition.CenterParent };
            var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new(12) };
            var close = new Button { Text = "Annuler", AutoSize = true, DialogResult = DialogResult.Cancel };
            var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft, AutoSize = true }; footer.Controls.Add(close);
            persistentLoginWindow.Controls.Add(body); persistentLoginWindow.Controls.Add(footer); body.Controls.Add(loginPanel); loginPanel.Dock = DockStyle.Top;
            persistentLoginWindow.CancelButton = close;
            persistentLoginWindow.FormClosing += (_, e) => { if (loginBusy) e.Cancel = true; };
        }
        loginResult.Text = ""; loginWindow = persistentLoginWindow;
        try { return persistentLoginWindow.ShowDialog(parent) == DialogResult.OK; }
        finally { loginWindow = null; }
    }
    private void InvalidateSelection(bool clearRepositories)
    {
        if (filling) return;
        VerifiedConnection = null; VerifiedAccess = null; VerifiedIdentity = null;
        if (clearRepositories) { Connected = false; filling = true; repositories.Items.Clear(); repositories.Enabled = false; owner.Clear(); filling = false; }
        result.ForeColor = SystemColors.ControlText; result.Text = "Dépôt à valider avant de sélectionner les versions."; changed();
    }
    private ForgejoConnection Host() => ForgejoConnection.FromAddress(server.Text, "forgejo", "Star-Seagulls-Game");
    private ForgejoAuthorization Access(ForgejoConnection host)
    {
        if (useToken.Checked)
        {
            if (token.Text.Length > 0) return ForgejoAuthorization.Token(token.Text);
            if (accessServer == host.Server && access is { IsPassword: false }) return access;
            throw new PublisherException("Renseignez le jeton Forgejo.");
        }
        if (password.Text.Length > 0) return ForgejoAuthorization.Password(user.Text.Trim(), password.Text);
        if (accessServer == host.Server && access is { IsPassword: true } && access.User == user.Text.Trim()) return access;
        throw new PublisherException("Renseignez votre identifiant et votre mot de passe.");
    }
    internal async Task RefreshRepositories()
    {
        var host = Host(); var authorization = Access(host); var previous = (repositories.SelectedItem as ForgejoRepository)?.FullName ?? preferredRepository;
        InvalidateSelection(true); log("Lecture des dépôts accessibles via l'API Forgejo…");
        using var client = clientFactory(host, authorization); var found = await client.Repositories(cancellation);
        filling = true;
        try
        {
            access = authorization; accessServer = host.Server; password.Clear(); token.Clear();
            repositories.Items.AddRange(found.Cast<object>().ToArray()); repositories.SelectedItem = found.SingleOrDefault(r => r.FullName == previous);
            repositories.Enabled = found.Count > 0;
            owner.Text = (repositories.SelectedItem as ForgejoRepository)?.Owner ?? "";
        }
        finally { filling = false; }
        Connected = true; result.ForeColor = Color.DarkGreen; result.Text = $"Connexion réussie — {found.Count} dépôt(s) accessible(s). Choisissez le dépôt puis validez-le."; log(result.Text); changed();
    }
    internal async Task<(ForgejoConnection Connection, ForgejoAuthorization Authorization)> ValidateSelection()
    {
        if (repositories.Items.Count == 0) await RefreshRepositories();
        var selected = repositories.SelectedItem as ForgejoRepository ?? throw new PublisherException("Choisissez le dépôt du jeu dans la liste des dépôts accessibles.");
        var host = Host(); var authorization = Access(host); var connection = new ForgejoConnection(host.Server, selected.Owner, selected.Name).Validate();
        log("Vérification du dépôt sélectionné et de son identité SSH…");
        using var client = clientFactory(connection, authorization); var identity = await client.TestSelectedRepository(cancellation);
        preferredRepository = remember.Checked ? selected.FullName : null;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(RepositoryPreferencePath, Json.Bytes(remember.Checked));
        if (rememberAccess.Checked)
        {
            WindowsCredentials.Write(connection.CredentialTarget, authorization.ForWindows());
        }
        else if (File.Exists(path) && Json.Read<ForgejoConnection>(path).CredentialTarget == connection.CredentialTarget)
        {
            WindowsCredentials.Forget(connection.CredentialTarget);
        }
        if (remember.Checked || rememberAccess.Checked) File.WriteAllBytes(path, Json.Bytes(connection));
        else if (File.Exists(path) && Json.Read<ForgejoConnection>(path).CredentialTarget == connection.CredentialTarget) File.Delete(path);
        VerifiedConnection = connection; VerifiedAccess = authorization; VerifiedIdentity = identity; result.Text = "Dépôt vérifié : " + selected.FullName + (remember.Checked ? " — dépôt par défaut mémorisé." : " — dépôt choisi pour cette préparation.");
        return (connection, authorization);
    }
    private sealed class FixtureReplies(List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested(); var route = request.RequestUri!.PathAndQuery; requests.Add(route);
            var repo = new { owner = new { login = "forgejo" }, name = "Star-Seagulls-Game", full_name = "forgejo/Star-Seagulls-Game", ssh_url = GitSource.GameOrigin };
            var json = route.StartsWith("/api/v1/user/repos?", StringComparison.Ordinal) ? route.Contains("page=1&") ? System.Text.Json.JsonSerializer.Serialize(new[] { repo }) : "[]" : route == "/api/v1/version" ? "{\"version\":\"fixture\"}" : System.Text.Json.JsonSerializer.Serialize(repo);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(json) });
        }
    }
    private sealed class FixtureWindow : PublisherWindow { }
    private sealed class ConnectionWindow : PublisherWindow
    {
        private bool loaded;
        protected override void OnLoad(EventArgs e)
        {
            if (loaded) return;
            loaded = true; base.OnLoad(e);
        }
    }
    internal static async Task VerifyFixture(Form parent, string directory)
    {
        var requests = new List<string>(); var path = Path.Combine(directory, "inline-connection.fixture.json");
        using var editor = new ForgejoConnectionEditor(path, (action, _) => action(), () => { }, _ => { }, CancellationToken.None,
            (connection, authorization) => new(connection, authorization, new FixtureReplies(requests)));
        using var window = new FixtureWindow { Width = 1250, Height = 820 }; window.Controls.Add(new Panel { Dock = DockStyle.Fill, AutoScroll = true }); window.Controls[0].Controls.Add(editor);
        window.Show(parent); editor.server.Text = "https://publisher.fixture.invalid"; editor.user.Text = "fixture-account"; editor.password.Text = "fixture-inline-not-a-real-password";
        await editor.RefreshRepositories();
        if (requests.Any(r => !r.StartsWith("/api/v1/user/repos?", StringComparison.Ordinal)) || editor.CanValidate) throw new Exception("La liste seule ne doit pas valider un dépôt non choisi ni lire les publications.");
        editor.repositories.SelectedIndex = 0;
        if (editor.owner.Text != "forgejo" || !editor.CanValidate) throw new Exception("Le propriétaire doit venir du dépôt choisi.");
        editor.LockRepositoryChoice(true);
        if (editor.repositories.Enabled || editor.remember.Enabled || !editor.RepositoryActions.Enabled) throw new Exception("Verrouillage incomplet du dépôt cible.");
        editor.LockRepositoryChoice(false);
        if (!editor.repositories.Enabled || !editor.remember.Enabled) throw new Exception("Actualiser doit permettre de choisir à nouveau le dépôt.");
        var accepted = await editor.ValidateSelection();
        if (accepted.Connection.Repository != "Star-Seagulls-Game" || File.Exists(path) || editor.password.TextLength != 0 || editor.token.TextLength != 0) throw new Exception("L'accès sans mémorisation doit rester dans la session uniquement.");
        if (!editor.useToken.Visible || editor.useToken.Parent != editor.password.Parent) throw new Exception("Le jeton doit être directement accessible dans la partie identifiants.");
        editor.PerformLayout(); using (var picture = new Bitmap(window.Width, window.Height)) { window.DrawToBitmap(picture, new(0, 0, window.Width, window.Height)); picture.Save(Path.Combine(directory, "inline-connection.fixture.png")); }
        editor.remember.Checked = true; await editor.ValidateSelection();
        editor.repositories.Items.Add(new ForgejoRepository("other", "game", "other/game", "ssh://fixture.invalid/game")); editor.repositories.SelectedIndex = 1;
        if (editor.CanAutoValidate || editor.VerifiedConnection != null) throw new Exception("Un nouveau dépôt sélectionné ne doit pas hériter de la validation automatique du défaut.");
        editor.repositories.SelectedIndex = 0;
        if (!File.Exists(path) || !Json.Read<bool>(editor.RepositoryPreferencePath) || File.ReadAllText(path).Contains("fixture-inline-not-a-real-password")) throw new Exception("Le dépôt par défaut doit être mémorisé sans secret.");
        using (var reopened = new ForgejoConnectionEditor(path, (action, _) => action(), () => { }, _ => { }, CancellationToken.None,
            (connection, authorization) => new(connection, authorization, new FixtureReplies(requests))))
        {
            if (!reopened.HasDefaultRepository || reopened.CanValidate || reopened.HasAccess) throw new Exception("Un dépôt mémorisé sans accès doit attendre la connexion.");
            reopened.user.Text = "fixture-account"; reopened.password.Text = "fixture-secret";
            await reopened.RefreshRepositories();
            if (!reopened.CanAutoValidate || reopened.VerifiedConnection != null) throw new Exception("La reconnexion doit retrouver le dépôt par défaut sans encore le valider.");
            await reopened.ValidateSelection();
            reopened.remember.Checked = false; await reopened.ValidateSelection();
            if (File.Exists(path) || Json.Read<bool>(reopened.RepositoryPreferencePath)) throw new Exception("Désactiver les deux mémorisations doit supprimer la cible mémorisée.");
        }
        using (var click = new System.Windows.Forms.Timer { Interval = 100 })
        {
            click.Tick += (_, _) =>
            {
                if (editor.loginWindow == null) return;
                click.Stop();
                using var picture = new Bitmap(editor.loginWindow.Width, editor.loginWindow.Height);
                editor.loginWindow.DrawToBitmap(picture, new(0, 0, picture.Width, picture.Height)); picture.Save(Path.Combine(directory, "connection-dialog.fixture.png"));
                editor.loginConnect.PerformClick();
            };
            click.Start(); if (!editor.ShowLogin(parent) || !editor.Connected) throw new Exception("La fenêtre doit connecter puis se fermer après réussite.");
            var size = editor.server.Font.SizeInPoints; var bounds = editor.server.Bounds;
            click.Start(); if (!editor.ShowLogin(parent) || editor.server.Font.SizeInPoints != size || editor.server.Bounds != bounds)
                throw new Exception($"Rouvrir la connexion ne doit pas cumuler le zoom ou déplacer les champs : {size}/{editor.server.Font.SizeInPoints}, {bounds}/{editor.server.Bounds}.");
        }
        editor.server.Text = "https://different.fixture.invalid";
        var before = requests.Count;
        try { await editor.RefreshRepositories(); throw new Exception("Accès automatiquement transmis à un autre serveur."); } catch (PublisherException) { }
        if (requests.Count != before || editor.VerifiedConnection != null || editor.CanValidate) throw new Exception("Le changement de serveur doit invalider l'accès et les propositions.");
        window.Close();
    }
}
