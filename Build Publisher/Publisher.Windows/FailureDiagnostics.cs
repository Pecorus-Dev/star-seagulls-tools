using System.Diagnostics;

namespace StarSeagulls.Publisher.Windows;

internal static class FailureDiagnostics
{
    // Arguments, exception messages and request bodies may contain credentials. Store only types/frames.
    internal static string? Write(string profile, Exception error)
    {
        try
        {
            var directory = SafePaths.Under(profile, "diagnostics"); Directory.CreateDirectory(directory);
            var path = SafePaths.Under(directory, "error-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".json");
            var frames = new StackTrace(error, true).GetFrames().Select(f => new { method = f.GetMethod()?.DeclaringType?.FullName + "." + f.GetMethod()?.Name, line = f.GetFileLineNumber() }).ToArray();
            File.WriteAllBytes(path, Json.Bytes(new { at = DateTimeOffset.UtcNow, version = typeof(PublisherForm).Assembly.GetName().Version?.ToString(), type = error.GetType().FullName, innerType = error.InnerException?.GetType().FullName, frames }));
            return path;
        }
        catch { return null; }
    }
    internal static void Verify(string profile)
    {
        Exception error;
        try { throw new ArgumentOutOfRangeException("fixture-secret-token"); } catch (Exception caught) { error = caught; }
        var path = Write(profile, error) ?? throw new Exception("Diagnostic local non enregistré.");
        var text = File.ReadAllText(path);
        if (text.Contains("fixture-secret-token") || !text.Contains("ArgumentOutOfRangeException") || !text.Contains("FailureDiagnostics.Verify")) throw new Exception("Diagnostic trop détaillé ou inexploitable.");
    }
}
