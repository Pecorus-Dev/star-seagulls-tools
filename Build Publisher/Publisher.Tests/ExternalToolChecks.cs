using System.Diagnostics;
using StarSeagulls.Publisher;

internal static class ExternalToolChecks
{
    public static int Run(string root, string repository, string expectedCommit)
    {
        var count = 0;
        void Check(bool ok, string label) { if (!ok) throw new Exception("FAIL " + label); count++; Console.WriteLine("PASS " + label); }
        void Reject(Action action, string label) { try { action(); } catch (PublisherException) { Check(true, label); return; } throw new Exception("FAIL expected rejection: " + label); }
        var git = ExternalTools.ResolveGit(); var ssh = ExternalTools.ResolveSsh();
        var toolsFile = Path.Combine(root, "publisher-tools.fixture.json"); File.WriteAllBytes(toolsFile, Json.Bytes(new ToolLocations(git, ssh)));
        Check(ExternalTools.ResolveGit("", toolsFile, []) == git, "Git located by published tool hint with empty PATH");
        Check(ExternalTools.ResolveSsh("", toolsFile, []) == ssh, "OpenSSH located by published tool hint with empty PATH");
        var missing = Path.Combine(root, "missing-tools.json");
        Check(ExternalTools.ResolveGit(Path.GetDirectoryName(git), missing, []) == git, "Git located from absolute PATH directory");
        Check(ExternalTools.ResolveGit("", missing, [git]) == git, "Git located from installed candidates without PATH");
        Reject(() => ExternalTools.ResolveGit("", missing, []), "missing Git gives readable prerequisite error");
        Reject(() => ExternalTools.ResolveGit(".;relative-folder", missing, []), "relative PATH entries cannot execute Git from the game folder");
        File.WriteAllBytes(toolsFile, Json.Bytes(new ToolLocations(Path.Combine(root, "stale", "git.exe"), null)));
        Check(ExternalTools.ResolveGit("", toolsFile, [git]) == git, "stale publication hint falls back to installed Git");
        var portable = Path.Combine(root, "portable-distribution");
        var portableGit = Path.Combine(portable, "tools", "git", "cmd", "git.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(portableGit)!);
        File.WriteAllText(portableGit, "synthetic locator fixture, never executed");
        var portableConfig = Path.Combine(portable, "publisher-tools.json");
        File.WriteAllBytes(portableConfig, Json.Bytes(new ToolLocations("tools/git/cmd/git.exe", null)));
        Check(ExternalTools.ResolveGit("", portableConfig, []) == portableGit, "portable Git resolves against configuration with empty Explorer PATH");
        var relocated = Path.Combine(root, "relocated-distribution"); Directory.CreateDirectory(relocated);
        var relocatedGit = Path.Combine(relocated, "tools", "git", "cmd", "git.exe"); Directory.CreateDirectory(Path.GetDirectoryName(relocatedGit)!);
        File.Copy(portableGit, relocatedGit); File.Copy(portableConfig, Path.Combine(relocated, "publisher-tools.json"));
        Check(ExternalTools.ResolveGit("", Path.Combine(relocated, "publisher-tools.json"), []) == relocatedGit, "portable Git remains locatable after moving the distribution");
        File.WriteAllBytes(portableConfig, Json.Bytes(new ToolLocations("../git.exe", null)));
        Reject(() => ExternalTools.ResolveGit("", portableConfig, []), "portable tool hint cannot escape its configuration directory");

        var config = ExternalTools.ConfigurationPath; var originalConfig = File.Exists(config) ? File.ReadAllBytes(config) : null;
        var originalPath = Environment.GetEnvironmentVariable("PATH");
        try
        {
            File.WriteAllBytes(config, Json.Bytes(new ToolLocations(git, ssh)));
            Environment.SetEnvironmentVariable("PATH", "");
            Check(new GitSource(repository).Resolve(expectedCommit) == expectedCommit, "actual Git process works with empty parent PATH like Explorer");
            Check(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PATH")), "child tool setup does not modify parent PATH");
            var info = new ProcessStartInfo(ExternalTools.ResolveSsh()) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add("-V"); using var p = Process.Start(info)!; var stderr = p.StandardError.ReadToEndAsync(); p.StandardOutput.ReadToEnd(); p.WaitForExit();
            Check(p.ExitCode == 0 && stderr.GetAwaiter().GetResult().Contains("OpenSSH", StringComparison.Ordinal), "actual OpenSSH starts by absolute path without PATH or network");
            Reject(() => new GitSource(Path.Combine(root, "absent-clone")).Resolve(expectedCommit), "missing clone distinguished from missing executable");
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", originalPath);
            if (originalConfig == null) File.Delete(config); else File.WriteAllBytes(config, originalConfig);
        }
        return count;
    }
}
