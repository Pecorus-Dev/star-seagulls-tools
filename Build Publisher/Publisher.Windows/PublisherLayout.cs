namespace StarSeagulls.Publisher.Windows;

internal sealed class PublisherScrollPage : Panel
{
    public PublisherScrollPage() { AutoScroll = true; AutoScrollMargin = new(0, 12); }
    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (e.Control != null) Track(e.Control);
    }
    private void Track(Control control)
    {
        control.Enter += (_, _) =>
        {
            if (!IsHandleCreated || IsDisposed || MouseButtons != MouseButtons.None) return;
            // ContainerControl can reset scrolling while it activates a child. Follow the settled focus.
            BeginInvoke(() =>
            {
                if (IsDisposed || control.IsDisposed || MouseButtons != MouseButtons.None || !control.Visible || !control.ContainsFocus && FindForm()?.ActiveControl != control) return;
                RevealControl(control);
            });
        };
        control.ControlAdded += (_, e) => { if (e.Control != null) Track(e.Control); };
        foreach (Control child in control.Controls) Track(child);
    }
    internal void RevealControl(Control control)
    {
        var bounds = new Rectangle(PointToClient(control.PointToScreen(Point.Empty)), control.Size);
        if (ClientRectangle.Contains(bounds)) return;
        var target = control;
        if (control.Parent is TableLayoutPanel table)
        {
            var row = table.GetRow(control);
            target = table.Controls.Cast<Control>().Where(c => table.GetRow(c) == row).OrderByDescending(c => c.Height).FirstOrDefault() ?? control;
        }
        ScrollControlIntoView(target.Height <= ClientSize.Height ? target : control);
    }
}

// Native combo boxes enforce their font-dependent height after the table measures them.
// Recenter the actual height, rather than retaining the table's stale preferred-height offset.
internal sealed class CenteredControlRow : TableLayoutPanel
{
    private bool centering;
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (centering) return;
        centering = true;
        try
        {
            foreach (Control child in Controls)
                child.Top = Padding.Top + Math.Max(0, (ClientSize.Height - Padding.Vertical - child.Height) / 2);
        }
        finally { centering = false; }
    }
}

// Explicit rows preserve insertion order even when docking changes the native control order.
internal sealed class PublisherStack : TableLayoutPanel
{
    private int nextRow;
    public PublisherStack()
    {
        Dock = DockStyle.Top; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink; ColumnCount = 1; RowCount = 0;
        ColumnStyles.Add(new(SizeType.Percent, 100));
    }
    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (e.Control == null) return;
        var row = nextRow++; RowCount = nextRow; RowStyles.Add(new(SizeType.AutoSize));
        SetCellPosition(e.Control, new(0, row));
        if (e.Control is not SourceModeSelector) e.Control.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
    }
}

// Keep readable page widths on wide monitors; tables still use the available page area.
internal sealed class PublisherWorkspace : Panel
{
    private bool arranging;
    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (e.Control is not Panel page) return;
        page.Dock = DockStyle.None;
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
            foreach (Control page in Controls) page.Bounds = new((ClientSize.Width - width) / 2, 0, width, ClientSize.Height);
        }
        finally { arranging = false; }
    }
}
