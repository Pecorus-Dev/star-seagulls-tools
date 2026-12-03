namespace StarSeagulls.Publisher.Windows;

internal sealed class ForgejoConnectionEditor : UserControl
{
    private readonly TextBox server = new() { Dock = DockStyle.Fill, PlaceholderText = "Adresse Forgejo" };
    private readonly TextBox user = new() { Dock = DockStyle.Fill };
    private readonly TextBox password = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, PlaceholderText = "Vide pour conserver l'accès de cette session ou mémorisé" };
    private readonly CheckBox useToken = new() { Text = "Utiliser un jeton", AutoSize = true };
    private readonly TextBox token = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly ComboBox repositories = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Dépôt du jeu" };
    private readonly TextBox owner = new() { Dock = DockStyle.Fill, ReadOnly = true };
    private readonly CheckBox remember = new() { AutoSize = true, Text = "Mémoriser cet accès et ce dépôt sur ce poste" };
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
    private readonly Func<ForgejoConnection, ForgejoAuthorization, ForgejoClient> clientFactory;
    public ForgejoConnection? VerifiedConnection { get; private set; }
    public ForgejoAuthorization? VerifiedAccess { get; private set; }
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
            var group = new GroupBox { Text = title, Dock = DockStyle.Top, AutoSize = true, Padding = new(12, 20, 12, 12) };
            var table = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2 };
            table.ColumnStyles.Add(new(SizeType.Absolute, 150)); table.ColumnStyles.Add(new(SizeType.Percent, 100)); group.Controls.Add(table); root.Controls.Add(group, root.Controls.Count, 0); return table;
        }
        void Row(TableLayoutPanel table, string title, Control control)
        {
            var row = table.RowCount++; table.Controls.Add(new Label { Text = title, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row); table.Controls.Add(control, 1, row);
        }
        void Span(TableLayoutPanel table, Control control) { var row = table.RowCount++; table.Controls.Add(control, 0, row); table.SetColumnSpan(control, 2); }
        var login = Group("1. Identifiants de connexion"); Row(login, "Adresse", server); Row(login, "Identifiant", user); Row(login, "Mot de passe", password); Span(login, useToken); Row(login, "Jeton", token);
        var connect = new Button { Text = "Se connecter", AutoSize = true };
        connect.Click += async (_, _) => await run(RefreshRepositories, "Connexion et lecture des dépôts Forgejo"); Span(login, connect);
        var selection = Group("2. Dépôt du jeu"); Row(selection, "Dépôt", repositories); Row(selection, "Propriétaire", owner);
        var refresh = new Button { Text = "Actualiser les dépôts", AutoSize = true };
        refresh.Click += async (_, _) => await run(RefreshRepositories, "Actualisation des dépôts Forgejo"); Span(selection, refresh); Span(selection, remember); Span(selection, result);
        selection.SizeChanged += (_, _) => result.MaximumSize = new(Math.Max(100, selection.ClientSize.Width - 12), 0);
        foreach (var box in new[] { server, user, password, token }) box.TextChanged += (_, _) => InvalidateSelection(true);
        useToken.CheckedChanged += (_, _) => { user.Enabled = password.Enabled = !useToken.Checked; token.Enabled = useToken.Checked; InvalidateSelection(true); };
        repositories.SelectedIndexChanged += (_, _) => { owner.Text = (repositories.SelectedItem as ForgejoRepository)?.Owner ?? ""; InvalidateSelection(false); };
        remember.CheckedChanged += (_, _) => InvalidateSelection(false);
        filling = true;
        try
        {
            var parts = new Uri(GitSource.GameOrigin).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            var connection = File.Exists(path) ? Json.Read<ForgejoConnection>(path).Validate() : new ForgejoConnection("http://10.0.0.7:3000", parts[^2], parts[^1].Replace(".git", ""));
            server.Text = connection.Server; preferredRepository = File.Exists(path) ? connection.Owner + "/" + connection.Repository : null;
            var saved = File.Exists(path) ? WindowsCredentials.Read(connection.CredentialTarget) : null;
            if (saved != null) { access = ForgejoAuthorization.FromWindows(saved); accessServer = connection.Server; user.Text = access.User; useToken.Checked = !access.IsPassword; remember.Checked = true; }
        }
        catch (Exception ex) when (ex is IOException or PublisherException or System.Text.Json.JsonException) { result.Text = "Accès enregistré à renseigner à nouveau."; }
        finally { filling = false; }
        user.Enabled = password.Enabled = !useToken.Checked; token.Enabled = useToken.Checked;
        if (result.Text.Length == 0) result.Text = "Connectez-vous, puis choisissez le dépôt du jeu. Suivant le vérifiera.";
    }
    private void InvalidateSelection(bool clearRepositories)
    {
        if (filling) return;
        VerifiedConnection = null; VerifiedAccess = null;
        if (clearRepositories) { filling = true; repositories.Items.Clear(); owner.Clear(); filling = false; }
        result.ForeColor = SystemColors.ControlText; result.Text = "Connexion ou sélection à valider avec Suivant."; changed();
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
            owner.Text = (repositories.SelectedItem as ForgejoRepository)?.Owner ?? "";
        }
        finally { filling = false; }
        result.ForeColor = Color.DarkGreen; result.Text = $"Connexion réussie — {found.Count} dépôt(s) accessible(s). Choisissez le dépôt puis cliquez sur Suivant."; log(result.Text); changed();
    }
    internal async Task<(ForgejoConnection Connection, ForgejoAuthorization Authorization)> ValidateSelection()
    {
        if (repositories.Items.Count == 0) await RefreshRepositories();
        var selected = repositories.SelectedItem as ForgejoRepository ?? throw new PublisherException("Choisissez le dépôt du jeu dans la liste des dépôts accessibles.");
        var host = Host(); var authorization = Access(host); var connection = new ForgejoConnection(host.Server, selected.Owner, selected.Name).Validate();
        log("Vérification du dépôt sélectionné et de son identité SSH…");
        using var client = clientFactory(connection, authorization); await client.TestConnection(GitSource.GameOrigin, cancellation);
        if (remember.Checked)
        {
            WindowsCredentials.Write(connection.CredentialTarget, authorization.ForWindows()); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, Json.Bytes(connection));
        }
        else if (File.Exists(path) && Json.Read<ForgejoConnection>(path).CredentialTarget == connection.CredentialTarget)
        {
            WindowsCredentials.Forget(connection.CredentialTarget); File.Delete(path);
        }
        VerifiedConnection = connection; VerifiedAccess = authorization; result.Text = "Dépôt vérifié : " + selected.FullName + (remember.Checked ? " — accès mémorisé." : " — accès conservé pour cette session seulement.");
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
    internal static async Task VerifyFixture(Form parent, string directory)
    {
        var requests = new List<string>(); var path = Path.Combine(directory, "inline-connection.fixture.json");
        using var editor = new ForgejoConnectionEditor(path, (action, _) => action(), () => { }, _ => { }, CancellationToken.None,
            (connection, authorization) => new(connection, authorization, new FixtureReplies(requests)));
        using var window = new FixtureWindow { Width = 1250, Height = 820 }; window.Controls.Add(new Panel { Dock = DockStyle.Fill, AutoScroll = true }); window.Controls[0].Controls.Add(editor);
        window.Show(parent); editor.user.Text = "fixture-account"; editor.password.Text = "fixture-inline-not-a-real-password";
        await editor.RefreshRepositories();
        if (requests.Any(r => !r.StartsWith("/api/v1/user/repos?", StringComparison.Ordinal)) || editor.CanValidate) throw new Exception("La liste seule ne doit pas valider un dépôt non choisi ni lire les publications.");
        editor.repositories.SelectedIndex = 0;
        if (editor.owner.Text != "forgejo" || !editor.CanValidate) throw new Exception("Le propriétaire doit venir du dépôt choisi.");
        var accepted = await editor.ValidateSelection();
        if (accepted.Connection.Repository != "Star-Seagulls-Game" || File.Exists(path) || editor.password.TextLength != 0 || editor.token.TextLength != 0) throw new Exception("L'accès sans mémorisation doit rester dans la session uniquement.");
        if (!editor.useToken.Visible || editor.useToken.Parent != editor.password.Parent) throw new Exception("Le jeton doit être directement accessible dans la partie identifiants.");
        editor.PerformLayout(); using (var picture = new Bitmap(window.Width, window.Height)) { window.DrawToBitmap(picture, new(0, 0, window.Width, window.Height)); picture.Save(Path.Combine(directory, "inline-connection.fixture.png")); }
        editor.server.Text = "https://different.fixture.invalid";
        var before = requests.Count;
        try { await editor.RefreshRepositories(); throw new Exception("Accès automatiquement transmis à un autre serveur."); } catch (PublisherException) { }
        if (requests.Count != before || editor.VerifiedConnection != null || editor.CanValidate) throw new Exception("Le changement de serveur doit invalider l'accès et les propositions.");
        window.Close();
    }
}
