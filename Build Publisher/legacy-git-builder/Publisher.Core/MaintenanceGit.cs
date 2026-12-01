using System.Diagnostics;
using System.Text;

namespace StarSeagulls.Publisher;

internal static class MaintenanceGit
{
    internal sealed record Result(int Code, string Output, string Error);
    public static async Task<Result> Run(string repository, CancellationToken ct, string[] args, Stream? input = null, bool allowFailure = false)
    {
        var start = new ProcessStartInfo { WorkingDirectory = repository, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        ExternalTools.ConfigureGitProcess(start, ExternalTools.ResolveGit()); GitEnvironment.PreserveArguments(start);
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var process = Process.Start(start) ?? throw new PublisherException("Git indisponible.");
        using var cancellation = ct.Register(() => { try { process.Kill(true); } catch (InvalidOperationException) { } });
        var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
        if (input != null) await input.CopyToAsync(process.StandardInput.BaseStream, ct); process.StandardInput.Close(); await process.WaitForExitAsync(ct);
        var result = new Result(process.ExitCode, (await output).TrimEnd('\r', '\n'), await error);
        if (result.Code != 0 && !allowFailure) throw new PublisherException("Git : " + result.Error[..Math.Min(result.Error.Length, 4000)]);
        return result;
    }
    public static async Task<string> Text(string repo, CancellationToken ct, params string[] args) => (await Run(repo, ct, args)).Output;
    public static Task<Result> Input(string repo, CancellationToken ct, string text, params string[] args) => Run(repo, ct, args, new MemoryStream(Encoding.UTF8.GetBytes(text)));
}
