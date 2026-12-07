using System.Diagnostics;
using System.Text;

namespace StarSeagulls.Publisher;

// Authentication exists only in child-process environment, never arguments, URLs or Git config files.
public sealed class GitHttpAccess
{
    public string Origin { get; }
    private readonly string header;
    public GitHttpAccess(ForgejoConnection connection, ForgejoAuthorization authorization, string login)
    {
        connection = connection.Validate();
        Origin = connection.Server + "/" + Uri.EscapeDataString(connection.Owner) + "/" + Uri.EscapeDataString(connection.Repository) + ".git";
        var user = authorization.IsPassword ? authorization.User : login;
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
        Setting("protocol.allow=never"); Setting("protocol.http.allow=always"); Setting("protocol.https.allow=always");
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var name in new[] { "GIT_TRACE", "GIT_TRACE_PACKET", "GIT_TRACE_CURL", "GIT_CURL_VERBOSE", "GIT_TRACE2", "GIT_TRACE2_EVENT", "GIT_TRACE2_PERF", "GIT_TRANSFER_TRACE" }) info.Environment[name] = "0";
    }
    public override string ToString() => "Forgejo Git Web access (redacted)";
}
