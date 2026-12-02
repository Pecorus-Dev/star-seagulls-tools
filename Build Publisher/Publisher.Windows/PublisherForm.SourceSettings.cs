namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private bool baselineApprovalMissing;
    private readonly ToolStripMenuItem privateTrialItem = new("Préparer un essai privé…");
    private readonly ToolStripMenuItem sourceAdvancedMenu = new("Sources avancées");
    private void AddSourceSettings(ToolStripMenuItem parameters, ToolStripMenuItem preparation)
    {
        var storage = new ToolStripMenuItem("Stockage des sources locales…");
        storage.Click += async (_, _) => await Run(() =>
        {
            if (ConnectionLocked) throw new PublisherException("Revenez à l'origine des sources ou à la connexion avant de modifier le stockage local.");
            using var dialog = new FolderBrowserDialog { Description = "Espace privé des instantanés locaux", SelectedPath = fields["snapshotStore"].Text };
            if (dialog.ShowDialog(this) == DialogResult.OK) fields["snapshotStore"].Text = dialog.SelectedPath;
            return Task.CompletedTask;
        });
        parameters.DropDownItems.Add(storage);
        var advanced = sourceAdvancedMenu;
        void Action(string title, Func<Task> action)
        {
            var item = new ToolStripMenuItem(title); item.Click += async (_, _) => await Run(action); advanced.DropDownItems.Add(item);
        }
        Action("Importer une référence enregistrée…", ImportPublisherInput);
        Action("Préparation normale (sans attestation Steam)", UseRepositoryQualification);
        Action("Revoir un tag déplacé…", ReconfirmRelease);
        advanced.DropDownItems.Add(new ToolStripSeparator());
        privateTrialItem.Click += async (_, _) => await Run(ChooseExperiment); advanced.DropDownItems.Add(privateTrialItem);
        preparation.DropDownItems.Add(advanced);
    }
}
