namespace StarSeagulls.Publisher.Windows;

internal static class InterfaceScaleChecks
{
    internal static void Run(PublisherForm owner, string directory)
    {
        var current = InterfaceScale.CurrentPercent;
        InterfaceScale.Save(175);
        if (InterfaceScale.Load(InterfaceScale.SettingsFile).ScalePercent != 175 || InterfaceScale.CurrentPercent != current) throw new Exception("Le réglage doit être mémorisé sans changer l'interface en cours.");
        File.WriteAllText(InterfaceScale.SettingsFile, "{\"scalePercent\":9999}");
        if (InterfaceScale.Load(InterfaceScale.SettingsFile).ScalePercent != 100) throw new Exception("Taille invalide non neutralisée.");
        File.WriteAllText(InterfaceScale.SettingsFile, "interrupted settings");
        if (InterfaceScale.Load(InterfaceScale.SettingsFile).ScalePercent != 100) throw new Exception("Réglages interrompus non neutralisés.");
        InterfaceScale.Save(current);
        if (owner.Font.SizeInPoints < 8 * current / 100f) throw new Exception("Texte principal non agrandi.");
        if (current != 100 && owner.ReadingViewport == null) throw new Exception("Défilement absent pour interface agrandie.");
        using var display = new InterfaceSettingsForm(); display.Show(owner); display.PerformLayout();
        try { display.VerifyLargePreviewFeedback(); } finally { InterfaceScale.Save(current); }
        Capture(display, Path.Combine(directory, "interface-settings.fixture.png")); display.Close();
        using var connection = new ForgejoSettingsForm(Path.Combine(directory, "synthetic-forgejo.json")); connection.Show(owner); connection.PerformLayout();
        if (connection.Font.SizeInPoints < 8 * current / 100f) throw new Exception("Fenêtre de connexion non agrandie.");
        Capture(connection, Path.Combine(directory, "interface-forgejo.fixture.png")); connection.Close();
        Capture(owner, Path.Combine(directory, "interface-main.fixture.png"));
    }
    private static void Capture(Form form, string path) { using var image = new Bitmap(form.Width, form.Height); form.DrawToBitmap(image, new(0, 0, form.Width, form.Height)); image.Save(path); }
}
