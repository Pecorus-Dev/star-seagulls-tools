using System.Text.Json;
using StarSeagulls.Publisher.Web;

internal static class SourceSettingsChecks
{
    internal static async Task<int> Run(string root, string original, string modified)
    {
        int checks = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS source settings: " + name); }
        var profile = Path.Combine(root, "source-settings");
        using var workspace = new Workspace(profile);
        async Task<JsonElement> Run(string action, object data, bool success = true)
        {
            workspace.Start(new(action, JsonSerializer.SerializeToElement(data)));
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (workspace.State().GetProperty("busy").GetBoolean() && DateTime.UtcNow < deadline) await Task.Delay(20);
            var result = workspace.State();
            if (result.GetProperty("busy").GetBoolean() || (result.GetProperty("error").GetString() == "") != success) throw new Exception("FAIL source settings command " + action + ": " + result.GetProperty("error").GetString());
            return result;
        }
        Check(!workspace.State().GetProperty("sourcesConfigured").GetBoolean(), "first use exposes missing source preferences");
        await Run("source-settings", new { baselineMode = "local", candidateMode = "forgejo", remember = true });
        var first = await Run("new", new { name = "Mixed defaults" });
        var firstId = first.GetProperty("activePreparationId").GetString()!;
        Check(first.GetProperty("draft").GetProperty("step").GetInt32() == 1 && first.GetProperty("draft").GetProperty("baselineMode").GetString() == "local" && first.GetProperty("draft").GetProperty("candidateMode").GetString() == "forgejo", "new publication starts selection with remembered mixed origins");
        await Run("source-settings", new { baselineMode = "local", candidateMode = "local", remember = false });
        Check(workspace.State().GetProperty("sourcePreferences").GetProperty("candidateMode").GetString() == "forgejo", "publication exception does not overwrite defaults");
        await Run("inspect", new { baselineLocal = original, candidateLocal = modified, approveLocal = true });
        await Run("decision", new { paths = new[] { "data/strings.pak", "data/new.xml", "cloud/data/special_values.xml" }, usage = "shared" });
        await Run("content", new { });
        await Run("version", new { version = "settings.1", output = Path.Combine(root, "settings-packages"), notes = "Synthetic", first = true, minLauncher = 1 });
        await Run("analyze", new { });
        var same = await Run("source-settings", new { baselineMode = "local", candidateMode = "local", remember = false });
        Check(same.GetProperty("report").ValueKind != JsonValueKind.Null && same.GetProperty("draft").GetProperty("step").GetInt32() == 4, "unchanged origins preserve completed checks and current step");
        await Run("source-settings", new { baselineMode = "forgejo", candidateMode = "local", remember = false }, false);
        var changed = await Run("source-settings", new { baselineMode = "forgejo", candidateMode = "local", remember = false, confirmChange = true });
        Check(!changed.GetProperty("sourcesVerified").GetBoolean() && changed.GetProperty("report").ValueKind == JsonValueKind.Null && changed.GetProperty("draft").GetProperty("step").GetInt32() == 1, "origin change invalidates checks and returns selection");
        await Run("home", new { });
        await Run("source-settings", new { baselineMode = "forgejo", candidateMode = "forgejo", remember = true });
        await Run("new", new { name = "New defaults" });
        var resumed = await Run("recover-draft", new { id = firstId });
        Check(resumed.GetProperty("draft").GetProperty("baselineMode").GetString() == "forgejo" && resumed.GetProperty("draft").GetProperty("candidateMode").GetString() == "local" && resumed.GetProperty("draft").GetProperty("step").GetInt32() == 1, "draft resumes its own exception despite later default changes");
        await Run("source-settings", new { baselineMode = "invalid", candidateMode = "local", remember = true }, false);
        Check(workspace.State().GetProperty("sourcePreferences").GetProperty("candidateMode").GetString() == "forgejo", "invalid settings preserve remembered preferences");
        workspace.Dispose();
        using var restarted = new Workspace(profile);
        Check(restarted.State().GetProperty("sourcesConfigured").GetBoolean() && restarted.State().GetProperty("sourcePreferences").GetProperty("baselineMode").GetString() == "forgejo", "default origins persist through restart independently of draft");
        return checks;
    }
}
