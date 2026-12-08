using System.Security.Cryptography;
using System.Text.Json;

namespace StarSeagulls.Publisher;

public interface IPublicationTransport
{
    Task<byte[]?> ReadIndex(string channel, CancellationToken ct);
    Task UploadImmutable(string relative, byte[] bytes, CancellationToken ct);
    Task UploadImmutableFile(string relative, string localFile, CancellationToken ct);
    Task VerifyRemote(string relative, string sha256, CancellationToken ct);
    Task ReplaceIndex(string channel, byte[] bytes, string? expectedOldHash, CancellationToken ct);
}

public sealed class PublicationService
{
    private readonly SemaphoreSlim mutex = new(1);
    public async Task<PublicationReceipt> Publish(string directory, string channel, long revision, DateTimeOffset expiresAt,
        string contractPath, Adoption adoption, PublicationApproval approval, ECDsa privateKey,
        IPublicationTransport transport, Acceptance? acceptance = null, PublicationReceipt? betaReceipt = null, CancellationToken ct = default)
    {
        await mutex.WaitAsync(ct);
        string? journal = null;
        string? packageHash = null;
        try
        {
            if (channel is not ("beta" or "stable")) throw new PublisherException("Canal inconnu.");
            var m = PackageVerifier.Verify(directory); var manifestPath = SafePaths.Under(directory, "manifest.json"); var manifestBytes = File.ReadAllBytes(manifestPath); var hash = Json.Hash(manifestBytes);
            if (m.Experiment != null) throw new PublisherException("Essai privé : publication beta, promotion stable et transfert interdits.");
            if (!PackageVerifier.PublicationFormat(m)) throw new PublisherException("Paquet local/mixte ou dépôt hors profil de distribution Star Seagulls. Un contrat de distribution adapté doit être adopté et testé avant publication ; aucune annonce effectuée.");
            if (adoption.Schema != "star-seagulls.publisher-adoption/1" || Json.FileHash(contractPath) != adoption.ContractSha256) throw new PublisherException("Contrat commun non adopté ou modifié.");
            Builder.RequireText(adoption.LauncherEvidence, adoption.WebEvidence, adoption.TrustEvidence, adoption.ApprovedBy, approval.ApprovedBy);
            Builder.Hash(adoption.CompatibilitySha256);
            using var publicKey = ECDsa.Create(); publicKey.ImportFromPem(adoption.PublicKeyPem);
            var signedManifest = Signing.Sign(manifestBytes, adoption.KeyId, privateKey);
            Signing.Verify(signedManifest, adoption.KeyId, publicKey);
            if (approval.ManifestSha256 != hash || approval.Channel != channel || approval.Revision != revision) throw new PublisherException("Validation requise pour ce paquet, canal et révision précis.");
            packageHash = hash;
            if (revision < 1 || revision > Builder.MaxCounter || expiresAt <= DateTimeOffset.UtcNow || expiresAt > DateTimeOffset.UtcNow.AddHours(24)) throw new PublisherException("Révision positive exacte et expiration future de 24 heures maximum requises.");
            if (channel == "stable")
            {
                if (acceptance == null || betaReceipt == null || betaReceipt.Channel != "beta" || betaReceipt.ManifestSha256 != hash || acceptance.ManifestSha256 != hash || acceptance.DistributedBetaIndexSha256 != betaReceipt.IndexSha256)
                    throw new PublisherException("Recette du paquet beta effectivement distribué requise.");
                Builder.RequireText(acceptance.LauncherEvidence, acceptance.Multiplayer, acceptance.Solo, acceptance.InitialInstall, acceptance.SkipUpdate, acceptance.Restoration, acceptance.ApprovedBy);
                // The same beta index must still be available and authentic. No reconstruction during promotion.
                var betaBytes = await transport.ReadIndex("beta", ct) ?? throw new PublisherException("Annonce beta absente.");
                var beta = ReadIndex(betaBytes, "beta", adoption, publicKey, allowExpired: true);
                if (Json.Hash(betaBytes) != betaReceipt.IndexSha256 || beta.ManifestSha256 != hash || beta.Build != m.Build || beta.Version != m.Version) throw new PublisherException("La beta annoncée ne correspond plus à la recette.");
            }
            var oldBytes = await transport.ReadIndex(channel, ct);
            if (oldBytes != null)
            {
                var old = ReadIndex(oldBytes, channel, adoption, publicKey, allowExpired: true);
                if (revision <= old.Revision || m.Build < old.Build || (m.Build == old.Build && hash != old.ManifestSha256)) throw new PublisherException("Rejeu/retour de version ou mutation d'un build refusé.");
                if (channel == "beta" && m.Build > old.Build && m.PreviousManifestSha256 != old.ManifestSha256) throw new PublisherException("Historique incomplet : la nouvelle beta doit prolonger le manifeste beta annoncé.");
            }
            else if (channel == "beta" && m.PreviousManifestSha256 != null) throw new PublisherException("Annonce beta précédente absente : réconcilier l'historique avant publication.");
            var prefix = "versions/" + m.Version + "/";
            journal = SafePaths.Under(directory, "private-attempt-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllBytes(journal, Json.Bytes(new { state = "validated-before-transfer", manifestSha256 = hash, channel, revision, adoption, approval, acceptance, betaReceipt, at = DateTimeOffset.UtcNow }));
            if (channel == "beta")
            {
                foreach (var file in PackageVerifier.PublicFiles(m))
                {
                    ct.ThrowIfCancellationRequested();
                    var local = SafePaths.Under(directory, file);
                    await transport.UploadImmutableFile(prefix + file, local, ct);
                    await transport.VerifyRemote(prefix + file, Json.FileHash(local), ct);
                }
                // Existing signatures are immutable, too. Randomized ECDSA signatures need a persisted local envelope.
                var signaturePath = SafePaths.Under(directory, "manifest.signature.json");
                byte[] signatureBytes;
                if (File.Exists(signaturePath))
                {
                    signatureBytes = File.ReadAllBytes(signaturePath);
                    var existing = JsonSerializer.Deserialize<SignedEnvelope>(signatureBytes, Json.Options)!;
                    if (!Signing.Verify(existing, adoption.KeyId, publicKey).SequenceEqual(manifestBytes)) throw new PublisherException("Signature locale d'un autre manifeste.");
                }
                else { signatureBytes = Json.Bytes(signedManifest); using var output = new FileStream(signaturePath, FileMode.CreateNew); output.Write(signatureBytes); }
                await transport.UploadImmutable(prefix + "manifest.signature.json", signatureBytes, ct);
                await transport.VerifyRemote(prefix + "manifest.signature.json", Json.Hash(signatureBytes), ct);
            }
            else
            {
                foreach (var file in PackageVerifier.PublicFiles(m)) await transport.VerifyRemote(prefix + file, Json.FileHash(SafePaths.Under(directory, file)), ct);
                var signatureBytes = File.ReadAllBytes(SafePaths.Under(directory, "manifest.signature.json"));
                if (!Signing.Verify(JsonSerializer.Deserialize<SignedEnvelope>(signatureBytes, Json.Options)!, adoption.KeyId, publicKey).SequenceEqual(manifestBytes)) throw new PublisherException("Signature beta altérée.");
                await transport.VerifyRemote(prefix + "manifest.signature.json", Json.Hash(signatureBytes), ct);
            }
            // Re-read all local bytes after upload: a file changed mid-publication must not become announced.
            PackageVerifier.Verify(directory);
            if (Json.FileHash(manifestPath) != hash) throw new PublisherException("Manifeste modifié pendant la publication.");
            var index = new ChannelIndex("star-seagulls.publisher-channel-draft/1", "client", channel, revision, expiresAt, m.Version, m.Build,
                "/updates/client/" + prefix + "manifest.json", hash, adoption.CompatibilitySha256);
            var indexBytes = Json.Bytes(Signing.Sign(Json.Bytes(index), adoption.KeyId, privateKey));
            ct.ThrowIfCancellationRequested();
            File.WriteAllBytes(journal, Json.Bytes(new { state = "contents-verified-before-announcement", manifestSha256 = hash, indexSha256 = Json.Hash(indexBytes), channel, revision, adoption, approval, acceptance, betaReceipt, at = DateTimeOffset.UtcNow }));
            await transport.ReplaceIndex(channel, indexBytes, oldBytes == null ? null : Json.Hash(oldBytes), ct);
            // A failure here is an uncertain announcement, never a reason to overwrite/roll back blindly. Reconcile receipt by hash.
            var announced = await transport.ReadIndex(channel, ct);
            if (announced == null || !announced.SequenceEqual(indexBytes)) throw new PublisherException("Annonce non confirmée : réconcilier l'index avant tout nouvel essai.");
            var receipt = new PublicationReceipt(channel, hash, Json.Hash(indexBytes), DateTimeOffset.UtcNow, approval.ApprovedBy);
            var receiptPath = SafePaths.Under(directory, $"private-receipt-{channel}-{revision}.json");
            using (var output = new FileStream(receiptPath, FileMode.CreateNew)) output.Write(Json.Bytes(receipt));
            File.WriteAllBytes(journal, Json.Bytes(new { state = "announcement-confirmed", receipt, adoption, approval, acceptance, betaReceipt }));
            return receipt;
        }
        catch
        {
            // Do not persist exception text: external tools may include private local information.
            // Keep the last checkpoint, particularly the expected index hash, for reconciliation after uncertainty.
            if (journal != null) File.WriteAllBytes(journal + ".interrupted", Json.Bytes(new { state = "failed-or-uncertain", manifestSha256 = packageHash, channel, revision, at = DateTimeOffset.UtcNow }));
            throw;
        }
        finally { mutex.Release(); }
    }
    private static ChannelIndex ReadIndex(byte[] bytes, string channel, Adoption adoption, ECDsa publicKey, bool allowExpired)
    {
        var envelope = JsonSerializer.Deserialize<SignedEnvelope>(bytes, Json.Options) ?? throw new PublisherException("Index vide.");
        var index = JsonSerializer.Deserialize<ChannelIndex>(Signing.Verify(envelope, adoption.KeyId, publicKey), Json.Options) ?? throw new PublisherException("Index vide.");
        SafePaths.Version(index.Version); Builder.Hash(index.ManifestSha256); Builder.Hash(index.CompatibilitySha256);
        if (index.Schema != "star-seagulls.publisher-channel-draft/1" || index.Product != "client" || index.Channel != channel || index.Build < 1 || index.Revision < 1 ||
            index.Manifest != $"/updates/client/versions/{index.Version}/manifest.json" || (!allowExpired && index.ExpiresAt <= DateTimeOffset.UtcNow)) throw new PublisherException("Index invalide.");
        return index;
    }
}

// Isolated local publication simulator. Never use a directory served by production Nginx.
public sealed class SandboxTransport(string root) : IPublicationTransport
{
    public int? FailAfterUploads { get; set; }
    public int UploadCount { get; private set; }
    public Task<byte[]?> ReadIndex(string channel, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); var path = SafePaths.Under(root, channel + "/latest.json");
        return Task.FromResult(File.Exists(path) ? File.ReadAllBytes(path) : null);
    }
    public Task UploadImmutable(string relative, byte[] bytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var uploadNumber = UploadCount++;
        if (FailAfterUploads is int fail && uploadNumber >= fail) throw new IOException("Transfert interrompu (simulation).");
        var path = SafePaths.Under(root, relative); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) { if (Json.FileHash(path) != Json.Hash(bytes)) throw new PublisherException("Version distante immuable."); }
        else { using var output = new FileStream(path, FileMode.CreateNew); output.Write(bytes); }
        return Task.CompletedTask;
    }
    public Task UploadImmutableFile(string relative, string localFile, CancellationToken ct) => UploadImmutable(relative, File.ReadAllBytes(localFile), ct);
    public Task VerifyRemote(string relative, string sha256, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); if (Json.FileHash(SafePaths.Under(root, relative)) != sha256) throw new PublisherException("Contenu distant altéré."); return Task.CompletedTask;
    }
    public Task ReplaceIndex(string channel, byte[] bytes, string? expectedOldHash, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); var path = SafePaths.Under(root, channel + "/latest.json"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var lease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if ((File.Exists(path) ? Json.FileHash(path) : null) != expectedOldHash) throw new PublisherException("Canal changé par un autre éditeur.");
        var pending = path + ".pending-" + Guid.NewGuid().ToString("N"); File.WriteAllBytes(pending, bytes); File.Move(pending, path, true); return Task.CompletedTask;
    }
}
