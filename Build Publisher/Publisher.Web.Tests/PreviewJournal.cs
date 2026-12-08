using System.Reflection;
using StarSeagulls.Publisher.Web;
internal static class PreviewJournal
{
    // Synthetic UI fixture only. No production operation or external source is involved.
    internal static async Task Append(Workspace workspace, Task stopped)
    {
        var log = typeof(Workspace).GetMethod("Log", BindingFlags.NonPublic | BindingFlags.Instance)!;
        for (var n = 0; n < 180; n++) log.Invoke(workspace, [$"Baseline : synthetic/data/file-{n:D4}.xml"]);
        var i = 180;
        while (!stopped.IsCompleted)
        {
            await Task.WhenAny(Task.Delay(1000), stopped);
            if (!stopped.IsCompleted) log.Invoke(workspace, [$"Patch synthetic-preview : synthetic/data/file-{i++:D4}.xml"]);
        }
    }
}

internal sealed class ResumeDelayHandler : System.Net.Http.HttpMessageHandler
{
    protected override async Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request,CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(45),ct);
        throw new System.Net.Http.HttpRequestException("Synthetic delayed resume connection, never production");
    }
}
