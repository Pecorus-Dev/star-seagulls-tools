using System.Diagnostics;

namespace StarSeagulls.Publisher.Windows;

internal static class WindowsCredentialChecks
{
    internal const string SyntheticValue = "publisher-fixture-not-an-authorization";
    internal static void Run()
    {
        var target = "StarSeagullsPublisher/Fixture/" + Guid.NewGuid().ToString("N");
        try
        {
            WindowsCredentials.Write(target, SyntheticValue);
            if (WindowsCredentials.Read(target) != SyntheticValue) throw new Exception("Échec de lecture du stockage Windows.");
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("--verify-fixture-credential"); start.ArgumentList.Add(target);
            using var process = Process.Start(start)!;
            if (!process.WaitForExit(15000)) { process.Kill(true); throw new Exception("Lecture Windows après redémarrage interrompue."); }
            if (process.ExitCode != 0) throw new Exception("Accès non retrouvé dans un nouveau processus.");
            WindowsCredentials.Forget(target);
            if (WindowsCredentials.Read(target) != null) throw new Exception("Accès non oublié.");
        }
        finally { WindowsCredentials.Forget(target); }
    }
}
