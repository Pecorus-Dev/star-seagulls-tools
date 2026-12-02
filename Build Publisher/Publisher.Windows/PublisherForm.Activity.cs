using System.Diagnostics;

namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private sealed class ActivityProgress(Action<string> report) : IProgress<string> { public void Report(string value) => report(value); }
    private readonly ProgressBar operationProgress = new() { Width = 160, Height = 18, Style = ProgressBarStyle.Continuous, AccessibleName = "Activité en cours" };
    private readonly Label operationPhase = new() { AutoSize = true, Text = "Prêt.", MaximumSize = new(1150, 0) };
    private readonly TextBox operationLog = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Dock = DockStyle.Top, Height = 110, Visible = false, AccessibleName = "Journal d'activité en direct" };
    private readonly Button activityToggle = new() { AutoSize = true, Text = "Afficher le journal" };
    private readonly System.Windows.Forms.Timer activityTimer = new() { Interval = 250 };
    private readonly Stopwatch operationWatch = new();
    private readonly Queue<string> activityLines = new();
    private string? pendingActivity;
    private string currentPhase = "Prêt.";
    private int activityTicks;
    private Control ActivityPanel()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
        var line = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true };
        line.Controls.Add(operationProgress); line.Controls.Add(operationPhase);
        activityToggle.Click += (_, _) => { operationLog.Visible = !operationLog.Visible; activityToggle.Text = operationLog.Visible ? "Masquer le journal" : "Afficher le journal"; };
        line.Controls.Add(activityToggle); panel.Controls.Add(line); panel.Controls.Add(operationLog);
        activityTimer.Tick += (_, _) =>
        {
            activityTicks++;
            var message = Interlocked.Exchange(ref pendingActivity, null); if (message != null) Activity(message);
            operationPhase.Text = currentPhase + (busy ? $" — {operationWatch.Elapsed:mm\\:ss}" : "");
        };
        FormClosed += (_, _) => activityTimer.Dispose();
        return panel;
    }
    // File-level notifications are sampled by the UI timer: no thousands of queued UI callbacks.
    private void Activity(string message)
    {
        if (InvokeRequired) { Interlocked.Exchange(ref pendingActivity, message); return; }
        Interlocked.Exchange(ref pendingActivity, null);
        currentPhase = message; operationPhase.Text = message;
        var entry = $"[{DateTime.Now:HH:mm:ss}] {message}";
        activityLines.Enqueue(entry); while (activityLines.Count > 200) activityLines.Dequeue();
        operationLog.Text = string.Join(Environment.NewLine, activityLines); operationLog.SelectionStart = operationLog.TextLength; operationLog.ScrollToCaret();
    }
    private async Task<Snapshot> InspectWithActivity(IContentSource source, string reference, string role)
    {
        Activity("Vérification des fichiers : " + role);
        return await Task.Run(() => source.Inspect(reference, path => Activity(role + " : " + path)), cancellation.Token);
    }
    private async Task VerifyActivityFeedback()
    {
        var startTicks = activityTicks;
        activityToggle.PerformClick(); if (!operationLog.Visible) throw new Exception("Le journal doit être ouvrable.");
        await Run(async () =>
        {
            Activity("Test de réactivité");
            await Task.Run(() => { Activity("Traitement en arrière-plan"); Thread.Sleep(650); });
            if (activityTicks <= startTicks || operationProgress.Style != ProgressBarStyle.Marquee || !busy) throw new Exception("Le suivi doit rester actif pendant le travail.");
            using var picture = new Bitmap(Width, Height); DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "activity-live.png"));
        });
        if (busy || operationProgress.Style == ProgressBarStyle.Marquee || !operationLog.Text.Contains("Test de réactivité") || !operationLog.Text.Contains("Traitement en arrière-plan")) throw new Exception("Journal en direct ou fin d'opération incorrects.");
        activityToggle.PerformClick(); if (operationLog.Visible) throw new Exception("Le journal doit pouvoir être replié.");
    }
}
