using System;
using System.Runtime.InteropServices;

static class Native
{
    [StructLayout(LayoutKind.Sequential)] public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] public struct KeyInfo { public uint Vk, Scan, Flags, Time; public nint Extra; }
    [StructLayout(LayoutKind.Sequential)] public struct KeyInput { public ushort Vk, Scan; public uint Flags, Time; public nint Extra; }
    // 40 bytes matches the native INPUT size on x64, whose union is sized by MOUSEINPUT.
    [StructLayout(LayoutKind.Explicit, Size = 40)] public struct Input { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public KeyInput Key; }
    [StructLayout(LayoutKind.Sequential)] public struct MouseInfo { public Point At; public uint Data, Flags, Time; public nint Extra; }
    public delegate nint HookProc(int code, nint message, ref KeyInfo info);

    [DllImport("user32.dll", SetLastError = true)] public static extern nint SetWindowsHookEx(int id, HookProc proc, nint module, uint thread);
    public delegate nint MouseHookProc(int code, nint message, ref MouseInfo info);
    [DllImport("user32.dll", SetLastError = true)] public static extern nint SetWindowsHookEx(int id, MouseHookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint message, ref MouseInfo info);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern int SHCreateItemFromParsingName(string name, nint context, ref Guid kind, out nint item);
    [DllImport("user32.dll")] public static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32.dll")] public static extern nint CallNextHookEx(nint hook, int code, nint message, ref KeyInfo info);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", SetLastError = true)] public static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("kernel32.dll")] public static extern nint GetModuleHandle(string? name);

    [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] public static extern nint MonitorFromPoint(Point point, uint flags);
    [DllImport("user32.dll")] public static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] public static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(nint window, nint after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] public static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll")] public static extern nint SetWindowLongPtr(nint window, int index, nint value);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmFlush();

    [StructLayout(LayoutKind.Sequential)] public struct Placement { public int Length; public uint Flags, Show; public Point Min, Max; public Rect Normal; }
    public delegate bool WindowProc(nint window, nint data);
    [DllImport("user32.dll")] public static extern bool EnumWindows(WindowProc proc, nint data);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] public static extern bool IsIconic(nint window);
    [DllImport("user32.dll")] public static extern bool IsZoomed(nint window);
    [DllImport("user32.dll")] public static extern nint GetWindow(nint window, uint relation);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")] public static extern int GetWindowTextLength(nint window);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(nint window, out Rect rect);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(nint window, int show);
    [DllImport("user32.dll")] public static extern bool SetWindowPlacement(nint window, ref Placement placement);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] public static extern nint GetForegroundWindow();
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(nint window, int attribute, out Rect value, int size);
    [DllImport("kernel32.dll")] public static extern nint GetCurrentProcess();
    [DllImport("kernel32.dll")] public static extern bool K32EmptyWorkingSet(nint process);
    [DllImport("kernel32.dll")] public static extern nint OpenProcess(uint access, bool inherit, uint id);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(nint handle);
    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(nint process, uint flags, [Out] char[] name, ref int length);

    [DllImport("user32.dll")] public static extern nint GetDC(nint window);
    [DllImport("user32.dll")] public static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] public static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] public static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] public static extern nint CreateCompatibleBitmap(nint dc, int w, int h);
    [DllImport("gdi32.dll")] public static extern nint SelectObject(nint dc, nint item);
    [DllImport("gdi32.dll")] public static extern bool DeleteObject(nint item);
    [DllImport("gdi32.dll")] public static extern int SetStretchBltMode(nint dc, int mode);
    [DllImport("gdi32.dll")] public static extern bool BitBlt(nint to, int x, int y, int w, int h, nint from, int sx, int sy, uint op);
    [DllImport("gdi32.dll")] public static extern bool StretchBlt(nint to, int x, int y, int w, int h, nint from, int sx, int sy, int sw, int sh, uint op);

    /// The id Windows groups a window under on the taskbar, or nothing if it has none of its own.
    public static string AppId(nint window)
    {
        var kind = typeof(IPropertyStore).GUID;
        if (SHGetPropertyStoreForWindow(window, ref kind, out var store) != 0) return "";
        var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
        string id = store.GetValue(ref key, out var value) == 0 && value.Type == 31 ? Marshal.PtrToStringUni(value.Data) ?? "" : "";
        PropVariantClear(ref value);
        Marshal.ReleaseComObject(store);
        return id;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PropertyKey { public Guid Format; public uint Id; }
    [StructLayout(LayoutKind.Sequential)] struct PropVariant { public ushort Type, A, B, C; public nint Data, More; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [DllImport("shell32.dll")] static extern int SHGetPropertyStoreForWindow(nint window, ref Guid kind, out IPropertyStore store);
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);
}
