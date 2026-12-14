using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace HalleyFans;

// A second process owns an independent PawnIO session. It never sets a speed.
// Heartbeats come from the same thread that checks temperature and both tachometers.
internal sealed class Guard : IDisposable
{
    readonly string key = "HalleyFans-" + Guid.NewGuid().ToString("N");
    readonly EventWaitHandle ready, pulse, finished, expired;
    readonly Process process;
    readonly Stopwatch age = new Stopwatch();

    public Guard()
    {
        ready = new EventWaitHandle(false, EventResetMode.ManualReset, key + "Ready");
        pulse = new EventWaitHandle(false, EventResetMode.AutoReset, key + "Pulse");
        finished = new EventWaitHandle(false, EventResetMode.ManualReset, key + "Done");
        expired = new EventWaitHandle(false, EventResetMode.ManualReset, key + "Expired");
        try
        {
            process = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--guard " + key) { UseShellExecute = false });
            if (!ready.WaitOne(7000) || process.HasExited) throw new IOException("Не запустилась защита возврата к автоматике.");
            age.Start();
        }
        catch { Dispose(); throw; }
    }
    public void Check()
    {
        if (process.HasExited || expired.WaitOne(0) || age.ElapsedMilliseconds > 4000)
            throw new IOException("Контроль оборотов прерван. Проверь автоматику.");
    }
    public void Heartbeat() { Check(); pulse.Set(); age.Restart(); }
    public void Dispose()
    {
        finished.Set(); process?.Dispose(); ready.Dispose(); pulse.Dispose(); finished.Dispose(); expired.Dispose();
    }
    public static int Watch(string key)
    {
        using var ready = EventWaitHandle.OpenExisting(key + "Ready");
        using var finished = EventWaitHandle.OpenExisting(key + "Done");
        using var pulse = EventWaitHandle.OpenExisting(key + "Pulse");
        using var expired = EventWaitHandle.OpenExisting(key + "Expired");
        using var hw = new Hardware();
        var handles = new WaitHandle[] { finished, pulse };
        ready.Set();
        while (true)
        {
            int result = WaitHandle.WaitAny(handles, 5000);
            if (result == 0) return 0;
            if (result == 1) continue;
            expired.Set();
            hw.Auto();
            return 0;
        }
    }
}

internal sealed class Controller : IDisposable
{
    readonly Hardware hw = new Hardware();
    Guard guard;
    public bool Active => guard != null;
    public int Left { get; private set; }
    public int Right { get; private set; }
    public const int Hot = 80;
    public static int Floor(int t) => t >= 75 ? 4100 : t >= 70 ? 3700 : t >= 60 ? 2800 : 2200;
    public static int Target(int[] curve, int t)
    {
        if (t <= 45) return curve[0];
        if (t >= 75) return curve[3];
        int index = (t - 45) / 10, delta = (t - 45) % 10;
        int weighted = curve[index] * (10 - delta) + curve[index + 1] * delta;
        return ((weighted + 500) / 1000) * 100;
    }
    public Sample Read()
    {
        var s = hw.Read();
        if (Active)
        {
            guard.Check();
            if (s.Flags != 10) throw new IOException("Контроллер изменил режим.");
            Check(s);
        }
        return s;
    }
    static void Check(Sample s)
    {
        if (s.Temperature >= Hot || s.Temperature < 15) throw new IOException("Температура вне рабочего диапазона.");
        if (s.Left < 1000 || s.Right < 1000) throw new IOException("Один из вентиляторов не набрал обороты.");
    }
    public Sample Start(int left, int right, bool boostTest = false)
    {
        if (Active) throw new InvalidOperationException("Сначала верни автоматический режим.");
        var s = Read();
        if (s.Flags != 0) throw new IOException("Контроллер уже в ручном режиме.");
        Check(s);
        guard = new Guard();
        try
        {
            s = hw.Read();
            Check(s);
            if (boostTest && (s.Left + 150 > left || s.Right + 150 > right))
                throw new IOException("Недостаточно запаса для теста с повышением оборотов.");
            Update(s, left, right, true);
            return s;
        }
        catch { Stop(); throw; }
    }
    public void Update(Sample s, int left, int right, bool entering = false)
    {
        Check(s);
        int floor = Floor(s.Temperature);
        left = Math.Max(left, floor); right = Math.Max(right, floor);
        if (entering || Left != left || Right != right)
        {
            hw.Set(left, right, entering, guard.Check);
            Left = left; Right = right;
        }
        guard.Heartbeat();
    }
    public void Stop()
    {
        if (!Active) return;
        hw.Auto();
        guard.Dispose(); guard = null;
    }
    public void Recover() { if (Active) Stop(); else if (Read().Flags != 0) hw.Auto(); }
    public void Dispose()
    {
        try { Stop(); } finally { hw.Dispose(); }
    }
}
