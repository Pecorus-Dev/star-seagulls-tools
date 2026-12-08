namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private Control? modifiedSourceGroup;
    private readonly Label sourceRefreshDate = new() { AutoSize = true, Padding = new(8, 6, 0, 0), Text = "Dernière actualisation : aucune dans cette session" };
    private string PatchActivityName => "Patch " + (draft.Release?.Release.Tag ?? (string.IsNullOrWhiteSpace(fields["version"].Text) ? "local" : fields["version"].Text));
    private void UpdateSourceMetadata()
    {
        if (refreshed != null) sourceRefreshDate.Text = "Dernière actualisation : " + refreshed.At.LocalDateTime.ToString("g");
        sourceRefreshDate.Visible = NeedsRepository;
        var baselines = baselineList.Items.Count; var baselineSuffix = baselines == 1 ? "" : "s";
        if (originalSourceGroup != null) originalSourceGroup.Text = "Original de référence" + (!BaselineFromRepository ? "" : RepositoryChoicesAvailable ? $" — {baselines} baseline{baselineSuffix} trouvée{baselineSuffix}" : " — références à actualiser");
        var count = releaseList.Items.Count; var suffix = count == 1 ? "" : "s";
        if (modifiedSourceGroup != null) modifiedSourceGroup.Text = "Version à distribuer" +
            (!CandidateFromRepository ? "" : RepositoryChoicesAvailable ? $" — {count} publication{suffix} trouvée{suffix}" : " — références à actualiser");
    }
    private void UpdateStatusVisibility() => status.Visible = status.Text.Length > 0 && status.Text != "Opération en cours…" &&
        !status.Text.StartsWith("Opération terminée", StringComparison.Ordinal) && !status.Text.StartsWith("Choix modifiés", StringComparison.Ordinal);
    private string DescribeOperation(Func<Task> action) => action.Method.Name switch
    {
        nameof(Advance) => WorkflowStep switch { 0 => "Validation de l'origine des sources", 1 => "Connexion et chargement des références Forgejo", 2 => "Contrôle des sources sélectionnées", 3 => "Validation du contenu du patch", 4 => "Validation de la version et des notes", _ => "Préparation du paquet" },
        nameof(RefreshForgejo) => "Actualisation des publications et références Forgejo",
        nameof(InitializeRepositorySelection) => "Connexion Forgejo et lecture des dépôts accessibles",
        nameof(ValidateGameRepository) => "Validation du dépôt et chargement des versions",
        nameof(ConfigureForgejo) => "Configuration de la connexion Forgejo",
        nameof(Analyze) => "Vérification du contenu du patch",
        nameof(Prepare) => "Préparation du paquet",
        _ => "Traitement demandé"
    };
}
