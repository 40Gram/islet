namespace NetBond.Client;

/// <summary>
/// The window is built in code with sizes in pixels for a 100% screen. On laptops with 125–200%
/// scaling the text gets bigger but the boxes do not, so numbers and keys get cut off.
/// This scales every fixed size by the screen's DPI and keeps the last list column filling the list.
/// </summary>
static class Dpi
{
    public static void Apply(Control root, float f)
    {
        if (Math.Abs(f - 1f) < 0.01f) return;
        Walk(root, f);
    }

    static void Walk(Control c, float f)
    {
        if (c is Form form)
        {
            if (form.MinimumSize != Size.Empty) form.MinimumSize = S(form.MinimumSize, f);
        }
        else
        {
            bool fixedWidth = !c.AutoSize && c.Dock == DockStyle.None
                && c is TextBox or NumericUpDown or ComboBox or Button or Label;
            if (fixedWidth) c.Size = S(c.Size, f);
            if (c.MinimumSize != Size.Empty) c.MinimumSize = S(c.MinimumSize, f);
            if (c is Label l && l.MaximumSize.Width > 0) l.MaximumSize = new Size((int)(l.MaximumSize.Width * f), l.MaximumSize.Height);
            if (c is Label or Button && c.Padding != Padding.Empty) c.Padding = P(c.Padding, f);
            if (c.Parent is not (FlowLayoutPanel or TableLayoutPanel) && c.Dock == DockStyle.None && c.Location != Point.Empty)
                c.Location = new Point((int)(c.Left * f), (int)(c.Top * f));
        }
        if (c is ListView lv)
            foreach (ColumnHeader h in lv.Columns) h.Width = (int)(h.Width * f);
        foreach (Control ch in c.Controls) Walk(ch, f);
    }

    /// <summary>The last column takes the rest of the list's width, so long text (keys) is not cut off.</summary>
    public static void FillLastColumn(ListView lv)
    {
        void Fit()
        {
            if (lv.Columns.Count == 0 || lv.ClientSize.Width <= 0) return;
            int others = 0;
            for (int i = 0; i < lv.Columns.Count - 1; i++) others += lv.Columns[i].Width;
            var last = lv.Columns[^1];
            int min = TextRenderer.MeasureText(last.Text, lv.Font).Width + 16;
            last.Width = Math.Max(min, lv.ClientSize.Width - others - 2);
        }
        lv.Resize += (_, _) => Fit();
        lv.HandleCreated += (_, _) => Fit();
        lv.ColumnWidthChanged += (_, e) => { if (e.ColumnIndex < lv.Columns.Count - 1) Fit(); };
    }

    static Size S(Size s, float f) => new((int)(s.Width * f), (int)(s.Height * f));
    static Padding P(Padding p, float f) => new((int)(p.Left * f), (int)(p.Top * f), (int)(p.Right * f), (int)(p.Bottom * f));
}
