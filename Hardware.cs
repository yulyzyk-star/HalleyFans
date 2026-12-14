using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace HalleyFans;

internal readonly struct Sample
{
    public readonly int Temperature, Left, Right, Flags;
    public Sample(int temperature, int left, int right, int flags)
    { Temperature = temperature; Left = left; Right = right; Flags = flags; }
    public override string ToString() => $"{Temperature} °C  |  {Left} / {Right} об/мин  |  режим {Flags:X2}";
}

// HalleyM (NB5533), IT8320 V02.12.00. Not the standard ACPI EC channel.
internal sealed class Hardware : IDisposable
{
    const string Lib = @"C:\Program Files\PawnIO\PawnIOLib.dll";
    [DllImport(Lib)] static extern int pawnio_open(out IntPtr h);
    [DllImport(Lib)] static extern int pawnio_load(IntPtr h, byte[] blob, UIntPtr length);
    [DllImport(Lib)] static extern int pawnio_execute(IntPtr h, string function, ulong[] input, UIntPtr count, [Out] ulong[] output, UIntPtr size, out UIntPtr written);
    [DllImport(Lib)] static extern int pawnio_close(IntPtr h);
    const int Status = 0x25D, Data = 0x25C;
    const int FanMask = 0x0A;
    readonly Mutex bus = new Mutex(false, @"Global\Access_ISABUS.HTP.Method");
    readonly ulong[] input = new ulong[2], output = new ulong[1];
    readonly byte[] request = new byte[64];
    readonly IntPtr handle;
    ManagementObject oem;

    static ManagementObject First(string scope, string name)
    {
        using var search = new ManagementObjectSearcher(scope, "SELECT * FROM " + name);
        using var results = search.Get();
        foreach (ManagementObject item in results) return item;
        throw new IOException("Нет доступа к " + name);
    }

    public Hardware()
    {
        using var board = First(@"root\CIMV2", "Win32_BaseBoard");
        using var bios = First(@"root\CIMV2", "Win32_BIOS");
        if ((string)board["Manufacturer"] != "HONOR" || (string)board["Product"] != "HYM-WXX-PCB" ||
            (string)board["Version"] != "M1010" || (string)bios["SMBIOSBIOSVersion"] != "2.12" ||
            Convert.ToInt32(bios["EmbeddedControllerMajorVersion"]) != 2 || Convert.ToInt32(bios["EmbeddedControllerMinorVersion"]) != 12)
            throw new NotSupportedException("Только для HONOR HYM-WXX-PCB M1010, BIOS и EC 2.12.");
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("LpcIO.bin");
        using var reader = new BinaryReader(stream);
        var module = reader.ReadBytes((int)stream.Length);
        Marshal.ThrowExceptionForHR(pawnio_open(out handle));
        try
        {
            Marshal.ThrowExceptionForHR(pawnio_load(handle, module, (UIntPtr)module.Length));
            Locked(() => { Call("ioctl_select_slot", 0); return 0; });
        }
        catch { Dispose(); throw; }
    }

    public void Dispose()
    {
        oem?.Dispose();
        pawnio_close(handle);
        bus.Dispose();
    }

    T Locked<T>(Func<T> action)
    {
        try { if (!bus.WaitOne(600)) throw new IOException("Шина контроллера занята."); }
        catch (AbandonedMutexException) { /* Windows transferred ownership. */ }
        try { return action(); } finally { bus.ReleaseMutex(); }
    }

    int Call(string name, int port, int value = -1)
    {
        input[0] = (ulong)port;
        input[1] = (ulong)value;
        bool read = name == "ioctl_pio_inb";
        int hr = pawnio_execute(handle, name, input, (UIntPtr)(value < 0 ? 1 : 2), output, (UIntPtr)(read ? 1 : 0), out var n);
        Marshal.ThrowExceptionForHR(hr);
        if (read && n.ToUInt64() != 1) throw new IOException("Нет ответа PM2.");
        return (int)output[0];
    }

    void Wait(int expected)
    {
        long end = Stopwatch.GetTimestamp() + Stopwatch.Frequency / 25;
        do
        {
            if ((Call("ioctl_pio_inb", Status) & 3) == expected) return;
            Thread.SpinWait(150);
        } while (Stopwatch.GetTimestamp() < end);
        throw new TimeoutException("PM2 не отвечает или занят.");
    }

    // Firmware dispatch 0x11544..0x11550, data handlers 0x111a4, 0x11274, 0x11298.
    void Send(int command, int data)
    {
        Wait(0);
        Call("ioctl_pio_outb", Status, command);
        Wait(0);
        Call("ioctl_pio_outb", Data, data);
    }
    int Byte() { Wait(1); return Call("ioctl_pio_inb", Data); }
    int Flags() { Send(0xD5, 0x12); return Byte() & FanMask; }
    int Rpm(int channel) { Send(0xD5, channel); return Byte() | (Byte() << 8); }

    int Sensor(byte function, byte channel)
    {
        oem ??= First(@"root\WMI", "OemWMIMethod");
        request[0] = 2; request[1] = function; request[2] = channel;
        using var args = oem.GetMethodParameters("OemWMIfun");
        args["u8Input"] = request;
        using var reply = oem.InvokeMethod("OemWMIfun", args, null);
        var b = (byte[])reply["u8Output"];
        if (b.Length < 3 || b[0] != 0 || (function == 2 && b[1] != 0)) throw new IOException("Ошибка датчика HONOR.");
        return function == 2 ? b[2] : b[1] | (b[2] << 8);
    }

    public Sample Read()
    {
        int t = Sensor(2, 0), a = Sensor(8, 0), b = Sensor(8, 1);
        var s = Locked(() => new Sample(t, Rpm(0x13), Rpm(0x19), Flags()));
        if (t < 5 || t > 110 || s.Left > 8200 || s.Right > 8200 || Math.Abs(s.Left - a) > 250 || Math.Abs(s.Right - b) > 250)
            throw new IOException("Показания WMI и PM2 недостоверны. Проверь охлаждение.");
        return s;
    }

    public void Set(int left, int right, bool entering, Action checkLease)
    {
        // Below 19 the EC stops the fan. Never allow this, even for a single tick.
        if (left < 2200 || right < 2200 || left > 4400 || right > 4400 || left % 100 != 0 || right % 100 != 0)
            throw new ArgumentOutOfRangeException("RPM");
        Locked(() => {
            checkLease();
            if (Flags() != (entering ? 0 : FanMask)) throw new IOException("Режим изменён вне программы.");
            // Prime BOTH setpoints before switching either loop away from firmware.
            Send(0xD6, left / 100); Wait(0);
            Send(0xD7, right / 100); Wait(0);
            if (entering)
            {
                Send(0xD5, 0x11); Wait(0);
                Send(0xD5, 0x17); Wait(0);
            }
            if (Flags() != FanMask) throw new IOException("Ручной режим не подтверждён.");
            return 0;
        });
    }

    public void Auto()
    {
        Locked(() => {
            // These handlers clear both the enable bit and that channel's target.
            try { Send(0xD5, 0x10); Wait(0); }
            finally { Send(0xD5, 0x16); Wait(0); }
            if (Flags() != 0) throw new IOException("Не подтверждён возврат автоматики!");
            return 0;
        });
    }
}
