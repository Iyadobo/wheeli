using System;
using System.Threading;
using System.Windows.Threading;

/// Keeps the cursor inside a circle. It slides along the rim instead of stopping dead,
/// and pulling back responds at once however far you pushed. Left clicks go to the wheel and nothing else.
sealed class CursorLeash
{
    readonly Dispatcher thread;
    readonly Native.MouseHookProc proc;
    readonly Action clicked;
    Native.Point centre;
    double radius;
    nint hook;
    bool buttonDown, released;

    public CursorLeash(Action onClick)
    {
        clicked = onClick;
        proc = OnMouse;
        using var ready = new ManualResetEventSlim();
        Dispatcher? started = null;
        var worker = new Thread(() => { started = Dispatcher.CurrentDispatcher; ready.Set(); Dispatcher.Run(); })
            { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        ready.Wait();
        thread = started!;
    }

    public void Hold(Native.Point middle, double reach) => thread.BeginInvoke(DispatcherPriority.Send, () =>
    {
        (centre, radius, released) = (middle, reach, false);
        if (hook == 0) hook = Native.SetWindowsHookEx(14, proc, Native.GetModuleHandle(null), 0);
    });

    public void Release() => thread.BeginInvoke(DispatcherPriority.Send, () =>
    {
        released = true;
        if (!buttonDown) Unhook();      // otherwise stay to catch the button coming up, so no app sees half a click
    });

    void Unhook()
    {
        if (hook != 0) Native.UnhookWindowsHookEx(hook);
        hook = 0;
    }

    nint OnMouse(int code, nint message, ref Native.MouseInfo info)
    {
        if (code >= 0 && message == 0x201 && !released)
        {
            buttonDown = true;
            clicked();
            return 1;
        }
        if (code >= 0 && message == 0x202 && buttonDown)
        {
            buttonDown = false;
            if (released) thread.BeginInvoke(() => { if (released && !buttonDown) Unhook(); });
            return 1;
        }
        if (code >= 0 && message == 0x200 && !released)
        {
            double x = info.At.X - centre.X, y = info.At.Y - centre.Y, far = Math.Sqrt(x * x + y * y);
            if (far > radius)
            {
                Native.SetCursorPos((int)(centre.X + x / far * radius), (int)(centre.Y + y / far * radius));
                return 1;
            }
        }
        return Native.CallNextHookEx(hook, code, message, ref info);
    }
}
