using System.Diagnostics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Forms = System.Windows.Forms;

sealed class WheelWindow : Window
{
    // The knobs worth playing with. Sizes are in pixels at 100% display scaling.
    const double Inner = 72, Outer = 218, Gap = 6, LogoRadius = 147, LogoSize = 43;
    const double PairLogoSize = 36, PairGap = 9;                    // the two logos of a fusion
    const double NarrowLogoRadius = 150, NarrowLogoSize = 26;       // of one that shares its segment
    const double HeldLogoSize = 33, HeldSpread = 29;                // the locked app and its partner, in the middle
    const int MinSlots = 8;             // more slots make each segment narrower
    const double DeadZone = 22;         // stay this close to the middle to pick nothing
    const double Sticky = 3;            // degrees past a boundary before the pick changes, so it never flickers
    const double NearDark = 0.22, FarDark = 0.42;       // darkness beside the wheel, and out at the edges
    const double Glow = 0.05;                           // faint light in the spotlight, so it shows on dark screens too
    const double Reach = 460;                           // how gradually the light falls away from the wheel
    const double Leash = 202;                           // how far the cursor may stray from the middle
    const double OpenMs = 120, CloseMs = 100, HighlightMs = 55, PopOut = 7, PickedSize = 1.05;
    const double SpringMs = 170, StaggerMs = 11;        // segments spring out one after another
    const double Lean = 0.03;                           // how much the wheel drifts after the cursor
    const double Zoom = 1.03;                           // how far the screen behind pushes in
    const double PunchSize = 1.16, PunchMs = 90;        // the pick jumps forward as soon as you let go
    const double PickedMs = 60, FlickedMs = 150, AloneMs = 35;  // AloneMs: the least time the rest takes to drop away
    // PickedMs, FlickedMs: how long a pick stays lit; longer when the flick beat the wheel to it

    const double FlipAfter = 170;       // how long to point at the + before the wheel flips, so passing over it does nothing
    const double RestAfter = 6;         // seconds unused before it gives its memory back

    const double GlassOnDark = 0.42, GlassOnBright = 0.68;      // how solid the black segments are; bright screens need more

    /// The body of a segment. Slots that share one move with it, so it always reads as a single piece.
    sealed record Segment(double Axis, SolidColorBrush Glass, TranslateTransform Shift, ScaleTransform Size, Canvas Visual);

    /// One thing to pick: a whole segment, or a slice of one. Its colours sit over the segment's glass, clear until picked.
    sealed record Slot(Segment Segment, App[] Apps, double Angle, double Width, GradientStop[] Plate, Color Left, Color Right, double LogoAt, double LogoSize, double Spread,
                       Canvas Tinted, Canvas Picked, Canvas Visual)
    {
        public bool Empty => Apps.Length == 0;
        public bool Flips => Apps is [{ Id: "" }];        // the + and the way back
        public string Name => string.Join(" + ", Apps.Select(a => a.Name));
    }

