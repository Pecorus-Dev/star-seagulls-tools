using System.Text.Json;
using StarSeagulls.Publisher.Windows;

namespace StarSeagulls.Publisher.Web;

public sealed record Command(string Action, JsonElement Data);
public sealed record VersionCheck(string Version, string Output);
public sealed record WebDraft(string Schema, int Step, string BaselineMode, string CandidateMode, string BaselineLocal,
    string CandidateLocal, string BaselineRef, long ReleaseId, string Version, string Notes, string Output,
    string Previous, bool First, long MinLauncher, List<ContentRule> Rules, string? Package, string? PackageHash,
    ForgejoConnection? Connection, bool RememberRepository, int? ResumeStep = null);

// One writer per profile, one operation at a time. UI state and secrets are separate.
public sealed partial class Workspace : IDisposable
{
    private readonly object gate = new();
    private readonly FileStream owner;
    private readonly string profile;
    private readonly string draftPath;
    private readonly List<string> logs = [];
    private readonly Builder builder = new();
    private WebDraft draft;
    private ForgejoAuthorization? access;
    private string? authorizedServer;
    private string accountLogin = "";
    private string sourceMode = "token";
    private PublicationAccessSettings? publicationAccess;
    private ForgejoAuthorization? publicationAuthorization;
    private string publicationAccessStatus = "Non configuré";
    private bool publicationAccessVerified;
    private bool rememberAccess;
    private bool sourceReachable;
    private ForgejoConnection? connection;
    private List<ForgejoRepository> repositories = [];
    private List<ForgejoRelease> releases = [];
    private List<ForgejoRelease> patchPublications = [];
    private List<BaselineSelection> baselines = [];
    private RefreshedSources? refreshed;
    private IContentSource? baselineSource, candidateSource;
    private Snapshot? baseline, candidate;
    private Builder.Analysis? analysis;
    private PreparedPackage? package;
    private PreparedPackage? retainedPackage;
    private bool retainedHome;
    private List<HistoryCandidate> catalog = [];
    private WebDraft? savedDraft;
    private DateTimeOffset? savedAt;
    private bool targetValidated, busy, closing, home = true;
    private int available, resumeAt;
    private string activity = "", detail = "", error = "";
    private string referenceError = "";
    private string errorKind = "", referenceErrorKind = "";
    private string errorAction = "";
    internal Func<ForgejoConnection, ForgejoAuthorization, ForgejoClient> CreateClient { get; set; } = (c, a) => new(c, a);
    internal Action VerifyTools { get; set; } = () => { _ = ExternalTools.ResolveGit(); };
    private int? percentage;
    private DateTimeOffset? started, refreshedAt;
    private bool disposed;
    private CancellationTokenSource? operationCancellation;
    private bool canCancel;
    private DateTimeOffset lastProgressLog;
    private CancellationToken OperationToken => operationCancellation?.Token ?? CancellationToken.None;
    private int readingScale = 100;
    public Workspace(string profile)
    {
        this.profile = Path.GetFullPath(profile);
        SafePaths.RejectLinks(this.profile);
        Directory.CreateDirectory(this.profile);
        owner = new FileStream(Path.Combine(this.profile, "application.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        draftPath = Path.Combine(this.profile, "draft.json");
        draft = Defaults();
        if (File.Exists(draftPath))
        {
            try { savedDraft = Json.Read<WebDraft>(draftPath); savedAt = File.GetLastWriteTimeUtc(draftPath); }
            catch (Exception ex) when (ex is IOException or JsonException) { }
        }
        var display = Path.Combine(this.profile, "reading-scale.json");
        if (File.Exists(display))
        { try { var scale = Json.Read<int>(display); if (new[] { 90, 100, 125, 150, 175, 200 }.Contains(scale)) readingScale = scale; } catch (Exception ex) when (ex is IOException or JsonException) { } }
        // Read only the non-secret connection settings. The legacy draft remains untouched.
        var old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSeagullsPublisher", "preparation", "forgejo-connection.json");
        if (File.Exists(old))
        { try { connection = Json.Read<ForgejoConnection>(old).Validate(); } catch (Exception ex) when (ex is IOException or JsonException or PublisherException) { } }
        var remembered = Path.Combine(this.profile, "forgejo-connection.json");
        if (File.Exists(remembered))
        { try { connection = Json.Read<ForgejoConnection>(remembered).Validate(); } catch (Exception ex) when (ex is IOException or JsonException or PublisherException) { } }
        var loginFile = Path.Combine(this.profile, "forgejo-login.json");
        if (File.Exists(loginFile))
        {
            try { var login = Json.Read<RememberedLogin>(loginFile); if (login.Server == connection?.Server) accountLogin = login.Login; }
            catch (Exception ex) when (ex is IOException or JsonException) { }
        }
        var sourceModeFile = Path.Combine(this.profile, "forgejo-source-mode.json");
        if (File.Exists(sourceModeFile))
        { try { var mode = Json.Read<string>(sourceModeFile); if (mode is "token" or "password") sourceMode = mode; } catch (Exception ex) when (ex is IOException or JsonException) { } }
        var publicationFile = Path.Combine(this.profile, "forgejo-publication-access.json");
        if (File.Exists(publicationFile))
        { try { publicationAccess = Json.Read<PublicationAccessSettings>(publicationFile); publicationAccess.Connection.Validate(); publicationAccessStatus = "Accès mémorisé — à revérifier"; } catch (Exception ex) when (ex is IOException or JsonException or PublisherException) { publicationAccess = null; } }
        InitializeSourceSettings(); InitializeDrafts(); InitializeWebsiteProfile();
        var websitePathFile = Path.Combine(this.profile, "website-settings-path.json");
        if (File.Exists(websitePathFile))
        { try { websiteSettingsPath = Json.Read<string>(websitePathFile); } catch (Exception ex) when (ex is IOException or JsonException) { } }
    }
    private WebDraft Defaults() => new("star-seagulls.publisher-web/1", 1, sourcePreferences.BaselineMode, sourcePreferences.CandidateMode, "", "", "", 0, "", "",
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StarSeagullsPublisher", "packages"), "", false, 1, [], null, null, null, true);
    private bool NeedsForgejo => draft.BaselineMode == "forgejo" || draft.CandidateMode == "forgejo";
    public JsonElement State()
    {
        lock (gate)
        {
            var displayed = retainedPackage ?? package;
            return JsonSerializer.SerializeToElement(new
        {
            home = retainedPackage == null && home, busy, canCancel, activity, detail, percentage, started, error, referenceError, available, readingScale, resumption, websiteProfile, websiteProbe, accountLogin, sourceMode, startupChecking, sourceAccessStatus, resumeNotice,
            publicationAccess, publicationAccessStatus, publicationAccessVerified, patchPublications, publicationReview, websiteSettingsPath, publicationStatus = PublicationStatus(displayed), sourcePreferences, sourcesConfigured, errorKind, referenceErrorKind, errorAction,
            verifiedAccessCount = (access != null && sourceReachable ? 1 : 0) + (publicationAccessVerified ? 1 : 0),
            savedPreparations = preparations.Select(p => new { p.Id, p.Name, p.SavedAt, p.Archived, p.Data.Version, resumeKind = ResumeStatus(p).Kind, resumeReason = ResumeStatus(p).Reason, Step = p.Data.ResumeStep ?? p.Data.Step, p.Data.Connection, packageDirectory = p.Data.Package, hasPackage = p.Data.Package != null }).ToArray(), activePreparationId, activePreparationName, exportArchives, savedAt,
            hasDraft = preparations.Any(p => !p.Archived), draft = retainedPackage == null ? draft : draft with { Step = 5 }, connected = access != null && sourceReachable, targetValidated,
            viewingRetained = retainedPackage != null,
            saved = savedDraft == null ? null : new { savedDraft.Version, savedDraft.Step, savedDraft.Connection, savedAt },
            catalog = catalog.Select(c => new { c.Manifest.Version, c.Manifest.Build, directory = Path.GetDirectoryName(c.ManifestPath), c.ManifestSha256 }).ToArray(),
            connection = connection ?? draft.Connection,
            repositories = access == null || !sourceReachable ? [] : repositories,
            releases = targetValidated ? releases : [], baselines = targetValidated ? baselines : [], refreshedAt,
            sourcesVerified = baseline != null && candidate != null, sourcesEditing, targetEditing, versionEditing, referencesChanged,
            protectedPaths = draft.Rules.Where(r => SafePaths.Excluded(r.Path) != null).Select(r => r.Path).ToArray(),
            report = analysis?.Report,
            package = displayed == null ? null : new { displayed.Directory, displayed.ManifestSha256, displayed.Manifest.Version, displayed.Manifest.Build,
                count = displayed.Manifest.Files.Count, size = displayed.Manifest.Files.Sum(f => f.Size), experimental = displayed.Manifest.Experiment != null },
            logs = logs.TakeLast(200).ToArray()
        }, Json.Options);
        }
    }
    public static object CheckVersion(VersionCheck request)
    {
        try { PackagePlanning.RequireAvailableVersion(request.Output, request.Version); return new { available = true, occupied = false, message = "Version disponible dans ce dossier de sortie." }; }
        catch (Exception ex) when (ex is PublisherException or IOException or ArgumentException or UnauthorizedAccessException)
        { return new { available = false, occupied = ex is PublisherException && ex.Message.StartsWith("Version déjà préparée", StringComparison.Ordinal), message = ex is PublisherException ? ex.Message : "Dossier de sortie inaccessible ou invalide." }; }
    }
    public void Start(Command command)
    {
        lock (gate)
        {
            if (busy || closing) throw new PublisherException("Attendez la fin de l'opération en cours.");
            if (resumption != null && command.Action is not ("resume" or "resume-sources" or "resume-home" or "connect" or "forget" or "publication-access" or "display")) throw new PublisherException("Terminez ou quittez la reprise avant une autre action.");
            if (command.Action == "resume") BeginResumePresentation(command.Data);
            destinationFailure = false;
            if (retainedPackage != null && command.Action is not ("return" or "display" or "publication-access" or "publication-forget" or "archive-export" or "publication-review" or "publication-confirm" or "website-profile" or "website-probe" or "website-import")) throw new PublisherException("Revenez à la préparation avant de modifier le brouillon.");
            busy = true; error = ""; errorKind = ""; errorAction = ""; percentage = null; detail = ""; started = DateTimeOffset.UtcNow;
            operationCancellation = new();
            canCancel = command.Action is "inspect" or "refresh" or "target" or "connect" or "repositories" or "source-check" or "publication-access" or "patch-publications" or "analyze" or "publication-review" or "resume" or "load-source-target" or "website-probe";
            if (command.Action == "patch-publications") { patchPublications = []; publicationAccessVerified = false; }
            if (command.Action == "publication-access") { patchPublications = []; publicationAccessVerified = false; publicationAccessStatus = "Vérification en cours"; }
            activity = command.Action switch
            {
                "patch-publications" => "Consultation des publications du dépôt Patch", "connect" => "Connexion à Forgejo", "source-check" => "Vérification de l'accès en lecture", "repositories" => "Lecture des dépôts", "target" => "Validation du dépôt",
                "refresh" => "Actualisation des références", "inspect" => "Vérification des sources", "analyze" => "Vérification du paquet",
                "website-probe" => "Contrôle de connexion Web sans écriture", "website-profile" => "Enregistrement du profil Web", "prepare" => "Préparation du paquet", "resume" => "Reprise de la préparation", "display" => "Réglage de lecture", "go" => "Navigation",
                "decision" => "Enregistrement des décisions", "origins" => "Choix des origines", "version" => "Validation de la version", "content" => "Validation du contenu", "publication-review" => "Contrôle des prérequis de publication", "publication-confirm" => "Publication du paquet", "publication-access" => "Vérification de l'accès au dépôt Patch", _ => "Enregistrement des choix"
            };
            if (command.Action != "stash") Log(activity);
        }
        // Independent of a browser request or tab lifetime; no UI thread performs Git/hash work.
        _ = Task.Run(async () =>
        {
            using var heartbeat = new System.Threading.Timer(_ => { lock (gate) { if (busy) Log("Traitement toujours en cours — " + (detail.Length > 0 ? detail : activity)); } }, null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
            try { if (RequiresStartupSession(command)) await startupTask; await Execute(command); OperationToken.ThrowIfCancellationRequested(); lock (gate) { if (command.Action == "resume") resumption=null; if (!home && resumption == null) Save(); if (command.Action != "stash") Log("Opération terminée"); } }
            catch (Exception ex)
            {
                lock (gate)
                {
                    var cancelled = OperationToken.IsCancellationRequested;
                    error = cancelled ? "Traitement annulé. Aucun paquet n'a été publié ; les contenus déjà récupérés restent en cache." : ex is PublisherException ? ex.Message : "L'opération a échoué. Vérifiez les chemins, les droits et la connexion.";
                    errorKind = cancelled ? "cancelled" : ex is AccessFailure failure ? failure.Kind : "validation";
                    errorAction = command.Action;
                    if (command.Action == "resume" && resumption != null) resumption = resumption with {Status="failed", Reason=error};
                    // Cancelled acquisition keeps the previous frozen sources and results.
                    if (cancelled && command.Action == "analyze") { analysis = null; package = null; }
                    if ((destinationFailure || command.Action is "publication-review" or "publication-confirm") && ex is AccessFailure)
                    { publicationAccessVerified = false; publicationAccessStatus = "Dernière vérification en échec — " + error; }
                    if (!cancelled && !destinationFailure && !command.Action.StartsWith("website-",StringComparison.Ordinal) && command.Action is not ("publication-access" or "publication-forget" or "patch-publications" or "publication-review" or "publication-confirm")) SourceFailure(ex);
                    if (command.Action == "publication-access") publicationAccessStatus = "Dernière vérification en échec — " + error;
                    Log(error);
                }
            }
            finally { lock (gate) { busy = false; canCancel = false; percentage = null; activity = ""; detail = ""; operationCancellation?.Dispose(); operationCancellation = null; } }
        });
    }
    private void Log(string message)
    { lock (gate) { logs.Add($"[{DateTime.Now:HH:mm:ss}] {message}"); if (logs.Count > 500) logs.RemoveRange(0, logs.Count - 500); } }
    private void Progress(string label, int? percent = null)
    { OperationToken.ThrowIfCancellationRequested(); lock (gate) { detail = label; percentage = percent; if (DateTimeOffset.UtcNow - lastProgressLog >= TimeSpan.FromSeconds(2)) { Log(label); lastProgressLog = DateTimeOffset.UtcNow; } } }
    public bool Cancel()
    {
        CancellationTokenSource? cancellation;
        lock (gate) { if (!busy || !canCancel) return false; canCancel = false; cancellation = operationCancellation; Log("Annulation demandée ; arrêt du traitement en cours"); }
        try { cancellation?.Cancel(); } catch (ObjectDisposedException) { }
        return true;
    }
    private void Save()
    {
        var temporary = draftPath + ".pending";
        var data = draft with { ResumeStep = resumeAt > 0 ? resumeAt : null };
        File.WriteAllBytes(temporary, Json.Bytes(data)); File.Move(temporary, draftPath, true);
        SaveNamedDraft(data);
        SaveCheckpoint(data);
        savedDraft = data; savedAt = DateTimeOffset.UtcNow;
    }
    private void Invalidate(int through)
    {
        available = Math.Min(available, through); analysis = null; package = null; analysisPrevious = null;
        draft = draft with { Package = null, PackageHash = null, Step = Math.Min(draft.Step, through) };
        if (through < 2) { baseline = null; candidate = null; baselineSource = null; candidateSource = null; }
    }
    private static string Text(JsonElement data, string name, string fallback = "") => data.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString()! : fallback;
    private static bool Flag(JsonElement data, string name) => data.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.True;
    private static long Number(JsonElement data, string name, long fallback = 0) => data.TryGetProperty(name, out var item) && item.TryGetInt64(out var value) ? value : fallback;
    private ForgejoClient Client()
    {
        if (connection == null || access == null || authorizedServer != connection.Server) throw new PublisherException("Connectez-vous à Forgejo pour continuer.");
        return CreateClient(connection, access);
    }
    private async Task Execute(Command command)
    {
        var data = command.Data;
        switch (command.Action)
        {
            case "website-profile": SaveWebsiteProfile(data); break;
            case "website-probe": await ProbeWebsiteProfile(); break;
            case "website-import": ImportWebsiteProfile(Text(data,"path")); break;
            case "resume-sources": lock(gate) ResumeAtSources(); break;
            case "resume-home": lock(gate) {resumption=null; home=true; error="";} break;
            case "source-settings": ApplySourceSettings(data); break;
            case "home":
                if (!home) Save();
                lock (gate) { retainedPackage = null; home = true; }
                break;
            case "rename-draft": RenameDraft(Text(data, "id"), Text(data, "name")); break;
            case "archive-draft": SetDraftArchived(Text(data, "id"), true); break;
            case "restore-draft": SetDraftArchived(Text(data, "id"), false); break;
            case "archive-export": ArchiveExport(data); break;
            case "restore-export": RestoreExport(Text(data, "id")); break;
            case "patch-publications":
                var destinationSettings = publicationAccess ?? throw new AccessFailure("publication-access-required", "Renseignez l'accès au dépôt Patch pour consulter ses publications.");
                var destinationSecret = publicationAuthorization == null ? WindowsCredentials.Read(PublicationAccessSettings.CredentialTarget(destinationSettings.Connection)) : null;
                var destinationAuth = publicationAuthorization ?? (destinationSecret == null ? null : ForgejoAuthorization.FromWindows(destinationSecret));
                if (destinationAuth == null) throw new AccessFailure("publication-access-required", "Renseignez l'accès au dépôt Patch pour consulter ses publications.");
                using (var client = CreateClient(destinationSettings.Connection, destinationAuth))
                {
                    await client.VerifyWebRepository(OperationToken); var published = await client.Releases(OperationToken);
                    lock (gate) { patchPublications = published; publicationAccessVerified = true; publicationAccessStatus = "Publications consultées en lecture — écriture non testée"; }
                }
                Log("Publications du dépôt Patch consultées sans modification distante"); break;
            case "publication-access":
                await ConfigurePublicationAccess(data); break;
            case "publication-forget":
                if (publicationAccess != null) WindowsCredentials.Forget(PublicationAccessSettings.CredentialTarget(publicationAccess.Connection));
                lock (gate) { publicationAccess = null; publicationAuthorization = null; patchPublications = []; publicationAccessVerified = false; publicationAccessStatus = "Accès oublié"; }
                var publicationFile = Path.Combine(profile, "forgejo-publication-access.json");
                if (File.Exists(publicationFile)) File.WriteAllBytes(publicationFile, Json.Bytes<PublicationAccessSettings?>(null));
                break;
            case "publication-review": await ReviewPublication(data); break;
            case "publication-confirm": await ConfirmPublication(data); break;
            case "packages":
                var packages = new List<HistoryCandidate>();
                if (Directory.Exists(draft.Output)) foreach (var directory in Directory.EnumerateDirectories(draft.Output))
                {
                    if (Path.GetFileName(directory).StartsWith('.')) continue;
                    var manifestPath = Path.Combine(directory, "manifest.json");
                    if (!File.Exists(manifestPath)) continue;
                    try { var m = PackageVerifier.ReadManifest(manifestPath); packages.Add(new(manifestPath, Json.FileHash(manifestPath), m)); }
                    catch (Exception ex) when (ex is IOException or PublisherException or JsonException) { Log("Paquet illisible : " + Path.GetFileName(directory)); }
                }
                lock (gate) catalog = packages.OrderByDescending(c => c.Manifest.Build).ToList();
                LoadExportArchives();
                break;
            case "open-package":
                var selected = catalog.SingleOrDefault(c => Path.GetDirectoryName(c.ManifestPath) == Text(data, "directory")) ?? throw new PublisherException("Actualisez la liste des paquets conservés.");
                var checkedManifest = PackagePlanning.VerifyLocal(selected).Manifest;
                var dir = Path.GetDirectoryName(selected.ManifestPath)!;
                lock (gate)
                {
                    retainedHome = home;
                    retainedPackage = new(dir, selected.ManifestSha256, checkedManifest, new("", "", checkedManifest.Version, checkedManifest.Files.Sum(f => f.Size), [], []));
                }
                break;
            case "return":
                lock (gate) { retainedPackage = null; home = retainedHome; }
                break;
            case "display":
                var scale = (int)Number(data, "scale", 100);
                if (!new[] { 90, 100, 125, 150, 175, 200 }.Contains(scale)) throw new PublisherException("Taille de lecture inconnue.");
                File.WriteAllBytes(Path.Combine(profile, "reading-scale.json"), Json.Bytes(scale));
                lock (gate) readingScale = scale;
                break;
            case "stash":
                // Save visible editing fields without pretending that an unvalidated step is complete.
                lock (gate)
                {
                    if (draft.Step == 0)
                    {
                        var originalMode = Text(data, "baselineMode", draft.BaselineMode); var modifiedMode = Text(data, "candidateMode", draft.CandidateMode);
                        if (originalMode is not ("forgejo" or "local") || modifiedMode is not ("forgejo" or "local")) throw new PublisherException("Choisissez l'origine de chaque source.");
                        if (originalMode != draft.BaselineMode || modifiedMode != draft.CandidateMode) Invalidate(0);
                        draft = draft with { BaselineMode = originalMode, CandidateMode = modifiedMode };
                    }
                    if (draft.Step == 3)
                    {
                        var next = VersionInputs(data);
                        if (next != draft) { RequireVersionChange(data); Invalidate(3); draft = next with { Package = null, PackageHash = null }; }
                    }
                    if (draft.Step == 1)
                    {
                        var next = draft with { BaselineRef = Text(data, "baselineRef", draft.BaselineRef), ReleaseId = Number(data, "releaseId", draft.ReleaseId), BaselineLocal = Text(data, "baselineLocal", draft.BaselineLocal), CandidateLocal = Text(data, "candidateLocal", draft.CandidateLocal) };
                        if (next != draft) { RequireSourceChange(data); Invalidate(1); draft = next with { Package = null, PackageHash = null }; }
                    }
                }
                break;
            case "new":
                var preparationName = DraftName(Text(data, "name", "Préparation du " + DateTime.Now.ToString("dd/MM/yyyy HH:mm")));
                if (!home) Save();
                lock (gate)
                {
                    // Keep the sole previous draft until the user explicitly confirms a new preparation.
                    sourcesEditing = targetEditing = versionEditing = referencesChanged = false; draft = Defaults() with { Connection = connection }; home = false; available = 1; resumeAt = 0;
                    targetValidated = false; refreshed = null; Invalidate(1);
                    activePreparationId = Guid.NewGuid().ToString("N"); activePreparationName = preparationName; resumePackage = null; resumeNotice = "";
                }
                break;
            case "resume":
            case "recover-draft":
                var preparation = preparations.SingleOrDefault(p => p.Id == Text(data, "id", activePreparationId) && !p.Archived) ?? throw new PublisherException("Choisissez un brouillon enregistré.");
                resumeStatuses.Remove(preparation.Id); var status = ResumeStatus(preparation);
                if (status.Kind == "empty") throw new PublisherException("Ce brouillon ne contient aucun travail à reprendre. Créez une nouvelle publication.");
                if (command.Action == "resume" && status.Kind != "resume") throw new PublisherException("La reprise complète est indisponible. Utilisez Récupérer les choix pour vérifier les sources à partir des informations conservées.");
                var saved = preparation.Data;
                if (saved.Schema != "star-seagulls.publisher-web/1" || saved.Step is < 0 or > 5) throw new PublisherException("Brouillon Web incompatible.");
                if (command.Action == "resume" && await TryResumeCheckpoint(preparation, Flag(data, "edit"))) break;
                lock (gate)
                {
                    if (saved.Connection != null && saved.Connection != connection) { access = null; authorizedServer = null; sourceReachable = false; repositories = []; }
                    draft = saved with { Step = 1, Rules = saved.Rules.Select(ContentDecisions.Restored).ToList() };
                    resumeAt = Flag(data, "edit") ? 3 : Math.Max(1, saved.ResumeStep ?? saved.Step); connection = saved.Connection ?? connection; home = false; available = 1;
                    targetValidated = false; refreshed = null; analysis = null; package = null;
                    baseline = null; candidate = null; baselineSource = null; candidateSource = null; analysisPrevious = null;
                    activePreparationId = preparation.Id; activePreparationName = preparation.Name;
                    resumeNotice = ""; sourcesEditing = targetEditing = versionEditing = referencesChanged = false;
                    resumePackage = Flag(data, "edit") || saved.Package == null || saved.PackageHash == null ? null : (saved.Package, saved.PackageHash);
                }
                break;
            case "origins":
                var a = Text(data, "baselineMode"); var b = Text(data, "candidateMode");
                if (a is not ("forgejo" or "local") || b is not ("forgejo" or "local")) throw new PublisherException("Choisissez l'origine de chaque source.");
                if (draft.BaselineMode != a || draft.CandidateMode != b) RequireSourceChange(data);
                lock (gate) { if (draft.BaselineMode != a || draft.CandidateMode != b) Invalidate(0); draft = draft with { BaselineMode = a, CandidateMode = b, Step = 1 }; available = Math.Max(available, 1); }
                break;
            case "connect":
                await Connect(data); break;
            case "source-check":
                try { using var client = Client(); var list = await client.Repositories(OperationToken); lock (gate) { repositories = list; sourceReachable = true; } }
                catch { lock (gate) { sourceReachable = false; targetValidated = false; repositories = []; } throw; }
                Log("Accès en lecture vérifié ; accès d'écriture demandé uniquement pour une publication");
                if (!targetValidated && draft.RememberRepository && connection != null && repositories.Any(r => r.Owner == connection.Owner && r.Name == connection.Repository))
                {
                    try { await Refresh(); }
                    catch (Exception ex) when (ex is PublisherException or IOException)
                    { lock (gate) { SourceFailure(ex); referenceError = "Lecture Forgejo vérifiée ; chargement du dépôt à reprendre : " + ex.Message; referenceErrorKind = ex is AccessFailure failure ? failure.Kind : "git-local"; } Log(referenceError); }
                }
                await CheckRememberedPublicationAccess();
                break;
            case "load-source-target":
                if (connection == null) throw new AccessFailure("authentication", "Connectez l’accès de lecture aux sources.");
                await EnsureSourceSession(connection);
                if (!targetValidated && draft.RememberRepository && repositories.Any(r => r.Owner == connection.Owner && r.Name == connection.Repository)) await Refresh();
                break;
            case "forget":
                if (connection != null) WindowsCredentials.Forget(connection.CredentialTarget);
                lock (gate) { access = null; authorizedServer = null; sourceReachable = false; targetValidated = false; repositories = []; }
                break;
            case "repositories":
                using (var client = Client()) { var list = await client.Repositories(); lock (gate) { repositories = list; targetEditing = true; } }
                break;
            case "cancel-target-edit": lock (gate) targetEditing = false; break;
            case "edit-sources":
                RequireSourceChange(data); lock (gate) sourcesEditing = true; break;
            case "cancel-source-edit": lock (gate) sourcesEditing = false; break;
            case "edit-version":
                RequireVersionChange(data); lock (gate) versionEditing = true; break;
            case "target":
                var chosen = repositories.SingleOrDefault(r => r.FullName == Text(data, "repository")) ?? throw new PublisherException("Choisissez un dépôt dans la liste actualisée.");
                var newConnection = new ForgejoConnection(connection!.Server, chosen.Owner, chosen.Name);
                if (newConnection == connection && targetValidated) { lock (gate) { targetEditing = false; draft = draft with { RememberRepository = Flag(data, "remember") }; } break; }
                RequireSourceChange(data);
                lock (gate)
                {
                    connection = newConnection;
                    draft = draft with { RememberRepository = Flag(data, "remember") };
                }
                try { await Refresh(); } catch { lock (gate) connection = draft.Connection ?? connection; throw; } lock (gate) targetEditing = false; break;
            case "refresh":
                if (!targetValidated) throw new PublisherException("Validez d'abord le dépôt cible.");
                await Refresh(); break;
            case "inspect":
                await Inspect(data); break;
            case "decision":
                if (baseline == null || candidate == null) throw new PublisherException("Vérifiez d'abord les sources.");
                var usage = Text(data, "usage");
                if (usage is not ("review" or "shared" or "exclude" or "preserve")) throw new PublisherException("Décision inconnue.");
                var paths = data.GetProperty("paths").EnumerateArray().Select(p => p.GetString()!).ToHashSet(StringComparer.Ordinal);
                if (paths.Any(p => !draft.Rules.Any(r => r.Path == p) || SafePaths.Excluded(p) != null)) throw new PublisherException("Un fichier protégé ou inconnu ne peut pas être modifié.");
                lock (gate)
                {
                    if (draft.Rules.Any(r => paths.Contains(r.Path) && r.Usage != usage))
                    {
                        if (HasCalculatedPackage && !Flag(data, "confirmChange")) throw new PublisherException("Confirmez la modification des décisions : le rapport sera à refaire, les exports conservés resteront intacts.");
                        Invalidate(2); draft = draft with { Rules = draft.Rules.Select(r => paths.Contains(r.Path) ? r with { Usage = usage, Reason = usage == "review" ? "" : "Choix manuel", OriginalReason = null } : r).ToList() };
                    }
                }
                break;
            case "content":
                if (baseline == null || candidate == null) throw new PublisherException("Vérifiez d'abord les sources.");
                if (draft.Rules.Any(r => r.Usage == "review")) throw new PublisherException("Traitez les fichiers à examiner avant de continuer.");
                lock (gate) { available = Math.Max(available, 3); draft = draft with { Step = 3 }; }
                break;
            case "version":
                if (available < 3) throw new PublisherException("Validez d'abord le contenu du patch.");
                var version = Text(data, "version"); SafePaths.Version(version);
                var min = Number(data, "minLauncher", 1); if (min < 1 || min > Builder.MaxCounter) throw new PublisherException("Build minimal du launcher invalide.");
                var versionInput = VersionInputs(data);
                if (versionInput == draft && available >= 4) { lock (gate) { draft = draft with { Step = 4 }; versionEditing = false; } break; }
                if (versionInput != draft) RequireVersionChange(data);
                PackagePlanning.RequireAvailableVersion(Text(data, "output"), version);
                lock (gate)
                {
                    Invalidate(3);
                    draft = draft with { Version = version, Notes = Text(data, "notes"), Output = Path.GetFullPath(Text(data, "output")), Previous = Text(data, "previous"), First = Flag(data, "first"), MinLauncher = min, Step = 4 };
                    available = 4;
                    versionEditing = false;
                }
                break;
            case "analyze":
                if (available < 4 || baselineSource == null || candidateSource == null || baseline == null || candidate == null) throw new PublisherException("Complétez les étapes précédentes.");
                PackagePlanning.RequireAvailableVersion(draft.Output, draft.Version);
                await VerifyRelease();
                var previous = await ResolvePrevious();
                var rulesFile = Path.Combine(profile, "content-rules.json"); var notesFile = Path.Combine(profile, "release-notes.md");
                File.WriteAllBytes(rulesFile, Json.Bytes(draft.Rules)); File.WriteAllText(notesFile, draft.Notes);
                var build = previous == null ? 1 : checked(PackageVerifier.ReadManifest(previous).Build + 1);
                var request = new BuildRequest(candidateSource.Repository, baseline.Commit, candidate.Commit, "", rulesFile, previous, draft.Version, build, draft.MinLauncher, notesFile, draft.Output);
                lock (gate) { analysis = null; package = null; }
                Progress("Contrôle des sources figées et de l'historique", 0);
                var inspectedFiles = 0; var totalFiles = baseline.Files.Count + candidate.Files.Count;
                var result = builder.AnalyzeReference(request, baselineSource, candidateSource, p => { var completed = inspectedFiles++; Progress("Contrôle : " + p, totalFiles == 0 ? 0 : Math.Min(99, (int)((long)completed * 100 / totalFiles))); });
                analysisPrevious = previous;
                Progress("Rapport de vérification établi", 100);
                lock (gate) analysis = result;
                if (result.Report.Blockers.Count > 0) throw new PublisherException(string.Join("\n", result.Report.Blockers));
                Log($"Vérification réussie : {result.Manifest.Files.Count} fichiers, {result.Report.DownloadBytes} octets");
                break;
            case "prepare":
                var verified = analysis ?? throw new PublisherException("Vérifiez d'abord le paquet.");
                if (verified.Report.Blockers.Count > 0) throw new PublisherException("Le rapport contient des blocages.");
                await VerifyRelease();
                Progress("Recontrôle et export des contenus figés", 0);
                var prepared = builder.Prepare(verified, draft.Output, (label, percent) => Progress(label, percent));
                lock (gate) { package = prepared; draft = draft with { Package = prepared.Directory, PackageHash = prepared.ManifestSha256, Step = 5 }; available = 5; }
                Log("Paquet conservé localement : " + prepared.Manifest.Version);
                break;
            case "go":
                var step = (int)Number(data, "step");
                lock (gate) { if (step < 1 || step > available) throw new PublisherException("Terminez les étapes précédentes."); draft = draft with { Step = step }; sourcesEditing = false; versionEditing = false; targetEditing = false; }
                break;
            default: throw new PublisherException("Commande inconnue.");
        }
    }
    private async Task Connect(JsonElement data)
    {
        lock (gate)
        {
            if (!home && draft.Step > 1 && resumption == null) throw new PublisherException("Revenez à la sélection des sources avant de modifier la connexion.");
            access = null; authorizedServer = null; sourceReachable = false; repositories = [];
            targetValidated = false; referenceError = ""; referenceErrorKind = "";
        }
        var address = Text(data, "server", connection?.Server ?? "");
        var config = ForgejoConnection.FromAddress(address, connection?.Owner ?? "forgejo", connection?.Repository ?? "Star-Seagulls-Game");
        var secret = Text(data, "secret");
        var saved = secret.Length == 0 ? WindowsCredentials.Read(config.CredentialTarget) : null;
        var auth = secret.Length > 0 ? Flag(data, "token") ? ForgejoAuthorization.Token(secret) : ForgejoAuthorization.Password(Text(data, "user"), secret) :
            saved == null ? throw new PublisherException("Renseignez votre mot de passe ou votre jeton.") : ForgejoAuthorization.FromWindows(saved);
        var requestedMode = Flag(data, "token") ? "token" : "password";
        if (auth.IsPassword != (requestedMode == "password")) throw new PublisherException("L'accès mémorisé utilise un autre mode. Saisissez un nouveau jeton ou sélectionnez explicitement Mot de passe.");
        using var client = CreateClient(config, auth);
        List<ForgejoRepository> list;
        try { list = await client.Repositories(OperationToken); }
        catch { lock (gate) { access = null; targetValidated = false; } throw; }
        var login = auth.IsPassword ? auth.User : "";
        accountLogin = login;
        lock (gate) sourceMode = requestedMode;
        if (Flag(data, "remember"))
        {
            WindowsCredentials.Write(config.CredentialTarget, auth.ForWindows());
            File.WriteAllBytes(Path.Combine(profile, "forgejo-login.json"), Json.Bytes(new RememberedLogin(config.Server, login)));
            File.WriteAllBytes(Path.Combine(profile, "forgejo-source-mode.json"), Json.Bytes(requestedMode));
        }
        lock (gate) { connection = config; verifiedSourceConnection = config; access = auth; authorizedServer = config.Server; sourceReachable = true; repositories = list; rememberAccess = Flag(data, "remember") || saved != null; sourceAccessStatus = "Lecture vérifiée"; }
        // Reopening never trusts a remembered target until API + Git have verified it again.
        if (draft.RememberRepository && list.Any(r => r.Owner == config.Owner && r.Name == config.Repository))
        {
            try { await Refresh(); }
            catch (Exception ex) when (ex is PublisherException or IOException)
            {
                // HTTP authentication has succeeded. Do not reopen the password prompt for a Git failure.
                lock (gate) { SourceFailure(ex); referenceError = (sourceReachable ? "Connexion Forgejo réussie. Le chargement du dépôt a échoué : " : "Forgejo indisponible pendant le chargement : ") + ex.Message; referenceErrorKind = ex is AccessFailure failure ? failure.Kind : "git-local"; }
                Log(referenceError);
            }
        }
        await CheckRememberedPublicationAccess();
    }
    private async Task CheckRememberedPublicationAccess()
    {
        if (publicationAccess == null) return;
        var settings = publicationAccess;
        lock (gate) publicationAccessVerified = false;
        try
        {
            var saved = publicationAuthorization == null ? WindowsCredentials.Read(PublicationAccessSettings.CredentialTarget(settings.Connection)) : null;
            var auth = publicationAuthorization ?? (saved == null ? null : ForgejoAuthorization.FromWindows(saved));
            if (auth == null) { lock (gate) publicationAccessStatus = "Accès de publication à renseigner au moment de publier"; return; }
            Progress("Vérification de l'accès mémorisé au dépôt Patch");
            using var client = CreateClient(settings.Connection, auth);
            await client.VerifyWebRepository(OperationToken);
            lock (gate) { publicationAuthorization = auth; publicationAccessVerified = true; publicationAccessStatus = "Accès au dépôt confirmé — écriture non testée"; }
            Log("Accès mémorisé au dépôt Patch vérifié sans écriture");
        }
        catch (Exception ex) when (!OperationToken.IsCancellationRequested && ex is PublisherException or IOException or System.ComponentModel.Win32Exception)
        {
            lock (gate) publicationAccessStatus = "À revérifier avant publication — " + ex.Message;
            Log("La préparation reste disponible en lecture. Accès au dépôt Patch à revérifier avant publication : " + ex.Message);
        }
    }
    private async Task ConfigurePublicationAccess(JsonElement data)
    {
        var config = ForgejoConnection.FromAddress(Text(data, "repository"), "forgejo", "StarSeagulls-Patch");
        var mode = Flag(data, "token") ? "token" : "password";
        var login = mode == "password" ? Text(data, "user") : "";
        if (mode == "password" && (string.IsNullOrWhiteSpace(login) || login.Contains(':') || login.Any(char.IsControl))) throw new PublisherException("Indiquez le compte auquel appartient l'accès de publication.");
        var secret = Text(data, "secret");
        var session = secret.Length == 0 && publicationAccess?.Connection == config && publicationAccess.Login == login ? publicationAuthorization : null;
        var saved = secret.Length == 0 && session == null ? WindowsCredentials.Read(PublicationAccessSettings.CredentialTarget(config)) : null;
        var auth = secret.Length > 0 ? mode == "token" ? ForgejoAuthorization.Token(secret) : ForgejoAuthorization.Password(login, secret) :
            session ?? (saved == null ? throw new PublisherException("Renseignez le jeton de publication ou le mot de passe choisi.") : ForgejoAuthorization.FromWindows(saved));
        if (auth.IsPassword != (mode == "password")) throw new PublisherException("Le mode de l'accès mémorisé diffère. Saisissez le secret du mode choisi.");
        using var client = CreateClient(config, auth);
        await client.VerifyWebRepository(OperationToken); // Read-only: never create a dummy release to test a token.
        var settings = new PublicationAccessSettings(config, login, mode);
        if (Flag(data, "remember"))
        {
            WindowsCredentials.Write(PublicationAccessSettings.CredentialTarget(config), auth.ForWindows());
            File.WriteAllBytes(Path.Combine(profile, "forgejo-publication-access.json"), Json.Bytes(settings));
        }
        lock (gate)
        {
            publicationAccess = settings;
            publicationAuthorization = auth;
            publicationAccessVerified = true;
            publicationAccessStatus = Flag(data, "remember") ? "Accès au dépôt confirmé et mémorisé — écriture non testée" : "Accès au dépôt confirmé — non mémorisé, écriture non testée";
        }
        Log("Dépôt de publication vérifié en lecture. Aucun commit, tag ou paquet envoyé.");
    }
    private async Task Refresh()
    {
        try
        {
            // A successful HTTP sign-in does not prove that local Git is available.
            // Check before creating a cache or issuing repository operations.
            VerifyTools();
            using var client = Client();
            Progress("Lecture du dépôt cible"); await client.VerifyWebRepository(OperationToken);
            Progress("Chargement des publications et des références Git");
            var web = new GitHttpAccess(connection!, access!);
            var cache = GitSource.HttpTargetCache(Path.Combine(profile, "repository-caches-web"), web);
            var source = new GitSource(cache, web, OperationToken);
            var releaseTask = client.Releases(OperationToken);
            var referenceTask = source.Refresh(OperationToken, expectedOrigin: source.Origin);
            await Task.WhenAll(releaseTask, referenceTask);
            var references = await referenceTask;
            var found = await releaseTask;
            var originals = BaselineChoices.From(references);
            lock (gate)
            {
                var sameRepository = draft.Connection == connection;
                var preserve = HasFrozenSources && sameRepository;
                if (preserve)
                {
                    var a = references.Candidates.SingleOrDefault(r => r.Reference == draft.BaselineRef);
                    var oldRelease = releases.SingleOrDefault(r => r.Id == draft.ReleaseId);
                    var newRelease = found.SingleOrDefault(r => r.Id == draft.ReleaseId);
                    referencesChanged = (draft.BaselineMode == "forgejo" && a?.Commit != baseline!.Commit) ||
                        (draft.CandidateMode == "forgejo" && (oldRelease != newRelease || newRelease == null || !references.Candidates.Any(r => r.Commit == candidate!.Commit && r.Reference.EndsWith("/" + newRelease.Tag, StringComparison.Ordinal))));
                }
                else Invalidate(1);
                refreshed = references; releases = found; baselines = originals; targetValidated = true; sourceReachable = true; refreshedAt = references.At; referenceError = ""; referenceErrorKind = "";
                if (!preserve) draft = draft with { Connection = connection, BaselineRef = sameRepository && originals.Any(b => b.Reference == draft.BaselineRef) ? draft.BaselineRef : "", ReleaseId = sameRepository && found.Any(r => r.Id == draft.ReleaseId) ? draft.ReleaseId : 0 };
                if (draft.RememberRepository)
                {
                    File.WriteAllBytes(Path.Combine(profile, "forgejo-connection.json"), Json.Bytes(connection));
                    if (rememberAccess) WindowsCredentials.Write(connection!.CredentialTarget, access!.ForWindows());
                }
            }
            Log($"Références actualisées : {originals.Count} baseline(s), {found.Count} publication(s)");
        }
        catch
        {
            lock (gate) { targetValidated = false; }
            throw;
        }
    }
    private async Task Inspect(JsonElement data)
    {
        var baselineRef = Text(data, "baselineRef", draft.BaselineRef);
        var releaseId = Number(data, "releaseId", draft.ReleaseId);
        var originalPath = Text(data, "baselineLocal", draft.BaselineLocal);
        var modifiedPath = Text(data, "candidateLocal", draft.CandidateLocal);
        if (SameSources(data) && !Flag(data, "recaptureLocal"))
        { lock (gate) { draft = draft with { Step = 2 }; available = Math.Max(available, 2); sourcesEditing = false; } Log("Sources figées conservées — aucune nouvelle acquisition ni invalidation"); return; }
        RequireSourceChange(data);
        GitSource? git = null; ForgejoRelease? release = null; string a = "", b = "";
        // Validate every required choice before LFS, hashing or a local copy starts.
        if ((draft.BaselineMode == "local" || draft.CandidateMode == "local") && !Flag(data, "approveLocal"))
            throw new PublisherException("Confirmez la capture privée des dossiers locaux.");
        if (NeedsForgejo)
        {
            if (!targetValidated || refreshed == null) throw new PublisherException("Connectez-vous puis validez le dépôt cible.");
            git = new GitSource(refreshed.Repository, new GitHttpAccess(connection!, access!), OperationToken);
        }
        if (draft.BaselineMode == "forgejo") a = BaselineChoices.Verify(refreshed!, baselines.SingleOrDefault(r => r.Reference == baselineRef));
        else if (!Directory.Exists(originalPath)) throw new PublisherException("Choisissez le dossier local de l'original.");
        if (draft.CandidateMode == "forgejo")
        {
            release = releases.SingleOrDefault(r => r.Id == releaseId) ?? throw new PublisherException("Sélectionnez une publication pour continuer.");
            b = refreshed!.Candidates.SingleOrDefault(c => c.Reference == BaselineChoices.TagNamespace + release.Tag)?.Commit ?? throw new PublisherException("Le tag de la publication est absent des références Git.");
            Progress("Vérification du tag et de la publication Forgejo");
            using var client = Client(); await client.EnsureUnchanged(release, OperationToken); await client.EnsureTagCommit(release, b, OperationToken);
        }
        else if (!Directory.Exists(modifiedPath)) throw new PublisherException("Choisissez le dossier local de la version à distribuer.");
        if (git != null)
        {
            Progress("Vérification de la disponibilité des contenus LFS");
            Log("LFS : un premier téléchargement peut récupérer une part importante des deux versions ; les suivants réutilisent le cache");
            await git.FetchLfsCommits(new[] { a, b }.Where(s => s.Length > 0), OperationToken, expectedOrigin: git.Origin, progress: p => Progress(p));
        }
        IContentSource original, modified;
        if (draft.BaselineMode == "local")
        {
            if (!Flag(data, "approveLocal")) throw new PublisherException("Confirmez la capture privée des dossiers locaux.");
            Progress("Capture de l'original local");
            var frozen = FrozenDirectorySource.Capture(originalPath, Path.Combine(profile, "source-snapshots"), true, ct: OperationToken);
            original = frozen; a = frozen.Identity;
        }
        else original = git!;
        if (draft.CandidateMode == "local")
        {
            if (!Flag(data, "approveLocal")) throw new PublisherException("Confirmez la capture privée des dossiers locaux.");
            Progress("Capture de la version locale");
            var frozen = FrozenDirectorySource.Capture(modifiedPath, Path.Combine(profile, "source-snapshots"), true, ct: OperationToken);
            modified = frozen; b = frozen.Identity;
        }
        else modified = git!;
        Progress("Comptage des fichiers à vérifier");
        var totalA = Count(original, a); var totalB = Count(modified, b); var total = totalA + totalB;
        var sa = Read(original, a, "Baseline", 0, total);
        var sb = Read(modified, b, "Patch " + (release?.Tag ?? "local"), totalA, total);
        var rules = ContentDecisions.Reconcile(sa, sb, draft.Rules);
        if (resumeAt > 0) rules = rules.Select(ContentDecisions.Restored).ToList();
        var previousRelease = releases.SingleOrDefault(r => r.Id == draft.ReleaseId);
        var replaceVersion = draft.Version.Length == 0 || previousRelease != null && draft.Version == PackagePlanning.VersionFromTag(previousRelease.Tag);
        var version = replaceVersion ? release == null ? "0.1.0-local.1" : PackagePlanning.SuggestVersion(release.Tag, false, draft.Output) : draft.Version;
        var notes = draft.Notes.Length == 0 || previousRelease != null && draft.Notes == previousRelease.Notes ? release?.Notes ?? draft.Notes : draft.Notes;
        lock (gate)
        {
            Invalidate(1); sourcesEditing = false; referencesChanged = false;
            baselineSource = original; candidateSource = modified; baseline = sa; candidate = sb;
            draft = draft with { BaselineRef = baselineRef, ReleaseId = releaseId, BaselineLocal = originalPath, CandidateLocal = modifiedPath,
                Rules = rules, Version = version, Notes = notes, Step = rules.Any(r => r.Usage == "review") ? 2 : Math.Clamp(resumeAt, 2, 4) };
            available = draft.Step; resumeAt = 0;
        }
        if (rules.All(r => r.Usage != "review") && TryRestorePreparedPackage(sa, sb, rules))
            Log("Export local du brouillon rétabli après vérification ; aucune nouvelle fabrication nécessaire");
        Log($"Sources figées : {rules.Count} différences à examiner");
    }
    private static int Count(IContentSource source, string reference) => source is GitSource git ? git.FileCount(reference) : ((FrozenDirectorySource)source).FileCount;
    private Snapshot Read(IContentSource source, string reference, string label, int offset, int total, int range = 100)
    {
        Action<string> path = p => Progress(label + " : " + p, percentage);
        // A counter update must not erase the file path emitted immediately before it.
        Action<int, int> done = (n, _) => { OperationToken.ThrowIfCancellationRequested(); lock (gate) percentage = total == 0 ? range : (int)((offset + (long)n) * range / total); };
        return source is GitSource git ? git.InspectMeasured(reference, path, done) : ((FrozenDirectorySource)source).InspectMeasured(reference, path, done);
    }
    private async Task VerifyRelease()
    {
        if (!NeedsForgejo) return;
        if (!targetValidated || refreshed == null) throw new PublisherException("Revérifiez le dépôt cible.");
        if (draft.CandidateMode == "forgejo")
        {
            var release = releases.Single(r => r.Id == draft.ReleaseId);
            using var client = Client(); await client.EnsureUnchanged(release); await client.EnsureTagCommit(release, candidate!.Commit);
        }
    }
    private string? Previous()
    {
        if (baseline == null) throw new PublisherException("Sources non vérifiées.");
        if (draft.Previous.Length > 0)
        {
            var manifest = PackageVerifier.ReadManifest(draft.Previous);
            if (manifest.Experiment != null || PackageVerifier.BaselineIdentity(manifest) != baseline.Commit || PackageVerifier.BaselineInventory(manifest) != baseline.InventorySha256 || manifest.ForgejoRepository != (candidateSource is GitSource ? candidateSource.Origin : baselineSource is GitSource ? baselineSource.Origin : "")) throw new PublisherException("La publication précédente ne correspond pas à ces sources.");
            PackageVerifier.Verify(Path.GetDirectoryName(Path.GetFullPath(draft.Previous))!);
            return draft.Previous;
        }
        // Never silently declare a first package: missing or disconnected history is not proof of absence.
        if (!draft.First) throw new PublisherException("Choisissez le manifeste précédent ou confirmez explicitement qu'il s'agit du premier paquet. L'historique Forgejo Patch n'est pas encore raccordé.");
        return null;
    }
    public bool TryClose() { lock (gate) { if (busy) return false; closing = true; return true; } }
    private void SourceFailure(Exception error)
    {
        if (error is AccessFailure failure && failure.Kind is "network" or "timeout" or "tls" or "authentication" or "server")
        { sourceReachable = false; sourceAccessStatus = error.Message; targetValidated = false; }
    }
    public void Reopen() { lock (gate) closing = false; }
    public void Dispose() { if (disposed) return; disposed = true; access = null; publicationAuthorization = null; owner.Dispose(); }
}
internal sealed record RememberedLogin(string Server, string Login);
public sealed record PublicationAccessSettings(ForgejoConnection Connection, string Login, string Mode)
{
    public static string CredentialTarget(ForgejoConnection connection) => "StarSeagullsPublisher/ForgejoPublication/" + Json.Hash(Json.Bytes(connection.Validate()));
}
