using System.Drawing.Drawing2D;

namespace StarSeagulls.Publisher.Windows;

// Draw a determinate fill directly; native theme sheen must not look like indeterminate progress.
internal sealed class ActivityProgressBar : Control
{
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 75 };
    private int value; private int offset; private ProgressBarStyle style;
    internal int Value { get => value; set { this.value = Math.Clamp(value, 0, 100); Invalidate(); } }
    internal ProgressBarStyle Style { get => style; set { style = value; UpdateAnimation(); Invalidate(); } }
    internal int FillPixels => (int)Math.Round(Math.Max(0, ClientSize.Width - 2) * value / 100d);
    internal bool IsAnimating => animation.Enabled;
    public ActivityProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        AccessibleRole = AccessibleRole.ProgressBar;
        animation.Tick += (_, _) => { offset = (offset + Math.Max(1, Width / 30)) % Math.Max(1, Width); Invalidate(); };
    }
    private void UpdateAnimation() { if (Visible && style == ProgressBarStyle.Marquee) animation.Start(); else animation.Stop(); }
    protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); UpdateAnimation(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var rect = ClientRectangle; if (rect.Width < 3 || rect.Height < 3) return;
        e.Graphics.FillRectangle(SystemBrushes.ControlLight, rect);
        if (style == ProgressBarStyle.Marquee)
        {
            var width = Math.Max(4, (rect.Width - 2) / 5);
            e.Graphics.FillRectangle(SystemBrushes.Highlight, 1 + offset, 1, Math.Min(width, Math.Max(0, rect.Width - 2 - offset)), rect.Height - 2);
        }
        else e.Graphics.FillRectangle(SystemBrushes.Highlight, 1, 1, FillPixels, rect.Height - 2);
        e.Graphics.DrawRectangle(SystemPens.ControlDark, 0, 0, rect.Width - 1, rect.Height - 1);
    }
    protected override void Dispose(bool disposing) { if (disposing) animation.Dispose(); base.Dispose(disposing); }
}

internal static class SelectionGlyph
{
    internal static int Side(Control control) => Math.Max(20, (int)Math.Round(20 * InterfaceScale.CurrentPercent / 100d * control.DeviceDpi / 96d));
    internal static Rectangle Bounds(Rectangle cell, int side) => new(cell.X + (cell.Width - side) / 2, cell.Y + (cell.Height - side) / 2, side, side);
    internal static void Draw(Graphics graphics, Rectangle rect, CheckState state, bool enabled)
    {
        var active = enabled ? SystemColors.Highlight : SystemColors.GrayText;
        using var fill = new SolidBrush(state == CheckState.Unchecked ? SystemColors.Window : active);
        using var border = new Pen(enabled ? SystemColors.ControlDarkDark : SystemColors.GrayText, Math.Max(1, rect.Width / 16f));
        graphics.FillRectangle(fill, rect); graphics.DrawRectangle(border, rect.X, rect.Y, rect.Width - 1, rect.Height - 1);
        if (state == CheckState.Unchecked) return;
        using var mark = new Pen(SystemColors.HighlightText, Math.Max(2, rect.Width / 9f)) { StartCap = LineCap.Square, EndCap = LineCap.Square };
        if (state == CheckState.Indeterminate) graphics.DrawLine(mark, rect.X + rect.Width / 4, rect.Y + rect.Height / 2, rect.Right - rect.Width / 4, rect.Y + rect.Height / 2);
        else graphics.DrawLines(mark, new Point[] {new(rect.X + rect.Width / 5, rect.Y + rect.Height / 2), new(rect.X + rect.Width * 2 / 5, rect.Y + rect.Height * 3 / 4), new(rect.X + rect.Width * 4 / 5, rect.Y + rect.Height / 4) });
    }
}

internal sealed class ScaledSquareCheckBox : CheckBox
{
    public ScaledSquareCheckBox() => SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor); var side = Math.Max(1, Math.Min(Width, Height) - 4);
        var rect = SelectionGlyph.Bounds(ClientRectangle, side); SelectionGlyph.Draw(e.Graphics, rect, CheckState, Enabled);
        if (Focused) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle);
    }
    protected override void OnCheckStateChanged(EventArgs e) { base.OnCheckStateChanged(e); Invalidate(); }
    protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
}