    readonly Image sharp = new() { Stretch = Stretch.Fill };
    readonly Grid backdrop = new();     // fades as a whole: the shader inside ignores its own element's opacity
    readonly Spotlight spotlight = new(NearDark, FarDark, Glow, Reach);
    readonly CursorLeash leash;
    readonly Pointer pointer = new();
    public Sounds Sounds { get; }
    public bool Pretend { get; init; }      // for testing: pick without opening anything
    readonly Canvas wheel = new() { Width = 0, Height = 0, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    readonly TranslateTransform lean = new();
    readonly ScaleTransform labelSize = new(1, 1, Inner, 13);
    readonly TranslateTransform place = new();
    readonly TextBlock label = new() { Width = 2 * Inner, TextAlignment = TextAlignment.Center, FontSize = 21, FontWeight = FontWeights.Bold, FontStretch = FontStretches.Condensed,
                                       FontFamily = new FontFamily("Bahnschrift, Arial Narrow, Segoe UI"), Foreground = Brushes.White };
    readonly (Slot[] Slots, Segment[] Segments)[] pages;       // the wheel, and the one behind the +
    int page;
    Slot[] slots => pages[page].Slots;
    Segment[] segments => pages[page].Segments;
    readonly Dictionary<Slot, (Canvas Visual, TranslateTransform Shift, ScaleTransform Size)> held;     // single apps only
    readonly Path plus = new() { Data = Geometry.Parse("M-6,0 H6 M0,-6 V6"), StrokeThickness = 2.6, Opacity = 0 };
    readonly double step;

    readonly System.Windows.Threading.DispatcherTimer flip = new(System.Windows.Threading.DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(FlipAfter) };
    // The slots that can be swapped, and everything each can hold: the second wheel's apps or the +. Kept in a small file, one line each.
    static readonly int[] Swappable = { Apps.More.Slot, Apps.Bottom.Slot };
    readonly Dictionary<(int At, string Name), Slot> homes = new();
    int target = Swappable[0];          // the slot the second wheel is choosing for
    static readonly string SavedSlot = System.IO.Path.Combine(AppContext.BaseDirectory, "slot.txt");
    const double ParkedReach = 30;      // after saving, how far the cursor must move before it picks again
    const int ClickGuardMs = 350, ClickGuardPixels = 12;       // the second half of a double click must not land on the wheel that just appeared
    Native.Point? parked;
    (Slot? Slot, long At) lastClick;
    (Native.Point Spot, long At) flipped;
    bool canFlip;           // not again until the cursor has been somewhere else
    readonly System.Windows.Threading.DispatcherTimer rest = new() { Interval = TimeSpan.FromSeconds(RestAfter) };

    nint handle;
    int session;            // changes on every open and close, so late callbacks can tell they are stale
    bool tracking, opening;
    Native.Point origin;    // where the cursor was when the key went down
    long pressedAt, litAt;
    (bool Waiting, Native.Point? At) earlyRelease;
    Native.Point? letGo;        // set while the key is up but might still come back
    bool flashed;               // a pick was lit before the wheel had opened
    Color glass = Colors.Black;
    bool brightMiddle;      // whether the screen behind the app name is light
    Native.Point centre;
    double scale = 1;
    Slot? picked;
    Slot? locked;           // clicked, and waiting for a second app
    bool lamp;              // whether a colour is shining behind the wheel
    (nint Monitor, Task<(BitmapSource Sharp, BitmapSource Near, BitmapSource Far)> Shot)? early, current;

    public WheelWindow()
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        ShowInTaskbar = ShowActivated = false;
        Topmost = true;
        Title = "Wheeli";
        Background = Brushes.Black;
        Cursor = Cursors.None;

        int count = Math.Max(MinSlots, Apps.All.Concat(Apps.Extra).Select(a => a.Slot).Concat(Apps.Fusions.Select(f => f.Slot)).Max() + 1);
        step = 360.0 / count;
        // Without its usual app, the bottom starts out as a second +.
        var extra = Apps.Extra.Where(Installed.Has).ToArray();
        var bottom = Installed.Has(Apps.Bottom) ? Apps.Bottom : Apps.More with { Slot = Apps.Bottom.Slot };
        pages = new[] { MakePage(count, Apps.All.Append(Apps.More).Append(bottom).Where(Installed.Has).ToArray(), Apps.Fusions), MakePage(count, extra.Append(Apps.Back).ToArray(), Array.Empty<Fusion>()) };
        foreach (var (slots, segments) in pages)
        {
            foreach (var segment in segments) wheel.Children.Add(segment.Visual);
            foreach (var slot in slots) wheel.Children.Add(slot.Visual);
        }
        foreach (int at in Swappable)
            foreach (var app in extra.Append(Apps.More))
            {
                if (pages[0].Slots[at].Name == app.Name) { homes[(at, app.Name)] = pages[0].Slots[at]; continue; }
                var made = homes[(at, app.Name)] = MakeSegment(at, new[] { app with { Slot = at } }, Array.Empty<Fusion>()).Single();
                made.Visual.Visibility = made.Segment.Visual.Visibility = Visibility.Collapsed;
                wheel.Children.Add(made.Segment.Visual);
                wheel.Children.Add(made.Visual);
            }
        Sounds = new Sounds();
        leash = new CursorLeash(() => Dispatcher.BeginInvoke(Click));
        Canvas.SetLeft(label, -Inner);
        Canvas.SetTop(label, -13);
        label.RenderTransform = labelSize;
        wheel.Children.Add(label);
        wheel.Children.Add(plus);
        held = pages.SelectMany(p => p.Slots).Union(homes.Values).Where(s => s.Apps.Length == 1 && !s.Flips).ToDictionary(s => s, s => MakeHeld(s.Apps[0]));
        wheel.RenderTransform = new TransformGroup { Children = { lean, place } };

        RenderOptions.SetBitmapScalingMode(sharp, BitmapScalingMode.NearestNeighbor);
        backdrop.Children.Add(new Rectangle { Fill = Brushes.Black, Effect = spotlight });
        Content = new Grid { Children = { sharp, backdrop, wheel, pointer } };

        flip.Tick += (_, _) => { flip.Stop(); if (tracking && letGo is null && picked is { Flips: true }) Flip(); };
        rest.Tick += (_, _) => { if (!IsVisible) Rest(); };
        CompositionTarget.Rendering += (_, _) => { if (tracking && letGo is null && Native.GetCursorPos(out var p)) Track(p); };
    }

    (Slot[], Segment[]) MakePage(int count, App[] apps, Fusion[] fusions)
    {
        var made = Enumerable.Range(0, count).SelectMany(i => MakeSegment(i, apps, fusions)).ToArray();
        return (made, made.Select(s => s.Segment).Distinct().ToArray());
    }

