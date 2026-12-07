using System.Diagnostics;
using System.Text;

namespace StarSeagulls.Publisher;

// Authentication exists only in child-process environment, never arguments, URLs or Git config files.
public sealed class GitHttpAccess
{
    public string Origin { get; }
    private readonly string header;
    public GitHttpAccess(ForgejoConnection connection, ForgejoAuthorization authorization)
    {
        connection = connection.Validate();
        Origin = connection.Server + "/" + Uri.EscapeDataString(connection.Owner) + "/" + Uri.EscapeDataString(connection.Repository) + ".git";
        // Forgejo identifies a personal access token from the Basic password.
        // The fixed transport username is not the user's account or repository owner.
        var user = authorization.IsPassword ? authorization.User : "token";
        if (string.IsNullOrWhiteSpace(user) || user.Contains(':') || user.Any(char.IsControl)) throw new PublisherException("Identifiant du compte Forgejo incompatible avec Git Web.");
        _ = authorization.Header();
        header = "Authorization: Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + authorization.Secret));
    }
    public void Configure(ProcessStartInfo info)
    {
        void Setting(string text) { info.ArgumentList.Add("-c"); info.ArgumentList.Add(text); }
        Setting("credential.helper="); Setting("credential.interactive=false");
        Setting("http.followRedirects=false"); Setting("http.sslVerify=true");
        Setting("http.extraHeader=");
        info.ArgumentList.Add("--config-env=http." + Origin + ".extraHeader=PUBLISHER_GIT_AUTH");
        info.Environment["PUBLISHER_GIT_AUTH"] = header;
        Setting("lfs.url=" + Origin + "/info/lfs");
        Setting("remote.origin.lfsurl=" + Origin + "/info/lfs");
        Setting("lfs.basictransfersonly=true");
        Setting("lfs.dialtimeout=15"); Setting("lfs.tlstimeout=15"); Setting("lfs.activitytimeout=60"); Setting("lfs.transfer.maxretries=2");
        Setting("http.lowSpeedLimit=1"); Setting("http.lowSpeedTime=60");
        Setting("protocol.allow=never"); Setting("protocol.http.allow=always"); Setting("protocol.https.allow=always");
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var name in new[] { "GIT_TRACE", "GIT_TRACE_PACKET", "GIT_TRACE_CURL", "GIT_CURL_VERBOSE", "GIT_TRACE2", "GIT_TRACE2_EVENT", "GIT_TRACE2_PERF", "GIT_TRANSFER_TRACE" }) info.Environment[name] = "0";
    }
    public override string ToString() => "Forgejo Git Web access (redacted)";
    public static AccessFailure Failure(string error)
    {
        var text = error.ToLowerInvariant();
        bool Status(string value) => System.Text.RegularExpressions.Regex.IsMatch(text, @"(?:http(?:/\d+(?:\.\d+)?)?(?:\s+status)?|returned error|status(?:\s*code)?)\s*[:=]?\s*" + value + @"\b");
        if (text.Contains("certificate") || text.Contains("ssl peer")) return new("tls", "Connexion TLS Git/LFS refusée : vérifiez le certificat du serveur.");
        if (text.Contains("timed out") || text.Contains("timeout")) return new("timeout", "Délai de réponse Git/LFS dépassé. Réessayez lorsque le serveur répond.");
        if (text.Contains("could not resolve") || text.Contains("failed to connect") || text.Contains("connection refused") || text.Contains("no such host") || text.Contains("connection reset")) return new("network", "Serveur Git/LFS injoignable ou connexion interrompue. Vérifiez le réseau et le VPN.");
        if (Status("403")) return new("permission", "Droits insuffisants pour lire Git/LFS (403). Vérifiez la portée et les dépôts autorisés du jeton.");
        if (Status("401") || text.Contains("authentication failed")) return new("authentication", "Identification Git/LFS refusée : jeton invalide ou expiré, ou identifiants incorrects.");
        if (Status("404") || text.Contains("repository not found")) return new("not-found-or-hidden", "Dépôt Git/LFS introuvable ou masqué par les droits de cet accès (404).");
        return new("git-web", "Lecture Git/LFS Web impossible. Consultez la cible et les prérequis locaux ; la cause ne permet pas de conclure à un mauvais jeton. Aucun SSH n'est utilisé.");
    }
}
