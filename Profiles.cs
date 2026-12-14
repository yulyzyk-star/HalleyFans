using System;
using System.IO;
using System.Linq;

namespace HalleyFans;

internal static class Profiles
{
    public static readonly string[] Names = { "Тихий", "Сбалансированный", "Производительный", "Своя кривая" };
    public static readonly int[][] Presets = {
        new[] { 2200, 2400, Controller.Floor(65), 4100 },
        new[] { 2400, 2800, 3500, 4200 },
        new[] { 2800, 3300, 3900, 4400 }
    };
    static readonly string Settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HalleyFans.curve");

    // The four actual setpoints identify the profile, including curves from older versions.
    public static int Index(int[] points)
    {
        for (int i=0; i<Presets.Length; i++)
        {
            int[] p = Presets[i];
            if (p[0]==points[0] && p[1]==points[1] && p[2]==points[2] && p[3]==points[3]) return i;
        }
        return Presets.Length;
    }
    public static string Name(int[] points) => Names[Index(points)];

    public static bool Valid(int[] points)
    {
        if (points.Length != 4) return false;
        int min = 2200;
        foreach (int rpm in points)
        {
            if (rpm < min || rpm > 4400 || rpm % 100 != 0) return false;
            min = rpm;
        }
        return true;
    }

    public static int[] Load()
    {
        try
        {
            using var stream = File.OpenRead(Settings);
            if (stream.Length > 128) return null;
            using var reader = new StreamReader(stream);
            var points = new int[4];
            for (int i=0; i<points.Length; i++)
                if (!int.TryParse(reader.ReadLine(), out points[i])) return null;
            return reader.EndOfStream && Valid(points) ? points : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static void Save(int[] points)
    {
        // Do not leave a partially written profile for the next logon.
        string temp = Settings + "." + Path.GetRandomFileName();
        try
        {
            File.WriteAllLines(temp, points.Select(v => v.ToString()));
            if (File.Exists(Settings)) File.Replace(temp, Settings, null);
            else File.Move(temp, Settings);
        }
        finally { File.Delete(temp); }
    }
}
