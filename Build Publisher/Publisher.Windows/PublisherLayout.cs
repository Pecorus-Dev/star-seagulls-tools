namespace StarSeagulls.Publisher.Windows;

// Keep readable page widths on wide monitors; tables still use the available page area.
internal sealed class PublisherWorkspace : Panel
{
    private bool arranging;
    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (e.Control is not Panel page) return;
        page.Dock = DockStyle.None;
        page.Layout += (_, _) => CenterStack(page);
    }
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (arranging) return;
        arranging = true;
        try
        {
            var maximum = (int)Math.Round(1240 * DeviceDpi / 96d * InterfaceScale.CurrentPercent / 100d);
            var width = Math.Min(ClientSize.Width, maximum);
            foreach (Control page in Controls) { page.Bounds = new((ClientSize.Width - width) / 2, 0, width, ClientSize.Height); if (page is Panel panel) CenterStack(panel); }
        }
        finally { arranging = false; }
    }
    private static void CenterStack(Panel page)
    {
        if (page.Controls.Count != 1 || page.Controls[0] is not FlowLayoutPanel { AutoSize: true } stack) return;
        stack.Dock = DockStyle.None;
        var horizontalOffset = stack.Width > page.ClientSize.Width ? page.AutoScrollPosition.X : 0;
        var target = new Point(Math.Max(0, (page.ClientSize.Width - stack.Width) / 2) + horizontalOffset, page.AutoScrollPosition.Y);
        if (stack.Location != target) stack.Location = target;
    }
}
