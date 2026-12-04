namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private async Task VerifyAuditPresentation()
    {
        void Check(bool valid, string message) { if (!valid) throw new Exception(message); }
        void Capture(string name) { PerformLayout(); using var picture = new Bitmap(Width, Height); DrawToBitmap(picture, new(0, 0, Width, Height)); picture.Save(Path.Combine(store.Directory, name + ".png")); }
        Check(draft.ReportVerified && analysis != null, "La recette IHM nécessite un rapport vérifié.");
        Check(reportState.Text.StartsWith("Vérification réussie") && reportGrid.Columns.Count == 4 && reportGrid.Columns[0].HeaderText == "Fichier", "Le rapport doit donner son état et des colonnes explicites en français.");
        var differences = analysis!.Report.Differences;
        Check(reportRows.Count == differences.Count(d => d.Status != "excluded"), "La vue de travail doit conserver les opérations utiles et masquer les exclusions.");
        reportExclusions.Checked = true;
        Check(reportRows.Count == differences.Count, "Les exclusions doivent rester consultables dans la vue complète.");
        reportExclusions.Checked = false;
        var detail = new ReportDisplay(new("data/long/chemin-complet.pak", "replace", "shared", 7041118, new string('a', 64), "Choix manuel"));
        Check(detail.Action == "Remplacer" && ReportDetailText(detail).Contains(detail.Path) && ReportDetailText(detail).Contains(detail.Source.Sha256!) && ReportDetailText(detail).Contains(7041118L.ToString("N0")), "Les détails doivent préserver chemin, empreinte et taille exacte, sans altérer les données techniques.");
        reportChecking = true; RenderReportState(); Check(reportState.Text.StartsWith("Vérification en cours"), "L'état en cours doit remplacer le résultat précédent.");
        reportChecking = false; reportFailure = "Blocage de fixture"; RenderReportState(); Check(reportState.Text.Contains("Blocage de fixture"), "Un contrôle bloqué doit afficher sa cause.");
        reportFailure = null; RenderReportState();
        Capture("audit-report-ready");
        var saved = draft.Capture(); var initialSize = Size; var initialJournal = workSplit.Panel2Collapsed;
        var advanced = fields["output"].Parent!; var wasVisible = advanced.Visible;
        try
        {
            draft.Go(2); Render(); advanced.Visible = true;
            Size = MinimumSize; PerformLayout(); if (workSplit.Panel2Collapsed) ToggleJournal();
            foreach (var size in new[] { new Size(Math.Max(Width, 2800), Math.Max(Height, 1600)), MinimumSize })
            {
                Size = size; PerformLayout(); pages[4].PerformLayout(); fields["version"].Select(); fields["output"].Select();
                await Task.Delay(20);
                // A hidden test window cannot acquire native focus reliably. Exercise the same reveal path directly.
                ((PublisherScrollPage)pages[4]).RevealControl(fields["output"]);
                var location = pages[4].PointToClient(fields["output"].PointToScreen(Point.Empty));
                Capture("audit-version-details-current");
                Check(pages[4].ClientRectangle.Contains(new Rectangle(location, fields["output"].Size)), $"Le dossier des paquets doit être atteignable après sélection clavier, même avec le journal ouvert. Champ {location}/{fields["output"].Size}, zone {pages[4].ClientSize}, défilement {pages[4].AutoScrollPosition}.");
            }
            Capture("audit-version-details-narrow");
            Check(crumbs.Where(c => c.Visible).Select(c => c.Top).Distinct().Count() == 1, "Le bandeau compact ne doit pas isoler une étape sur une seconde ligne.");
            draft.Go(3); Render();
            reportGrid.Select(); await Task.Delay(20); ((PublisherScrollPage)pages[5]).RevealControl(reportGrid);
            Check(reportGrid.Width <= pages[5].ClientSize.Width && reportGrid.Columns.Cast<DataGridViewColumn>().Sum(c => c.Width) <= reportGrid.ClientSize.Width, "Le rapport doit rester lisible sans défilement horizontal en fenêtre normale.");
            Check(reportGrid.Height >= reportGrid.Font.Height * 3, "Le rapport doit conserver des lignes lisibles même avec le journal ouvert.");
            Capture("audit-report-narrow");
        }
        finally
        {
            advanced.Visible = wasVisible; if (workSplit.Panel2Collapsed != initialJournal) ToggleJournal(); Size = initialSize; draft.Go(saved.Step); Render();
        }
        var logCount = activityLines.Count; var elapsed = operationWatch.Elapsed;
        await DialogAction(() => { using var dialog = new InterfaceSettingsForm(); dialog.Shown += (_, _) => dialog.Close(); dialog.ShowDialog(this); return Task.CompletedTask; });
        Check(!busy && !operationWatch.IsRunning && operationWatch.Elapsed == elapsed && activityLines.Count == logCount, "Consulter les réglages ne doit pas créer de fausse activité.");
        var resume = ResumeSummary(saved, new DateTime(2026, 12, 3, 10, 30, 0));
        Check(resume.Contains(fields["version"].Text) && resume.Contains("Étape enregistrée") && resume.Contains("Enregistrée le"), "La reprise doit présenter le brouillon sans accès réseau.");
        Check(ContentCountText(0, 0, 0, 0, 0).StartsWith("0 fichier coché") && ContentCountText(1, 1, 1, 0, 0).StartsWith("1 fichier coché") && ContentCountText(2, 2, 2, 0, 0).StartsWith("2 fichiers cochés"), "Les compteurs doivent s'accorder à zéro, un et plusieurs éléments.");
    }
    private async Task VerifyRetainedPackageContext(string directory)
    {
        var snapshot = draft.Capture(); var notes = fields["notesText"].Text; var rules = Json.Hash(Json.Bytes(Rules()));
        ShowSavedPackage(PackageVerifier.Verify(directory), directory); Render();
        if (next.Visible || previous.Visible || !returnToDraft.Visible) throw new Exception("Un paquet conservé doit proposer uniquement Retour à la préparation.");
        await Advance(); NavigateWorkflow(0);
        if (!viewingSavedPackage || draft.Step != snapshot.Step || fields["notesText"].Text != notes || Json.Hash(Json.Bytes(Rules())) != rules) throw new Exception("Consulter un paquet ne doit pas avancer ou modifier le brouillon.");
        returnToDraft.PerformClick();
        if (viewingSavedPackage || draft.Step != snapshot.Step || fields["notesText"].Text != notes || draft.Sources != snapshot.Sources || Json.Hash(Json.Bytes(Rules())) != rules) throw new Exception("Le retour doit conserver exactement le contexte du brouillon.");
    }
    private void VerifyPairedPackageContexts(PatchManifest manifest)
    {
        var originalDraft = draft; var originalView = draftPackageView;
        if (originalView == null || originalDraft.Sources == null) throw new Exception("Paquet de préparation nécessaire à la recette de contexte.");
        var hashA = new string('a', 64); var hashB = new string('b', 64);
        var normal = manifest with { Version = "context-normal", Experiment = null };
        var experiment = manifest with { Version = "context-private", Experiment = new("unverified", new("fixture", "base", hashA), new("fixture", "candidate", hashB), "Essai synthétique non publiable") };
        try
        {
            foreach (var privateDraft in new[] { false, true })
            {
                draft = new(); draft.Pin(originalDraft.Sources); draft.ContentReady(); draft.VersionReady(); draft.Verified();
                var a = new PackageView(privateDraft ? experiment : normal, Path.Combine(store.Directory, "context-A"), hashA);
                var b = new PackageView(privateDraft ? normal : experiment, Path.Combine(store.Directory, "context-B"), hashB);
                draft.Prepared(a.Directory, a.ManifestSha256); draftPackageView = a; SelectPackageView(a, false); Render();
                var expectedSummary = packageSummary.Text; var expectedTitle = packageHeadline.Text;
                var expectedBeta = beta.Enabled; var expectedStable = stable.Enabled; var expectedAdoption = packageRequiresSourceAdoption;
                SelectPackageView(b, true); Render(); ReturnToDraft(); NavigateWorkflow(5); NavigateWorkflow(6);
                if (packageDirectory != a.Directory || packageSummary.Text != expectedSummary || packageHeadline.Text != expectedTitle || packageIsExperiment != privateDraft || packageRequiresSourceAdoption != expectedAdoption || beta.Enabled != expectedBeta || stable.Enabled != expectedStable)
                    throw new Exception("Le retour doit restaurer ensemble identité, résumé, statut et actions du paquet A dans les deux sens normal/privé.");
                draft.Changed(2); SelectPackageView(b, true); ReturnToDraft();
                if (packageDirectory != null || beta.Enabled || stable.Enabled || packageSummary.Text.Contains(b.Manifest.Version) || !packageHeadline.Text.StartsWith("Aucun paquet"))
                    throw new Exception("Un brouillon sans paquet correspondant ne doit conserver aucune identité du paquet consulté.");
            }
        }
        finally { draft = originalDraft; draftPackageView = originalView; SelectPackageView(originalView, false); Render(); }
    }
    internal void PrepareInteractionReview(string session)
    {
        if (!smokeTest) throw new PublisherException("Recette d'interaction réservée aux fixtures.");
        Defaults(); var request = Json.Read<BuildRequest>(session); LoadRequest(request); var source = new GitSource(request.Repository);
        draft.Pin(new(request.Repository, source.Resolve(request.BaselineRef), source.Resolve(request.CandidateRef), DateTimeOffset.UtcNow));
        draft.ContentReady(); draft.VersionReady(); draft.Go(2); sourceStage = 2; originsAccepted = true; Render();
        fields["output"].Parent!.Visible = true;
        Text = "Publisher — Recette IHM isolée";
        PerformLayout(); Hide(); Show();
    }
}
