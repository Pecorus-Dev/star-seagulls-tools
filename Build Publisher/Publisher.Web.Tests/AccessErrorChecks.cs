using System.Net;
using StarSeagulls.Publisher;

internal static class AccessErrorChecks
{
    internal static async Task<int> Run()
    {
        int checks = 0;
        var connection = new ForgejoConnection("https://fixture.invalid", "fixture", "game");
        foreach (var (status, kind) in new[] { (401, "authentication"), (403, "permission"), (404, "not-found-or-hidden"), (500, "server") })
        {
            using var client = new ForgejoClient(connection, "synthetic", new Response(() => new HttpResponseMessage((HttpStatusCode)status)));
            try { await client.VerifyWebRepository(); throw new Exception("FAIL error category missing"); }
            catch (AccessFailure ex) when (ex.Kind == kind) { checks++; Console.WriteLine("PASS access category: " + status + " => " + kind); }
        }
        foreach (var (failure, kind) in new (Func<HttpResponseMessage>, string)[]
        {
            (() => throw new HttpRequestException(HttpRequestError.ConnectionError), "network"),
            (() => throw new HttpRequestException(HttpRequestError.SecureConnectionError), "tls"),
            (() => throw new TaskCanceledException(), "timeout")
        })
        {
            using var client = new ForgejoClient(connection, "synthetic", new Response(failure));
            try { await client.VerifyWebRepository(); throw new Exception("FAIL transport error missing"); }
            catch (AccessFailure ex) when (ex.Kind == kind) { checks++; Console.WriteLine("PASS access category: " + kind); }
        }
        foreach (var (diagnostic, kind) in new[] { ("returned error: 403", "permission"), ("Authentication failed", "authentication"), ("Failed to connect to host", "network"), ("Failed to connect to host port 403", "network"), ("Operation timed out", "timeout"), ("SSL certificate problem", "tls"), ("returned error: 404", "not-found-or-hidden") })
        {
            if (GitHttpAccess.Failure(diagnostic).Kind != kind) throw new Exception("FAIL Git failure category");
            checks++; Console.WriteLine("PASS Git failure category: " + kind);
        }
        return checks;
    }
    private sealed class Response(Func<HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(response());
    }
}
