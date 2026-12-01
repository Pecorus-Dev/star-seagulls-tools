using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace StarSeagulls.Publisher;

public sealed record SteamCmdSettings(string Executable, string DownloadRoot, string Account = "anonymous");
public sealed record SteamPublicBuild(string BuildId, DateTimeOffset CheckedAt);
public sealed record SteamAcquisition(string Directory, SteamPublicBuild Requested, OriginalInventory Inventory, DateTimeOffset ValidatedAt);
public interface ISteamCmdRunner
{
    Task<string> Run(SteamCmdSettings settings, IReadOnlyList<string> arguments, bool interactive, CancellationToken ct);
}

public sealed class SteamCmdProcess : ISteamCmdRunner
{
    public async Task<string> Run(SteamCmdSettings settings, IReadOnlyList<string> arguments, bool interactive, CancellationToken ct)
    {
        SteamCmd.Validate(settings);
        // One SteamCMD session per executable, including interactive authentication.
        var lockFile = Path.Combine(Path.GetTempPath(), "publisher-steamcmd-" + Json.Hash(Encoding.UTF8.GetBytes(Path.GetFullPath(settings.Executable).ToUpperInvariant())) + ".lock");
        SafePaths.RejectLinks(lockFile);
        using var lease = OpenLock(lockFile);
        var start = new ProcessStartInfo(settings.Executable) { WorkingDirectory = Path.GetDirectoryName(Path.GetFullPath(settings.Executable))!, UseShellExecute = interactive, CreateNoWindow = !interactive, RedirectStandardOutput = !interactive, RedirectStandardError = !interactive, RedirectStandardInput = !interactive };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new PublisherException("SteamCMD ne peut pas démarrer.");
        using var cancellation = ct.Register(() => { try { process.Kill(true); } catch (InvalidOperationException) { } });
        if (interactive) { await process.WaitForExitAsync(ct); if (process.ExitCode != 0) throw new PublisherException("Connexion SteamCMD non terminée. Réessayez dans les réglages."); return ""; }
        process.StandardInput.Close();
        // Never persist or display raw output: SteamCMD owns its account/session diagnostics.
        var output = ReadBounded(process.StandardOutput, ct); var error = ReadBounded(process.StandardError, ct);
        try { await process.WaitForExitAsync(ct); var text = await output; await error; if (process.ExitCode != 0) throw new PublisherException("SteamCMD a échoué. Vérifiez la connexion, les droits du compte et les diagnostics SteamCMD dans son dossier."); return text; }
        finally { if (!process.HasExited) process.Kill(true); }
    }
    private static FileStream OpenLock(string file) { try { return new(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); } catch (IOException) { throw new PublisherException("SteamCMD est déjà utilisé par Publisher. Attendez la fin de cette opération."); } }
    private static async Task<string> ReadBounded(StreamReader reader, CancellationToken ct)
    {
        var text = new StringBuilder(); var buffer = new char[4096]; int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), ct)) != 0) { if (text.Length + count > 16 * 1024 * 1024) text.Remove(0, Math.Min(text.Length, count)); text.Append(buffer, 0, count); }
        return text.ToString();
    }
}

