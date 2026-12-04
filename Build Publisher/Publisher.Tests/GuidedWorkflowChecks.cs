using System.Diagnostics;
using StarSeagulls.Publisher;

internal static class GuidedWorkflowChecks
{
    public static async Task<int> Run(string root, string repository, string baseline, string candidate)
    {
        var count = 0;
        void Check(bool condition, string label) { if (!condition) throw new Exception("FAIL " + label); count++; Console.WriteLine("PASS " + label); }
        async Task Reject(Func<Task> action, string label)
        {
            try { await action(); } catch (Exception e) when (e is PublisherException or IOException or OperationCanceledException) { Check(true, label); return; }
            throw new Exception("FAIL expected rejection: " + label);
        }
        Task Action(Action action) { action(); return Task.CompletedTask; }
        string Git(params string[] args)
        {
            var info = new ProcessStartInfo("git") { WorkingDirectory = repository, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
            GitEnvironment.PreserveArguments(info); foreach (var arg in args) info.ArgumentList.Add(arg);
            using var process = Process.Start(info)!; var error = process.StandardError.ReadToEndAsync(); var text = process.StandardOutput.ReadToEnd(); process.WaitForExit(); if (process.ExitCode != 0) throw new Exception(error.GetAwaiter().GetResult()); return text.Trim();
        }
        var steamText = "\"AppState\" { \"appid\" \"212070\" \"buildid\" \"12345\" \"InstalledDepots\" { \"212071\" { \"manifest\" \"99999\" \"size\" \"10\" } } \"UserConfig\" { } }";
        var steamRoot = Path.Combine(root, "steam-original-fixture"); Directory.CreateDirectory(Path.Combine(steamRoot, "steamapps"));
        File.WriteAllText(Path.Combine(steamRoot, "steamapps", "appmanifest_212070.acf"), steamText);
        var identity = SteamDetection.Detect(steamRoot);
        Check(identity.AppId == "212070" && identity.BuildId == "12345" && identity.DepotManifests["212071"] == "99999", "Steam identity and depot IDs detected from isolated ACF");
        Check(identity.MetadataSha256 == Json.FileHash(Path.Combine(steamRoot, "steamapps", "appmanifest_212070.acf")), "Steam detection tied to exact metadata bytes");
        await Reject(() => Action(() => SteamDetection.Parse(steamText.Replace("12345", "unknown"), identity.MetadataSha256)), "nonnumeric Steam build rejected");
        await Reject(() => Action(() => SteamDetection.Parse(steamText.Replace("212070", "999999"), identity.MetadataSha256)), "metadata for another Steam app rejected");
        await Reject(() => Action(() => SteamDetection.Parse(steamText.Replace("\"buildid\" \"12345\"", "\"buildid\" \"12345\" \"buildid\" \"54321\""), identity.MetadataSha256)), "duplicate Steam identity key rejected");
        await Reject(() => Action(() => SteamDetection.Parse(steamText[..^1], identity.MetadataSha256)), "truncated Steam metadata rejected");
        await Reject(() => Action(() => SteamDetection.Detect(Path.Combine(root, "missing-original"))), "missing Steam metadata gives actionable blocker");
        Check(SafePaths.Excluded("steamapps/appmanifest_212070.acf") != null, "Steam installation metadata excluded from patch payload");

        var draft = new PreparationDraft();
        await Reject(() => Action(() => draft.Go(1)), "future wizard steps locked before source checks");
        draft.Fields["candidate"] = candidate; draft.Fields["notesText"] = "private synthetic notes";
        var pins = new PinnedSources(repository, baseline, candidate, DateTimeOffset.UtcNow); draft.Pin(pins); draft.Go(1);
        draft.ContentReady(); draft.Go(2); draft.VersionReady(); draft.Go(3); draft.Verified();
        draft.Go(0); draft.Go(2);
        Check(draft.ReportVerified && draft.Sources == pins, "visiting earlier steps preserves verified results");
        draft.Prepared(Path.Combine(root, "existing-package"), new('a', 64)); draft.Changed(1);
        Check(!draft.ReportVerified && !draft.PackageMatchesDraft && draft.AvailableThrough == 1 && draft.PackageDirectory != null, "content edit preserves old package but invalidates current target");
        await Reject(() => Action(() => draft.Go(3)), "old package cannot unlock forward navigation after edits");
        draft.Changed(0); Check(draft.Sources == null && draft.AvailableThrough == 0, "source edit invalidates dependent workflow");
        draft.Pin(pins); draft.Go(1); draft.ContentReady(); draft.Go(2); draft.VersionReady(); draft.Go(3); draft.Verified();
        var store = new DraftStore(Path.Combine(root, "draft-store")); store.Save(draft.Capture());
        var restored = PreparationDraft.Restore(store.Load());
        Check(restored.Step == 3 && restored.Sources?.CandidateCommit == candidate && restored.Fields["notesText"] == "private synthetic notes", "autosave restores exact commit, fields and visited step");
        Check(!restored.ReportVerified && restored.AvailableThrough == 0 && !restored.PackageMatchesDraft, "restart does not trust old verification or select old package for publication");
        var oldVerification = PreparationDraft.Restore(store.Load() with { Schema = "star-seagulls.publisher-preparation/2", Step = 2 });
        var oldPackage = PreparationDraft.Restore(store.Load() with { Schema = "star-seagulls.publisher-preparation/1", Step = 3 });
        Check(oldVerification.Step == 3 && oldPackage.Step == 4 && oldPackage.AvailableThrough == 0, "legacy four-step drafts migrate to five steps without trusting previous verification");
        draft.Fields["notesText"] = "second save"; store.Save(draft.Capture());
        Check(store.Load().Fields["notesText"] == "second save" && File.Exists(Path.Combine(store.Directory, "preparation.previous.json")), "atomic autosave retains previous private snapshot");
        File.WriteAllText(Path.Combine(store.Directory, "preparation.pending-interruption.json"), "incomplete");
        Check(store.Load().Fields["notesText"] == "second save", "interrupted pending save does not replace last complete draft");
        store.ArchiveCurrent(); Check(Directory.GetFiles(store.Directory, "preparation.archived-*.json").Length == 1, "starting a new preparation can preserve the complete previous draft");
        using (var owner = store.AcquireOwner()) await Reject(() => Action(() => new DraftStore(store.Directory).AcquireOwner().Dispose()), "second application cannot own the same autosave profile");
        await Reject(() => Action(() => PreparationDraft.Restore(store.Load() with { Schema = "unknown" })), "unknown draft schema rejected");
        await Reject(() => Action(() => PreparationDraft.Restore(store.Load() with { Step = 10 })), "invalid saved step rejected");

        // Real fetch/ls-remote against a synthetic LOCAL bare repository; never a production remote.
        var bare = Path.Combine(root, "local-forgejo-fixture.git"); Git("clone", "--bare", "--local", repository, bare);
        var originalOrigin = Git("remote", "get-url", "origin"); var branch = Git("branch", "--show-current");
        var activeFile = Path.Combine(repository, "data", "a.pak"); File.WriteAllText(activeFile, "dirty active game fixture"); var activeHash = Json.FileHash(activeFile);
        var head = Git("rev-parse", "HEAD"); var status = Git("status", "--porcelain");
        try
        {
            Git("remote", "set-url", "origin", bare); var source = new GitSource(repository);
            var refresh = await source.Refresh(expectedOrigin: bare);
            Check(refresh.Candidates.Count > 0 && refresh.Candidates.All(c => c.Commit.Length == 40), "Git fetch advertises actual remote candidates");
            Check(Git("rev-parse", "HEAD") == head && Git("status", "--porcelain") == status && Json.FileHash(activeFile) == activeHash, "refresh preserves active branch and dirty worktree bytes");
            var frozen = source.Pin(refresh, baseline, candidate, bare);
            Check(frozen.CandidateCommit == candidate && frozen.BaselineCommit == baseline, "remote-reachable candidate and baseline pinned by commit");
            File.WriteAllText(Path.Combine(repository, "remote-evolution.txt"), "synthetic remote evolution"); Git("add", "--", "remote-evolution.txt");
            Git("-c", "user.name=Publisher Fixture", "-c", "user.email=fixture@invalid", "-c", "core.hooksPath=NUL", "commit", "-qm", "remote evolution fixture");
            var unpublished = Git("rev-parse", "HEAD");
            await Reject(() => Action(() => source.Pin(refresh, baseline, unpublished, bare)), "local-only unpushed candidate rejected");
            Git("push", bare, "HEAD:refs/heads/" + branch);
            var refreshedAgain = await source.Refresh(expectedOrigin: bare);
            Check(refreshedAgain.Candidates.Any(c => c.Commit == unpublished) && frozen.CandidateCommit == candidate, "new remote version does not silently change pinned candidate");
            Check(Json.FileHash(activeFile) == activeHash, "second refresh still preserves active modifications");
            await Reject(() => source.Refresh(expectedOrigin: "wrong-origin"), "unexpected remote blocks refresh before fetch");
            using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
            await Reject(() => source.Refresh(cancelled.Token, bare), "cancelled refresh fails instead of reporting current sources");
            var missing = Path.Combine(root, "unavailable-remote.git"); Git("remote", "set-url", "origin", missing);
            await Reject(() => source.Refresh(expectedOrigin: missing), "unavailable remote fails without an up-to-date receipt");
            Check(Json.FileHash(activeFile) == activeHash, "failed refresh does not alter active game files");
        }
        finally { Git("remote", "set-url", "origin", originalOrigin); }
        return count;
    }
}
