using System.Text.Json;
using StarSeagulls.Publisher.Windows;

namespace StarSeagulls.Publisher.Web;

public sealed partial class Workspace
{
    private bool RequiresStartupSession(Command command)
    {
        if (command.Action.StartsWith("publication-", StringComparison.Ordinal) || command.Action == "patch-publications") return true;
        if (command.Action == "resume")
        {
            var saved = preparations.FirstOrDefault(p => p.Id == Text(command.Data, "id", activePreparationId))?.Data;
            return saved?.BaselineMode == "forgejo" || saved?.CandidateMode == "forgejo";
        }
        return command.Action is "connect" or "source-check" or "load-source-target" or "repositories" or "target" or "refresh" || NeedsForgejo && command.Action is "inspect" or "analyze";
    }
    private Task startupTask = Task.CompletedTask;
    private bool startupChecking;
    private string sourceAccessStatus = "Accès à vérifier";
    private ForgejoConnection? verifiedSourceConnection;
    internal Func<string, string?> ReadCredential { get; set; } = WindowsCredentials.Read;
    public void BeginStartupChecks()
    {
        lock (gate)
        {
            if (startupChecking || !startupTask.IsCompleted) return;
            startupChecking = true;
            startupTask = Task.Run(async () =>
            {
                try { await Task.WhenAll(ProbeSourceAtStartup(), ProbePublicationAtStartup()); }
                finally { lock (gate) startupChecking = false; }
            });
        }
    }
    private async Task ProbeSourceAtStartup()
    {
        var config = connection; if (config == null) return;
        try
        {
            var secret = ReadCredential(config.CredentialTarget);
            if (secret == null) { lock (gate) sourceAccessStatus = "Accès à renseigner si nécessaire"; return; }
            lock (gate) sourceAccessStatus = "Vérification de l’accès mémorisé…";
            var authorization = ForgejoAuthorization.FromWindows(secret);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var client = CreateClient(config, authorization); var list = await client.Repositories(timeout.Token);
            lock (gate)
            {
                if (connection != config) return;
                access = authorization; authorizedServer = config.Server; verifiedSourceConnection = config;
                sourceReachable = true; repositories = list; sourceMode = authorization.IsPassword ? "password" : "token";
                sourceAccessStatus = "Lecture vérifiée au lancement"; rememberAccess = true;
            }
            Log("Accès source mémorisé vérifié au lancement — aucun téléchargement Git/LFS");
        }
        catch (Exception ex) when (ex is PublisherException or IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
        { lock (gate) { sourceReachable = false; sourceAccessStatus = "Lecture à rétablir — " + SessionError(ex); } Log(sourceAccessStatus); }
    }
    private async Task ProbePublicationAtStartup()
    {
        var settings = publicationAccess; if (settings == null) return;
        try
        {
            var secret = ReadCredential(PublicationAccessSettings.CredentialTarget(settings.Connection));
            if (secret == null) { lock (gate) publicationAccessStatus = "Accès à renseigner au moment de publier"; return; }
            lock (gate) publicationAccessStatus = "Vérification de l’accès mémorisé…";
            var authorization = ForgejoAuthorization.FromWindows(secret);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var client = CreateClient(settings.Connection, authorization); await client.VerifyWebRepository(timeout.Token);
            lock (gate) { publicationAuthorization = authorization; publicationAccessVerified = true; publicationAccessStatus = "Accès vérifié au lancement — écriture non testée"; }
            Log("Accès Patch mémorisé vérifié au lancement — aucune écriture distante");
        }
        catch (Exception ex) when (ex is PublisherException or IOException or OperationCanceledException or System.ComponentModel.Win32Exception)
        { lock (gate) { publicationAccessVerified = false; publicationAccessStatus = "Accès Patch à rétablir — " + SessionError(ex); } Log(publicationAccessStatus); }
    }
    private static string SessionError(Exception ex) => ex is OperationCanceledException ? "Délai de connexion dépassé" : ex is PublisherException ? ex.Message : "Accès mémorisé indisponible";
    private async Task EnsureSourceSession(ForgejoConnection config)
    {
        if (access != null && sourceReachable && verifiedSourceConnection == config) return;
        var secret = ReadCredential(config.CredentialTarget);
        if (secret == null) throw new AccessFailure("authentication", "Renseignez l’accès de lecture de ce brouillon pour le reprendre.");
        var authorization = ForgejoAuthorization.FromWindows(secret);
        using var client = CreateClient(config, authorization); var list = await client.Repositories(OperationToken);
        lock (gate) { connection = config; verifiedSourceConnection = config; access = authorization; authorizedServer = config.Server; sourceReachable = true; repositories = list; }
    }
}
