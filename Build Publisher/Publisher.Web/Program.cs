using System.Diagnostics;
using StarSeagulls.Publisher;

namespace StarSeagulls.Publisher.Web;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var index = Array.IndexOf(args, "--data-directory");
        var profile = index >= 0 && index + 1 < args.Length ? Path.GetFullPath(args[index + 1]) :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSeagullsPublisher", "web");
        try
        {
            using var service = new Workspace(profile);
            using var context = new TrayContext(service);
            Application.Run(context);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex is IOException ? "Publisher utilise déjà ce profil, ou son dossier est indisponible. Retrouvez son icône près de l'horloge." : "Publisher n'a pas pu démarrer : " + ex.Message,
                "Build Publisher", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}

internal sealed class TrayContext : ApplicationContext
{
    private readonly NotifyIcon icon;
    private readonly Control dispatcher = new();
    private readonly LoopbackHost server;
    private readonly Workspace workspace;
    private bool exiting;
    private readonly Action<string> openBrowser;
    internal TrayContext(Workspace workspace, Action<string>? openBrowser = null)
    {
        this.workspace = workspace;
        this.openBrowser = openBrowser ?? (url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));
        _ = dispatcher.Handle;
        server = LoopbackHost.Start(workspace, () => dispatcher.BeginInvoke((Action)(() => Quit(false)))).GetAwaiter().GetResult();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Ouvrir Publisher", null, (_, _) => Open());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quitter Publisher", null, (_, _) => Quit(true));
        icon = new NotifyIcon { Text = "Build Publisher — interface Web locale", Icon = SystemIcons.Application, ContextMenuStrip = menu, Visible = true };
        icon.DoubleClick += (_, _) => Open();
        if (openBrowser == null) workspace.BeginStartupChecks();
        Open();
    }
    private void Open()
    {
        try { openBrowser(server.LaunchUrl); }
        catch (System.ComponentModel.Win32Exception) { MessageBox.Show("Impossible d'ouvrir le navigateur. Réessayez depuis l'icône Publisher.", "Publisher"); }
    }
    private async void Quit(bool confirm)
    {
        if (exiting) return;
        if (!workspace.TryClose())
        {
            MessageBox.Show("Une opération est en cours. Attendez sa fin avant de quitter ; l'interface peut rester fermée pendant ce temps.", "Publisher", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (confirm && MessageBox.Show("Quitter Publisher ? La dernière étape sauvegardée restera disponible.", "Publisher", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        { workspace.Reopen(); return; }
        exiting = true;
        try
        {
            // Keep the STA message pump alive while the host drains its requests.
            await server.DisposeAsync();
            icon.Visible = false;
            ExitThread();
        }
        catch (Exception)
        {
            exiting = false; workspace.Reopen();
            MessageBox.Show("L'arrêt n'a pas pu se terminer. Réessayez depuis l'icône Publisher.", "Publisher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { icon.Dispose(); dispatcher.Dispose(); server.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        base.Dispose(disposing);
    }
}
