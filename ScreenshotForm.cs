using System;
using System.Drawing;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

/// Снимок прямоугольной области (все мониторы). Результат идёт только в буфер обмена, на диск ничего не пишется.
public class ScreenshotForm : Forms.Form
{
    readonly Bitmap shot;
    Point a, b;
    bool drag;
    public bool Copied;
    public Bitmap? Result;
    public Color? Picked;
    readonly bool copy, pick;

    public ScreenshotForm(bool copyToClipboard = true, bool pickColor = false)
    {
        copy = copyToClipboard; pick = pickColor;
        var vs = Forms.SystemInformation.VirtualScreen;
        AutoScaleMode = Forms.AutoScaleMode.None; FormBorderStyle = Forms.FormBorderStyle.None;
        StartPosition = Forms.FormStartPosition.Manual; Bounds = vs; TopMost = true; ShowInTaskbar = false;
        DoubleBuffered = true; Cursor = Forms.Cursors.Cross;
        shot = new Bitmap(vs.Width, vs.Height);
        using var g = Graphics.FromImage(shot);
        g.CopyFromScreen(vs.Location, Point.Empty, vs.Size);
    }

    Rectangle Sel => Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));

    protected override void OnPaint(Forms.PaintEventArgs e)
    {
        var g = e.Graphics;
        g.DrawImage(shot, 0, 0);
        using var dim = new SolidBrush(Color.FromArgb(120, 0, 0, 0));
        g.FillRectangle(dim, ClientRectangle);
        var r = Sel;
        if (drag && r.Width > 0 && r.Height > 0)
        {
            g.DrawImage(shot, r, r, GraphicsUnit.Pixel);
            using var pen = new Pen(Color.FromArgb(143, 168, 255), 2);
            g.DrawRectangle(pen, r);
        }
    }

    protected override void OnMouseDown(Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Right) { Close(); return; }
        if (pick) { Picked = shot.GetPixel(Math.Clamp(e.X, 0, shot.Width - 1), Math.Clamp(e.Y, 0, shot.Height - 1)); Close(); return; }
        a = b = e.Location; drag = true; Invalidate();
    }
    protected override void OnMouseMove(Forms.MouseEventArgs e) { if (drag) { b = e.Location; Invalidate(); } }
    protected override void OnMouseUp(Forms.MouseEventArgs e)
    {
        if (!drag) return;
        drag = false; b = e.Location;
        var r = Rectangle.Intersect(Sel, new Rectangle(Point.Empty, shot.Size));
        if (r.Width > 3 && r.Height > 3)
        {
            Result = shot.Clone(r, shot.PixelFormat);
            if (copy) { try { Forms.Clipboard.SetImage(Result); Copied = true; } catch { } }
        }
        Close();
    }
    protected override bool ProcessCmdKey(ref Forms.Message m, Forms.Keys k)
    {
        if (k == Forms.Keys.Escape) { Close(); return true; }
        return base.ProcessCmdKey(ref m, k);
    }
    protected override void Dispose(bool d) { if (d) shot.Dispose(); base.Dispose(d); }
}