public sealed class SteamCmd(ISteamCmdRunner? runner = null)
{
    private readonly ISteamCmdRunner runner = runner ?? new SteamCmdProcess();
    public static void Validate(SteamCmdSettings settings)
    {
        if (!Path.IsPathFullyQualified(settings.Executable) || !File.Exists(settings.Executable) || !settings.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) throw new PublisherException("Choisissez l'exécutable SteamCMD installé sur ce poste.");
        SafePaths.RejectLinks(settings.Executable);
        if (!Regex.IsMatch(settings.Account, "^[A-Za-z0-9_]{1,64}$", RegexOptions.CultureInvariant)) throw new PublisherException("Identifiant Steam invalide. Utilisez anonymous ou votre identifiant de connexion Steam, sans mot de passe.");
        PrivateDirectory(settings.DownloadRoot);
        SteamOriginal.Separate(Path.GetDirectoryName(settings.Executable)!, settings.DownloadRoot);
    }
    public static void PrivateDirectory(string path)
    {
        if (!Path.IsPathFullyQualified(path)) throw new PublisherException("Choisissez un chemin privé absolu.");
        SafePaths.RejectLinks(path);
        for (var directory = new DirectoryInfo(path); directory != null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, ".git")) || Directory.Exists(Path.Combine(directory.FullName, ".git"))) throw new PublisherException("Le dossier de téléchargement doit être hors de tout dépôt Git.");
    }
    private static List<string> Login(SteamCmdSettings settings) => ["+@ShutdownOnFailedCommand", "1", "+@NoPromptForPassword", "1", "+@sSteamCmdForcePlatformType", "windows", "+login", settings.Account];
    public Task Connect(SteamCmdSettings settings, CancellationToken ct = default)
    {
        Validate(settings);
        if (settings.Account == "anonymous") throw new PublisherException("L'accès anonyme ne nécessite pas de connexion préalable. Lancez Vérifier Steam.");
        return runner.Run(settings, ["+login", settings.Account, "+quit"], true, ct);
    }
    public async Task<SteamPublicBuild> Latest(SteamCmdSettings settings, CancellationToken ct = default)
    {
        Validate(settings); var args = Login(settings); args.AddRange(["+app_info_update", "1", "+app_info_print", "212070", "+quit"]);
        return new(ParsePublicBuild(await runner.Run(settings, args, false, ct)), DateTimeOffset.UtcNow);
    }
    public static string ParsePublicBuild(string output)
    {
        // App info is nested KeyValues surrounded by SteamCMD diagnostics. Parse structure, not the first buildid.
        var match = Regex.Match(output, "(?m)^\\s*\"212070\"\\s*\\r?\\n?\\s*\\{", RegexOptions.CultureInvariant);
        if (!match.Success) throw new PublisherException("SteamCMD n'a pas retourné les informations de Star Conflict. Vérifiez l'accès Steam dans les réglages.");
        var tokens = Regex.Matches(output[(match.Index + match.Value.IndexOf('{'))..], "\"(?:\\\\.|[^\"\\\\])*\"|[{}]").Select(m => m.Value).ToList(); var position = 0;
        Dictionary<string, object> Read(int depth)
        {
            if (depth > 32 || position >= tokens.Count || tokens[position++] != "{") throw new PublisherException("Informations Steam mal formées.");
            var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            while (position < tokens.Count && tokens[position] != "}") { var key = tokens[position++]; if (!key.StartsWith('"') || position >= tokens.Count) throw new PublisherException("Informations Steam tronquées."); object value = tokens[position] == "{" ? Read(depth + 1) : tokens[position++].Trim('"'); if (!result.TryAdd(key.Trim('"'), value)) throw new PublisherException("Informations Steam ambiguës."); }
            if (position >= tokens.Count || tokens[position++] != "}") throw new PublisherException("Informations Steam tronquées."); return result;
        }
        var root = Read(0); object current = root;
        foreach (var key in new[] { "depots", "branches", "public", "buildid" }) { if (current is not Dictionary<string, object> values || !values.TryGetValue(key, out var next)) throw new PublisherException("Build de la branche publique Steam introuvable."); current = next; }
        var build = current as string;
        if (build == null || !Regex.IsMatch(build, "^[1-9][0-9]{0,19}$") || !ulong.TryParse(build, out _)) throw new PublisherException("Build Steam public invalide."); return build;
    }
    public async Task<SteamAcquisition> Download(SteamCmdSettings settings, SteamPublicBuild requested, string repository, string workspace, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        Validate(settings); PrivateDirectory(workspace); SteamOriginal.Separate(repository, settings.DownloadRoot); SteamOriginal.Separate(workspace, settings.DownloadRoot);
        if (!Regex.IsMatch(requested.BuildId, "^[1-9][0-9]{0,19}$") || DateTimeOffset.UtcNow - requested.CheckedAt > TimeSpan.FromMinutes(30) || requested.CheckedAt > DateTimeOffset.UtcNow.AddMinutes(1)) throw new PublisherException("La recherche Steam a expiré. Vérifiez Steam à nouveau.");
        Directory.CreateDirectory(settings.DownloadRoot);
        var target = Path.Combine(settings.DownloadRoot, "steam-" + requested.BuildId + "-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(target);
        var journal = Path.Combine(target, ".publisher"); Directory.CreateDirectory(journal);
        File.WriteAllBytes(Path.Combine(journal, "steamcmd-acquisition.json"), Json.Bytes(new { appId = "212070", requested, state = "downloading" }));
        progress?.Report("Téléchargement Steam en cours. Dossier : " + target);
        var args = new List<string> { "+force_install_dir", target }; args.AddRange(Login(settings)); args.AddRange(["+app_update", "212070", "validate", "+quit"]);
        var output = await runner.Run(settings, args, false, ct);
        if (!Regex.IsMatch(output, "Success!\\s+App\\s+'212070'\\s+(fully installed|already up to date)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) throw new PublisherException("SteamCMD n'a pas confirmé la fin de l'installation. Le dossier partiel reste conservé ; aucun import autorisé : " + target);
        progress?.Report("Téléchargement terminé ; contrôle du build et calcul des empreintes…");
        var metadata = SteamOriginal.MetadataPath(target); var state = File.ReadAllText(metadata);
        if (!Regex.IsMatch(state, "\"StateFlags\"\\s+\"4\"", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) throw new PublisherException("L'état Steam ne confirme pas une installation complète. Aucun import autorisé.");
        var inventory = await Task.Run(() => SteamOriginal.Read(target, ct), ct);
        if (inventory.Steam.BuildId != requested.BuildId) throw new PublisherException("Steam a changé de build pendant l'acquisition. Vérifiez Steam à nouveau ; aucun import autorisé. Dossier conservé : " + target);
        var acquisition = new SteamAcquisition(target, requested, inventory, DateTimeOffset.UtcNow);
        File.WriteAllBytes(Path.Combine(journal, "steamcmd-acquisition.json"), Json.Bytes(acquisition)); return acquisition;
    }
}