    /// What a segment holds: one app, or a fusion's two. Fusions that share a segment split it between them.
    IEnumerable<Slot> MakeSegment(int index, App[] all, Fusion[] fusions)
    {
        double axis = index * step;
        App Find(string name) => all.First(a => a.Name == name);
        fusions = fusions.Where(f => all.Any(a => a.Name == f.Left) && all.Any(a => a.Name == f.Right)).ToArray();
        var parts = all.Where(a => a.Slot == index).Select(a => new[] { a })
            .Concat(fusions.Where(f => f.Slot == index).Select(f => new[] { Find(f.Left), Find(f.Right) })).ToList();
        if (parts.Count == 0) parts.Add(Array.Empty<App>());
        var (shift, size, body) = (new TranslateTransform(), new ScaleTransform(), new SolidColorBrush(glass));
        var visual = new Canvas { RenderTransform = new TransformGroup { Children = { size, shift } } };
        visual.Children.Add(Shape(axis, -step / 2, step / 2, body));
        var segment = new Segment(axis, body, shift, size, visual);
        double width = step / parts.Count;
        return parts.Select((apps, i) => MakeSlot(segment, i * width - step / 2, width, apps)).ToList();
    }

    /// A segment, or a slice of it between two angles from its axis. Only the segment's own sides leave a gap.
    Polygon Shape(double axis, double from, double to, Brush fill)
    {
        var turn = new RotateTransform(axis).Value;
        Point Corner(double side, double depth)
        {
            double a = side * Math.PI / 180, gap = Math.Abs(side) > step / 2 - .01 ? -Math.Sign(side) * Gap / 2 / Math.Cos(a) : 0;
            return turn.Transform(new Point(depth * Math.Tan(a) + gap, -depth));
        }
        return new Polygon { Fill = fill, Points = { Corner(from, Outer), Corner(to, Outer), Corner(to, Inner), Corner(from, Inner) } };
    }

    /// Builds the part of a segment that starts at an angle from the segment's axis and is this wide.
    Slot MakeSlot(Segment segment, double from, double width, App[] apps)
    {
        double angle = segment.Axis + from + width / 2;
        bool pair = apps.Length > 1, narrow = width < step;
        double logoAt = narrow ? NarrowLogoRadius : LogoRadius;
        double logoSize = !pair ? LogoSize : narrow ? NarrowLogoSize : PairLogoSize;
        double spread = pair ? (logoSize + PairGap) / 2 : 0;
        var (x, y) = Direction(angle);

        // Two colours meet in a clean line between the two logos. A single app has the same colour on both sides.
        var colours = apps.Select(a => (Color)ColorConverter.ConvertFromString(a.Colour)).DefaultIfEmpty(Colors.Black).ToArray();
        var plate = new[] { new GradientStop(Clear(colours[0]), .4995), new GradientStop(Clear(colours[^1]), .5005) };
        var fill = new LinearGradientBrush(new GradientStopCollection(plate), new Point(x * logoAt - 500, 0), new Point(x * logoAt + 500, 0)) { MappingMode = BrushMappingMode.Absolute };
        var visual = new Canvas { RenderTransform = segment.Visual.RenderTransform };
        visual.Children.Add(Shape(segment.Axis, from, from + width, fill));
        Canvas tinted = new(), picked = new();
        for (int i = 0; i < apps.Length; i++)
        {
            var at = new Point(x * logoAt + (i * 2 - 1) * spread, y * logoAt);
            tinted.Children.Add(Logo(apps[i], at, logoSize));
            picked.Children.Add(Logo(apps[i], at, logoSize, new SolidColorBrush((Color)ColorConverter.ConvertFromString(apps[i].PickedLogo))));
        }
        visual.Children.Add(tinted);
        visual.Children.Add(picked);
        return new Slot(segment, apps, angle, width, plate, colours[0], colours[^1], logoAt, logoSize, spread, tinted, picked, visual);
    }

