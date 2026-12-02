using StarSeagulls.Publisher;

namespace StarSeagulls.Publisher.Windows;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--prepare-private-test")
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            try { return PrivatePilot.Run(args[1]); }
            catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
        }
        if (args.Length == 2 && args[0] == "--verify-fixture-credential" && args[1].StartsWith("StarSeagullsPublisher/Fixture/", StringComparison.Ordinal))
            return WindowsCredentials.Read(args[1]) == WindowsCredentialChecks.SyntheticValue ? 0 : 1;
        ApplicationConfiguration.Initialize();
        var isSmoke = args.Contains("--smoke-test");
        var sessionIndex = Array.IndexOf(args, "--session");
        var smokeStore = isSmoke && sessionIndex >= 0 ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[sessionIndex + 1]))!, "ui-state") : null;
        var dataIndex = Array.IndexOf(args, "--data-directory");
        var profile = smokeStore ?? (dataIndex >= 0 ? args[dataIndex + 1] : isSmoke ? Path.Combine(Path.GetTempPath(), "PublisherUiSmoke-" + Guid.NewGuid().ToString("N")) : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSeagullsPublisher", "preparation"));
        var scaleIndex = Array.IndexOf(args, "--ui-scale");
        InterfaceScale.Configure(profile, isSmoke && scaleIndex >= 0 ? int.Parse(args[scaleIndex + 1]) : null);
        PublisherForm form;
        try { form = new PublisherForm(isSmoke, smokeStore ?? (dataIndex >= 0 ? args[dataIndex + 1] : null)); }
        catch (IOException) { MessageBox.Show("Le dossier de préparation est indisponible ou déjà utilisé par une autre instance de Publisher.", "Publisher", MessageBoxButtons.OK, MessageBoxIcon.Warning); return 1; }
        using var formLifetime = form;
        var exitCode = 0;
        if (args.Contains("--smoke-test"))
        {
            form.Shown += async (_, _) =>
            {
                try
                {
                    form.PerformLayout(); if (form.Controls.Count == 0) throw new Exception("Interface vide.");
                    var session = Array.IndexOf(args, "--session");
                    if (session >= 0) await form.VerifyFixtureSession(args[session + 1]);
                }
                catch (Exception ex) { exitCode = 1; if (smokeStore != null) { Directory.CreateDirectory(smokeStore); File.WriteAllText(Path.Combine(smokeStore, "smoke-failure.txt"), ex.ToString()); } }
                finally { form.Close(); }
            };
        }
        Application.Run(form);
        return exitCode;
    }
}
