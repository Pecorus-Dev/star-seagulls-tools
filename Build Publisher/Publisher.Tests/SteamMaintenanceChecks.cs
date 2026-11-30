using System.Diagnostics;
using StarSeagulls.Publisher;

internal static class SteamMaintenanceChecks
{
    public static async Task<int> Run(string fixtureRoot)
    {
        var root = Path.Combine(fixtureRoot, "steam-maintenance"); var repo = Path.Combine(root, "repo"); var source = Path.Combine(root, "new-original"); var operationRoot = Path.Combine(Path.GetTempPath(), "StarSeagullsPublisherFixture-" + Guid.NewGuid().ToString("N")); var workspace = Path.Combine(operationRoot, "first"); var remote = Path.Combine(root, "remote.git");
        Directory.CreateDirectory(repo); Directory.CreateDirectory(source); int checks = 0;
        void Check(bool value, string name) { if (!value) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS " + name); }
        async Task Reject(Func<Task> action, string name) { try { await action(); } catch (Exception ex) when (ex is PublisherException or OperationCanceledException or IOException) { Check(true, name); return; } throw new Exception("FAIL expected rejection: " + name); }
        string Git(string directory, params string[] args)
        {
            var start = new ProcessStartInfo { WorkingDirectory = directory, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            ExternalTools.ConfigureGitProcess(start, ExternalTools.ResolveGit()); GitEnvironment.PreserveArguments(start); foreach (var arg in args) start.ArgumentList.Add(arg);
            using var p = Process.Start(start)!; var output = p.StandardOutput.ReadToEndAsync(); var error = p.StandardError.ReadToEndAsync(); p.WaitForExit(); if (p.ExitCode != 0) throw new Exception(error.GetAwaiter().GetResult()); return output.GetAwaiter().GetResult().Trim();
        }
        void Write(string directory, string path, string value) { var file = Path.Combine(directory, path); Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllText(file, value); }
        string Metadata(string build) => $"\"AppState\" {{ \"appid\" \"212070\" \"buildid\" \"{build}\" \"InstalledDepots\" {{ \"212071\" {{ \"manifest\" \"{build}\" }} }} }}";
        Git(repo, "init", "--initial-branch=main"); Git(repo, "config", "user.name", "Steam Fixture"); Git(repo, "config", "user.email", "fixture@invalid"); Git(repo, "config", "core.autocrlf", "false"); Git(repo, "lfs", "install", "--local");
        Write(repo, ".gitattributes", "* -text\n*.pak filter=lfs diff=lfs merge=lfs -text\n");
        Write(repo, ".publisher/marker.json", "preserve management"); Write(repo, "win64/game.exe", "synthetic executable, never run"); Write(repo, "data/game.txt", "original\n"); Write(repo, "data/base.pak", "synthetic original archive"); Write(repo, "data/retired.txt", "removed by next Steam"); Write(repo, SteamOriginal.Manifest, Metadata("990001"));
        Git(repo, "add", "--", "."); Git(repo, "commit", "-qm", "synthetic original"); var old = Git(repo, "rev-parse", "HEAD"); Git(repo, "branch", "upstream/steam");
        Write(repo, "data/mod.lua", "synthetic mod\n"); Git(repo, "add", "--", "data/mod.lua"); Git(repo, "commit", "-qm", "synthetic mod"); var main = Git(repo, "rev-parse", "HEAD");
        Directory.CreateDirectory(remote); Git(remote, "init", "--bare", "--initial-branch=main"); Git(repo, "remote", "add", "origin", remote); Git(repo, "push", "origin", "main", "upstream/steam");
        Write(repo, "data/mod.lua", "dirty active bytes, must remain"); Write(repo, "player-shortcut.lnk", "untracked, must remain");
        Write(source, "win64/game.exe", "synthetic executable, never run"); Write(source, "data/game.txt", "official update\n"); Write(source, "data/base.pak", "synthetic updated archive"); Write(source, "data/new.txt", "official addition"); Write(source, SteamOriginal.Manifest, Metadata("990002")); Write(source, "saves/private.dat", "never import"); Write(source, ".publisher/poison.json", "never import");
        var service = new SteamMaintenance(remote); var plan = await service.Analyze(repo, source, workspace);
        Check(plan.Upstream == old && plan.Main == main && plan.Inventory.Steam.BuildId == "990002", "Steam maintenance pins real remote tips and detected fixture build");
        Check(plan.Changes.Any(c => c.Action == "retirer" && c.Path == "data/retired.txt") && plan.Changes.Any(c => c.Action == "ajouter" && c.Path == "data/new.txt"), "Steam import reports official additions and removals");
        Check(plan.Inventory.Excluded.Contains("saves/") && plan.Changes.All(c => !c.Path.StartsWith(".publisher/")), "Steam acquisition excludes private and administrative input");
        await Reject(() => service.Import(plan, new("wrong", "fixture", "controlled fixture acquisition", true)), "import requires approval of exact report");
        await Reject(() => service.Import(plan, new(plan.Fingerprint, "fixture", "", false)), "Steam provenance cannot be silently certified");
        Write(source, "data/new.txt", "changed after scan"); await Reject(() => service.Import(plan, new(plan.Fingerprint, "fixture", "fixture acquisition", true)), "changed original invalidates analyzed report before import"); Write(source, "data/new.txt", "official addition");
        var receipt = await service.Import(plan, new(plan.Fingerprint, "fixture", "Synthetic acquisition and review; not a production approval", true));
        var importTree = Path.Combine(workspace, "steam-import-" + plan.Id);
        Check(!Directory.Exists(Path.Combine(importTree, "data")) && !Directory.Exists(Path.Combine(importTree, "win64")), "Steam import does not materialize another full game copy");
        var imported = new GitSource(repo).Inspect(receipt.ImportCommit);
        Check(imported.Files.Any(f => f.Path == "data/base.pak" && f.LfsObject != null && f.Sha256 == Json.FileHash(Path.Combine(source, "data/base.pak"))), "Steam import stores effective new archive through real LFS clean filter");
        Check(imported.Files.Any(f => f.Path == ".publisher/marker.json") && imported.Files.All(f => f.Path != "saves/private.dat" && f.Path != "data/retired.txt"), "import preserves management and applies only reviewed official removal");
        var qualification = Json.Read<SteamQualification>(receipt.QualificationFile);
        Check(qualification.Commit == receipt.ImportCommit && qualification.InventorySha256 == imported.InventorySha256, "generated qualification binds exact imported inventory without self-reference");
        Check(Git(repo, "rev-parse", "main") == main && File.ReadAllText(Path.Combine(repo, "data/mod.lua")) == "dirty active bytes, must remain" && File.Exists(Path.Combine(repo, "player-shortcut.lnk")), "Steam import preserves active branch and dirty untracked player files");
        await Reject(() => service.PublishBaseline(receipt, old), "baseline transfer requires exact imported commit approval");
        Git(repo, "config", "core.hooksPath", Path.Combine(root, "no-client-hooks"));
        Write(remote, "hooks/pre-receive", "#!/bin/sh\nexit 1\n");
        await Reject(() => service.PublishBaseline(receipt, receipt.ImportCommit), "rejected atomic transfer does not announce a baseline");
        Check(Git(remote, "rev-parse", "upstream/steam") == old && !Git(remote, "tag", "--list").Contains("baseline/steam-990002"), "failed publication keeps old upstream and no incomplete tag");
        File.Delete(Path.Combine(remote, "hooks/pre-receive"));
        receipt = await service.PublishBaseline(receipt, receipt.ImportCommit);
        var archiveOid = imported.Files.Single(f => f.Path == "data/base.pak").LfsObject!;
        Check(Directory.EnumerateFiles(Path.Combine(remote, "lfs"), "*", SearchOption.AllDirectories).Any(f => Path.GetFileName(f) == archiveOid && Json.FileHash(f) == archiveOid), "LFS content transferred before baseline announcement even without pre-push hook");
        Check(receipt.Published && Git(remote, "rev-parse", "upstream/steam") == receipt.ImportCommit && Git(remote, "rev-parse", "baseline/steam-990002^{commit}") == receipt.ImportCommit, "baseline branch and immutable tag published atomically to LOCAL fixture remote");
        Check(Git(repo, "rev-parse", "upstream/steam") == receipt.ImportCommit && Git(remote, "rev-parse", "main") == main, "publication advances original lineage without touching mod main");
        receipt = await service.PublishBaseline(receipt, receipt.ImportCommit); Check(receipt.Published, "baseline retry reconciles exact remote state without replacement");
        var known = await service.FetchBaseline(repo);
        Check(known.Commit == receipt.ImportCommit && known.BuildId == "990002", "Steam lookup identifies baseline from committed metadata rather than active client");
        var acquired = new SteamAcquisition(source, new("990002", DateTimeOffset.UtcNow), SteamOriginal.Read(source), DateTimeOffset.UtcNow);
        Check(await service.IsCurrentAcquisition(repo, acquired), "matching acquired build and effective files require no new baseline");
        Write(source, "data/new.txt", "unexpected same-build difference");
        await Reject(() => service.IsCurrentAcquisition(repo, acquired with { Inventory = SteamOriginal.Read(source) }), "same build with different acquired contents requires examination");
        Write(source, "data/new.txt", "official addition");
        await Reject(async () => await service.Analyze(repo, source, Path.Combine(operationRoot, "other-operations")), "existing build baseline cannot be overwritten by another import");
        receipt = await service.StartAdaptation(receipt); var adaptation = SteamMaintenance.AdaptationDirectory(plan);
        Check(receipt.Conflicts?.Count == 0 && File.ReadAllText(Path.Combine(adaptation, "data/mod.lua")) == "synthetic mod\n" && File.ReadAllText(Path.Combine(adaptation, "data/game.txt")) == "official update\n", "isolated three-way adaptation combines official update and mod content");
        var tree = await service.AdaptationTree(receipt);
        await Reject(() => service.RecordTests(receipt, tree, "fixture", "test evidence", true, false, true), "incomplete multiplayer Solo recipe cannot commit adaptation");
        await Reject(() => service.RecordTests(receipt, old, "fixture", "test evidence", true, true, true), "test approval tied to exact adaptation tree");
        receipt = await service.RecordTests(receipt, tree, "fixture", "All tests are simulated; no game run", true, true, true);
        receipt = await service.PublishAdaptation(receipt, receipt.AdaptationCommit!);
        Check(receipt.AdaptationPublished && Git(remote, "rev-parse", receipt.AdaptationBranch!) == receipt.AdaptationCommit && Git(remote, "rev-parse", "main") == main, "tested adaptation sent for review without automatic main integration");
        Check(Json.Read<SteamMaintenanceReceipt>(SteamMaintenance.ReceiptFile(plan)).AdaptationPublished, "operation journal resumes baseline and tested adaptation state");
        File.WriteAllBytes(Path.Combine(fixtureRoot, "steam-maintenance-ui-receipt.json"), Json.Bytes(receipt));
        await Reject(async () => await service.Analyze(repo, repo, workspace), "active client cannot be selected as nested acquisition");
        await Reject(() => Task.Run(() => SteamOriginal.Read(repo)), "another Git development checkout cannot be certified as a Steam acquisition");
        // A second official change conflicts with a committed mod change on the same text file.
        var modCandidate = Path.Combine(root, "mod-candidate"); Git(repo, "worktree", "add", "-b", "fixture-mod-candidate", modCandidate, main);
        Write(modCandidate, "data/game.txt", "internal mod change on same original line\n"); Git(modCandidate, "add", "--", "data/game.txt"); Git(modCandidate, "commit", "-qm", "fixture conflict"); Git(modCandidate, "push", "origin", "HEAD:refs/heads/main");
        Write(source, SteamOriginal.Manifest, Metadata("990003")); Write(source, "data/game.txt", "next official change\n");
        var second = await service.Analyze(repo, source, Path.Combine(operationRoot, "second"));
        // Deliberately change the active fixture's upstream tip to exercise concurrent-update rejection.
        Git(repo, "update-ref", "refs/heads/upstream/steam", old);
        var secondReceipt = await service.Import(second, new(second.Fingerprint, "fixture", "Synthetic controlled original", true));
        await Reject(() => service.PublishBaseline(secondReceipt, secondReceipt.ImportCommit), "unexpected local upstream state blocks publication");
        Git(repo, "update-ref", "refs/heads/upstream/steam", second.Upstream);
        secondReceipt = await service.PublishBaseline(secondReceipt, secondReceipt.ImportCommit);
        secondReceipt = await service.StartAdaptation(secondReceipt);
        var conflictPath = Path.Combine(SteamMaintenance.AdaptationDirectory(second), "data/game.txt");
        Check(secondReceipt.Conflicts?.Contains("data/game.txt") == true && File.ReadAllText(conflictPath).Contains("<<<<<<<"), "conflicting official and mod changes stop for manual resolution");
        await Reject(async () => await service.AdaptationTree(secondReceipt), "unresolved merge cannot become a testable tree");
        await Reject(() => service.StageResolutions(secondReceipt), "conflict markers cannot be staged as a resolution");
        File.WriteAllText(conflictPath, "mod deliberately adapted to new official version\n"); secondReceipt = await service.StageResolutions(secondReceipt);
        Check((await service.AdaptationTree(secondReceipt)).Length >= 40, "explicit manual resolution enables review without choosing old or new content automatically");
        var library = Path.Combine(root, "steam-library/steamapps"); var installed = Path.Combine(library, "common/FixtureGame"); Directory.CreateDirectory(installed);
        Write(library, "appmanifest_212070.acf", Metadata("990004").Replace("\"buildid\"", "\"installdir\" \"FixtureGame\" \"buildid\""));
        Check(SteamDetection.Detect(installed).BuildId == "990004", "standard Steam library metadata detected outside game root");
        var wrongDirectory = Path.Combine(library, "common/WrongGame"); Directory.CreateDirectory(wrongDirectory);
        await Reject(() => Task.Run(() => SteamDetection.Detect(wrongDirectory)), "Steam library metadata cannot identify a different game folder");
        var unrelatedRepo = Path.Combine(root, "unrelated-repository"); Directory.CreateDirectory(unrelatedRepo); Git(unrelatedRepo, "init", "--quiet");
        await Reject(async () => await service.Analyze(repo, source, Path.Combine(unrelatedRepo, "operations")), "full-game operation workspace cannot be nested in another repository");
        Check(Git(repo, "branch", "--show-current") == "main" && File.ReadAllText(Path.Combine(repo, "data/mod.lua")) == "dirty active bytes, must remain", "all maintenance operations preserve the active worktree contents");
        return checks;
    }
}
