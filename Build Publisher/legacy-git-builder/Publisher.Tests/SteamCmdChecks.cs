using StarSeagulls.Publisher;

internal static class SteamCmdChecks
{
    private const string FixtureVariable = "STARSEAGULLS_STEAMCMD_FIXTURE";
    internal const string Info = "SteamCMD diagnostics\n\"212070\"\n{ \"common\" { \"name\" \"Synthetic only\" } \"depots\" { \"branches\" { \"preview\" { \"buildid\" \"999999\" } \"public\" { \"buildid\" \"990010\" } } } }\nSteam>quit";
    public static bool IsChild(string[] args) => Environment.GetEnvironmentVariable(FixtureVariable) != null && args.Any(a => a == "+app_info_print" || a == "+app_update");
    public static async Task Child(string[] args)
    {
        var mode = Environment.GetEnvironmentVariable(FixtureVariable);
        if (mode == "wait") { await Task.Delay(TimeSpan.FromMinutes(5)); return; }
        if (mode == "fail") { Console.Error.WriteLine("Synthetic secret must not escape diagnostics"); Environment.ExitCode = 12; return; }
        if (args.Contains("+app_info_print")) { Console.WriteLine(Info); return; }
        var target = args[Array.IndexOf(args, "+force_install_dir") + 1];
        if (Array.IndexOf(args, "+force_install_dir") > Array.IndexOf(args, "+login") || !args.Contains("validate") || !args.Contains("windows")) { Environment.ExitCode = 13; return; }
        Directory.CreateDirectory(Path.Combine(target, "win64")); Directory.CreateDirectory(Path.Combine(target, "steamapps"));
        File.WriteAllText(Path.Combine(target, "win64/game.exe"), "Synthetic, never executed");
        var build = mode == "mismatch" ? "990011" : "990010"; var state = mode == "incomplete" ? "6" : "4";
        File.WriteAllText(Path.Combine(target, SteamOriginal.Manifest), $"\"AppState\" {{ \"appid\" \"212070\" \"buildid\" \"{build}\" \"StateFlags\" \"{state}\" \"InstalledDepots\" {{ \"212071\" {{ \"manifest\" \"990020\" }} }} }}");
        Console.WriteLine(mode == "false-success" ? "ERROR! failed download" : "Success! App '212070' fully installed.");
    }
    public static async Task<int> Run(string fixtureRoot)
    {
        int checks = 0;
        void Check(bool value, string name) { if (!value) throw new Exception("FAIL " + name); checks++; Console.WriteLine("PASS " + name); }
        async Task Reject(Func<Task> action, string name) { try { await action(); } catch (Exception ex) when (ex is PublisherException or OperationCanceledException) { Check(!ex.Message.Contains("Synthetic secret"), name); return; } throw new Exception("FAIL expected rejection: " + name); }
        var privateRoot = Path.Combine(Path.GetTempPath(), "PublisherSteamCmdFixture-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(privateRoot);
        var settings = new SteamCmdSettings(Path.Combine(AppContext.BaseDirectory, "Publisher.Tests.exe"), Path.Combine(privateRoot, "downloads"));
        var service = new SteamCmd(); var previous = Environment.GetEnvironmentVariable(FixtureVariable);
        try
        {
            Check(SteamCmd.ParsePublicBuild(Info) == "990010", "SteamCMD reads nested public build rather than another branch");
            await Reject(() => Task.FromResult(SteamCmd.ParsePublicBuild(Info.Replace("\"public\"", "\"private\""))), "SteamCMD requires public branch");
            await Reject(() => Task.FromResult(SteamCmd.ParsePublicBuild(Info.Replace("212070", "123456"))), "SteamCMD rejects another app");
            await Reject(() => Task.FromResult(SteamCmd.ParsePublicBuild(Info.Replace("990010", "not-a-build"))), "SteamCMD rejects malformed build");
            await Reject(() => service.Latest(settings with { Account = "+quit" }), "Steam account cannot inject a command");
            await Reject(() => service.Latest(settings with { Executable = "missing.exe" }), "SteamCMD requires installed absolute executable");
            await Reject(() => service.Latest(settings with { DownloadRoot = fixtureRoot }), "Steam full-game downloads cannot be stored under Tools Git");
            Environment.SetEnvironmentVariable(FixtureVariable, "lookup");
            var latest = await service.Latest(settings); Check(latest.BuildId == "990010", "real child process resolves synthetic Steam public build");
            Environment.SetEnvironmentVariable(FixtureVariable, "download");
            var acquisition = await service.Download(settings, latest, Path.Combine(privateRoot, "repository"), Path.Combine(privateRoot, "operations"));
            Check(acquisition.Inventory.Steam.BuildId == "990010" && acquisition.Inventory.Files.Any(f => f.Path == "win64/game.exe"), "SteamCMD acquisition verifies actual metadata and hashes");
            Check(acquisition.Inventory.Files.All(f => !f.Path.StartsWith(".publisher/")), "Steam acquisition journal stays outside original content inventory");
            var another = await service.Download(settings, latest, Path.Combine(privateRoot, "repository"), Path.Combine(privateRoot, "operations"));
            Check(another.Directory != acquisition.Directory && File.Exists(Path.Combine(acquisition.Directory, "win64/game.exe")), "fresh Steam download preserves prior acquisition and avoids stale files");
            await Reject(() => service.Download(settings, latest with { CheckedAt = DateTimeOffset.UtcNow.AddHours(-1) }, Path.Combine(privateRoot, "repository"), Path.Combine(privateRoot, "operations")), "expired Steam selection cannot trigger download");
            await Reject(() => service.Download(settings, latest, settings.DownloadRoot, Path.Combine(privateRoot, "operations")), "Steam download cannot overlap active repository");
            Environment.SetEnvironmentVariable(FixtureVariable, "mismatch"); await Reject(() => service.Download(settings, latest, Path.Combine(privateRoot, "repository"), Path.Combine(privateRoot, "operations")), "build drift during acquisition blocks import");
            Environment.SetEnvironmentVariable(FixtureVariable, "incomplete"); await Reject(() => service.Download(settings, latest, Path.Combine(privateRoot, "repository"), Path.Combine(privateRoot, "operations")), "incomplete Steam installation blocks import");
            Environment.SetEnvironmentVariable(FixtureVariable, "false-success"); await Reject(() => service.Download(settings, latest, Path.Combine(privateRoot, "repository"), Path.Combine(privateRoot, "operations")), "exit zero without Steam success cannot certify acquisition");
            Environment.SetEnvironmentVariable(FixtureVariable, "fail"); await Reject(() => service.Latest(settings), "Steam process errors never expose raw account diagnostics");
            Environment.SetEnvironmentVariable(FixtureVariable, "wait"); using var cancelled = new CancellationTokenSource(250); await Reject(() => service.Latest(settings, cancelled.Token), "interrupted Steam process is cancelled without verified acquisition");
            Environment.SetEnvironmentVariable(FixtureVariable, "lookup"); Check((await service.Latest(settings)).BuildId == latest.BuildId, "Steam process lock released after interruption");
        }
        finally { Environment.SetEnvironmentVariable(FixtureVariable, previous); }
        return checks;
    }
}
