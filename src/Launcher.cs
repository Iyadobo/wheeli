using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

/// Brings apps to the front, starting them if needed. One app fills the screen; two are put side by side.
static class Launcher
{
    const int StartTimeoutMs = 20000;       // how long to wait for an app that was not running
    const int RestoredMs = 500;             // Windows can add a restored window's borders a moment after it is placed
    const int SettleMs = 1500;              // a new window may still move itself for this long

    static int latest;      // changes on every pick, so a slow start never steals focus from a newer pick

    /// Opens the apps on the screen that contains the point given.
    public static void Open(App[] apps, Native.Point at)
    {
        int id = Interlocked.Increment(ref latest);
        Task.Run(async () =>
        {
            try { await Run(apps, at, () => id == latest); }
            catch (Exception e) { Console.WriteLine($"open failed: {e.Message}"); }
        });
    }

    static async Task Run(App[] apps, Native.Point at, Func<bool> wanted)
    {
        var info = new Native.MonitorInfo { Size = Marshal.SizeOf<Native.MonitorInfo>() };
        Native.GetMonitorInfo(Native.MonitorFromPoint(at, 2), ref info);

        var windows = await Task.WhenAll(apps.Select((app, i) => Show(app, apps.Length > 1 ? Half(info.Work, i) : null, info, wanted)));
        // The left one gets the keyboard, and the other goes directly behind it, above everything else.
        var up = windows.Where(w => w != 0).ToArray();
        if (up.Length > 0 && wanted()) await Raise(up[0]);
        for (int i = 1; i < up.Length && wanted(); i++) Native.SetWindowPos(up[i], up[i - 1], 0, 0, 0, 0, 0x4013);
        if (wanted()) Console.WriteLine($"opened {string.Join(" + ", apps.Select((a, i) => windows[i] == 0 ? $"({a.Name} did not open)" : a.Name))}");
    }

    static Native.Rect Half(Native.Rect work, int side)
    {
        int middle = (work.Left + work.Right) / 2;
        return side == 0 ? work with { Right = middle } : work with { Left = middle };
    }

    static async Task<nint> Show(App app, Native.Rect? area, Native.MonitorInfo screen, Func<bool> wanted)
    {
        nint window = Find(app);
        bool started = window == 0;
        if (started)
        {
            // Explorer starts it, so the app does not depend on the wheel. An app hiding in the tray shows itself.
            if (Installed.Start(app) is not { } start) { Console.WriteLine($"{app.Name} is not installed"); return 0; }
            using (Process.Start(new ProcessStartInfo("explorer.exe", start))) { }
            var waited = Stopwatch.StartNew();
            while (window == 0 && wanted() && waited.ElapsedMilliseconds < StartTimeoutMs)
            {
                await Task.Delay(50);
                window = Find(app);
            }
        }
        if (window == 0 || !wanted()) return window;
        if (area is not { } target)
        {
            Fill(window);
            if (started) _ = Keep(() => { Fill(window); return Task.CompletedTask; }, wanted);
            return window;
        }
        bool restored = Native.IsIconic(window) || Native.IsZoomed(window);
        await Place(window, target, screen);
        if (started || restored) _ = Keep(() => Place(window, target, screen), wanted, started ? SettleMs : RestoredMs);
        return window;
    }

    /// Fills an area exactly. Windows have invisible borders, which hang over its edges.
    static async Task Place(nint window, Native.Rect area, Native.MonitorInfo screen)
    {
        if (Native.IsIconic(window) || Native.IsZoomed(window))
        {
            // Straight to its new size, rather than flashing up at the old one. Placement counts from the work area.
            int x = screen.Work.Left - screen.Monitor.Left, y = screen.Work.Top - screen.Monitor.Top;
            var placement = new Native.Placement { Length = Marshal.SizeOf<Native.Placement>(), Flags = 4, Show = 1,
                Normal = new() { Left = area.Left - x, Top = area.Top - y, Right = area.Right - x, Bottom = area.Bottom - y } };
            Native.SetWindowPlacement(window, ref placement);
            for (int i = 0; i < 60 && (Native.IsIconic(window) || Native.IsZoomed(window)); i++) await Task.Delay(10);
        }
        // Borders can change with the move itself, so check and correct.
        for (int i = 0; i < 4 && !Fits(window, area, out var outer, out var seen); i++)
        {
            int left = area.Left - (seen.Left - outer.Left), top = area.Top - (seen.Top - outer.Top);
            int right = area.Right + (outer.Right - seen.Right), bottom = area.Bottom + (outer.Bottom - seen.Bottom);
            Native.SetWindowPos(window, 0, left, top, right - left, bottom - top, 0x4034);
            await Task.Delay(40);
        }
    }

