using System;
using System.Text;

namespace DiskMap.Services;

/// <summary>An in-flight native scan. Poll progress, then take the result.</summary>
public sealed class ScanSession : IDisposable
{
    private IntPtr _handle;

    public string Root { get; }

    private ScanSession(IntPtr handle, string root)
    {
        _handle = handle;
        Root = root;
    }

    public static string NormalizeRoot(string input)
    {
        string s = (input ?? string.Empty).Trim().Trim('"').Replace('/', '\\');
        if (s.Length == 0) return s;
        while (s.Length > 3 && s.EndsWith('\\')) s = s[..^1];
        if (s.Length == 2 && s[1] == ':') s += "\\";
        return s;
    }

    public static ScanSession Start(string path, uint threads)
    {
        string root = NormalizeRoot(path);
        byte[] utf8 = Encoding.UTF8.GetBytes(root);
        IntPtr h;
        unsafe
        {
            fixed (byte* p = utf8)
            {
                h = DmNative.dm_scan_start((IntPtr)p, (nuint)utf8.Length, threads);
            }
        }
        if (h == IntPtr.Zero)
            throw new InvalidOperationException("无法启动扫描（路径无效）");
        return new ScanSession(h, root);
    }

    public DmProgress Poll()
    {
        if (_handle == IntPtr.Zero) throw new ObjectDisposedException(nameof(ScanSession));
        DmNative.dm_progress(_handle, out var p);
        return p;
    }

    public bool RefreshLive(LiveScanData live) => RefreshLive(live, out _, out _);

    public bool RefreshLive(LiveScanData live, out double nativeMs, out double appendMs)
    {
        nativeMs = 0;
        appendMs = 0;
        if (_handle == IntPtr.Zero || live == null) return false;
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        int ok = DmNative.dm_live_poll(_handle, (ulong)live.Count, out var delta);
        long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
        nativeMs = (t1 - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (ok == 0) return false;
        live.AppendDelta(ref delta);
        long t2 = System.Diagnostics.Stopwatch.GetTimestamp();
        appendMs = (t2 - t1) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        return true;
    }

    /// <summary>Returns the finished result (transferring handle ownership) or null if not ready.</summary>
    public ScanResult TakeResult()
    {
        if (_handle == IntPtr.Zero) return null;
        if (DmNative.dm_result(_handle, out var info) == 0) return null;
        IntPtr h = _handle;
        _handle = IntPtr.Zero;
        return ScanResult.FromHandle(h, info, Root);
    }

    public void Cancel()
    {
        if (_handle != IntPtr.Zero) DmNative.dm_cancel(_handle);
    }

    public void Dispose()
    {
        if (_handle != IntPtr.Zero)
        {
            DmNative.dm_free(_handle);
            _handle = IntPtr.Zero;
        }
    }
}
