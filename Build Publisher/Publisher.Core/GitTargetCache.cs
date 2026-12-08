using System.Text;

namespace StarSeagulls.Publisher;

public sealed partial class GitSource
{
    public static string HttpTargetCache(string root, GitHttpAccess access)
    {
        SafePaths.RejectLinks(root); Directory.CreateDirectory(root);
        var destination = Path.Combine(root, Json.Hash(Encoding.UTF8.GetBytes(access.Origin)));
        SafePaths.RejectLinks(destination);
        var marker = Path.Combine(destination, "publisher-cache.json");
        if (Directory.Exists(destination) && !File.Exists(marker) && Directory.EnumerateFileSystemEntries(destination).Any()) throw new PublisherException("Le dossier de cache Web est déjà occupé.");
        Directory.CreateDirectory(destination);
        if (File.Exists(marker) && Json.Read<string>(marker) != access.Origin) throw new PublisherException("Le cache appartient à un autre dépôt.");
        File.WriteAllBytes(marker, Json.Bytes(access.Origin));
        var source = new GitSource(destination);
        if (!File.Exists(Path.Combine(destination, "config"))) source.Run("init", "--bare");
        var remotes = Encoding.UTF8.GetString(source.Run("remote")).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (!remotes.Contains("origin")) source.Run("remote", "add", "origin", access.Origin);
        if (source.Origin != access.Origin) throw new PublisherException("L'origine du cache Web a changé.");
        return destination;
    }
    // Migration reads the former default clone's origin too, even if the user never saved settings.
    // This is transport discovery only: no refs, files, remote or configuration are written there.
    public static string? KnownOrigin(string settingsFile, string defaultRepository)
    {
        var repository = defaultRepository;
        if (File.Exists(settingsFile))
        {
            using var settings = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(settingsFile));
            repository = settings.RootElement.GetProperty("repository").GetString() ?? defaultRepository;
        }
        return Directory.Exists(repository) ? new GitSource(repository).Origin : null;
    }
    public static string TargetCache(string root, string configuredRepository, ForgejoConnection connection, ForgejoIdentity identity)
    {
        string? known = null;
        try { known = new GitSource(configuredRepository).Origin; } catch (PublisherException) { }
        if (known != null)
        {
            try { SshRepositoryIdentity.Verify(connection, identity.FullName, identity.SshUrl, known); return Path.GetFullPath(configuredRepository); }
            catch (PublisherException) { }
        }
        var origin = SshRepositoryIdentity.Transport(connection, identity, known);
        SafePaths.RejectLinks(root); Directory.CreateDirectory(root);
        var destination = Path.Combine(root, Json.Hash(Encoding.UTF8.GetBytes(origin)));
        SafePaths.RejectLinks(destination);
        var marker = Path.Combine(destination, "publisher-cache.json");
        if (Directory.Exists(destination) && !File.Exists(marker) && Directory.EnumerateFileSystemEntries(destination).Any())
            throw new PublisherException("Le dossier du cache cible est déjà occupé par des données non gérées par Publisher.");
        Directory.CreateDirectory(destination);
        if (File.Exists(marker) && Json.Read<string>(marker) != origin) throw new PublisherException("Le cache privé appartient à un autre dépôt.");
        File.WriteAllBytes(marker, Json.Bytes(origin));
        var source = new GitSource(destination);
        if (!File.Exists(Path.Combine(destination, "config"))) source.Run("init", "--bare");
        var remotes = Encoding.UTF8.GetString(source.Run("remote")).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (!remotes.Contains("origin")) source.Run("remote", "add", "origin", origin);
        if (source.Origin != origin) throw new PublisherException("Le remote du cache cible a changé. Aucun remplacement automatique n'est autorisé.");
        return destination;
    }
}
