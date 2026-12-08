using System.Security.Cryptography;
using System.Text.Json;
using StarSeagulls.Publisher.Windows;

namespace StarSeagulls.Publisher.Web;

public sealed record PublicationReview(string Id, string Kind, string Directory, string ManifestSha256,
    string Version, string Channel, string Destination, string SettingsPath, string SettingsHash, DateTimeOffset At);
public sealed record WebsitePublicationSettings(string ContractFile, string AdoptionFile, string ApprovalFile,
    string SigningKeyFile, string SshKeyFile, string? AcceptanceFile = null, string? BetaReceiptFile = null);

public sealed partial class Workspace
{
    private PublicationReview? publicationReview;
    private bool destinationFailure;
    private string websiteSettingsPath = "";
    internal Func<ForgejoConnection, ForgejoAuthorization, ForgejoPublisher> CreatePublisher { get; set; } = (c, a) => new(c, a);
    internal Func<string, IPublicationTransport> CreateTransport { get; set; } = key => new SshHttpsTransport(key);
    private PreparedPackage DisplayedPackage() => retainedPackage ?? package ?? throw new PublisherException("Ouvrez un paquet préparé avant publication.");
    private async Task<string?> ResolvePrevious()
    {
        if (publicationAccess == null || draft.BaselineMode != "forgejo" || draft.CandidateMode != "forgejo") return Previous();
        try { return await ReadRemotePrevious(candidateSource!.Origin, baseline!.Commit, baseline.InventorySha256, draft.Version); }
        catch (AccessFailure) { lock (gate) destinationFailure = true; throw; }
    }
    internal async Task<string?> ReadRemotePrevious(string origin, string identity, string inventory, string version)
    {
        var auth = PublicationAuthorization(); var config = publicationAccess!.Connection;
        Progress("Lecture de l’historique du dépôt Patch");
        using var client = CreateClient(config, auth); await client.VerifyWebRepository(OperationToken);
        var published = await client.Releases(OperationToken);
        if (published.Any(r => r.Tag == "v" + version || r.Tag == version)) throw new PublisherException("Version déjà publiée dans Forgejo : choisissez une nouvelle version ou consultez la publication existante.");
        using var publisher = CreatePublisher(config, auth);
        var candidates = new List<PublishedPatch>();
        foreach (var release in published)
        {
            var item = await publisher.ReadPublishedManifest(release, OperationToken);
            await client.EnsureUnchanged(release, OperationToken); await client.EnsureTagCommit(release, item.Commit, OperationToken);
            if (item.Manifest.ForgejoRepository == origin) candidates.Add(item);
        }
        var matching = candidates.Where(c => PackageVerifier.BaselineIdentity(c.Manifest) == identity && PackageVerifier.BaselineInventory(c.Manifest) == inventory).ToArray();
        if (matching.Length == 0)
        {
            if (candidates.Count > 0) throw new PublisherException("L’historique publié utilise une autre baseline. La migration/restauration doit être qualifiée avant de prolonger cette distribution.");
            Log("Historique Forgejo complet : premier paquet pour ces sources"); return null;
        }
        var build = matching.Max(c => c.Manifest.Build); var latest = matching.Where(c => c.Manifest.Build == build).ToArray();
        if (latest.Select(c => Json.Hash(c.ManifestBytes)).Distinct().Count() != 1) throw new PublisherException("Plusieurs manifestes publiés portent le même build. Réconciliez l’historique avant de continuer.");
        var selected = latest[0]; var hash = Json.Hash(selected.ManifestBytes);
        var folder = Path.Combine(profile, "patch-history", Json.Hash(Json.Bytes(config)), hash); SafePaths.RejectLinks(folder); Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "manifest.json");
        if (File.Exists(path) && Json.FileHash(path) != hash) throw new PublisherException("Copie privée de l’historique altérée.");
        File.WriteAllBytes(path, selected.ManifestBytes);
        Log("Historique Forgejo : " + selected.Manifest.Version + " / build " + build + " retenu comme prédécesseur");
        return path;
    }
    private static object? PublicationStatus(PreparedPackage? p)
    {
        if (p == null) return null;
        ForgejoPublicationReceipt? forgejo = null; var website = new List<PublicationReceipt>();
        try
        {
            var file = SafePaths.Under(p.Directory, "private-forgejo-receipt.json");
            if (File.Exists(file)) { var receipt = Json.Read<ForgejoPublicationReceipt>(file); if (receipt.ManifestSha256 == p.ManifestSha256) forgejo = receipt; }
            foreach (var path in Directory.EnumerateFiles(p.Directory, "private-receipt-*.json"))
            { var receipt = Json.Read<PublicationReceipt>(path); if (receipt.ManifestSha256 == p.ManifestSha256 && receipt.Channel is "beta" or "stable") website.Add(receipt); }
        }
        catch (Exception ex) when (ex is IOException or JsonException or PublisherException) { }
        return new { forgejo, website };
    }
    private ForgejoAuthorization PublicationAuthorization()
    {
        var settings = publicationAccess ?? throw new AccessFailure("publication-access-required", "Connectez l’accès d’écriture au dépôt Patch.");
        var secret = publicationAuthorization == null ? WindowsCredentials.Read(PublicationAccessSettings.CredentialTarget(settings.Connection)) : null;
        return publicationAuthorization ?? (secret == null ? throw new AccessFailure("publication-access-required", "Renseignez l’accès d’écriture au dépôt Patch.") : ForgejoAuthorization.FromWindows(secret));
    }
    private static void ProtectPublicationKey(string key, string directory)
    {
        var full = Path.GetFullPath(key); SafePaths.RejectLinks(full);
        if (!File.Exists(full)) throw new PublisherException("Clé privée absente.");
        if (Within(directory, full)) throw new PublisherException("Les clés doivent rester hors du dossier des paquets.");
        for (var parent = Path.GetDirectoryName(full); parent != null; parent = Path.GetDirectoryName(parent))
            if (Directory.Exists(Path.Combine(parent, ".git")) || File.Exists(Path.Combine(parent, ".git"))) throw new PublisherException("Les clés privées doivent rester hors de tout dépôt Git.");
    }
    private static string SettingsHash(WebsitePublicationSettings settings)
    {
        var files = new[] { settings.ContractFile, settings.AdoptionFile, settings.ApprovalFile, settings.AcceptanceFile, settings.BetaReceiptFile, settings.SigningKeyFile, settings.SshKeyFile };
        foreach (var file in files.Where(p => p != null)) SafePaths.RejectLinks(Path.GetFullPath(file!));
        return Json.Hash(Json.Bytes(files.Select(p => p == null ? null : new { path = Path.GetFullPath(p), sha256 = Json.FileHash(p) }).ToArray()));
    }
    private WebsitePublicationSettings ValidateWebsite(string path, PreparedPackage p, string channel)
    {
        SafePaths.RejectLinks(Path.GetFullPath(path)); var settings = Json.Read<WebsitePublicationSettings>(path);
        if (!PackageVerifier.PublicationFormat(p.Manifest)) throw new PublisherException("Ce profil de distribution Web ne prend pas en charge les sources de ce paquet. Un contrat adapté doit être adopté.");
        ProtectPublicationKey(settings.SigningKeyFile, p.Directory); ProtectPublicationKey(settings.SshKeyFile, p.Directory);
        ProtectPublicationKey(settings.SigningKeyFile, draft.Output); ProtectPublicationKey(settings.SshKeyFile, draft.Output);
        var adoption = Json.Read<Adoption>(settings.AdoptionFile); var approval = Json.Read<PublicationApproval>(settings.ApprovalFile);
        if (adoption.Schema != "star-seagulls.publisher-adoption/1" || Json.FileHash(settings.ContractFile) != adoption.ContractSha256) throw new PublisherException("Contrat commun absent, modifié ou non adopté.");
        Builder.RequireText(adoption.LauncherEvidence, adoption.WebEvidence, adoption.TrustEvidence, adoption.ApprovedBy, approval.ApprovedBy); Builder.Hash(adoption.CompatibilitySha256);
        if (approval.ManifestSha256 != p.ManifestSha256 || approval.Channel != channel || approval.Revision < 1 || approval.Revision > Builder.MaxCounter) throw new PublisherException("L’approbation doit viser ce manifeste, ce canal et une révision positive exacte.");
        using var key = ECDsa.Create(); key.ImportFromPem(File.ReadAllText(settings.SigningKeyFile));
        using var trusted = ECDsa.Create(); trusted.ImportFromPem(adoption.PublicKeyPem);
        Signing.Verify(Signing.Sign(File.ReadAllBytes(SafePaths.Under(p.Directory, "manifest.json")), adoption.KeyId, key), adoption.KeyId, trusted);
        if (channel == "stable")
        {
            if (settings.AcceptanceFile == null || settings.BetaReceiptFile == null) throw new PublisherException("Promotion stable : recette et reçu de la bêta distribuée requis.");
            var acceptance = Json.Read<Acceptance>(settings.AcceptanceFile); var beta = Json.Read<PublicationReceipt>(settings.BetaReceiptFile);
            if (beta.Channel != "beta" || beta.ManifestSha256 != p.ManifestSha256 || acceptance.ManifestSha256 != p.ManifestSha256 || acceptance.DistributedBetaIndexSha256 != beta.IndexSha256) throw new PublisherException("La recette ne correspond pas à la bêta de ce paquet.");
            Builder.RequireText(acceptance.LauncherEvidence, acceptance.Multiplayer, acceptance.Solo, acceptance.InitialInstall, acceptance.SkipUpdate, acceptance.Restoration, acceptance.ApprovedBy);
        }
        return settings;
    }
    private async Task ReviewPublication(JsonElement data)
    {
        lock (gate) publicationReview = null;
        var p = DisplayedPackage(); var manifest = PackageVerifier.Verify(p.Directory);
        if (Json.FileHash(SafePaths.Under(p.Directory, "manifest.json")) != p.ManifestSha256) throw new PublisherException("Le manifeste du paquet a changé.");
        ForgejoPublisher.RequirePackage(manifest);
        var kind = Text(data, "kind"); var channel = Text(data, "channel");
        if (channel is not ("beta" or "stable")) throw new PublisherException("Choisissez un canal.");
        string destination, settingsPath = "", hash = "";
        if (kind == "forgejo")
        {
            var auth = PublicationAuthorization(); var config = publicationAccess!.Connection;
            using var client = CreateClient(config, auth); await client.VerifyWebRepository(OperationToken);
            destination = config.Server + "/" + config.Owner + "/" + config.Repository;
            if (p.Manifest.ForgejoRepository == destination + ".git") throw new PublisherException("Choisissez un dépôt Patch distinct du dépôt source.");
            lock (gate) { publicationAuthorization = auth; publicationAccessVerified = true; }
        }
        else if (kind == "website")
        {
            settingsPath = Text(data,"settings").Length == 0 ? ProfileWebsiteSettings() : Path.GetFullPath(Text(data, "settings"));
            var settings = ValidateWebsite(settingsPath, p, channel);
            hash = Json.Hash(Json.Bytes(new { file = Json.FileHash(settingsPath), dependencies = SettingsHash(settings) }));
            destination = "https://starseagulls.nawakseagulls.fr/updates/client/" + channel + "/latest.json";
            File.WriteAllBytes(Path.Combine(profile, "website-settings-path.json"), Json.Bytes(settingsPath));
            lock (gate) websiteSettingsPath = settingsPath;
        }
        else throw new PublisherException("Destination inconnue.");
        lock (gate) publicationReview = new(Guid.NewGuid().ToString("N"), kind, p.Directory, p.ManifestSha256, p.Manifest.Version, channel, destination, settingsPath, hash, DateTimeOffset.UtcNow);
        Log("Prérequis de publication contrôlés — aucun envoi effectué");
    }
    private async Task ConfirmPublication(JsonElement data)
    {
        var review = publicationReview ?? throw new PublisherException("Contrôlez d’abord la destination et le paquet.");
        var p = DisplayedPackage();
        if (Text(data, "reviewId") != review.Id || !Flag(data, "confirmed") || DateTimeOffset.UtcNow - review.At > TimeSpan.FromMinutes(10) || review.Directory != p.Directory || review.ManifestSha256 != p.ManifestSha256) throw new PublisherException("Confirmation absente ou expirée. Contrôlez de nouveau la publication.");
        lock (gate) publicationReview = null; // Every attempt requires a fresh explicit confirmation.
        PackageVerifier.Verify(p.Directory);
        if (Json.FileHash(SafePaths.Under(p.Directory, "manifest.json")) != review.ManifestSha256) throw new PublisherException("Le paquet a changé depuis sa confirmation.");
        if (review.Kind == "forgejo")
        {
            var auth = PublicationAuthorization(); var config = publicationAccess!.Connection;
            if (config.Server + "/" + config.Owner + "/" + config.Repository != review.Destination) throw new PublisherException("La destination a changé. Contrôlez de nouveau la publication.");
            using var publisher = CreatePublisher(config, auth);
            await publisher.Publish(p.Directory, review.ManifestSha256, review.Channel, (label, percent) => Progress(label, percent), OperationToken);
            lock (gate) publicationAccessStatus = "Publication Forgejo confirmée — écriture validée";
        }
        else
        {
            var settings = ValidateWebsite(review.SettingsPath, p, review.Channel);
            if (Json.Hash(Json.Bytes(new { file = Json.FileHash(review.SettingsPath), dependencies = SettingsHash(settings) })) != review.SettingsHash) throw new PublisherException("Les paramètres ou validations ont changé. Contrôlez de nouveau la publication.");
            var adoption = Json.Read<Adoption>(settings.AdoptionFile); var approval = Json.Read<PublicationApproval>(settings.ApprovalFile);
            using var key = ECDsa.Create(); key.ImportFromPem(File.ReadAllText(settings.SigningKeyFile));
            var transport = CreateTransport(settings.SshKeyFile);
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(OperationToken); deadline.CancelAfter(TimeSpan.FromMinutes(30));
                var measured = new PublicationProgressTransport(transport, p.Manifest, review.Channel, (label, percent) => Progress(label, percent));
                await new PublicationService().Publish(p.Directory, review.Channel, approval.Revision, DateTimeOffset.UtcNow.AddHours(12), settings.ContractFile, adoption, approval, key, measured,
                    settings.AcceptanceFile == null ? null : Json.Read<Acceptance>(settings.AcceptanceFile), settings.BetaReceiptFile == null ? null : Json.Read<PublicationReceipt>(settings.BetaReceiptFile), deadline.Token);
                Progress("Annonce HTTPS confirmée pour le launcher", 100);
            }
            catch (OperationCanceledException) when (!OperationToken.IsCancellationRequested) { throw new AccessFailure("timeout", "Délai de distribution dépassé. Des fichiers ou l’annonce peuvent déjà avoir été transférés ; réconciliez l’index avant une nouvelle tentative."); }
            finally { (transport as IDisposable)?.Dispose(); }
        }
    }
}