    /// An app's logo centred on a point, in its own colours unless given another.
    static Canvas Logo(App app, Point at, double size, Brush? ink = null)
    {
        ink ??= app.Artwork is null ? new SolidColorBrush((Color)ColorConverter.ConvertFromString(app.Colour))
            : new ImageBrush(new BitmapImage(new Uri($"pack://application:,,,/assets/{app.Artwork}"))) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 24, 24) };
        double s = size / 24;
        var logo = new Canvas { RenderTransform = new MatrixTransform(s, 0, 0, s, at.X - size / 2, at.Y - size / 2) };
        if (app.WhiteInside) logo.Children.Add(new Path { Data = new EllipseGeometry(new Point(12, 12), 11.6, 11.6), Fill = Brushes.White });
        if (app.Shade is not null) logo.Children.Add(new Path { Data = Geometry.Parse(app.Shade), Fill = ink, Opacity = .32 });
        logo.Children.Add(new Path { Data = Geometry.Parse(app.Logo), Fill = ink });
        return logo;
    }

    /// Makes the logo that shows in the middle while an app is locked or about to join one.
    (Canvas Visual, TranslateTransform Shift, ScaleTransform Size) MakeHeld(App app)
    {
        var (shift, size) = (new TranslateTransform(), new ScaleTransform());
        var visual = new Canvas { Opacity = 0, RenderTransform = new TransformGroup { Children = { size, shift } } };
        visual.Children.Add(Logo(app, default, HeldLogoSize));
        wheel.Children.Add(visual);
        return (visual, shift, size);
    }

    static Color Clear(Color c) => Color.FromArgb(0, c.R, c.G, c.B);

    static (double X, double Y) Direction(double angle) => (Math.Sin(angle * Math.PI / 180), -Math.Cos(angle * Math.PI / 180));

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        handle = new WindowInteropHelper(this).Handle;
        // Never take focus, so whatever you were typing in keeps it.
        Native.SetWindowLongPtr(handle, -20, Native.GetWindowLongPtr(handle, -20) | 0x08000000 | 0x80);
    }

    /// Runs one invisible show, so the first real one is not slow.
    public void WarmUp()
    {
        try { if (!Pretend && System.IO.File.Exists(SavedSlot)) foreach (var (at, name) in Swappable.Zip(System.IO.File.ReadAllLines(SavedSlot))) PutInSlot(at, name.Trim()); }
        catch (Exception e) { Console.WriteLine($"could not read the saved slots: {e.Message}"); }
        new WindowInteropHelper(this).EnsureHandle();
        Cloak(true);
        Show();
        AfterFrames(2, () => { Hide(); rest.Start(); });
    }

    /// Lets go of everything the wheel only needs while open. The next press brings it back.
    void Rest()
    {
        rest.Stop();
        early = current = null;
        Native.SetWindowPos(handle, 0, 0, 0, 1, 1, 0x16);      // frees the screen-sized drawing buffers
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Aggressive, true, true);
        Native.K32EmptyWorkingSet(Native.GetCurrentProcess());
    }

    /// Grabs the screen on key press, so it is ready by the time the press counts as a hold.
    public void Prepare(Native.Point at)
    {
        rest.Stop();
        rest.Start();
        Sounds.Wake();
        origin = at;
        pressedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        var (monitor, area) = MonitorAt(at);
        // Still fading out, the wheel would end up in its own picture. The last one is only a moment old.
        if (IsVisible) { early = current; return; }
        early = (monitor, Task.Run(() => Screenshot.Take(area)));
    }

    static (nint Monitor, Native.Rect Area) MonitorAt(Native.Point point)
    {
        nint monitor = Native.MonitorFromPoint(point, 2);
        var info = new Native.MonitorInfo { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.MonitorInfo>() };
        Native.GetMonitorInfo(monitor, ref info);
        return (monitor, info.Monitor);
    }

    public void Open()
    {
        int id = ++session;
        opening = true;
        tracking = false;
        earlyRelease = default;
        letGo = null;
        flashed = false;
        if (IsVisible) { Cloak(true); Hide(); Native.DwmFlush(); }

        var (monitor, r) = MonitorAt(origin);
        scale = Native.GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1;

        // Near a screen edge the wheel shifts inward and takes the cursor with it.
        int reach = (int)((Outer / Math.Cos(step / 2 * Math.PI / 180) + PopOut + 12) * scale);
        centre = new Native.Point { X = Math.Clamp(origin.X, r.Left + reach, r.Right - reach), Y = Math.Clamp(origin.Y, r.Top + reach, r.Bottom - reach) };

        current = early is { } e && e.Monitor == monitor ? e : (monitor, Task.FromResult(Screenshot.Take(r)));
        early = null;
        (sharp.Source, var near, var far) = current.Value.Shot.Result;
        place.X = (centre.X - r.Left) / scale;
        place.Y = (centre.Y - r.Top) / scale;
        spotlight.Show(near, far, new Size((r.Right - r.Left) / scale, (r.Bottom - r.Top) / scale), new Point(place.X, place.Y), scale);
        picked = locked = null;
        lamp = false;
        label.Text = "";
        Set(plus, OpacityProperty, 0);
        foreach (var logo in held.Values) { Set(logo.Visual, OpacityProperty, 0); logo.Visual.Tag = false; }
        double u = place.X * scale / (r.Right - r.Left), v = place.Y * scale / (r.Bottom - r.Top);
        brightMiddle = Brightness(near, u, v, 40, 14) > 118;     // above this, black has more contrast than white
        double solid = GlassOnDark + (GlassOnBright - GlassOnDark) * Math.Min(1, Brightness(near, u, v, 120, 110) / 190);
        glass = Color.FromArgb((byte)(solid * 255), 0, 0, 0);
        foreach (var each in pages)
        {
            foreach (var slot in each.Slots) { Set(slot.Visual, OpacityProperty, 1); Highlight(slot, false, 0); }
            foreach (var segment in each.Segments) { Set(segment.Visual, OpacityProperty, 1); segment.Glass.Color = glass; }
        }
        TurnTo(0);
        canFlip = true;
        parked = null;
        lastClick = default;
        flipped = default;
        lean.X = lean.Y = 0;
        spotlight.BeginAnimation(Spotlight.TintProperty, null);
        spotlight.BeginAnimation(Spotlight.Tint2Property, null);
        spotlight.BeginAnimation(Spotlight.ZoomProperty, null);
        label.Foreground = plus.Stroke = brightMiddle ? Brushes.Black : Brushes.White;
        // Pale logos would wash out in the middle of a bright screen, so there they use their dark version.
        foreach (var (slot, logo) in held)
            if (slot.Apps[0] is { Artwork: null, PickedLogo: not "#FFFFFF" } app)
                foreach (var part in ((Canvas)logo.Visual.Children[0]).Children.OfType<Path>())
                    part.Fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(brightMiddle ? app.PickedLogo : app.Colour));
        pointer.Reset();
        pointer.Move(place.X, place.Y, 0, false, brightMiddle, false);
        Set(backdrop, OpacityProperty, 0); Set(wheel, OpacityProperty, 0); Set(pointer, OpacityProperty, 0);

        // Draw the first frame while hidden from the compositor, so nothing stale flashes up.
        Cloak(true);
        Show();
        Native.SetWindowPos(handle, -1, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, 0x10);
        AfterFrames(2, () =>
        {
            if (id != session) return;
            opening = false;
            if (earlyRelease is (true, null)) { Finish(Array.Empty<Slot>(), 0); return; }
            if (letGo is not { } at) { Engage(); return; }
            // Already let go. Light the pick at once, and wait to hear whether it was only a slip.
            Track(FromMiddle(at));
            if (picked is not null)
            {
                flashed = true;
                litAt = Now;
                Cloak(false);
                Set(backdrop, OpacityProperty, 1); Set(wheel, OpacityProperty, 1);
            }
            if (earlyRelease.Waiting) Close(earlyRelease.At);
        });
    }

    /// Hands the cursor to the wheel and brings it into view.
    void Engage()
    {
        // Movement since the key went down counts, so a flick is never lost to the opening delay.
        Native.GetCursorPos(out var now);
        now = FromMiddle(now);
        Cloak(false);
        Native.SetCursorPos(now.X, now.Y);      // also makes Windows swap in the hidden cursor straight away
        leash.Hold(centre, Leash * scale);
        tracking = true;
        Fade(pointer, 1, OpenMs * .5);
        spotlight.BeginAnimation(Spotlight.ZoomProperty, Move(Zoom, OpenMs * 2));
        if (!flashed)
        {
            Sounds.Open();
            Fade(backdrop, 1, OpenMs); Fade(wheel, 1, OpenMs * .7);
            Deploy();
        }
        AwaitFlip();
        Console.WriteLine($"open {centre.X},{centre.Y}, {SincePress():0} ms after press");
    }

    static long Now => System.Diagnostics.Stopwatch.GetTimestamp();

    double SincePress() => System.Diagnostics.Stopwatch.GetElapsedTime(pressedAt).TotalMilliseconds;

    /// Moves a point from around where the key was pressed to around the wheel, kept inside the leash.
    Native.Point FromMiddle(Native.Point p)
    {
        double x = p.X - origin.X, y = p.Y - origin.Y, far = Math.Sqrt(x * x + y * y), limit = Leash * scale;
        double fit = far > limit ? limit / far : 1;
        return new() { X = (int)(centre.X + x * fit), Y = (int)(centre.Y + y * fit) };
    }

    /// An app is locked and a different one is under the cursor, so letting go opens both.
    bool Fusing => locked is not null && picked is { Apps.Length: 1, Flips: false } && picked != locked;

    /// What letting go would open. Letting go in the middle opens nothing, even with an app locked.
    Slot[] Chosen => Fusing ? new[] { locked!, picked! } : picked is null or { Flips: true } ? Array.Empty<Slot>() : new[] { picked };

    /// Clicking an app locks it, so letting go on another opens both. Clicking it again, or the middle, lets it go.
    /// On the second wheel a click saves the app to the slot it was opened from. Double-clicking a swappable slot opens that wheel again.
    void Click()
    {
        if (!tracking || letGo is not null) return;
        Native.GetCursorPos(out var at);
        Track(at);
        if (flipped.At != 0 && Stopwatch.GetElapsedTime(flipped.At).TotalMilliseconds < ClickGuardMs && Math.Abs(at.X - flipped.Spot.X) + Math.Abs(at.Y - flipped.Spot.Y) < ClickGuardPixels) return;
        bool twice = picked is not null && lastClick.Slot == picked && Stopwatch.GetElapsedTime(lastClick.At).TotalMilliseconds < Forms.SystemInformation.DoubleClickTime;
        lastClick = (picked, Stopwatch.GetTimestamp());
        if (picked is { Flips: true }) { Flip(); return; }
        if (page == 1 && picked is not null) { Save(picked.Apps[0].Name, at); return; }
        if (twice && Swappable.Contains(Array.IndexOf(slots, picked)))
        {
            if (locked == picked) locked = null;
            Flip();
            return;
        }
        if (locked is not null && (picked is null || picked == locked))
        {
            var was = locked;
            locked = null;
            if (was != picked) Highlight(was, false, HighlightMs);
            Console.WriteLine($"unlocked {was.Name}");
        }
        else if (locked is null && picked is { Apps.Length: 1 })
        {
            locked = picked;
            Resize(locked.Segment, PickedSize, SpringMs, Spring, from: PunchSize);
            Sounds.Lock();
            Console.WriteLine($"locked {locked.Name}");
        }
        else return;
        Shine();
        ShowMiddle();
    }

    /// Puts an app in a swappable slot. Names that are no longer on the second wheel are ignored.
    void PutInSlot(int at, string name)
    {
        if (!homes.TryGetValue((at, name), out var home)) return;
        var (slots, segments) = pages[0];
        var old = slots[at];
        old.Visual.Visibility = old.Segment.Visual.Visibility = Visibility.Collapsed;
        slots[at] = home;
        segments[Array.IndexOf(segments, old.Segment)] = home.Segment;
        home.Segment.Glass.Color = old.Segment.Glass.Color;
    }

    void Save(string name, Native.Point at)
    {
        // An app that is already in the other slot trades places, so it never shows twice.
        int other = Swappable.First(s => s != target);
        if (pages[0].Slots[other].Name == name) PutInSlot(other, pages[0].Slots[target].Name);
        PutInSlot(target, name);
        // The cursor is now over some other app, so letting go right away opens nothing.
        parked = at;
        Flip();
        Sounds.Lock();
        Console.WriteLine($"saved {name}");
        if (Pretend) return;
        try { System.IO.File.WriteAllLines(SavedSlot, Swappable.Select(s => pages[0].Slots[s].Name)); }
        catch (Exception e) { Console.WriteLine($"could not save the slots: {e.Message}"); }
    }

    void TurnTo(int next)
    {
        page = next;
        for (int i = 0; i < pages.Length; i++)
        {
            var seen = i == page ? Visibility.Visible : Visibility.Collapsed;
            foreach (var segment in pages[i].Segments) segment.Visual.Visibility = seen;
            foreach (var slot in pages[i].Slots) slot.Visual.Visibility = seen;
        }
    }

    /// Resting on the + or the way back flips the wheel after a moment.
    void AwaitFlip()
    {
        flip.Stop();
        if (tracking && canFlip && picked is { Flips: true }) flip.Start();
    }

    /// Swaps in the other wheel. A locked app stays locked, so it can be fused with one from there.
    void Flip()
    {
        flip.Stop();
        canFlip = false;
        if (page == 0) target = Array.IndexOf(slots, picked);
        TurnTo(1 - page);
        picked = null;
        foreach (var slot in slots) Highlight(slot, slot == locked, 0);
        Sounds.Open();
        Deploy();
        Console.WriteLine(page == 0 ? "flipped back" : "flipped");
        Native.GetCursorPos(out var at);
        flipped = (at, Stopwatch.GetTimestamp());
        // The bottom has an app under it on the second wheel, where the + has the way back. Do not pick it by accident.
        if (page == 1 && slots[target] is { Empty: false, Flips: false }) parked = at;
        Track(at);
        if (picked is null) { Shine(); ShowMiddle(); }     // nothing here, so clear what the other wheel left behind
    }

    /// The key came up, maybe only for a moment: settle on what is under the cursor and wait.
    public void Loosen(Native.Point at)
    {
        if (!opening && !tracking) return;
        if (tracking) Track(at);
        letGo = at;
        litAt = Now;
        flip.Stop();
        if (tracking) foreach (var slot in Chosen) Resize(slot.Segment, PunchSize, PunchMs, null);
    }

    /// It was only a slip, so carry on.
    public void Regrip()
    {
        if (letGo is null) return;
        letGo = null;
        if (!opening) foreach (var slot in Chosen) Resize(slot.Segment, PickedSize, HighlightMs, null);
        if (!opening && !tracking) Engage(); else AwaitFlip();
    }

    /// Closes the wheel, picking what was under the cursor when the key came up, or nothing if there is no point given.
    public void Close(Native.Point? at)
    {
        if (opening) { earlyRelease = (true, at); return; }
        if (!tracking && letGo is null) return;
        // Time already spent waiting counts towards the beat a pick stays lit.
        double shown = System.Diagnostics.Stopwatch.GetElapsedTime(litAt).TotalMilliseconds;
        Finish(at is null ? Array.Empty<Slot>() : Chosen, Math.Max(AloneMs, (flashed && !tracking ? FlickedMs : PickedMs) - shown));
    }

    /// Opens the choice, if there is one, and fades out.
    void Finish(Slot[] choice, double lit)
    {
        bool any = choice.Length > 0;
        leash.Release();
        flip.Stop();
        tracking = false;
        letGo = null;
        int id = ++session;
        Console.WriteLine($"{(any ? $"picked {string.Join(" + ", choice.Select(s => s.Name))}" : "nothing picked")}, {SincePress():0} ms after press");

        if (any && !Pretend) Launcher.Open(choice.SelectMany(s => s.Apps).ToArray(), centre);

        // A pick stays lit for a beat while the rest drops away.
        double wait = any ? lit : 0;
        if (choice.Length > 1) Sounds.Fuse(); else if (any) Sounds.Pick();
        if (any)
        {
            foreach (var slot in slots.Except(choice)) Fade(slot.Visual, 0, wait);
            foreach (var segment in segments) Fade(segment.Visual, 0, wait);
        }
        // The pick punches forward; everything else folds back into the middle.
        foreach (var segment in segments)
        {
            bool chosen = choice.Any(s => s.Segment == segment);
            Resize(segment, chosen ? PunchSize : .82, chosen ? PunchMs : wait + CloseMs, null);
        }
        spotlight.BeginAnimation(Spotlight.ZoomProperty, Move(1, wait + CloseMs));
        Fade(wheel, 0, CloseMs, wait);
        Fade(pointer, 0, CloseMs * .5);
        Fade(backdrop, 0, CloseMs, wait, () =>
        {
            if (id != session) return;
            Cloak(true);
            Hide();
            sharp.Source = null;
            current = null;
            spotlight.Show(null, null, new Size(1, 1), default, 1);
        });
    }

    void Track(Native.Point p)
    {
        double x = (p.X - centre.X) / scale, y = (p.Y - centre.Y) / scale;
        double reach = Math.Sqrt(x * x + y * y), angle = Math.Atan2(x, -y) * 180 / Math.PI;
        // The slot being pointed at, if it holds an app.
        double Beyond(Slot s) => Math.Abs(Math.IEEERemainder(angle - s.Angle, 360)) - s.Width / 2;      // degrees past its edge
        var facing = picked is not null && Beyond(picked) < Sticky ? picked : slots.MinBy(Beyond)!;
        var next = reach > (picked is null ? DeadZone : DeadZone * .7) && !facing.Empty ? facing : null;
        if (parked is { } spot)
        {
            if (Math.Sqrt(Math.Pow(p.X - spot.X, 2) + Math.Pow(p.Y - spot.Y, 2)) < ParkedReach * scale) next = null; else parked = null;
        }
        // How far out along the nearest segment's own axis, which is what its straight inner edge is measured on.
        double off = Math.IEEERemainder(angle, step), depth = reach * Math.Cos(off * Math.PI / 180);
        var (outX, outY) = Direction(facing.Angle);
        double logoAt = facing.LogoAt * PickedSize + PopOut;
        double fromLogo = Math.Sqrt(Math.Pow(Math.Max(0, Math.Abs(x - outX * logoAt) - facing.Spread), 2) + Math.Pow(y - outY * logoAt, 2));
        pointer.Move(place.X + x, place.Y + y, angle, reach > DeadZone, depth < Inner && brightMiddle, next is not null && fromLogo < facing.LogoSize * .84);
        (lean.X, lean.Y) = (x * Lean, y * Lean);
        if (next == picked) return;
        Console.WriteLine($"  on {next?.Name ?? "nothing"}");
        // A locked app stays lit wherever the cursor goes.
        if (picked is not null && picked != locked) Highlight(picked, false, HighlightMs);
        if (next is not null && next != locked) Highlight(next, true, HighlightMs);
        picked = next;
        if (next is not { Flips: true }) canFlip = true;
        AwaitFlip();
        if (next is not null && tracking) Sounds.Tick(next.Angle, (Fusing ? Chosen : new[] { next }).SelectMany(s => s.Apps).Select(a => a.Slot * step).ToArray());
        Shine();
        ShowMiddle();
    }

    /// Names what is under the cursor, or shows the locked app's logo and the one about to join it, as their windows will sit.
    void ShowMiddle()
    {
        bool pairing = locked is not null && picked is not { Apps.Length: > 1 };
        foreach (var (slot, logo) in held)
        {
            bool first = pairing && slot == locked, on = first || pairing && slot == picked;
            if (on == (logo.Visual.Tag is true)) continue;     // already so
            logo.Visual.Tag = on;
            if (!on) { Fade(logo.Visual, 0, HighlightMs); continue; }
            // The locked one jumps in from its segment; its partner pops up beside it.
            var (x, y) = Direction(slot.Angle);
            double side = first ? -HeldSpread : HeldSpread, ms = first ? SpringMs : HighlightMs * 2;
            Fade(logo.Visual, 1, HighlightMs);
            Animate(logo.Shift, TranslateTransform.XProperty, first ? x * LogoRadius : side, side, ms);
            Animate(logo.Shift, TranslateTransform.YProperty, first ? y * LogoRadius : 0, 0, ms);
            Animate(logo.Size, ScaleTransform.ScaleXProperty, first ? LogoSize / HeldLogoSize : .6, 1, ms);
            Animate(logo.Size, ScaleTransform.ScaleYProperty, first ? LogoSize / HeldLogoSize : .6, 1, ms);
        }
        Fade(plus, !pairing ? 0 : Fusing ? 1 : .55, HighlightMs);

        // A fusion's names go on two lines, which moves the middle of the text.
        label.Text = pairing ? "" : picked?.Name.ToUpperInvariant().Replace(" + ", "\n+ ") ?? "";
        double half = picked is { Apps.Length: > 1 } ? 25 : 13;
        Canvas.SetTop(label, -half);
        labelSize.CenterY = half;
        Animate(labelSize, ScaleTransform.ScaleXProperty, 1.18, 1, HighlightMs * 2);
        Animate(labelSize, ScaleTransform.ScaleYProperty, 1.18, 1, HighlightMs * 2);
    }

    /// Average brightness (0 to 255) of the lit screen around a point, over w x h pixels of the shrunken copy.
    static double Brightness(BitmapSource screen, double x, double y, int w, int h)
    {
        int left = Math.Clamp((int)(x * screen.PixelWidth) - w / 2, 0, screen.PixelWidth - w);
        int top = Math.Clamp((int)(y * screen.PixelHeight) - h / 2, 0, screen.PixelHeight - h);
        var pixels = new byte[w * h * 4];
        screen.CopyPixels(new Int32Rect(left, top, w, h), pixels, w * 4, 0);
        double light = 0;
        for (int i = 0; i < pixels.Length; i += 4) light += .0722 * pixels[i] + .7152 * pixels[i + 1] + .2126 * pixels[i + 2];
        light = light / (w * h) * (1 - NearDark);
        return light + (255 - light) * Glow;
    }

    /// Springs the segments out of the middle in turn, starting with the single apps.
    void Deploy()
    {
        int order = 0;
        foreach (var group in slots.GroupBy(s => s.Segment).OrderBy(g => g.First().Apps.Length != 1).ThenBy(g => Math.IEEERemainder(g.Key.Axis, 360)))
        {
            double wait = order++ * StaggerMs;
            foreach (var visual in group.Select(s => s.Visual).Append(group.Key.Visual))
            {
                Set(visual, OpacityProperty, 0);
                Fade(visual, 1, SpringMs * .5, wait);
            }
            if (group.Key == picked?.Segment) continue;
            Resize(group.Key, group.Contains(locked) ? PickedSize : 1, SpringMs, Spring, wait, from: .55);
        }
    }

    static readonly IEasingFunction Spring = new BackEase { Amplitude = .5, EasingMode = EasingMode.EaseOut };

    static void Resize(Segment segment, double to, double ms, IEasingFunction? ease, double wait = 0, double? from = null)
    {
        var move = Move(to, ms);
        move.From = from;
        move.EasingFunction = ease ?? move.EasingFunction;
        move.BeginTime = TimeSpan.FromMilliseconds(wait);
        segment.Size.BeginAnimation(ScaleTransform.ScaleXProperty, move);
        segment.Size.BeginAnimation(ScaleTransform.ScaleYProperty, move);
    }

    /// Lights the screen behind what is picked in its colours. Two apps being fused light the middle, one from each side.
    void Shine()
    {
        var slot = picked ?? locked;
        var time = TimeSpan.FromMilliseconds(HighlightMs * 2.5);
        spotlight.BeginAnimation(Spotlight.TintProperty, new ColorAnimation(Fusing ? locked!.Left : slot?.Left ?? Colors.Black, time));
        spotlight.BeginAnimation(Spotlight.Tint2Property, new ColorAnimation(slot?.Right ?? Colors.Black, time));
        if (slot is not null)
        {
            var (x, y) = Fusing ? default : Direction(slot.Angle);
            var spot = new Point(place.X + x * Outer * .85, place.Y + y * Outer * .85);
            spotlight.BeginAnimation(Spotlight.LampProperty, new PointAnimation(spot, lamp ? time : TimeSpan.Zero));
        }
        lamp = slot is not null;
    }

    static void Highlight(Slot slot, bool on, double ms)
    {
        var (x, y) = Direction(slot.Segment.Axis);
        var time = TimeSpan.FromMilliseconds(ms);
        slot.Plate[0].BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(on ? slot.Left : Clear(slot.Left), time));
        slot.Plate[1].BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(on ? slot.Right : Clear(slot.Right), time));
        slot.Tinted.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 0 : 1, time));
        slot.Picked.BeginAnimation(OpacityProperty, new DoubleAnimation(on ? 1 : 0, time));
        Resize(slot.Segment, on ? PickedSize : 1, ms == 0 ? 0 : SpringMs, on ? Spring : null);
        slot.Segment.Shift.BeginAnimation(TranslateTransform.XProperty, Move(on ? x * PopOut : 0, ms));
        slot.Segment.Shift.BeginAnimation(TranslateTransform.YProperty, Move(on ? y * PopOut : 0, ms));
    }

    static DoubleAnimation Move(double to, double ms) =>
        new(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } };

    static void Animate(Animatable target, DependencyProperty property, double from, double to, double ms)
    {
        var move = Move(to, ms);
        move.From = from;
        target.BeginAnimation(property, move);
    }

    static void Fade(UIElement target, double to, double ms, double wait = 0, Action? done = null)
    {
        var move = Move(to, ms);
        move.BeginTime = TimeSpan.FromMilliseconds(wait);
        if (done is not null) move.Completed += (_, _) => done();
        target.BeginAnimation(OpacityProperty, move);
    }

    static void Set(UIElement target, DependencyProperty property, double value)
    {
        target.BeginAnimation(property, null);
        target.SetValue(property, value);
    }

    void Cloak(bool on)
    {
        int value = on ? 1 : 0;
        Native.DwmSetWindowAttribute(handle, 13, ref value, sizeof(int));
    }

    static void AfterFrames(int frames, Action then)
    {
        TimeSpan last = TimeSpan.MinValue;
        void Tick(object? sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (now == last) return;
            last = now;
            if (frames-- > 0) return;
            CompositionTarget.Rendering -= Tick;
            then();
        }
        CompositionTarget.Rendering += Tick;
    }
}
