using System.Text.RegularExpressions;

namespace StarSeagulls.Publisher;

// An advertised SSH clone URL is metadata, not necessarily the reachable NAT/container route.
public sealed record SshRepositoryIdentity(string Host, int Port, string User, string Repository)
{
    public static void VerifySelection(ForgejoConnection connection, string fullName, string advertisedSsh)
    {
        var selected = connection.Validate().Owner + "/" + connection.Repository;
        if (!string.Equals(selected, fullName, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Parse(advertisedSsh).Repository, selected, StringComparison.OrdinalIgnoreCase))
            throw new PublisherException("Les informations retournées par Forgejo ne correspondent pas au dépôt sélectionné. Actualisez les dépôts.");
    }
    public static string Transport(ForgejoConnection connection, ForgejoIdentity identity, string? knownOrigin)
    {
        VerifySelection(connection, identity.FullName, identity.SshUrl);
        var advertised = Parse(identity.SshUrl); var route = advertised;
        if (knownOrigin != null)
        {
            try
            {
                var known = Parse(knownOrigin);
                if (known.User == advertised.User && (known.Host == new Uri(connection.Server).IdnHost || known.Host == advertised.Host && known.Port == advertised.Port)) route = known;
            }
            catch (PublisherException) { }
        }
        return new UriBuilder("ssh", route.Host, route.Port, "/" + advertised.Repository + ".git") { UserName = route.User }.Uri.AbsoluteUri;
    }
    public static SshRepositoryIdentity Parse(string address)
    {
        Uri uri;
        if (address.StartsWith("ssh://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var parsed)) throw new PublisherException("Adresse SSH de dépôt invalide.");
            uri = parsed;
        }
        else
        {
            var scp = Regex.Match(address, @"^(?<user>[^@/:\s]+)@(?<host>\[[^\]]+\]|[^/:\s]+):(?<path>.+)$");
            if (!scp.Success || !Uri.TryCreate("ssh://" + scp.Groups["user"].Value + "@" + scp.Groups["host"].Value + "/" + scp.Groups["path"].Value.TrimStart('/'), UriKind.Absolute, out var parsed)) throw new PublisherException("Adresse SSH de dépôt invalide.");
            uri = parsed;
        }
        var path = Uri.UnescapeDataString(uri.AbsolutePath).Trim('/');
        if (path.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) path = path[..^4];
        if (uri.Scheme != "ssh" || uri.Host.Length == 0 || uri.UserInfo.Length == 0 || uri.UserInfo.Contains(':') || uri.Query.Length != 0 || uri.Fragment.Length != 0 || path.Split('/').Length != 2 || path.Any(c => char.IsControl(c) || c is '\\' or ':'))
            throw new PublisherException("Adresse SSH Forgejo incompatible avec un dépôt propriétaire/nom.");
        return new(uri.IdnHost.ToLowerInvariant(), uri.Port < 0 ? 22 : uri.Port, uri.UserInfo, path);
    }
    public static void Verify(ForgejoConnection connection, string fullName, string advertisedSsh, string expectedSsh)
    {
        var expected = Parse(expectedSsh);
        if (!string.Equals(fullName, connection.Owner + "/" + connection.Repository, StringComparison.OrdinalIgnoreCase) || !string.Equals(fullName, expected.Repository, StringComparison.OrdinalIgnoreCase))
            throw new PublisherException("Le dépôt retourné par Forgejo ne correspond pas à la cible ou au cache Git sélectionné. Actualisez et validez la cible.");
        var advertised = Parse(advertisedSsh);
        if (!string.Equals(advertised.Repository, expected.Repository, StringComparison.OrdinalIgnoreCase) || advertised.User != expected.User)
            throw new PublisherException("L'adresse SSH annoncée par Forgejo désigne un autre dépôt ou utilisateur SSH. Vérifiez la configuration du dépôt.");
        var sameSshRoute = advertised.Host == expected.Host && advertised.Port == expected.Port;
        var sameServer = string.Equals(new Uri(connection.Validate().Server).IdnHost, expected.Host, StringComparison.OrdinalIgnoreCase);
        if (!sameSshRoute && !sameServer)
            throw new PublisherException("Le serveur API et l'adresse SSH annoncée ne permettent pas de confirmer le serveur du jeu. Vérifiez l'adresse Forgejo.");
        // A known API host may advertise a container/internal SSH host or port. Git still uses the
        // expected origin, and every selected tag is also checked by API commit SHA before building.
    }
}
