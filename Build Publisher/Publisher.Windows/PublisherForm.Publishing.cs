using System.Security.Cryptography;
namespace StarSeagulls.Publisher.Windows;
public sealed partial class PublisherForm
{
    private async Task Publish(string channel)
    {
        if (packageIsExperiment) throw new PublisherException("Essai privé : publication et transfert interdits, même après réouverture.");
        if (packageRequiresSourceAdoption) throw new PublisherException("Le paquet local/mixte est disponible pour revue. Son format doit être adopté avec Launcher/Web avant envoi.");
        var directory = packageDirectory ?? throw new PublisherException("Ouvrir un paquet vérifié.");
        var configPath = SelectFile("Prérequis adoptés et accès privés (PublicationSettings JSON)"); if (configPath == null) return;
        var config = Json.Read<PublicationSettings>(configPath);
        var adoption = Json.Read<Adoption>(config.AdoptionFile); var approval = Json.Read<PublicationApproval>(config.ApprovalFile);
        var acceptance = config.AcceptanceFile == null ? null : Json.Read<Acceptance>(config.AcceptanceFile);
        var receipt = config.BetaReceiptFile == null ? null : Json.Read<PublicationReceipt>(config.BetaReceiptFile);
        ProtectKey(config.SigningKeyFile, directory); ProtectKey(config.SshKeyFile, directory);
        ProtectKey(config.SigningKeyFile, fields["output"].Text); ProtectKey(config.SshKeyFile, fields["output"].Text);
        var manifest = await Task.Run(() => PackageVerifier.Verify(directory)); var hash = Json.FileHash(Path.Combine(directory, "manifest.json"));
        if (approval.ManifestSha256 != hash || approval.Channel != channel) throw new PublisherException("Le fichier d'approbation ne vise pas ce paquet/canal.");
        if (MessageBox.Show(this, $"Publier réellement sur le site Star Seagulls ?\r\nCanal : {channel}\r\nVersion : {manifest.Version} / build {manifest.Build}\r\nManifeste : {hash}\r\nValidation : {approval.ApprovedBy}\r\nLes prérequis documentés doivent être adoptés et prouvés.", "Validation du paquet précis", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        using var key = ECDsa.Create(); key.ImportFromPem(File.ReadAllText(config.SigningKeyFile));
        using var transport = new SshHttpsTransport(config.SshKeyFile);
        var result = await new PublicationService().Publish(directory, channel, approval.Revision, DateTimeOffset.UtcNow.AddHours(12), config.ContractFile, adoption, approval, key, transport, acceptance, receipt, cancellation.Token);
        var before = loading; loading = true;
        try { fields["historyContract"].Text = config.ContractFile; fields["historyTrust"].Text = config.AdoptionFile; RememberHistorySettings(); } finally { loading = before; }
        packageSummary.AppendText($"\r\nAnnonce {result.Channel} confirmée : {result.IndexSha256}");
    }
    private static void ProtectKey(string key, string directory)
    {
        var full = Path.GetFullPath(key); SafePaths.RejectLinks(full);
        var current = Path.GetDirectoryName(full);
        while (current != null) { if (Directory.Exists(Path.Combine(current, ".git")) || File.Exists(Path.Combine(current, ".git"))) throw new PublisherException("Les clés doivent rester hors de tout dépôt Git."); current = Path.GetDirectoryName(current); }
        if (Path.GetRelativePath(directory, full) is var relative && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar) && !Path.IsPathRooted(relative)) throw new PublisherException("Clé interdite dans le paquet.");
    }
}

public sealed record PublicationSettings(string ContractFile, string AdoptionFile, string ApprovalFile, string SigningKeyFile, string SshKeyFile, string? AcceptanceFile, string? BetaReceiptFile);
