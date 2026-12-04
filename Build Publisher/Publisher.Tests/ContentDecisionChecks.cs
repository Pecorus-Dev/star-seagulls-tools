using StarSeagulls.Publisher;

internal static class ContentDecisionChecks
{
    public static int Run()
    {
        var checks = 0;
        void Check(bool condition, string message) { if (!condition) throw new Exception(message); checks++; Console.WriteLine("PASS " + message); }
        var a = new string('a', 64); var b = new string('b', 64); var c = new string('c', 64);
        SourceFile File(string path, string hash) => new(path, 1, hash, hash, null);
        var baseline = new Snapshot("base", a, [File("data/a", a), File("data/removed", a)]);
        var candidate = new Snapshot("candidate", b, [File("data/a", b), File("data/added", b), File("accounts/private.db", b)]);
        var initial = ContentDecisions.Reconcile(baseline, candidate, []);
        Check(initial.Count == 4 && initial.Count(r => r.Usage == "review") == 3, "new changes require decisions, protected files excluded");
        var approved = initial.Select(r => r.Usage == "review" ? r with { Usage = "shared", Reason = "Approved" } : r).ToList();
        Check(ContentDecisions.Reconcile(baseline, candidate, approved).Count(r => r.Usage == "shared") == 3, "unchanged file decisions reused including addition and removal");
        var changed = candidate with { Files = [File("data/a", c), File("data/added", b)] };
        Check(ContentDecisions.Reconcile(baseline, changed, approved).Single(r => r.Path == "data/a").Usage == "review", "changed candidate content requires review");
        var newBaseline = baseline with { Files = [File("data/a", c), File("data/removed", a)] };
        Check(ContentDecisions.Reconcile(newBaseline, candidate, approved).Single(r => r.Path == "data/a").Usage == "review", "changed baseline content requires review");
        Check(ContentDecisions.Reconcile(baseline, candidate, [new("data/a", "shared", "Legacy")]).Single(r => r.Path == "data/a").Usage == "review", "legacy path-only approval never silently reused");
        var restored = candidate with { Files = [File("data/a", a)] };
        Check(ContentDecisions.Reconcile(baseline, restored, approved).All(r => r.Path != "data/a"), "files identical to original leave current decision table");
        Check(ContentDecisions.Reconcile(baseline, candidate, [approved[0] with { Path = "accounts/private.db", Usage = "shared" }]).Single(r => r.Path == "accounts/private.db").Usage == "exclude", "import cannot override mandatory exclusions");
        var migrated = approved.Select(r => r with { Usage = "solo" }).ToList();
        Check(ContentDecisions.Reconcile(baseline, candidate, migrated).Where(r => SafePaths.Excluded(r.Path) == null).All(r => r.Usage == "shared"), "old solo decisions migrate to unified full patch");
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<List<ContentRule>>(Json.Bytes(approved), Json.Options)!;
        Check(roundTrip.SequenceEqual(approved), "decision export preserves content binding");
        var legacy = approved.Single(r => r.Path == "data/a") with { Reason = "Inclus dans le patch complet" };
        Check(ContentDecisions.FirstReason(legacy) == "Décision antérieure", "legacy generic reason does not invent manual origin");
        var manual = approved.Single(r => r.Path == "data/a") with { Reason = "Choix manuel" };
        var resumed = ContentDecisions.Restored(manual);
        Check(resumed.Reason == "Restauré (\"Choix manuel\")" && ContentDecisions.Restored(resumed) == resumed, "draft resume preserves first reason without nesting");
        var reused = ContentDecisions.Reconcile(baseline, candidate, [manual]).Single(r => r.Path == manual.Path);
        Check(reused.Reason == "Décision antérieure" && reused.OriginalReason == "Choix manuel", "previous decision keeps original reason separately");
        Check(ContentDecisions.Restored(reused).Reason == resumed.Reason, "resume after reuse restores the first validation reason");
        Check(System.Text.Json.JsonSerializer.Deserialize<ContentRule>(Json.Bytes(resumed), Json.Options) == resumed, "reason lineage survives serialization");
        return checks;
    }
}
