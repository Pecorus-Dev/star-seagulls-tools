using StarSeagulls.Publisher;

namespace StarSeagulls.Publisher.Windows;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        using var form = new PublisherForm();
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
                catch { exitCode = 1; }
                finally { form.Close(); }
            };
        }
        Application.Run(form);
        return exitCode;
    }
}
