using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

/// Watches one key system-wide. Holding it, or pressing it and flicking the mouse, raises Opened
/// then Released. A quick tap still types the key as normal. Ctrl+Alt switches it off, and the key is then left alone.
sealed class HoldKey
{
    const int Vk = 0xDC;            // the \ key
    const int VkEscape = 0x1B;
    const int HoldMs = 100;         // a still press opens the wheel after this long
    const int FlickPixels = 14;     // moving this far while pressed opens it at once
    const int BufferMs = 80;        // pressing again this soon after letting go counts as never letting go
    const int TapMs = 220;          // let go sooner than this without moving, and it was a tap after all
    static readonly nint OwnInput = 0x57484C;   // tags keys we send, so the hook ignores them

    enum State { Idle, Pending, Open, LetGo, WaitForUp, PassThrough }

    // Loosened comes the moment the key is up; then either Regripped, or Released (or Cancelled) once the buffer runs out.
    public event Action? Opened, Regripped, Cancelled, Tapped, Switched;
    public event Action<Native.Point>? Pressed, Loosened, Released;     // where the cursor was at that moment

    public volatile bool Enabled = true;

    readonly SwitchKeys switchKeys = new();
    State state;
    ushort scan;
    long pressedAt, releasedAt;
    Native.Point origin, letGoAt;
    bool wheelOpen, stillTap;
    int taps;
    nint hook;
    DispatcherTimer timer = null!;
    Native.HookProc proc = null!;

    // The hook has its own thread so drawing the wheel can never delay typing.
    public void Start()
    {
        var thread = new Thread(() =>
        {
            timer = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromMilliseconds(8) };
            timer.Tick += (_, _) =>
            {
                if (state == State.LetGo)
                {
                    if (Stopwatch.GetElapsedTime(releasedAt).TotalMilliseconds >= BufferMs) Settle();
                    return;
                }
                if (state == State.Pending && Held < HoldMs && !Flicked(out _)) return;
                timer.Stop();
                if (state == State.Pending) Open();
            };
            proc = OnKey;
            hook = Native.SetWindowsHookEx(13, proc, Native.GetModuleHandle(null), 0);
            Console.WriteLine(hook != 0 ? "ready" : $"hook failed: {Marshal.GetLastWin32Error()}");
            Dispatcher.Run();
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    nint OnKey(int code, nint message, ref Native.KeyInfo info)
    {
        if (code < 0 || info.Extra == OwnInput) return Native.CallNextHookEx(hook, code, message, ref info);
        bool down = message is 0x100 or 0x104;
        if (switchKeys.Saw(info.Vk, down, info.Time)) Switched?.Invoke();
        bool swallow = info.Vk == Vk ? OnTrigger(down, ref info) : down && OnOtherKey(ref info);
        return swallow ? 1 : Native.CallNextHookEx(hook, code, message, ref info);
    }

    bool OnTrigger(bool down, ref Native.KeyInfo info)
    {
        if (down)
        {
            if (state == State.PassThrough) return false;
            if (state == State.LetGo) { Regrip(); return true; }
            if (state != State.Idle) return true;
            if (!Enabled || ModifierHeld()) { state = State.PassThrough; return false; }
            scan = (ushort)info.Scan;
            state = State.Pending;
            (stillTap, taps) = (true, 1);
            pressedAt = Stopwatch.GetTimestamp();
            Native.GetCursorPos(out origin);
            timer.Start();
            Pressed?.Invoke(origin);
            return true;
        }
        if (state is not (State.Pending or State.Open))
        {
            bool ours = state == State.WaitForUp;
            state = State.Idle;
            return ours;
        }
        bool flicked = Flicked(out letGoAt);
        stillTap &= !flicked && Held < TapMs;
        // A whole flick can fit inside the opening delay. Open now, so the buffer costs it nothing.
        if (state == State.Pending && !stillTap) Open();
        wheelOpen = state == State.Open;
        releasedAt = Stopwatch.GetTimestamp();
        state = State.LetGo;
        timer.Start();
        if (wheelOpen) Loosened?.Invoke(letGoAt);
        return true;
    }

    void Open()
    {
        state = State.Open;
        Opened?.Invoke();
    }

    /// Pressed again within the buffer: carry on as if the key never came up.
    void Regrip()
    {
        Console.WriteLine($"slip of {Stopwatch.GetElapsedTime(releasedAt).TotalMilliseconds:0} ms ignored");
        // Two quick taps look the same so far, so remember both in case that is what this turns out to be.
        if (stillTap) { taps++; pressedAt = Stopwatch.GetTimestamp(); }
        state = wheelOpen ? State.Open : State.Pending;
        if (wheelOpen) { timer.Stop(); Regripped?.Invoke(); }
    }

    /// The buffer ran out, so the key really was let go.
    void Settle(params Native.Input[] next)
    {
        timer.Stop();
        state = State.Idle;
        if (!stillTap) { Released?.Invoke(letGoAt); return; }
        if (wheelOpen) Cancelled?.Invoke();
        TypeTaps(next);
        Tapped?.Invoke();
    }

    void TypeTaps(params Native.Input[] next)
    {
        var keys = new List<Native.Input>();
        for (int i = 0; i < taps; i++) { keys.Add(Press(Vk, scan)); keys.Add(Press(Vk, scan, 2)); }
        keys.AddRange(next);
        Send(keys.ToArray());
    }

    double Held => Stopwatch.GetElapsedTime(pressedAt).TotalMilliseconds;

    bool Flicked(out Native.Point now)
    {
        Native.GetCursorPos(out now);
        return Math.Abs(now.X - origin.X) + Math.Abs(now.Y - origin.Y) >= FlickPixels;
    }

    bool OnOtherKey(ref Native.KeyInfo info)
    {
        bool letGo = state == State.LetGo;
        if ((state == State.Open || letGo && wheelOpen) && info.Vk == VkEscape)
        {
            timer.Stop();
            state = letGo ? State.Idle : State.WaitForUp;
            Cancelled?.Invoke();
            return true;
        }
        if (letGo && !stillTap) { Settle(); return false; }
        if (state != State.Pending && !letGo) return false;
        // Fast typing: put the \ down first, then the key that followed it.
        var next = Press((ushort)info.Vk, (ushort)info.Scan, info.Flags & 1);
        if (letGo) { Settle(next); return true; }
        timer.Stop();
        state = State.WaitForUp;
        TypeTaps(next);
        return true;
    }

    static bool ModifierHeld()
    {
        foreach (int vk in new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C })
            if (Native.GetAsyncKeyState(vk) < 0) return true;
        return false;
    }

    static Native.Input Press(ushort vk, ushort scan, uint flags = 0) =>
        new() { Type = 1, Key = new() { Vk = vk, Scan = scan, Flags = flags, Extra = OwnInput } };

    static void Send(params Native.Input[] keys) => Native.SendInput((uint)keys.Length, keys, Marshal.SizeOf<Native.Input>());
}