internal sealed class PublicationProgressTransport(IPublicationTransport inner, PatchManifest manifest, string channel, Action<string, int> report) : IPublicationTransport
{
    private int done;
    private readonly int total = (PackageVerifier.PublicFiles(manifest).Count + 1) * (channel == "beta" ? 2 : 1) + (channel == "beta" ? 4 : 5);
    private void Step(string label) => report(label, Math.Min(99, ++done * 100 / total));
    public async Task<byte[]?> ReadIndex(string c, CancellationToken ct) { report("Lecture de l’annonce " + c, done * 100 / total); var b = await inner.ReadIndex(c, ct); Step("Annonce " + c + " lue"); return b; }
    public async Task UploadImmutable(string path, byte[] bytes, CancellationToken ct) { report("Envoi : " + path, done * 100 / total); await inner.UploadImmutable(path, bytes, ct); Step("Envoyé : " + path); }
    public async Task UploadImmutableFile(string path, string file, CancellationToken ct) { report("Envoi : " + path, done * 100 / total); await inner.UploadImmutableFile(path, file, ct); Step("Envoyé : " + path); }
    public async Task VerifyRemote(string path, string hash, CancellationToken ct) { report("Contrôle HTTPS : " + path, done * 100 / total); await inner.VerifyRemote(path, hash, ct); Step("Vérifié : " + path); }
    public async Task ReplaceIndex(string c, byte[] bytes, string? old, CancellationToken ct) { report("Annonce atomique " + c, done * 100 / total); await inner.ReplaceIndex(c, bytes, old, ct); Step("Annonce " + c + " envoyée"); }
}
