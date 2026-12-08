using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace StarSeagulls.Publisher.Web;

// No LAN listener, cookies, CORS, remote assets, request logging or file-serving endpoint.
public sealed class LoopbackHost : IAsyncDisposable
{
    private readonly WebApplication app;
    private bool disposed;
    public string Address { get; }
    public string Token { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    public string LaunchUrl => Address + "/#" + Token;
    private LoopbackHost(WebApplication app, string address) { this.app = app; Address = address; }
    public static async Task<LoopbackHost> Start(Workspace workspace, Action quit)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        // This desktop host has no deployment configuration: inherited server endpoint settings
        // must never add a listener on the LAN alongside our explicitly bound loopback socket.
        builder.Configuration.Sources.Clear();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(k => { k.Listen(IPAddress.Loopback, 0); k.Limits.MaxRequestBodySize = 1024 * 1024; });
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);
        var app = builder.Build();
        LoopbackHost? host = null;
        app.Use(async (context, next) =>
        {
            var origin = host?.Address;
            if (origin == null || context.Request.Host.Value != new Uri(origin).Authority ||
                context.Request.Headers.TryGetValue("Origin", out var supplied) && supplied != origin)
            { context.Response.StatusCode = 403; return; }
            context.Response.Headers["Cache-Control"] = "no-store";
            context.Response.Headers["Content-Security-Policy"] = "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (context.Request.Path.StartsWithSegments("/api"))
            {
                var header = context.Request.Headers.Authorization.ToString();
                var expected = "Bearer " + host!.Token;
                if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(header), Encoding.UTF8.GetBytes(expected)))
                { context.Response.StatusCode = 401; return; }
            }
            try { await next(context); }
            catch (Exception ex) when (ex is PublisherException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException)
            {
                context.Response.StatusCode = 400;
                await context.Response.WriteAsJsonAsync(new { error = ex is PublisherException ? ex.Message : "Données ou chemin indisponibles. Vérifiez votre sélection." });
            }
        });
        foreach (var entry in new[] { ("/", "index.html", "text/html; charset=utf-8"), ("/app.js", "app.js", "text/javascript; charset=utf-8"), ("/app.css", "app.css", "text/css; charset=utf-8") })
            app.MapGet(entry.Item1, () => Results.Stream(typeof(LoopbackHost).Assembly.GetManifestResourceStream("Publisher.Web.www." + entry.Item2)!, entry.Item3));
        app.MapGet("/api/state", () => workspace.State());
        app.MapPost("/api/version-check", (VersionCheck request) => Results.Json(workspace.CheckVersionForDraft(request)));
        app.MapPost("/api/cancel", () => workspace.Cancel() ? Results.Accepted() : Results.Conflict(new { error = "Aucun traitement annulable en cours." }));
        app.MapPost("/api/command", (Command command) => { workspace.Start(command); return Results.Accepted(); });
        app.MapPost("/api/quit", () =>
        {
            if (!workspace.TryClose()) return Results.Conflict(new { error = "Une opération est en cours. Attendez sa fin avant de quitter." });
            _ = Task.Run(async () => { await Task.Delay(250); quit(); });
            return Results.Ok(new { message = "Publisher s'arrête. Vous pouvez fermer cet onglet." });
        });
        await app.StartAsync().ConfigureAwait(false);
        host = new(app, app.Urls.Single());
        return host;
    }
    public async ValueTask DisposeAsync()
    {
        if (disposed) return; disposed = true;
        // The tray waits from its STA thread. Never capture that thread's Windows Forms context.
        await app.StopAsync().ConfigureAwait(false); await app.DisposeAsync().ConfigureAwait(false);
    }
}
