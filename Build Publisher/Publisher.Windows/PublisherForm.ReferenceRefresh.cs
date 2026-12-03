namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    // The target identity was checked by ValidateSelection. Refresh only its two reference lists.
    private static async Task<(List<ForgejoRelease> Releases, RefreshedSources References)> LoadReferenceLists(
        ForgejoClient client, Func<Task<RefreshedSources>> references, CancellationToken ct)
    {
        var releases = client.Releases(ct); var git = references();
        await Task.WhenAll(releases, git);
        return (await releases, await git);
    }
    private sealed class ReferenceReplies(List<string> requests, bool missing = false) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            requests.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(missing ? System.Net.HttpStatusCode.NotFound : System.Net.HttpStatusCode.OK) { Content = new StringContent("[]") });
        }
    }
    private static async Task VerifyReferenceRefresh()
    {
        var routes = new List<string>(); var calls = 0;
        var connection = new ForgejoConnection("https://fixture.invalid", "fixture", "game");
        using var client = new ForgejoClient(connection, "fixture", new ReferenceReplies(routes));
        var lists = await LoadReferenceLists(client, () => { calls++; return Task.FromResult(new RefreshedSources("fixture", DateTimeOffset.UtcNow, [])); }, CancellationToken.None);
        if (calls != 1 || lists.Releases.Count != 0 || routes.Count != 1 || !routes[0].StartsWith("/api/v1/repos/fixture/game/releases?", StringComparison.Ordinal))
            throw new Exception("Actualiser ne doit lire que les publications et les références Git, sans relire les dépôts ni leur identité.");
        using var unavailable = new ForgejoClient(connection, "fixture", new ReferenceReplies([], true));
        try { await LoadReferenceLists(unavailable, () => Task.FromResult(lists.References), CancellationToken.None); throw new Exception("Dépôt supprimé ignoré."); }
        catch (PublisherException) { }
        try { await LoadReferenceLists(client, () => Task.FromException<RefreshedSources>(new PublisherException("Git indisponible")), CancellationToken.None); throw new Exception("Git indisponible ignoré."); }
        catch (PublisherException) { }
    }
}
