using System.Text.Json;
using StarSeagulls.Publisher;
using StarSeagulls.Publisher.Web;

internal static class DraftChecks
{
    internal static async Task<int> Run(string root, string profile, string output)
    {
        int checks = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS drafts: " + name); }
        using var workspace = new Workspace(profile);
        async Task<JsonElement> Run(string action, object data, bool success = true)
        {
            workspace.Start(new(action, JsonSerializer.SerializeToElement(data)));
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (workspace.State().GetProperty("busy").GetBoolean() && DateTime.UtcNow < deadline) await Task.Delay(20);
            var result = workspace.State();
            if (result.GetProperty("busy").GetBoolean() || (result.GetProperty("error").GetString() == "") != success) throw new Exception("FAIL draft command " + action + ": " + result.GetProperty("error").GetString());
            return result;
        }
        var firstId = workspace.State().GetProperty("activePreparationId").GetString()!;
        await Run("rename-draft", new { id = firstId, name = "Bêta française" });
        var resumed = await Run("resume", new { id = firstId });
        Check(resumed.GetProperty("draft").GetProperty("step").GetInt32() == 5 && resumed.GetProperty("package").GetProperty("version").GetString() == "0.1.0-local.2", "prepared draft resumes its verified export instead of duplicate-version dead end");
        var manifest = Path.Combine(output, "0.1.0-local.2", "manifest.json"); var hash = Json.FileHash(manifest);
        await Run("archive-export", new { version = "0.1.0-local.2" });
        var archiveId = workspace.State().GetProperty("exportArchives")[0].GetProperty("id").GetString()!;
        Check(!File.Exists(manifest) && workspace.State().GetProperty("package").ValueKind == JsonValueKind.Null && workspace.State().GetProperty("draft").GetProperty("step").GetInt32() == 3, "archiving export frees version and returns its draft to editing");
        PackagePlanning.RequireAvailableVersion(output, "0.1.0-local.2");
        await Run("restore-export", new { id = archiveId });
        Check(Json.FileHash(manifest) == hash, "archive restoration preserves original package bytes");
        await Run("archive-export", new { version = "0.1.0-local.2" });
        archiveId = workspace.State().GetProperty("exportArchives")[0].GetProperty("id").GetString()!;
        Directory.CreateDirectory(Path.Combine(output, "0.1.0-local.2")); File.WriteAllText(Path.Combine(output, "0.1.0-local.2", "occupied.txt"), "preserve this new export");
        await Run("restore-export", new { id = archiveId }, false);
        Check(File.Exists(Path.Combine(output, "0.1.0-local.2", "occupied.txt")), "restoring archive never overwrites a newer export");
        await Run("home", new { });
        await Run("new", new { name = "Essai suivant" });
        var secondId = workspace.State().GetProperty("activePreparationId").GetString()!;
        Check(workspace.State().GetProperty("savedPreparations").EnumerateArray().Single(p => p.GetProperty("id").GetString() == secondId).GetProperty("resumeKind").GetString() == "empty", "empty draft does not advertise a useful resume");
        await Run("resume", new {id = secondId}, false);
        Check(workspace.State().GetProperty("activePreparationId").GetString() == secondId, "empty draft rejection leaves current preparation intact");
        var savedOrigins = await Run("source-settings", new { baselineMode = "local", candidateMode = "local", remember = false });
        Check(savedOrigins.GetProperty("draft").GetProperty("step").GetInt32() == 1 && savedOrigins.GetProperty("draft").GetProperty("baselineMode").GetString() == "local", "source settings open selection directly without an origin step");
        Check(!workspace.State().GetProperty("sourcesVerified").GetBoolean() && workspace.State().GetProperty("report").ValueKind == JsonValueKind.Null && workspace.State().GetProperty("package").ValueKind == JsonValueKind.Null, "new draft never inherits earlier runtime sources or prepared artifact");
        Check(firstId != secondId && workspace.State().GetProperty("savedPreparations").GetArrayLength() >= 2, "new named draft preserves earlier preparation");
        await Run("home", new { });
        await Run("archive-draft", new { id = firstId });
        Check(workspace.State().GetProperty("savedPreparations").EnumerateArray().Single(p => p.GetProperty("id").GetString() == firstId).GetProperty("archived").GetBoolean(), "archived draft is retained separately from active list");
        await Run("restore-draft", new { id = firstId });
        var originalDraft = await Run("resume", new { id = firstId, edit = true });
        Check(originalDraft.GetProperty("activePreparationName").GetString() == "Bêta française" && originalDraft.GetProperty("draft").GetProperty("notes").GetString() == "Second package", "chosen named draft restores its own name and notes independently");
        await Run("rename-draft", new { id = firstId, name = "" }, false);
        Check(workspace.State().GetProperty("activePreparationName").GetString() == "Bêta française", "invalid rename preserves existing name");
        await Run("archive-export", new { version = ".." }, false);
        Check(Directory.Exists(output), "invalid archive target cannot escape selected output root");
        Directory.CreateDirectory(Path.Combine(output, "not-an-export")); File.WriteAllText(Path.Combine(output, "not-an-export", "keep.txt"), "unrelated data");
        await Run("archive-export", new { version = "not-an-export" }, false);
        Check(File.Exists(Path.Combine(output, "not-an-export", "keep.txt")), "archive refuses unrelated directory without a Publisher manifest");
        await Run("origins", new { baselineMode = "local", candidateMode = "local" }); await Run("inspect", new { approveLocal = true });
        await Run("stash", new { version = "original", output = root, first = true, minLauncher = 1, notes = "Guard check" });
        await Run("archive-export", new { version = "original" }, false);
        Check(File.Exists(Path.Combine(root, "original", "win64/game.exe")), "archive refuses source directory even when output is its parent");
        await Run("stash", new { version = "0.1.0-local.2", output, first = true, minLauncher = 1, notes = "Second package" });
        var legacyProfile = Path.Combine(root, "legacy-draft-migration"); Directory.CreateDirectory(legacyProfile);
        var legacyBytes = File.ReadAllBytes(Path.Combine(profile, "draft.json")); File.WriteAllBytes(Path.Combine(legacyProfile, "draft.json"), legacyBytes);
        using var imported = new Workspace(legacyProfile);
        Check(imported.State().GetProperty("savedPreparations").GetArrayLength() == 1 && File.ReadAllBytes(Path.Combine(legacyProfile, "draft.json")).SequenceEqual(legacyBytes), "legacy single draft is copied to named catalog without rewriting original save");
        workspace.Dispose();
        using var restarted = new Workspace(profile);
        Check(restarted.State().GetProperty("savedPreparations").EnumerateArray().Any(p => p.GetProperty("name").GetString() == "Bêta française") && restarted.State().GetProperty("savedPreparations").EnumerateArray().Any(p => p.GetProperty("name").GetString() == "Essai suivant"), "independent draft names survive a full workspace restart");
        return checks;
    }
}
