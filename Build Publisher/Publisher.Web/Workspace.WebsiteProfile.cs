using System.Text.Json;
namespace StarSeagulls.Publisher.Web;
public sealed record WebDistributionProfile(string Name, string SshHost, int SshPort, string SshUser, string RemoteRoot, string PublicOrigin, WebsitePublicationSettings Settings);
public sealed partial class Workspace
{
    private static WebDistributionProfile WebsiteDefaults => new("Star Seagulls — patch client", "10.0.0.20",22,"coredockerusr","/srv/starseagulls/public/updates/client/","https://starseagulls.nawakseagulls.fr/updates/client/",new("","","","",""));
    private WebDistributionProfile websiteProfile = WebsiteDefaults;
    private string websiteProbe = "Connexion non contrôlée — aucun envoi effectué";
    private string WebsiteProfileFile => Path.Combine(profile,"website-profile.json");
    internal Func<WebDistributionProfile,CancellationToken,Task> CheckWebsiteConnection { get; set; } = async (p,ct) => {using var transport = new SshHttpsTransport(p.Settings.SshKeyFile); await transport.CheckConnection(ct);};
    private void InitializeWebsiteProfile()
    {
        try
        {
            if(File.Exists(WebsiteProfileFile)) {websiteProfile=Json.Read<WebDistributionProfile>(WebsiteProfileFile); ValidateWebsiteTarget(websiteProfile);}
            else {
                var legacy=Path.Combine(profile,"website-settings-path.json");
                if(File.Exists(legacy)) {var path=Json.Read<string>(legacy); if(File.Exists(path)) websiteProfile=WebsiteDefaults with {Settings=Json.Read<WebsitePublicationSettings>(path)};}
            }
        }
        catch(Exception ex) when(ex is IOException or JsonException or PublisherException or UnauthorizedAccessException) {websiteProfile=WebsiteDefaults; Log("Profil Web à renseigner dans Paramètres → Distribution Web");}
    }
    private static void ValidateWebsiteTarget(WebDistributionProfile p)
    {
        var expected=WebsiteDefaults;
        if(p.SshHost!=expected.SshHost || p.SshPort!=expected.SshPort || p.SshUser!=expected.SshUser || p.RemoteRoot!=expected.RemoteRoot || p.PublicOrigin!=expected.PublicOrigin) throw new PublisherException("Ce profil doit correspondre à la cible Web du contrat actuel. Aucun changement de route ou de serveur n’est appliqué implicitement.");
        if(string.IsNullOrWhiteSpace(p.Name) || p.Name.Length>80 || p.Name.Any(char.IsControl) || p.Settings==null) throw new PublisherException("Profil de distribution Web invalide.");
    }
    private void PersistWebsiteProfile(WebDistributionProfile p)
    {
        ValidateWebsiteTarget(p);
        SafePaths.RejectLinks(WebsiteProfileFile);
        File.WriteAllBytes(WebsiteProfileFile+".pending",Json.Bytes(p)); File.Move(WebsiteProfileFile+".pending",WebsiteProfileFile,true);
        lock(gate) {websiteProfile=p; websiteProbe="Profil mémorisé — connexion à contrôler ; écriture non testée"; publicationReview=null;}
    }
    private void SaveWebsiteProfile(JsonElement data)
    {
        var paths=new WebsitePublicationSettings(Text(data,"contractFile"),Text(data,"adoptionFile"),Text(data,"approvalFile"),Text(data,"signingKeyFile"),Text(data,"sshKeyFile"),NullPath(data,"acceptanceFile"),NullPath(data,"betaReceiptFile"));
        PersistWebsiteProfile(websiteProfile with {Name=Text(data,"name",websiteProfile.Name),Settings=paths});
        Log("Profil Web mémorisé localement ; seules les références de fichiers sont enregistrées, aucune clé n’est copiée.");
    }
    private static string? NullPath(JsonElement data,string name) {var value=Text(data,name); return value.Length==0?null:value;}
    private void ImportWebsiteProfile(string path)
    {
        SafePaths.RejectLinks(Path.GetFullPath(path)); PersistWebsiteProfile(websiteProfile with {Settings=Json.Read<WebsitePublicationSettings>(path)});
    }
    private async Task ProbeWebsiteProfile()
    {
        var selected=websiteProfile; ValidateWebsiteTarget(selected);
        if(string.IsNullOrWhiteSpace(selected.Settings.SshKeyFile)) throw new PublisherException("Renseignez le chemin de la clé SSH du serveur Web dans le profil.");
        ProtectPublicationKey(selected.Settings.SshKeyFile,draft.Output);
        lock(gate) websiteProbe="Contrôle SSH et HTTPS en cours — aucune écriture";
        try {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(OperationToken); timeout.CancelAfter(TimeSpan.FromSeconds(45));
            await CheckWebsiteConnection(selected,timeout.Token);
            lock(gate) websiteProbe="Connexion SSH en lecture et HTTPS contrôlées — écriture et publication non testées";
            Log(websiteProbe);
        }
        catch(OperationCanceledException) when(!OperationToken.IsCancellationRequested)
        {lock(gate) websiteProbe="Délai de contrôle dépassé — aucune publication validée"; throw new AccessFailure("timeout","Le contrôle de connexion Web a dépassé 45 secondes. Aucun fichier n’a été envoyé.");}
        catch {lock(gate) websiteProbe="Contrôle de connexion en échec — aucune publication validée"; throw;}
    }
    private string ProfileWebsiteSettings()
    {
        ValidateWebsiteTarget(websiteProfile); var s=websiteProfile.Settings;
        if(new[]{s.ContractFile,s.AdoptionFile,s.ApprovalFile,s.SigningKeyFile,s.SshKeyFile}.Any(string.IsNullOrWhiteSpace)) throw new PublisherException("Complétez le profil dans Paramètres → Distribution Web : contrat, adoption, approbation de ce paquet et chemins des clés.");
        var path=Path.Combine(profile,"website-generated-settings.json"); SafePaths.RejectLinks(path);
        File.WriteAllBytes(path+".pending",Json.Bytes(s)); File.Move(path+".pending",path,true); return path;
    }
}
