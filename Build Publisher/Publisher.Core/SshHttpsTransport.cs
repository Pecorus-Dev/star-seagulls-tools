using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;

namespace StarSeagulls.Publisher;

// Production adapter, deliberately fixed to the documented Web target. Construction performs no network action.
// Host keys must already be pinned in OpenSSH known_hosts. There is no accept-new/verification bypass.
public sealed class SshHttpsTransport : IPublicationTransport, IDisposable
{
    private readonly string sshKey;
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromMinutes(15) };
    private const string Root = "/srv/starseagulls/public/updates/client/";
    private const string Origin = "https://starseagulls.nawakseagulls.fr/updates/client/";
    public SshHttpsTransport(string sshKeyPath)
    {
        sshKey = Path.GetFullPath(sshKeyPath); SafePaths.RejectLinks(sshKey);
        if (!File.Exists(sshKey)) throw new PublisherException("Clé SSH absente.");
    }
    private static string Quote(string value) => "'" + value.Replace("'", "'\"'\"'") + "'";
    private static string Remote(string relative) => Root + SafePaths.Relative(relative);
    private static string Url(string relative) => Origin + string.Join('/', SafePaths.Relative(relative).Split('/').Select(Uri.EscapeDataString));
    private async Task Command(string command, Stream? input, CancellationToken ct)
    {
        var info = new ProcessStartInfo(ExternalTools.ResolveSsh()) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes", "-o", "ConnectTimeout=15", "-o", "IdentitiesOnly=yes", "-o", "UpdateHostKeys=no", "-i", sshKey, "coredockerusr@10.0.0.20", command }) info.ArgumentList.Add(arg);
        using var p = Process.Start(info) ?? throw new PublisherException("OpenSSH indisponible.");
        using var registration = ct.Register(() => { try { p.Kill(true); } catch (InvalidOperationException) { } });
        var stdout = p.StandardOutput.ReadToEndAsync(ct); var stderr = p.StandardError.ReadToEndAsync(ct);
        try { if (input != null) await input.CopyToAsync(p.StandardInput.BaseStream, ct); }
        finally { p.StandardInput.Close(); }
        await p.WaitForExitAsync(ct); await stdout;
        if (p.ExitCode != 0) throw new PublisherException("Échec SSH (aucune annonce garantie) : " + await stderr);
    }
    // Read-only preflight: no lock, temporary file, payload or channel announcement is created.
    public async Task CheckConnection(CancellationToken ct)
    {
        await Command($"test -d {Quote(Root)} && test -r {Quote(Root)}", null, ct);
        try { _ = await ReadIndex("beta",ct); _ = await ReadIndex("stable",ct); }
        catch(HttpRequestException ex) {throw new PublisherException("Contrôle HTTPS impossible : " + ex.Message);}
    }
    public async Task<byte[]?> ReadIndex(string channel, CancellationToken ct)
    {
        if (channel is not ("beta" or "stable")) throw new PublisherException("Canal invalide.");
        using var request = new HttpRequestMessage(HttpMethod.Get, Url(channel + "/latest.json")); request.Headers.CacheControl = new() { NoCache = true, NoStore = true };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > 1024 * 1024) throw new PublisherException("Index trop volumineux.");
        using var stream = await response.Content.ReadAsStreamAsync(ct); using var output = new MemoryStream(); var buffer = new byte[8192]; int count;
        while ((count = await stream.ReadAsync(buffer, ct)) > 0) { output.Write(buffer, 0, count); if (output.Length > 1024 * 1024) throw new PublisherException("Index trop volumineux."); }
        return output.ToArray();
    }
    public async Task UploadImmutable(string relative, byte[] bytes, CancellationToken ct)
    {
        using var input = new MemoryStream(bytes, false); await Upload(relative, input, Json.Hash(bytes), ct);
    }
    public async Task UploadImmutableFile(string relative, string localFile, CancellationToken ct)
    {
        using var input = File.OpenRead(localFile); var hash = Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant(); input.Position = 0;
        await Upload(relative, input, hash, ct);
    }
    private async Task Upload(string relative, Stream input, string sha256, CancellationToken ct)
    {
        var destination = Remote(relative); var parent = destination[..destination.LastIndexOf('/')]; var pending = parent + "/.pending-" + Guid.NewGuid().ToString("N");
        // Hard-link create is atomic and never replaces an immutable URL. Interrupted temporary files can be inspected later.
        var command = $"set -eu; umask 022; mkdir -p -- {Quote(parent)}; cat > {Quote(pending)}; test \"$(sha256sum -- {Quote(pending)} | cut -d ' ' -f1)\" = {Quote(sha256)}; chmod 644 -- {Quote(pending)}; if ln -T -- {Quote(pending)} {Quote(destination)} 2>/dev/null; then :; else test -f {Quote(destination)}; test \"$(sha256sum -- {Quote(destination)} | cut -d ' ' -f1)\" = {Quote(sha256)}; fi; rm -- {Quote(pending)}";
        await Command(command, input, ct);
    }
    public async Task VerifyRemote(string relative, string sha256, CancellationToken ct)
    {
        Builder.Hash(sha256);
        using var response = await http.GetAsync(Url(relative), HttpCompletionOption.ResponseHeadersRead, ct); response.EnsureSuccessStatusCode();
        using var stream = await response.Content.ReadAsStreamAsync(ct);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).ToLowerInvariant();
        if (actual != sha256) throw new PublisherException("Empreinte HTTPS incorrecte : " + relative);
    }
    public async Task ReplaceIndex(string channel, byte[] bytes, string? expectedOldHash, CancellationToken ct)
    {
        if (channel is not ("beta" or "stable")) throw new PublisherException("Canal invalide.");
        var path = Remote(channel + "/latest.json"); var parent = path[..path.LastIndexOf('/')]; var pending = parent + "/.pending-" + Guid.NewGuid().ToString("N");
        var comparison = expectedOldHash == null ? $"test ! -e {Quote(path)}" : $"test -f {Quote(path)}; test \"$(sha256sum -- {Quote(path)} | cut -d ' ' -f1)\" = {Quote(expectedOldHash)}";
        // flock serializes cooperating publishers; compare-and-swap rejects another publisher's intervening announcement.
        var command = $"set -eu; umask 022; mkdir -p -- {Quote(parent)}; cat > {Quote(pending)}; test \"$(sha256sum -- {Quote(pending)} | cut -d ' ' -f1)\" = {Quote(Json.Hash(bytes))}; chmod 644 -- {Quote(pending)}; (flock -x 9; {comparison}; mv -fT -- {Quote(pending)} {Quote(path)}) 9>{Quote(parent + "/.publisher.lock")}";
        using var input = new MemoryStream(bytes, false); await Command(command, input, ct);
    }
    public void Dispose() => http.Dispose();
}
