using System;
using System.Drawing;
using System.Threading;
using System.Windows;
using Forms = System.Windows.Forms;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var once = new Mutex(true, "Wheeli.SingleInstance", out bool first);
        if (!first) { Console.WriteLine("already running"); return; }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        var wheel = new WheelWindow { Pretend = Array.IndexOf(args, "--pretend") >= 0 };
        var key = new HoldKey();
        key.Pressed += at => app.Dispatcher.BeginInvoke(() => wheel.Prepare(at));
        key.Opened += () => app.Dispatcher.BeginInvoke(wheel.Open);
        key.Loosened += at => app.Dispatcher.BeginInvoke(() => wheel.Loosen(at));
        key.Regripped += () => app.Dispatcher.BeginInvoke(wheel.Regrip);
        key.Released += at => app.Dispatcher.BeginInvoke(() => wheel.Close(at));
        key.Cancelled += () => app.Dispatcher.BeginInvoke(() => wheel.Close(null));
        key.Tapped += () => Console.WriteLine("tap");

        using var icon = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(icon))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using var pen = new Pen(Color.White, 7);
            g.DrawPolygon(pen, new PointF[] { new(10, 5), new(22, 5), new(28, 16), new(22, 27), new(10, 27), new(4, 16) });
        }
        var menu = new Forms.ContextMenuStrip();
        var sound = new Forms.ToolStripMenuItem("Sounds") { Checked = true, CheckOnClick = true };
        sound.CheckedChanged += (_, _) => wheel.Sounds.Enabled = sound.Checked;
        menu.Items.Add(sound);
        menu.Items.Add("Quit", null, (_, _) => app.Shutdown());
        using var tray = new Forms.NotifyIcon { Icon = Icon.FromHandle(icon.GetHicon()), Text = "Wheeli: hold \\", ContextMenuStrip = menu, Visible = true };

        wheel.WarmUp();
        key.Start();
        app.Run();
        // Windows calls into these but does not count as using them, so without this they could be collected while running.
        GC.KeepAlive(key);
        GC.KeepAlive(wheel);
    }
}
