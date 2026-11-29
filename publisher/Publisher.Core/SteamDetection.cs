using System.Text.RegularExpressions;

namespace StarSeagulls.Publisher;

public sealed record SteamIdentity(string AppId, string BuildId, Dictionary<string, string> DepotManifests, string MetadataSha256);

public static partial class SteamDetection
{
    public static SteamIdentity Detect(string originalDirectory)
    {
        var path = SafePaths.Under(originalDirectory, "steamapps/appmanifest_212070.acf");
        if (!File.Exists(path)) throw new PublisherException("Métadonnées Steam absentes : sélectionnez le dossier original contenant steamapps/appmanifest_212070.acf.");
        if (new FileInfo(path).Length > 1024 * 1024) throw new PublisherException("Métadonnées Steam trop volumineuses.");
        return Parse(File.ReadAllText(path), Json.FileHash(path));
    }
    [GeneratedRegex("\\G\\s*(?:\"(?<text>[^\"\\r\\n]*)\"|(?<brace>[{}]))", RegexOptions.CultureInvariant)] private static partial Regex Tokens();
    public static SteamIdentity Parse(string text, string metadataSha256)
    {
        Builder.Hash(metadataSha256);
        var tokens = new List<string>(); var offset = 0;
        while (offset < text.Length)
        {
            if (string.IsNullOrWhiteSpace(text[offset..])) break;
            var match = Tokens().Match(text, offset); if (!match.Success) throw new PublisherException("Métadonnées Steam invalides.");
            tokens.Add(match.Groups["text"].Success ? "v" + match.Groups["text"].Value : match.Groups["brace"].Value); offset += match.Length;
        }
        var position = 0;
        Dictionary<string, object> Object(int depth)
        {
            if (depth > 16 || position >= tokens.Count || tokens[position++] != "{") throw new PublisherException("Structure Steam invalide.");
            var result = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            while (position < tokens.Count && tokens[position] != "}")
            {
                var key = tokens[position++]; if (!key.StartsWith('v') || position >= tokens.Count) throw new PublisherException("Clé Steam invalide.");
                object value = tokens[position] == "{" ? Object(depth + 1) : tokens[position++];
                if (value is string s) { if (!s.StartsWith('v')) throw new PublisherException("Valeur Steam invalide."); value = s[1..]; }
                if (!result.TryAdd(key[1..], value)) throw new PublisherException("Clé Steam dupliquée.");
            }
            if (position >= tokens.Count || tokens[position++] != "}") throw new PublisherException("Métadonnées Steam tronquées.");
            return result;
        }
        if (tokens.Count == 0 || tokens[position++] != "vAppState") throw new PublisherException("AppState Steam absent.");
        var root = Object(0); if (position != tokens.Count) throw new PublisherException("Données Steam supplémentaires.");
        string Number(Dictionary<string, object> obj, string name)
        {
            if (!obj.TryGetValue(name, out var value) || value is not string s || s.Length == 0 || s[0] == '0' || s.Any(c => c < '0' || c > '9') || !ulong.TryParse(s, out _)) throw new PublisherException($"Identifiant Steam absent/invalide : {name}");
            return s;
        }
        var appId = Number(root, "appid"); var buildId = Number(root, "buildid");
        if (appId != "212070") throw new PublisherException("Ces métadonnées ne désignent pas Star Conflict.");
        var depots = new Dictionary<string, string>();
        if (!root.TryGetValue("InstalledDepots", out var installed) || installed is not Dictionary<string, object> depotObjects) throw new PublisherException("Dépôts Steam installés absents.");
        foreach (var depot in depotObjects)
        {
            if (depot.Key.Any(c => c < '0' || c > '9') || !ulong.TryParse(depot.Key, out var id) || id == 0 || depot.Value is not Dictionary<string, object> values) throw new PublisherException("Dépôt Steam invalide.");
            depots.Add(depot.Key, Number(values, "manifest"));
        }
        if (depots.Count == 0) throw new PublisherException("Dépôts Steam vides.");
        return new(appId, buildId, depots, metadataSha256);
    }
}
