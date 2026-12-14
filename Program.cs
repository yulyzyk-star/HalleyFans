using System;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace HalleyFans;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool testing = args.Length == 1 && args[0] == "--boost-test";
        try
        {
            if (args.Length == 2 && args[0] == "--guard") return Guard.Watch(args[1]);
            bool startup = args.Length == 1 && args[0] == "--startup";
            using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\HalleyFans-Show");
            using var instance = new Mutex(true, @"Global\HalleyFans-HYM-M1010", out bool first);
            if (!first)
            {
                if (testing) throw new InvalidOperationException("Сначала закрой Halley Fans.");
                if (!startup) show.Set();
                return 0;
            }
            using (var driver = new ServiceController("PawnIO"))
            {
                if (driver.Status == ServiceControllerStatus.Stopped) driver.Start();
                driver.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(10));
            }
            using var control = new Controller();
            if (testing) return BoostTest(control);
            using var main = new Dashboard(control, startup);
            main.Run(show);
            return 0;
        }
        catch (Exception ex)
        {
            if (testing) File.AppendAllText(Log, ex.ToString() + Environment.NewLine, Encoding.UTF8);
            else MessageBox.Show(ex.Message + "\nЕсли вентиляторы не вернулись в автоматический режим, перезагрузи ноутбук.", "Halley Fans", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }
    }

    static string Log => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "boost-test.log");
    static int BoostTest(Controller control)
    {
        using var log = new StreamWriter(Log, false, Encoding.UTF8) { AutoFlush = true };
        var start = control.Read();
        log.WriteLine("Авто: " + start);
        int left = Math.Max(3800, Math.Min(4400, ((start.Left + 599) / 100) * 100));
        int right = Math.Max(3800, Math.Min(4400, ((start.Right + 599) / 100) * 100));
        log.WriteLine($"Проверка: {left} / {right}");
        bool responded = false;
        try
        {
            var before = control.Start(left, right, true);
            log.WriteLine("До включения: " + before);
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 5500)
            {
                Thread.Sleep(650);
                var s = control.Read();
                log.WriteLine($"{clock.ElapsedMilliseconds} мс: {s}");
                if (s.Left < before.Left - 180 || s.Right < before.Right - 180) throw new IOException("Обороты снизились при тесте.");
                control.Update(s, left, right);
                if (s.Left >= before.Left + 120 && s.Right >= before.Right + 120 &&
                    Math.Abs(s.Left - control.Left) <= 170 && Math.Abs(s.Right - control.Right) <= 170)
                { responded = true; break; }
            }
        }
        finally
        {
            control.Stop();
            var after = control.Read();
            log.WriteLine("Возврат: " + after);
            if (after.Flags != 0) throw new IOException("Не подтверждён возврат управления.");
        }
        Thread.Sleep(2000);
        var auto = control.Read();
        log.WriteLine("Авто через 2 с: " + auto);
        return responded && auto.Flags == 0 ? 0 : 2;
    }
}
