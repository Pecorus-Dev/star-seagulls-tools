using System.Text;

namespace StarSeagulls.Publisher;

public sealed record RemoteCandidate(string Reference, string Commit);
public sealed record RefreshedSources(string Repository, DateTimeOffset At, List<RemoteCandidate> Candidates);

public sealed partial class GitSource
{
    public const string GameOrigin = "ssh://git@10.0.0.7:222/forgejo/Star-Seagulls-Game.git";
    private async Task<byte[]> RunAsync(CancellationToken ct, params string[] args)
        => await RunAsync(ct, null, args);
    private async Task<byte[]> RunAsync(CancellationToken ct, Action<string>? progress, params string[] args)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, cancellationToken, timeout.Token);
        var token = linked.Token;
        var progressFile = progress == null ? null : Path.Combine(Path.GetTempPath(), "PublisherLfs-" + Guid.NewGuid().ToString("N") + ".progress");
        try
        {
            using var process = StartWithProgress(progressFile, args); process.StandardInput.Close();
            using var registration = token.Register(() => { try { process.Kill(true); } catch (InvalidOperationException) { } });
            var error = process.StandardError.ReadToEndAsync(token); using var output = new MemoryStream();
            var copy = process.StandardOutput.BaseStream.CopyToAsync(output, token);
            var completion = Task.WhenAll(copy, process.WaitForExitAsync(token), error);
            string? last = null;
            while (true)
            {
                if (progressFile != null && File.Exists(progressFile))
                {
                    try
                    {
                        using var file = new FileStream(progressFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        file.Seek(Math.Max(0, file.Length - 4096), SeekOrigin.Begin);
                        using var reader = new StreamReader(file);
                        var line = (await reader.ReadToEndAsync(token)).Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()?.Trim();
                        var match = System.Text.RegularExpressions.Regex.Match(line ?? "", @"^download (\d+)/(\d+) (\d+)/(\d+) (.+)$");
                        if (match.Success && line != last) { last = line; progress!("Téléchargement LFS : " + match.Groups[1].Value + "/" + match.Groups[2].Value + " fichiers · " + match.Groups[3].Value + "/" + match.Groups[4].Value + " octets · " + match.Groups[5].Value); }
                    }
                    catch (IOException) { /* Git may update the progress file concurrently. */ }
                }
                if (completion.IsCompleted) break;
                await Task.WhenAny(completion, Task.Delay(500, token));
                if (token.IsCancellationRequested) break;
            }
            await completion;
            token.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                var diagnostic = await error;
                if (httpAccess != null) throw GitHttpAccess.Failure(diagnostic);
                throw new PublisherException("Actualisation Git impossible. Vérifiez Forgejo, le VPN et l'accès SSH. " + diagnostic);
            }
            return output.ToArray();
        }
        catch (Exception) when (ct.IsCancellationRequested || cancellationToken.IsCancellationRequested)
        { throw new OperationCanceledException("Traitement Git/LFS annulé.", null, ct.IsCancellationRequested ? ct : cancellationToken); }
        catch (Exception) when (timeout.IsCancellationRequested)
        { throw new AccessFailure("timeout", "Le traitement Git/LFS a dépassé 30 minutes. Réessayez ; les contenus déjà téléchargés restent dans le cache privé."); }
        finally { if (progressFile != null) { try { File.Delete(progressFile); } catch (IOException) { } } }
    }
    // The caller pins the selected target origin; the default preserves historical game workflows.
    public async Task<RefreshedSources> Refresh(CancellationToken ct = default, string expectedOrigin = GameOrigin)
    {
        if (await Task.Run(() => Origin, ct).ConfigureAwait(false) != expectedOrigin) throw new PublisherException("Le clone ne correspond pas au dépôt Forgejo attendu.");
        // Only remote-tracking refs and a Publisher tag namespace change. No checkout, pull, prune or local branch rewrite.
        var transport = httpAccess == null ? new[] { "-c", ExternalTools.GitSshSetting } : Array.Empty<string>();
        await RunAsync(ct, transport.Concat(new[] { "fetch", "--no-tags", "--no-write-fetch-head", "origin", "refs/heads/*:refs/remotes/origin/*", "refs/tags/*:refs/publisher/tags/*" }).ToArray()).ConfigureAwait(false);
        var advertised = Encoding.UTF8.GetString(await RunAsync(ct, transport.Concat(new[] { "ls-remote", "--refs", "--heads", "--tags", "origin" }).ToArray()).ConfigureAwait(false));
        var candidates = new List<RemoteCandidate>();
        foreach (var line in advertised.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = line.TrimEnd('\r').Split('\t'); if (parts.Length != 2) throw new PublisherException("Références distantes invalides.");
            var remote = parts[1];
            var local = remote.StartsWith("refs/heads/", StringComparison.Ordinal) ? "refs/remotes/origin/" + remote[11..] : "refs/publisher/tags/" + remote[10..];
            var localObject = Encoding.UTF8.GetString(Run("rev-parse", "--verify", "--end-of-options", local)).Trim();
            if (localObject != parts[0]) throw new PublisherException("Forgejo a évolué pendant l'actualisation : recommencez avant de choisir le candidat.");
            candidates.Add(new(local, Resolve(local)));
        }
        if (candidates.Count == 0) throw new PublisherException("Aucun commit candidat disponible sur Forgejo.");
        return new(Repository, DateTimeOffset.UtcNow, candidates);
    }
    public PinnedSources Pin(RefreshedSources refreshed, string baseline, string candidate, string expectedOrigin = GameOrigin)
    {
        if (Origin != expectedOrigin) throw new PublisherException("Le remote du clone a changé : revérifiez les sources.");
        if (Path.GetFullPath(refreshed.Repository) != Repository || refreshed.At > DateTimeOffset.UtcNow || refreshed.Candidates.Count == 0) throw new PublisherException("Actualisez ce clone avant de sélectionner le candidat.");
        var candidateCommit = Resolve(candidate); var reachable = false;
        foreach (var tip in refreshed.Candidates)
        {
            if (candidateCommit == tip.Commit) { reachable = true; break; }
            using var p = Start("merge-base", "--is-ancestor", candidateCommit, tip.Commit); p.StandardInput.Close(); var error = p.StandardError.ReadToEndAsync(); p.WaitForExit();
            if (p.ExitCode == 0) { reachable = true; break; }
            if (p.ExitCode != 1) throw new PublisherException(error.GetAwaiter().GetResult());
        }
        if (!reachable) throw new PublisherException("Ce candidat n'appartient pas aux références récupérées depuis Forgejo. Publiez d'abord son commit dans le dépôt privé.");
        return new(Repository, Resolve(baseline), candidateCommit, refreshed.At);
    }
    public List<string> ChangedPaths(string baselineCommit, string candidateCommit)
    {
        var baseline = Resolve(baselineCommit); var candidate = Resolve(candidateCommit);
        var paths = new UTF8Encoding(false, true).GetString(Run("diff", "--no-ext-diff", "--no-renames", "--name-only", "-z", baseline, candidate, "--")).Split('\0', StringSplitOptions.RemoveEmptyEntries).ToList();
        SafePaths.Unique(paths); return paths;
    }
    public async Task FetchLfs(PinnedSources sources, CancellationToken ct = default, string expectedOrigin = GameOrigin)
    {
        if (sources.Repository != Repository || Origin != expectedOrigin) throw new PublisherException("Sources LFS incompatibles avec le dépôt sélectionné.");
        var baseline = Resolve(sources.BaselineCommit); var candidate = Resolve(sources.CandidateCommit);
        await FetchLfsCommits([baseline, candidate], ct, expectedOrigin);
    }
    public async Task FetchLfsCommits(IEnumerable<string> references, CancellationToken ct = default, string expectedOrigin = GameOrigin, Action<string>? progress = null)
    {
        if (Origin != expectedOrigin) throw new PublisherException("Le cache LFS ne correspond pas au dépôt sélectionné.");
        var commits = references.Select(Resolve).Distinct().ToArray();
        if (commits.Length == 0) return;
        var transport = httpAccess == null ? new[] { "-c", ExternalTools.GitSshSetting } : Array.Empty<string>();
        progress?.Invoke("Recherche des contenus LFS manquants dans le cache privé");
        await RunAsync(ct, progress, transport.Concat(new[] { "lfs", "fetch", "origin" }).Concat(commits).ToArray());
        progress?.Invoke("Téléchargement LFS terminé");
    }
}
