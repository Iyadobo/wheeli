using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

/// The wheel's sounds, made from scratch at startup and played from their own thread.
/// The audio device is only held while the wheel is in use.
sealed class Sounds
{
    // Loudness of each sound, where 1 is as loud as the computer goes.
    const double OpenLevel = .035, TickLevel = .06, PickLevel = .10, LockLevel = .075, FuseLevel = .11, SwitchLevel = .07;
    const double NoteGap = .045;        // seconds between the two notes of a fusion
    const int Rate = 48000, Voices = 3;

    readonly record struct Clip(nint Data, int Bytes);

    readonly Dispatcher thread;
    readonly Clip open, pick, lockIn, fuse, on, off;
    readonly Dictionary<(double Angle, double First, double Second), Clip> ticks = new();
    readonly List<(nint Device, nint Header)> voices = new();
    DispatcherTimer rest = null!;
    int next;

    public bool Enabled { get; set; } = true;

    public Sounds()
    {
        var random = new Random(7);
        double soft = 0;
        // A breath of filtered noise that swells and goes.
        open = Make(.13, 0, OpenLevel, (t, end) =>
        {
            soft += (random.NextDouble() * 2 - 1 - soft) * (.05 + .12 * t / end);
            return soft * 2.2 * Math.Pow(Math.Sin(Math.PI * t / end), 2);
        });
        // A soft knock with a short, clear note on top.
        pick = Make(.17, 0, PickLevel, (t, _) =>
            .75 * Math.Sin(2 * Math.PI * (120 * t + 1.6 * (1 - Math.Exp(-t / .018)))) * Math.Exp(-t / .028) +
            .28 * Tone(880, t) * Math.Exp(-t / .040) + .16 * Tone(1320, t) * Math.Exp(-t / .032));
        // A latch closing: a small click, then a firmer one.
        lockIn = Make(.12, 0, LockLevel, (t, _) =>
            .5 * Tone(2100, t) * Math.Exp(-t / .004) +
            (t < .028 ? 0 : (.8 * Tone(520, t - .028) + .35 * Tone(1560, t - .028)) * Math.Exp(-(t - .028) / .018)));
        // The pick's knock, with a bright clink as the two meet.
        fuse = Make(.30, 0, FuseLevel, (t, _) =>
            .75 * Math.Sin(2 * Math.PI * (120 * t + 1.6 * (1 - Math.Exp(-t / .018)))) * Math.Exp(-t / .028) +
            .26 * Tone(880, t) * Math.Exp(-t / .040) +
            (t < .035 ? 0 : (.30 * Tone(1760, t - .035) + .17 * Tone(2637, t - .035)) * Math.Exp(-(t - .035) / .055)));
        // Two soft notes: up for on, down for off.
        on = MakeSwitch(660, 990);
        off = MakeSwitch(660, 440);
        using var ready = new ManualResetEventSlim();
        Dispatcher? started = null;
        var worker = new Thread(() =>
        {
            started = Dispatcher.CurrentDispatcher;
            rest = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            rest.Tick += (_, _) => Close();
            ready.Set();
            Dispatcher.Run();
        }) { IsBackground = true, Priority = ThreadPriority.AboveNormal };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        ready.Wait();
        thread = started!;
    }

    /// Gets the audio device ready ahead of time, so the first sound is not late.
    public void Wake() { if (Enabled) thread.BeginInvoke(Ready); }
    public void Open() => Play(open);
    public void Pick() => Play(pick);
    public void Lock() => Play(lockIn);
    public void Fuse() => Play(fuse);
    public void Switch(bool to) => Play(to ? on : off);

    /// Each direction ticks at its own pitch, slightly to its own side. Two apps make two quick notes,
    /// whether they share a segment or one of them is already held. A note is the direction its app sits in.
    public void Tick(double angle, params double[] notes)
    {
        var key = (angle, notes[0], notes.Length > 1 ? notes[1] : -1);
        if (!ticks.TryGetValue(key, out var clip)) ticks[key] = clip = MakeTick(angle, notes);
        Play(clip);
    }

    static Clip MakeSwitch(double first, double second) => Make(.22, 0, SwitchLevel, (t, _) =>
        Tone(first, t) * Math.Exp(-t / .030) + (t < .080 ? 0 : Tone(second, t - .080) * Math.Exp(-(t - .080) / .040)));

