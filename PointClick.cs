using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using Forms = System.Windows.Forms;

namespace DynamicIsland;

/// Клик в заданную точку экрана по клавише.
public class PointClick
{
    public string Name { get; set; } = "";
    public string Hotkey { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    /// После клика вернуть курсор туда, где он был.
    public bool ReturnCursor { get; set; } = true;
}

public static class PointClicker
{
    /// Левый клик в точке (координаты экрана в пикселях). Работает в фоне, чтобы не тормозить панель.
    public static void Click(PointClick p) => Task.Run(() =>
    {
        try
        {
            var back = Forms.Cursor.Position;
            InputSim.SetCursorPos(p.X, p.Y);
            Thread.Sleep(15);                          // игре и окну нужно заметить, что курсор переехал
            InputSim.Mouse("Left", true);
            Thread.Sleep(15);
            InputSim.Mouse("Left", false);
            if (p.ReturnCursor) { Thread.Sleep(15); InputSim.SetCursorPos(back.X, back.Y); }
        }
        catch { }
    });

    /// Полупрозрачный слой на все мониторы: щёлкните в нужное место — вернёт координаты. Esc — отмена.
    public static Point? Pick()
    {
        Point? res = null;
        var vs = Forms.SystemInformation.VirtualScreen;
        using var f = new Forms.Form
        {
            FormBorderStyle = Forms.FormBorderStyle.None, StartPosition = Forms.FormStartPosition.Manual,
            AutoScaleMode = Forms.AutoScaleMode.None, Bounds = vs, TopMost = true, ShowInTaskbar = false,
            BackColor = Color.Black, Opacity = 0.3, Cursor = Forms.Cursors.Cross, KeyPreview = true
        };
        var tip = new Forms.Label
        {
            Text = "Щёлкните туда, куда должна нажимать клавиша.   Esc — отмена",
            AutoSize = true, ForeColor = Color.White, BackColor = Color.FromArgb(40, 40, 48),
            Font = new Font("Segoe UI", 14), Padding = new Forms.Padding(14, 8, 14, 8)
        };
        f.Controls.Add(tip);
        f.Shown += (_, _) =>
        {
            var prim = Forms.Screen.PrimaryScreen!.Bounds;
            tip.Location = new Point(prim.Left - vs.Left + (prim.Width - tip.Width) / 2, prim.Top - vs.Top + 60);
            f.Activate();
        };
        void Take() { res = Forms.Cursor.Position; f.Close(); }
        f.MouseDown += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Take(); else f.Close(); };
        tip.MouseDown += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Take(); else f.Close(); };
        f.KeyDown += (_, e) => { if (e.KeyCode == Forms.Keys.Escape) f.Close(); };
        f.ShowDialog();
        return res;
    }
}
