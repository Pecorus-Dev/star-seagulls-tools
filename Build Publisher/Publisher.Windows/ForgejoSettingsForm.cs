namespace StarSeagulls.Publisher.Windows;

internal sealed class ForgejoSettingsForm : Form
{
    private readonly TextBox server = new() { Dock = DockStyle.Fill, PlaceholderText = "Adresse du serveur Forgejo" };
    private readonly TextBox owner = new() { Dock = DockStyle.Fill };
    private readonly TextBox repository = new() { Dock = DockStyle.Fill };
    private readonly TextBox token = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true, PlaceholderText = "Jeton de lecture ; vide pour réutiliser l'accès mémorisé de cette cible" };
    private readonly Label result = new() { AutoSize = true, MaximumSize = new(650, 0) };
    private readonly string settingsPath;
    internal bool AccessForgotten { get; private set; }
    public ForgejoSettingsForm(string settingsPath)
    {
        this.settingsPath = settingsPath; Text = "Connexion Forgejo du jeu"; Width = 840; Height = 600; MinimumSize = new(760, 560); StartPosition = FormStartPosition.CenterParent;
        var table = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new(16), AutoScroll = true };
        table.ColumnStyles.Add(new(SizeType.Absolute, 170)); table.ColumnStyles.Add(new(SizeType.Percent, 100));
        var controls = new[] { ("Serveur Forgejo", server), ("Propriétaire du dépôt", owner), ("Nom du dépôt du jeu", repository), ("Autorisation de lecture", token) };
        for (var i = 0; i < controls.Length; i++) { table.RowStyles.Add(new(SizeType.AutoSize)); table.Controls.Add(new Label { Text = controls[i].Item1, AutoSize = true }, 0, i); table.Controls.Add(controls[i].Item2, 1, i); }
        var hint = new Label { Text = "Utilisez un jeton Forgejo avec lecture du dépôt (read:repository). L'accès Git SSH reste indépendant. L'autorisation est mémorisée pour votre compte Windows et cette cible uniquement.", AutoSize = true, MaximumSize = new(650, 0), Padding = new(0, 12, 0, 12) };
        table.Controls.Add(hint, 0, 4); table.SetColumnSpan(hint, 2);
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        var test = new Button { Text = "Tester et mémoriser", AutoSize = true };
        var forget = new Button { Text = "Oublier l'accès", AutoSize = true };
        var close = new Button { Text = "Fermer", AutoSize = true };
        test.Click += async (_, _) =>
        {
            table.Enabled = false;
            try
            {
                var connection = Current(); var authorization = token.Text.Length == 0 ? WindowsCredentials.Read(connection.CredentialTarget) ?? "" : token.Text;
                using var client = new ForgejoClient(connection, authorization);
                var identity = await client.TestConnection(GitSource.GameOrigin);
                WindowsCredentials.Write(connection.CredentialTarget, authorization);
                Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!); File.WriteAllBytes(settingsPath, Json.Bytes(connection));
                token.Clear(); result.Text = $"Connexion vérifiée : {identity.FullName}, Forgejo {identity.Version}. Accès mémorisé.";
                DialogResult = DialogResult.OK; Close();
            }
            catch (Exception ex) { result.Text = ex is PublisherException ? ex.Message : "Configuration impossible. Vérifiez les champs et le stockage local."; }
            finally { if (!IsDisposed) table.Enabled = true; }
        };
        forget.Click += (_, _) => { try { WindowsCredentials.Forget(Current().CredentialTarget); AccessForgotten = true; token.Clear(); result.Text = "Accès oublié pour cette cible. Une nouvelle autorisation sera demandée."; } catch (PublisherException ex) { result.Text = ex.Message; } };
        close.Click += (_, _) => Close(); buttons.Controls.AddRange([test, forget, close]);
        table.Controls.Add(buttons, 0, 5); table.SetColumnSpan(buttons, 2); table.Controls.Add(result, 0, 6); table.SetColumnSpan(result, 2); Controls.Add(table);
        if (File.Exists(settingsPath)) { var c = Json.Read<ForgejoConnection>(settingsPath).Validate(); server.Text = c.Server; owner.Text = c.Owner; repository.Text = c.Repository; }
    }
    private ForgejoConnection Current() => new ForgejoConnection(server.Text.Trim(), owner.Text.Trim(), repository.Text.Trim()).Validate();
}
