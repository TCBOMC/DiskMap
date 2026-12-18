using System;
using System.Diagnostics;
using System.IO;

namespace DiskMap.Services;

/// <summary>Temporary performance diagnostics for scan-time UI stalls.</summary>
internal static class PerfDiag
{
    private static readonly object _lock = new();
    private static readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskMap", "perf.log");

    public static bool Enabled { get; set; } = true;

    public static void Write(string msg)
    {
        if (!Enabled) return;
        try
        {
            lock (_lock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                File.AppendAllText(_path, $"{DateTime.Now:HH:mm:ss.fff} {msg}\r\n");
            }
        }
        catch
        {
        }
    }

    public static double Ms(Stopwatch sw) => sw.Elapsed.TotalMilliseconds;
}
