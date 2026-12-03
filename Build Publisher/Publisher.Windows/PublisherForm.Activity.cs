using System.Diagnostics;

namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private sealed class ActivityProgress(Action<string> report) : IProgress<string> { public void Report(string value) => report(value); }
    private sealed record JournalPreferences(int Lines = 4);
    private readonly SplitContainer workSplit = new() { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, Size = new(800, 450), FixedPanel = FixedPanel.Panel2, Panel2Collapsed = true, SplitterWidth = 6, Panel1MinSize = 40 };
    private readonly Button prepareAction = new() { Text = "Préparer le paquet", AutoSize = true, Enabled = false };
    protected override Panel? FixedContentViewport => content;
    private readonly ActivityProgressBar operationProgress = new() { Dock = DockStyle.Fill, Visible = false, Style = ProgressBarStyle.Continuous, AccessibleName = "Progression de la phase" };
    private readonly Label operationPhase = new() { AutoSize = false, Dock = DockStyle.Fill, Text = "Prêt.", AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Label operationPercent = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "—" };
    private readonly Label operationElapsed = new() { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Text = "00:00" };
    private readonly TextBox operationLog = new() { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.None, AccessibleName = "Journal d'activité en direct" };
    private readonly Button activityToggle = new() { AutoSize = false, Width = 200, Height = 38, Text = "Afficher les journaux" };
    private readonly System.Windows.Forms.Timer activityTimer = new() { Interval = 250 };
    private readonly Stopwatch operationWatch = new();
    private readonly Queue<string> activityLines = new();
    private string? pendingActivity;
    private int measuredPercent = -1;
    private int journalLines = 4;
    private bool sizingJournal;
    private string currentPhase = "Prêt.";
    private int activityTicks;
    private string JournalPreferencesPath => Path.Combine(store.Directory, "journal-settings.json");
    private Control WorkArea()
    {
        // Keep the activity commands above the resizable journal and navigation below it.
        var upper = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
        upper.ColumnStyles.Add(new(SizeType.Percent, 100));
        upper.RowStyles.Add(new(SizeType.Percent, 100));
        upper.RowStyles.Add(new(SizeType.AutoSize)); upper.RowStyles.Add(new(SizeType.AutoSize)); upper.RowStyles.Add(new(SizeType.AutoSize));
        upper.Controls.Add(content, 0, 0); upper.Controls.Add(status, 0, 1); upper.Controls.Add(saveStatus, 0, 2); upper.Controls.Add(ActivityPanel(), 0, 3);
        workSplit.Panel1.Controls.Add(upper); workSplit.Panel2.Controls.Add(operationLog);
        try { if (File.Exists(JournalPreferencesPath)) journalLines = Math.Clamp(Json.Read<JournalPreferences>(JournalPreferencesPath).Lines, 4, 20); } catch { journalLines = 4; }
        workSplit.SplitterMoved += (_, _) => { LayoutJournal(); if (!sizingJournal && !workSplit.Panel2Collapsed) { journalLines = Math.Clamp(VisibleJournalLines(), 4, 20); store.Materialize("journal-settings.json", Json.Bytes(new JournalPreferences(journalLines))); } };
        workSplit.Panel2.Resize += (_, _) => LayoutJournal();
        Shown += (_, _) => LayoutJournal();
        return workSplit;
    }
    private int VisibleJournalLines() => Math.Max(1, (workSplit.Panel2.ClientSize.Height - SystemInformation.HorizontalScrollBarHeight - 4) / operationLog.Font.Height);
    private void LayoutJournal()
    {
        if (workSplit.Panel2Collapsed) return;
        var rows = VisibleJournalLines();
        operationLog.SetBounds(0, 0, workSplit.Panel2.ClientSize.Width, rows * operationLog.Font.Height + SystemInformation.HorizontalScrollBarHeight + 4);
    }
    private void ToggleJournal()
    {
        sizingJournal = true;
        workSplit.Panel2Collapsed = !workSplit.Panel2Collapsed;
        if (!workSplit.Panel2Collapsed)
        {
            sizingJournal = true;
            try
            {
                var desired = journalLines * operationLog.Font.Height + SystemInformation.HorizontalScrollBarHeight + 4;
                workSplit.SplitterDistance = Math.Max(40, workSplit.Height - desired - workSplit.SplitterWidth);
                LayoutJournal();
            }
            finally { sizingJournal = false; }
        }
        sizingJournal = false;
        activityToggle.Text = workSplit.Panel2Collapsed ? "Afficher les journaux" : "Masquer les journaux";
    }
    private Control ActivityPanel()
    {
        var panel = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 5, RowCount = 2 };
        panel.ColumnStyles.Add(new(SizeType.AutoSize)); panel.ColumnStyles.Add(new(SizeType.Absolute, 65));
        panel.ColumnStyles.Add(new(SizeType.Percent, 100)); panel.ColumnStyles.Add(new(SizeType.Absolute, 85)); panel.ColumnStyles.Add(new(SizeType.AutoSize));
        panel.RowStyles.Add(new(SizeType.AutoSize)); panel.RowStyles.Add(new(SizeType.Absolute, operationPhase.Font.Height + 4));
        var slot = new Panel { Width = 140, Height = 18, Anchor = AnchorStyles.Left }; slot.Controls.Add(operationProgress);
        panel.Controls.Add(slot, 0, 0); panel.Controls.Add(operationPercent, 1, 0); panel.Controls.Add(operationElapsed, 3, 0); panel.Controls.Add(activityToggle, 4, 0);
        void SizePercent() => panel.ColumnStyles[1].Width = TextRenderer.MeasureText("100 %", operationPercent.Font).Width + 12;
        operationPercent.FontChanged += (_, _) => SizePercent(); SizePercent();
        void SizeJournalButton()
        {
            activityToggle.Width = Math.Max(activityToggle.Width, TextRenderer.MeasureText("Masquer les journaux", activityToggle.Font).Width + 24);
            activityToggle.Height = Math.Max(activityToggle.Height, activityToggle.Font.Height + 14);
        }
        activityToggle.FontChanged += (_, _) => SizeJournalButton(); SizeJournalButton();
        panel.Controls.Add(operationPhase, 0, 1); panel.SetColumnSpan(operationPhase, 5);
        operationPhase.Visible = false;
        operationPhase.FontChanged += (_, _) => panel.RowStyles[1].Height = operationPhase.Font.Height + 4;
        activityToggle.Click += (_, _) => ToggleJournal();
        activityTimer.Tick += (_, _) => { activityTicks++; FlushActivity(); };
        FormClosed += (_, _) => activityTimer.Dispose();
        return panel;
    }
    private void FlushActivity()
    {
        var message = Interlocked.Exchange(ref pendingActivity, null); if (message != null) Activity(message);
        operationElapsed.Text = operationWatch.Elapsed.ToString(@"mm\:ss");
        var percent = Volatile.Read(ref measuredPercent);
        operationProgress.Visible = busy; operationPhase.Visible = busy;
        operationPercent.Text = !busy ? "" : percent < 0 ? "—" : percent + " %";
        operationProgress.Style = busy && percent < 0 ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
        if (percent >= 0) operationProgress.Value = Math.Clamp(percent, 0, 100);
    }
    private void Activity(string message)
    {
        if (InvokeRequired) { Interlocked.Exchange(ref pendingActivity, message); return; }
        Interlocked.Exchange(ref pendingActivity, null); currentPhase = message; operationPhase.Text = message;
        activityLines.Enqueue($"[{DateTime.Now:HH:mm:ss}] {message}"); while (activityLines.Count > 200) activityLines.Dequeue();
        operationLog.Text = string.Join(Environment.NewLine, activityLines); operationLog.SelectionStart = operationLog.TextLength; operationLog.ScrollToCaret();
    }
    private static int SourceFileCount(IContentSource source, string reference) => source switch { GitSource git => git.FileCount(reference), FrozenDirectorySource local => local.FileCount, _ => throw new PublisherException("Source de progression inconnue.") };
    private async Task<Snapshot> InspectWithActivity(IContentSource source, string reference, string role, int offset = 0, int combinedTotal = 0)
    {
        Activity("Vérification des fichiers : " + role);
        void Completed(int done, int total) => Volatile.Write(ref measuredPercent, combinedTotal > 0 ? (int)(99L * (offset + done) / combinedTotal) : total == 0 ? 100 : (int)(100L * done / total));
        if (combinedTotal > 0) Completed(0, combinedTotal); else Volatile.Write(ref measuredPercent, -1);
        return await Task.Run(() => source switch
        {
            GitSource git => git.InspectMeasured(reference, path => Activity(role + " : " + path), Completed),
            FrozenDirectorySource local => local.InspectMeasured(reference, path => Activity(role + " : " + path), Completed),
            _ => source.Inspect(reference, path => Activity(role + " : " + path))
        }, cancellation.Token);
    }
    private async Task VerifyActivityFeedback()
    {
        var startTicks = activityTicks; var buttonBounds = activityToggle.Bounds; var clockBounds = operationElapsed.Bounds;
        if (TextRenderer.MeasureText("Masquer les journaux", activityToggle.Font).Width + 12 > activityToggle.ClientSize.Width) throw new Exception("Le bouton des journaux doit afficher son libellé complet.");
        activityToggle.PerformClick(); if (workSplit.Panel2Collapsed || VisibleJournalLines() < 4) throw new Exception("Le journal doit ouvrir au moins quatre lignes entières.");
        void CheckJournalOrder()
        {
            var toggleBottom = PointToClient(activityToggle.PointToScreen(new(0, activityToggle.Height))).Y;
            var logTop = PointToClient(operationLog.PointToScreen(Point.Empty)).Y;
            var logBottom = PointToClient(operationLog.PointToScreen(new(0, operationLog.Height))).Y;
            var footerTop = PointToClient(footer.PointToScreen(Point.Empty)).Y;
            if (toggleBottom > logTop || logBottom > footerTop) throw new Exception("Le journal doit se situer entre sa commande d'affichage et la navigation.");
        }
        CheckJournalOrder();
        if (workSplit.Height > 6 * operationLog.Font.Height + SystemInformation.HorizontalScrollBarHeight + 70)
        {
            workSplit.SplitterDistance = workSplit.Height - 6 * operationLog.Font.Height - SystemInformation.HorizontalScrollBarHeight - 4 - workSplit.SplitterWidth;
            var preference = Json.Read<JournalPreferences>(JournalPreferencesPath);
            activityToggle.PerformClick(); activityToggle.PerformClick();
            if (VisibleJournalLines() != preference.Lines) throw new Exception("La hauteur du journal n'est pas mémorisée.");
            CheckJournalOrder();
        }
        await Run(async () =>
        {
            Activity("Test de réactivité");
            await Task.Run(() => { Activity("Traitement en arrière-plan"); Thread.Sleep(650); });
            if (activityTicks <= startTicks || operationProgress.Style != ProgressBarStyle.Marquee || !busy) throw new Exception("Le suivi doit rester actif pendant le travail.");
            Activity(new string('x', 220)); PerformLayout();
            if (activityToggle.Bounds != buttonBounds || operationElapsed.Bounds != clockBounds) throw new Exception("Les commandes de suivi doivent rester fixes.");
            Volatile.Write(ref measuredPercent, 37); FlushActivity();
            if (operationPercent.Text != "37 %" || operationProgress.Value != 37) throw new Exception("Pourcentage mesuré incorrect.");
            if (TextRenderer.MeasureText("100 %", operationPercent.Font).Width > operationPercent.ClientSize.Width) throw new Exception("Le pourcentage doit rester lisible en entier à cette taille de lecture.");
            if (!operationProgress.Visible || operationProgress.IsAnimating || operationProgress.FillPixels != (int)Math.Round((operationProgress.ClientSize.Width - 2) * 0.37)) throw new Exception("Le remplissage doit représenter le pourcentage sans animation.");
            using (var fillImage = new Bitmap(operationProgress.Width, operationProgress.Height))
            {
                operationProgress.DrawToBitmap(fillImage, operationProgress.ClientRectangle);
                var middle = operationProgress.Height / 2;
                if (fillImage.GetPixel(Math.Max(1, operationProgress.FillPixels / 2), middle).ToArgb() != SystemColors.Highlight.ToArgb() || fillImage.GetPixel(operationProgress.Width - 3, middle).ToArgb() == SystemColors.Highlight.ToArgb()) throw new Exception("Le dessin de la barre ne suit pas la valeur.");
            }
            var last = operationLog.GetFirstCharIndexFromLine(operationLog.Lines.Length - 1);
            if (operationLog.GetPositionFromCharIndex(last).Y + operationLog.Font.Height > operationLog.ClientSize.Height) throw new Exception("La dernière ligne du journal est coupée.");
            using var picture = new Bitmap(Width, Height); DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, "activity-live.png"));
        });
        if (busy || !operationLog.Text.Contains("Traitement en arrière-plan")) throw new Exception("Journal en direct incorrect.");
        if (operationProgress.Visible || operationProgress.IsAnimating) throw new Exception("La barre doit disparaître et arrêter son animation après l'opération.");
        activityToggle.PerformClick(); if (!workSplit.Panel2Collapsed) throw new Exception("Le journal doit pouvoir être replié.");
        if (previous.Text != "Précédent" || next.Text != "Suivant" || previous.Left >= next.Left || footer.Bottom > ClientSize.Height) throw new Exception("Navigation fixe incorrecte.");
    }
}
