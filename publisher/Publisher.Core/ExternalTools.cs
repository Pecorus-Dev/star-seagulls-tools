using System.Diagnostics;

namespace StarSeagulls.Publisher;

public sealed record ToolLocations(string? GitExecutable, string? SshExecutable);

// Explorer and a development terminal can have different PATH values. Launch explicit executables;
// only the child environment receives helper directories. Never change the machine/user PATH.
public static class ExternalTools
{
    public static string ConfigurationPath => Path.Combine(AppContext.BaseDirectory, "publisher-tools.json");
    private static ToolLocations Configuration(string? file)
    {
        var path = file ?? ConfigurationPath;
        return File.Exists(path) ? Json.Read<ToolLocations>(path) : new(null, null);
    }
    public static string ResolveGit(string? searchPath = null, string? configurationFile = null, IEnumerable<string>? installedCandidates = null)
    {
        var hints = Configuration(configurationFile);
        return Find("git.exe", hints.GitExecutable, searchPath ?? Environment.GetEnvironmentVariable("PATH"), installedCandidates ?? StandardGitPaths());
    }
    public static string ResolveSsh(string? searchPath = null, string? configurationFile = null, IEnumerable<string>? installedCandidates = null)
    {
        var hints = Configuration(configurationFile);
        return Find("ssh.exe", hints.SshExecutable, searchPath ?? Environment.GetEnvironmentVariable("PATH"), installedCandidates ?? new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "OpenSSH", "ssh.exe") });
    }
    private static IEnumerable<string> StandardGitPaths()
    {
        foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs") })
        {
            if (string.IsNullOrWhiteSpace(root)) continue;
            yield return Path.Combine(root, "Git", "cmd", "git.exe");
            yield return Path.Combine(root, "Git", "bin", "git.exe");
        }
    }
    private static string Find(string name, string? hint, string? path, IEnumerable<string> installed)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(hint)) candidates.Add(hint);
        // Exclude empty/relative PATH entries: never execute a tool from the selected game directory.
        foreach (var entry in (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var directory = entry.Trim().Trim('"'); if (Path.IsPathFullyQualified(directory)) candidates.Add(Path.Combine(directory, name));
        }
        candidates.AddRange(installed);
        foreach (var candidate in candidates)
        {
            if (!Path.IsPathFullyQualified(candidate) || !Path.GetFileName(candidate).Equals(name, StringComparison.OrdinalIgnoreCase) || !File.Exists(candidate)) continue;
            return Path.GetFullPath(candidate);
        }
        throw new PublisherException(name == "git.exe"
            ? "Git est introuvable sur ce poste. Utilisez le dossier Publisher complet préparé pour ce poste, ou installez Git pour Windows. Aucun accès Forgejo n'a commencé."
            : "OpenSSH est introuvable sur ce poste. Vérifiez l'installation du client OpenSSH avant de contacter le serveur.");
    }
    public static void ConfigureGitProcess(ProcessStartInfo info, string gitExecutable)
    {
        info.FileName = gitExecutable;
        var root = Path.GetDirectoryName(Path.GetDirectoryName(gitExecutable))!;
        var directories = new[] { Path.GetDirectoryName(gitExecutable)!, Path.Combine(root, "cmd"), Path.Combine(root, "ucrt64", "bin"), Path.Combine(root, "mingw64", "bin"), Path.Combine(root, "usr", "bin"), Environment.GetFolderPath(Environment.SpecialFolder.System) }
            .Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
        info.Environment["PATH"] = string.Join(Path.PathSeparator, directories.Append(info.Environment.TryGetValue("PATH", out var inherited) ? inherited ?? "" : ""));
    }
    public static string GitSshSetting => "core.sshCommand=\"" + ResolveSsh().Replace('\\', '/') + "\" -o BatchMode=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=15";
}
