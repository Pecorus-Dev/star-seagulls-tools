using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace StarSeagulls.Publisher;

// Reads committed objects only, never the active game's working files. No checkout, fetch or smudge side effects.
public sealed partial class GitSource(string repository, GitHttpAccess? httpAccess = null, CancellationToken cancellationToken = default) : IContentSource
{
    public string Repository => Path.GetFullPath(repository);
    public IReadOnlyList<string> ProtectedDirectories => [Repository];
    public string Origin => Encoding.UTF8.GetString(Run("remote", "get-url", "origin")).Trim();
    private string? commonDirectory;
    [GeneratedRegex("^[0-9a-f]{40,64}$")] private static partial Regex ObjectPattern();
    private Process Start(params string[] args)
        => StartWithProgress(null, args);
    private Process StartWithProgress(string? progressFile, params string[] args)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Directory.Exists(repository)) throw new PublisherException("Le dossier du clone est introuvable. Sélectionnez le clone local du jeu dans l'étape Sources.");
        var info = new ProcessStartInfo(ExternalTools.ResolveGit()) { WorkingDirectory = repository, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        ExternalTools.ConfigureGitProcess(info, info.FileName);
        GitEnvironment.PreserveArguments(info);
        httpAccess?.Configure(info);
        if (progressFile != null) { info.Environment["GIT_LFS_PROGRESS"] = progressFile; info.Environment["GIT_LFS_FORCE_PROGRESS"] = "1"; }
        foreach (var arg in args) info.ArgumentList.Add(arg);
        try { return Process.Start(info) ?? throw new PublisherException("Git indisponible."); }
        catch (System.ComponentModel.Win32Exception) { throw new PublisherException("Git a été localisé mais ne peut pas démarrer. Vérifiez que son installation et le dossier du clone sont accessibles."); }
    }
    private byte[] Run(params string[] args)
    {
        using var p = Start(args); using var cancel = Watch(p); p.StandardInput.Close(); var error = p.StandardError.ReadToEndAsync(); using var buffer = new MemoryStream(); p.StandardOutput.BaseStream.CopyTo(buffer); p.WaitForExit();
        cancellationToken.ThrowIfCancellationRequested();
        if (p.ExitCode != 0) throw new PublisherException("Git : " + error.GetAwaiter().GetResult());
        return buffer.ToArray();
    }
    private CancellationTokenRegistration Watch(Process process) => cancellationToken.Register(() => { try { process.Kill(true); } catch (InvalidOperationException) { } });
    public string Resolve(string reference)
    {
        if (string.IsNullOrWhiteSpace(reference) || reference.StartsWith('-')) throw new PublisherException("Référence Git invalide.");
        var sha = Encoding.UTF8.GetString(Run("rev-parse", "--verify", "--end-of-options", reference + "^{commit}")).Trim();
        if (!ObjectPattern().IsMatch(sha)) throw new PublisherException("Commit non résolu.");
        return sha;
    }
    public string ReadSmallText(string reference, string path)
    {
        var commit = Resolve(reference); SafePaths.Relative(path); var spec = commit + ":" + path;
        var size = Encoding.UTF8.GetString(Run("cat-file", "-s", spec)).Trim();
        if (!int.TryParse(size, out var length) || length > 1024 * 1024) throw new PublisherException("Métadonnées Git trop volumineuses.");
        return new UTF8Encoding(false, true).GetString(Run("cat-file", "blob", spec));
    }
    public bool ContainsFile(string reference, string path)
    {
        var commit = Resolve(reference); SafePaths.Relative(path);
        var records = Encoding.UTF8.GetString(Run("ls-tree", "-z", "--full-tree", commit, "--", path)).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        if (records.Length == 0) return false;
        if (records.Length != 1 || !records[0].EndsWith("\t" + path, StringComparison.Ordinal) || !(records[0].StartsWith("100644 blob ", StringComparison.Ordinal) || records[0].StartsWith("100755 blob ", StringComparison.Ordinal))) throw new PublisherException("Métadonnée Git non régulière : " + path);
        return true;
    }
    private string LfsPath(string oid)
    {
        var common = commonDirectory ??= Encoding.UTF8.GetString(Run("rev-parse", "--git-common-dir")).Trim();
        return Path.GetFullPath(Path.Combine(repository, common, "lfs", "objects", oid[..2], oid.Substring(2, 2), oid));
    }
    public Snapshot Inspect(string reference, Action<string>? progress = null)
        => InspectMeasured(reference, progress, null);
    public int FileCount(string reference) => new UTF8Encoding(false, true).GetString(Run("ls-tree", "-r", "-z", "--name-only", Resolve(reference))).Split('\0', StringSplitOptions.RemoveEmptyEntries).Length;
    public Snapshot InspectMeasured(string reference, Action<string>? progress, Action<int, int>? completed)
    {
        var commit = Resolve(reference);
        var records = new UTF8Encoding(false, true).GetString(Run("ls-tree", "-r", "-z", "--full-tree", commit)).Split('\0', StringSplitOptions.RemoveEmptyEntries);
        var files = new List<SourceFile>();
        completed?.Invoke(0, records.Length);
        using var batch = Start("cat-file", "--batch");
        using var cancel = Watch(batch);
        var batchError = batch.StandardError.ReadToEndAsync();
        foreach (var record in records)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tab = record.IndexOf('\t'); var header = record[..tab].Split(' '); var path = SafePaths.Relative(record[(tab + 1)..]);
            if (header[0] is not ("100644" or "100755") || header[1] != "blob") throw new PublisherException($"Lien/sous-module interdit : {path}");
            progress?.Invoke(path);
            // Small blobs may be LFS pointers; large blobs are streamed without retaining them in RAM.
            batch.StandardInput.WriteLine(header[2]); batch.StandardInput.Flush();
            var input = batch.StandardOutput.BaseStream;
            var response = new StringBuilder(); int next;
            while ((next = input.ReadByte()) != '\n') { if (next < 0 || response.Length > 256) throw new PublisherException("Réponse Git batch invalide."); response.Append((char)next); }
            var objectHeader = response.ToString().Split(' ');
            if (objectHeader.Length != 3 || objectHeader[0] != header[2] || objectHeader[1] != "blob" || !long.TryParse(objectHeader[2], out var size) || size < 0) throw new PublisherException("Objet Git batch invalide.");
            string? lfs = null; string hash;
            if (size < 1024)
            {
                var bytes = new byte[(int)size]; input.ReadExactly(bytes); var content = Encoding.UTF8.GetString(bytes);
                if (content.StartsWith("version https://git-lfs.github.com/spec/v1", StringComparison.Ordinal))
                {
                    var lines = content.Replace("\r", "").Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    if (lines.Length != 3 || !lines[1].StartsWith("oid sha256:") || !lines[2].StartsWith("size ") || !long.TryParse(lines[2][5..], out size) || size < 0)
                        throw new PublisherException($"Pointeur LFS invalide : {path}");
                    lfs = lines[1][11..];
                    if (lfs.Length != 64 || lfs.Any(c => !"0123456789abcdef".Contains(c))) throw new PublisherException("OID LFS invalide.");
                    var actual = LfsPath(lfs); SafePaths.RejectLinks(actual);
                    if (!File.Exists(actual) || new FileInfo(actual).Length != size || FileHash(actual) != lfs) throw new PublisherException($"Contenu LFS absent/altéré : {path}");
                    hash = lfs;
                }
                else hash = Json.Hash(bytes);
            }
            else
            {
                using var objectDigest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var buffer = new byte[1024 * 128]; long remaining = size;
                while (remaining > 0) { cancellationToken.ThrowIfCancellationRequested(); var count = input.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining)); if (count == 0) throw new EndOfStreamException("Objet Git tronqué."); objectDigest.AppendData(buffer, 0, count); remaining -= count; }
                hash = Convert.ToHexString(objectDigest.GetHashAndReset()).ToLowerInvariant();
            }
            if (input.ReadByte() != '\n') throw new PublisherException("Objet Git batch tronqué.");
            files.Add(new(path, size, hash, header[2], lfs));
            completed?.Invoke(files.Count, records.Length);
        }
        batch.StandardInput.Close(); batch.WaitForExit();
        cancellationToken.ThrowIfCancellationRequested();
        if (batch.ExitCode != 0) throw new PublisherException(batchError.GetAwaiter().GetResult());
        SafePaths.Unique(files.Select(f => f.Path));
        files = files.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        // Storage object IDs deliberately excluded: content identity is independent of LFS representation.
        var digest = Json.Hash(Json.Bytes(files.Select(f => new { f.Path, f.Size, f.Sha256 }).ToList()));
        return new(commit, digest, files);
    }
    private string FileHash(string path)
    {
        using var input = File.OpenRead(path); using var digest = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024]; int count;
        while ((count = input.Read(buffer)) > 0) { cancellationToken.ThrowIfCancellationRequested(); digest.AppendData(buffer, 0, count); }
        return Convert.ToHexString(digest.GetHashAndReset()).ToLowerInvariant();
    }
    public void Export(SourceFile file, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write))
        {
            if (file.LfsObject != null) { using var input = File.OpenRead(LfsPath(file.LfsObject)); input.CopyTo(output); }
            else { using var p = Start("cat-file", "blob", file.ObjectId); var error = p.StandardError.ReadToEndAsync(); p.StandardOutput.BaseStream.CopyTo(output); p.WaitForExit(); if (p.ExitCode != 0) throw new PublisherException(error.GetAwaiter().GetResult()); }
        }
        if (new FileInfo(destination).Length != file.Size || Json.FileHash(destination) != file.Sha256) throw new PublisherException($"Source modifiée pendant export : {file.Path}");
    }
}
