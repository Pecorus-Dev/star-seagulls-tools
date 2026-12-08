using System.Text.Json;

namespace StarSeagulls.Publisher.Windows;

internal sealed record InterfacePreferences(int ScalePercent = 100);

internal static class InterfaceScale
{
    internal static readonly int[] Choices = [100, 125, 150, 175, 200, 250];
    internal static int CurrentPercent { get; private set; } = 100;
    internal static string SettingsFile { get; private set; } = "";
    internal static void Configure(string directory, int? smokePercent = null)
    {
        SettingsFile = Path.Combine(directory, "interface-settings.json");
        CurrentPercent = smokePercent ?? Load(SettingsFile).ScalePercent;
        if (!Choices.Contains(CurrentPercent)) throw new PublisherException("Taille d'interface non prise en charge.");
    }
    internal static InterfacePreferences Load(string file)
    {
        SafePaths.RejectLinks(file);
        if (!File.Exists(file)) return new();
        try { var settings = Json.Read<InterfacePreferences>(file); return Choices.Contains(settings.ScalePercent) ? settings : new(); }
        catch (Exception ex) when (ex is IOException or JsonException or PublisherException) { return new(); }
    }
    internal static void Save(int percent)
    {
        if (!Choices.Contains(percent)) throw new PublisherException("Choisissez une taille proposée.");
        SafePaths.RejectLinks(SettingsFile); Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
        var pending = SettingsFile + ".pending"; SafePaths.RejectLinks(pending);
        File.WriteAllBytes(pending, Json.Bytes(new InterfacePreferences(percent))); File.Move(pending, SettingsFile, true);
    }
}

// DPI remains managed by WinForms. This adds a separate user-selected reading scale once per window.
public class PublisherWindow : Form
{
    internal static Action<string>? StartupTrace;
    private readonly List<Font> scaledFonts = [];
    internal Panel? ReadingViewport { get; private set; }
    protected PublisherWindow() { AutoScaleMode = AutoScaleMode.Dpi; }
    protected virtual Panel? FixedContentViewport => null;
    protected override void OnLoad(EventArgs e)
    {
        StartupTrace?.Invoke("Load starting");
        try { if (InterfaceScale.CurrentPercent != 100) ApplyReadingScale(InterfaceScale.CurrentPercent / 100f); }
        catch (Exception ex) { StartupTrace?.Invoke(ex.ToString()); throw; }
        StartupTrace?.Invoke("Reading scale applied");
        base.OnLoad(e);
    }
    private void ApplyReadingScale(float factor)
    {
        static IEnumerable<Control> Descendants(Control root) { yield return root; foreach (Control child in root.Controls) foreach (var item in Descendants(child)) yield return item; }
        var controls = Descendants(this).ToList();
        // Capture every font before changing inheritance so a child's font is never multiplied twice.
        var fonts = controls.ToDictionary(c => c, c => new Font(c.Font.FontFamily, c.Font.SizeInPoints * factor, c.Font.Style, GraphicsUnit.Point));
        SuspendLayout();
        StartupTrace?.Invoke("Scale controls");
        Scale(new SizeF(factor, factor));
        StartupTrace?.Invoke("Assign fonts");
        foreach (var control in controls)
        {
            scaledFonts.Add(fonts[control]); control.Font = fonts[control];
            if (control is ComboBox combo) { combo.MinimumSize = new(combo.MinimumSize.Width, Math.Max(combo.Height, combo.PreferredHeight)); combo.DropDownWidth = (int)Math.Ceiling(combo.DropDownWidth * factor); }
            if (control is DataGridView grid) { grid.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells; grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize; foreach (DataGridViewColumn column in grid.Columns) if (column.AutoSizeMode == DataGridViewAutoSizeColumnMode.None) column.Width = (int)Math.Ceiling(column.Width * factor); }
        }
        StartupTrace?.Invoke("Fonts assigned");
        // Native ComboBox height rounds differently from TableLayoutPanel's preferred row height.
        foreach (var combo in controls.OfType<ComboBox>())
            if (combo.Parent is TableLayoutPanel table)
            {
                // Hidden wizard controls may have no computed cell yet. Use their declared row.
                var row = table.GetRow(combo);
                if (row < 0) row = table.GetPositionFromControl(combo).Row;
                if (row < 0) continue;
                while (table.RowStyles.Count <= row) table.RowStyles.Add(new(SizeType.AutoSize));
                table.RowStyles[row].SizeType = SizeType.Absolute;
                table.RowStyles[row].Height = Math.Max(combo.Height, combo.PreferredHeight) + combo.Margin.Vertical + 4;
            }
        var desiredMinimum = new Size(Math.Max(1, MinimumSize.Width - (Width - ClientSize.Width)), Math.Max(1, MinimumSize.Height - (Height - ClientSize.Height)));
        var working = Screen.FromControl(this).WorkingArea;
        MinimumSize = new(Math.Min(MinimumSize.Width, working.Width), Math.Min(MinimumSize.Height, working.Height));
        Size = new(Math.Min(Width, working.Width), Math.Min(Height, working.Height));
        if (FixedContentViewport is { } fixedContent)
        {
            // Keep navigation and operation controls outside the scrolling work area.
            ReadingViewport = fixedContent;
            foreach (var control in controls.AsEnumerable().Reverse()) control.PerformLayout();
            ResumeLayout(true); return;
        }
        // Keep the readable layout available even on a smaller monitor; scrolling is preferable to clipped actions.
        var surface = new Panel { Location = Point.Empty, Size = ClientSize, MinimumSize = desiredMinimum };
        var children = Controls.Cast<Control>().ToArray(); Controls.Clear();
        for (var i = children.Length - 1; i >= 0; i--) { surface.Controls.Add(children[i]); surface.Controls.SetChildIndex(children[i], 0); }
        ReadingViewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        ReadingViewport.Controls.Add(surface); Controls.Add(ReadingViewport);
        void Fit() { var available = ReadingViewport.ClientSize; surface.Size = new(Math.Max(desiredMinimum.Width, available.Width - (ReadingViewport.VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0)), Math.Max(desiredMinimum.Height, available.Height - (ReadingViewport.HorizontalScroll.Visible ? SystemInformation.HorizontalScrollBarHeight : 0))); }
        ReadingViewport.ClientSizeChanged += (_, _) => Fit(); Fit();
        foreach (var control in controls.AsEnumerable().Reverse()) control.PerformLayout();
        ResumeLayout(true);
    }
    protected override void Dispose(bool disposing) { base.Dispose(disposing); if (disposing) { foreach (var font in scaledFonts) font.Dispose(); scaledFonts.Clear(); } }
}