    static Clip MakeTick(double angle, double[] notes) =>
        Make(.040 + NoteGap * (notes.Length - 1), .45 * Math.Sin(angle * Math.PI / 180), TickLevel, (t, _) =>
        {
            double sum = 0;
            for (int i = 0; i < notes.Length && t >= i * NoteGap; i++)
            {
                double since = t - i * NoteGap, pitch = 1180 * Math.Pow(2, Math.IEEERemainder(notes[i], 360) / 60 * 2 / 12);
                sum += (.8 * Tone(pitch, since) + .2 * Tone(pitch * 2.4, since)) * Math.Exp(-since / .007);
            }
            return sum;
        });

    static double Tone(double pitch, double t) => Math.Sin(2 * Math.PI * pitch * t);

    static Clip Make(double seconds, double pan, double level, Func<double, double, double> wave)
    {
        int count = (int)(seconds * Rate);
        var mono = new double[count];
        double peak = 0;
        for (int i = 0; i < count; i++)
        {
            double t = (double)i / Rate;
            // Ease both ends to silence, so nothing pops.
            mono[i] = wave(t, seconds) * Math.Min(1, t / .0012) * Math.Min(1, (seconds - t) / .006);
            peak = Math.Max(peak, Math.Abs(mono[i]));
        }
        var stereo = new short[count * 2];
        double left = Math.Min(1, 1 - pan), right = Math.Min(1, 1 + pan);
        for (int i = 0; i < count; i++)
        {
            double v = mono[i] / peak * level * short.MaxValue;
            (stereo[i * 2], stereo[i * 2 + 1]) = ((short)(v * left), (short)(v * right));
        }
        nint data = Marshal.AllocHGlobal(stereo.Length * 2);
        Marshal.Copy(stereo, 0, data, stereo.Length);
        return new Clip(data, stereo.Length * 2);
    }

    void Play(Clip clip)
    {
        if (!Enabled) return;
        thread.BeginInvoke(DispatcherPriority.Send, () =>
        {
            Ready();
            if (voices.Count == 0) return;      // no audio device: stay silent
            var (device, header) = voices[next++ % voices.Count];
            waveOutReset(device);
            waveOutUnprepareHeader(device, header, HeaderSize);
            Marshal.StructureToPtr(new Header { Data = clip.Data, Length = (uint)clip.Bytes }, header, false);
            waveOutPrepareHeader(device, header, HeaderSize);
            waveOutWrite(device, header, HeaderSize);
        });
    }

    void Ready()
    {
        rest.Stop();
        rest.Start();
        if (voices.Count > 0) return;
        var format = new Format { Tag = 1, Channels = 2, Rate = Rate, BytesPerSecond = Rate * 4, Block = 4, Bits = 16 };
        for (int i = 0; i < Voices; i++)
        {
            if (waveOutOpen(out nint device, uint.MaxValue, ref format, 0, 0, 0) != 0) break;
            nint header = Marshal.AllocHGlobal(HeaderSize);
            Marshal.StructureToPtr(new Header(), header, false);
            voices.Add((device, header));
        }
    }

    void Close()
    {
        rest.Stop();
        foreach (var (device, header) in voices)
        {
            waveOutReset(device);
            waveOutUnprepareHeader(device, header, HeaderSize);
            waveOutClose(device);
            Marshal.FreeHGlobal(header);
        }
        voices.Clear();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct Format { public ushort Tag, Channels; public uint Rate, BytesPerSecond; public ushort Block, Bits, Extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct Header { public nint Data; public uint Length, Recorded; public nint User; public uint Flags, Loops; public nint Next, Reserved; }

    static readonly int HeaderSize = Marshal.SizeOf<Header>();

    [DllImport("winmm.dll")] static extern int waveOutOpen(out nint device, uint id, ref Format format, nint callback, nint instance, uint flags);
    [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(nint device, nint header, int size);
    [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(nint device, nint header, int size);
    [DllImport("winmm.dll")] static extern int waveOutWrite(nint device, nint header, int size);
    [DllImport("winmm.dll")] static extern int waveOutReset(nint device);
    [DllImport("winmm.dll")] static extern int waveOutClose(nint device);
}