    /// Maximizes, whatever size a fusion or anything else left the window at.
    static void Fill(nint window)
    {
        if (Native.IsIconic(window) || !Native.IsZoomed(window)) Native.ShowWindowAsync(window, 3);
    }

    static async Task Keep(Func<Task> arrange, Func<bool> wanted, int time = SettleMs)
    {
        for (var since = Stopwatch.StartNew(); since.ElapsedMilliseconds < time && wanted(); await Task.Delay(100))
            await arrange();
    }

    static bool Fits(nint window, Native.Rect area, out Native.Rect outer, out Native.Rect seen)
    {
        Native.GetWindowRect(window, out outer);
        if (Native.DwmGetWindowAttribute(window, 9, out seen, Marshal.SizeOf<Native.Rect>()) != 0) seen = outer;
        return Math.Abs(seen.Left - area.Left) <= 1 && Math.Abs(seen.Top - area.Top) <= 1 && Math.Abs(seen.Right - area.Right) <= 1 && Math.Abs(seen.Bottom - area.Bottom) <= 1;
    }

    static async Task Raise(nint window)
    {
        for (int i = 0; i < 10 && Native.GetForegroundWindow() != window; i++)
        {
            // Windows only lets the program with the latest input change the front window. This input does nothing else.
            Native.SendInput(1, new Native.Input[1], Marshal.SizeOf<Native.Input>());
            Native.SetForegroundWindow(window);
            await Task.Delay(20);
        }
    }

    /// The app's most recently used window, preferring one on the current desktop over another desktop's,
    /// or a small one that floats above everything, like a video popped out of its page.
    static nint Find(App app)
    {
        nint here = 0, elsewhere = 0;
        var known = new Dictionary<uint, bool>();
        Native.EnumWindows((window, _) =>
        {
            if (!Native.IsWindowVisible(window) || Native.GetWindow(window, 4) != 0 || Native.GetWindowTextLength(window) == 0) return true;
            if ((Native.GetWindowLongPtr(window, -20) & 0x80) != 0) return true;       // tool windows
            if ((Native.GetWindowLongPtr(window, -16) & 0x40000) == 0) return true;    // a fixed size, like the splash an app shows while it loads
            Native.GetWindowThreadProcessId(window, out uint process);
            if (!known.TryGetValue(process, out bool ours)) known[process] = ours = Path(process).Contains(app.Exe, StringComparison.OrdinalIgnoreCase);
            if (!ours || app.Except is not null && Native.AppId(window).Contains(app.Except)) return true;
            Native.DwmGetWindowAttribute(window, 14, out int cloaked, sizeof(int));
            bool floating = (Native.GetWindowLongPtr(window, -20) & 8) != 0;
            if (cloaked == 0 && !floating) { here = window; return false; }
            if (cloaked is 0 or 2 && elsewhere == 0) elsewhere = window;
            return true;
        }, 0);
        return here != 0 ? here : elsewhere;
    }

    static string Path(uint process)
    {
        nint handle = Native.OpenProcess(0x1000, false, process);
        if (handle == 0) return "";
        var name = new char[1024];
        int length = name.Length;
        bool ok = Native.QueryFullProcessImageName(handle, 0, name, ref length);
        Native.CloseHandle(handle);
        return ok ? new string(name, 0, length) : "";
    }
}