internal sealed class InterfaceSettingsForm : PublisherWindow
{
    private readonly ComboBox scale = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220 };
    private readonly Label preview = new() { AutoSize = true, Text = "Aperçu : préparation de la version et lecture des résultats", MaximumSize = new(700, 0), Padding = new(8) };
    private readonly Label feedback = new() { AutoSize = true, MaximumSize = new(700, 0) };
    private Button save = null!;
    private Font? previewFont;
    internal InterfaceSettingsForm()
    {
        Text = "Affichage et lisibilité"; Width = 900; Height = 510; MinimumSize = new(780, 460); StartPosition = FormStartPosition.CenterParent;
        var viewport = new PublisherScrollPage { Dock = DockStyle.Fill }; var root = new PublisherStack { Padding = new(20) }; viewport.Controls.Add(root);
        root.Controls.Add(new Label { AutoSize = true, MaximumSize = new(700, 0), Text = "Taille du texte et des contrôles de Publisher. Ce réglage s'ajoute à la mise à l'échelle Windows et concerne aussi les fenêtres Forgejo et SteamCMD." });
        scale.Items.AddRange(InterfaceScale.Choices.Select(p => (object)$"{p} %").ToArray()); scale.SelectedIndex = Array.IndexOf(InterfaceScale.Choices, InterfaceScale.Load(InterfaceScale.SettingsFile).ScalePercent);
        root.Controls.Add(scale); root.Controls.Add(preview);
        root.Controls.Add(new Label { AutoSize = true, MaximumSize = new(700, 0), Text = "Le choix est mémorisé sur ce poste et s'applique à la prochaine ouverture de Publisher. Fermez normalement l'application pour conserver votre préparation. Vous pouvez revenir à 100 % à tout moment." });
        var footer = new PublisherStack { Dock = DockStyle.Bottom, Padding = new(12) };
        var buttons = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        save = new Button { Text = "Enregistrer pour la prochaine ouverture", AutoSize = true }; save.Click += (_, _) => { try { InterfaceScale.Save(InterfaceScale.Choices[scale.SelectedIndex]); feedback.Text = "Taille enregistrée. Fermez puis rouvrez Publisher pour l'appliquer."; } catch (Exception ex) when (ex is IOException or PublisherException or UnauthorizedAccessException) { feedback.Text = "Réglage non enregistré : " + ex.Message; } };
        var reset = new Button { Text = "Rétablir 100 %", AutoSize = true }; reset.Click += (_, _) => scale.SelectedIndex = 0;
        var close = new Button { Text = "Fermer", AutoSize = true }; close.Click += (_, _) => Close(); buttons.Controls.Add(save); buttons.Controls.Add(reset); buttons.Controls.Add(close); footer.Controls.Add(buttons); footer.Controls.Add(feedback); Controls.Add(viewport); Controls.Add(footer);
        footer.SizeChanged += (_, _) => feedback.MaximumSize = new(Math.Max(100, footer.ClientSize.Width - footer.Padding.Horizontal), 0);
        scale.SelectedIndexChanged += (_, _) => UpdatePreview(); Shown += (_, _) => UpdatePreview();
        FormClosed += (_, _) => previewFont?.Dispose();
    }
    private void UpdatePreview() { var old = previewFont; previewFont = new Font(SystemFonts.MessageBoxFont!.FontFamily, SystemFonts.MessageBoxFont.SizeInPoints * InterfaceScale.Choices[scale.SelectedIndex] / 100f); preview.Font = previewFont; old?.Dispose(); }
    internal void VerifyLargePreviewFeedback()
    {
        scale.SelectedIndex = Array.IndexOf(InterfaceScale.Choices, 250); save.PerformClick(); PerformLayout();
        var point = PointToClient(feedback.PointToScreen(Point.Empty));
        if (!feedback.Text.StartsWith("Taille enregistrée") || !ClientRectangle.Contains(new Rectangle(point, feedback.Size))) throw new Exception("Le retour d'enregistrement doit rester visible avec un grand aperçu.");
    }
}
