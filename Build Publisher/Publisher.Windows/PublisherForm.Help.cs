namespace StarSeagulls.Publisher.Windows;

public sealed partial class PublisherForm
{
    private readonly Dictionary<int, string> stepHelp = [];
    private readonly Label headingHelp = Hint("");
    private void SetStepHelp(int step, string text) => stepHelp[step] = text;
    private Control HeadingPanel()
    {
        heading.Dock = DockStyle.None;
        var line = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = false };
        line.Controls.Add(heading); line.Controls.Add(headingHelp); return line;
    }
    private static Label Hint(string text)
    {
        var help = new HelpMarker { Text = "?", AutoSize = true, ForeColor = SystemColors.HotTrack, Cursor = Cursors.Help, AccessibleName = "Aide", Margin = new(3, 8, 3, 0) };
        var tip = new ToolTip { AutoPopDelay = 15000, InitialDelay = 350, ReshowDelay = 100, ShowAlways = true };
        help.Tag = tip; SetHelpText(help, text);
        void Show() { if (help.AccessibleDescription is { Length: > 0 } message) tip.Show(message, help, new Point(0, help.Height + 4), 15000); }
        help.Enter += (_, _) => Show(); help.Leave += (_, _) => tip.Hide(help); help.MouseLeave += (_, _) => tip.Hide(help); help.Click += (_, _) => Show();
        help.KeyDown += (_, e) => { if (e.KeyCode is Keys.Enter or Keys.Space) { Show(); e.Handled = true; e.SuppressKeyPress = true; } };
        help.Disposed += (_, _) => tip.Dispose(); return help;
    }
    private static void SetHelpText(Label help, string text)
    {
        if (help.AccessibleDescription == text) return;
        help.AccessibleDescription = text; help.Visible = text.Length > 0;
        if (help.Tag is ToolTip tip) { tip.Hide(help); tip.SetToolTip(help, text); }
    }
    private static Control WithHelp(Control element, string text)
    {
        var line = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Top, WrapContents = false };
        line.Controls.Add(element); line.Controls.Add(Hint(text)); return line;
    }
    private static Control HelpCaption(string title, string text) => WithHelp(new Label { Text = title, AutoSize = true, Margin = new(0, 8, 0, 0) }, text);
}

internal sealed class HelpMarker : Label
{
    public HelpMarker() { SetStyle(ControlStyles.Selectable, true); TabStop = true; }
}
