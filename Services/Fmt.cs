using System.Globalization;

namespace DiskMap.Services;

public static class Fmt
{
    public static string Human(ulong n)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB", "PB" };
        double v = n;
        int i = 0;
        while (v >= 1024.0 && i < units.Length - 1)
        {
            v /= 1024.0;
            i++;
        }
        return i == 0 ? $"{n} B" : v.ToString("0.##", CultureInfo.InvariantCulture) + " " + units[i];
    }

    public static string Count(ulong n) => n.ToString("N0", CultureInfo.InvariantCulture);

    public static string Percent(ulong part, ulong total)
    {
        if (total == 0) return "0%";
        double p = part * 100.0 / total;
        if (p >= 10) return p.ToString("0.#", CultureInfo.InvariantCulture) + "%";
        if (p >= 0.1) return p.ToString("0.##", CultureInfo.InvariantCulture) + "%";
        return p.ToString("0.###", CultureInfo.InvariantCulture) + "%";
    }
}
