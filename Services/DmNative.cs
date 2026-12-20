using System;
using System.Runtime.InteropServices;

namespace DiskMap.Services;

[StructLayout(LayoutKind.Sequential)]
public struct DmNode
{
    public long PathOffset;
    public int PathLen;
    public uint Flags;
    public int Parent;
    public int FirstChild;
    public int NextSibling;
    public ushort Depth;
    public ushort Attributes;
    public ulong Size;
    public ulong Disk;
    public ulong FileCount;
    public ulong DirCount;
    public ulong Created;
    public ulong Modified;
    public ulong Accessed;

    public bool IsDir => (Flags & 1u) != 0;
    public bool IsRoot => (Flags & 2u) != 0;
    public bool IsDeleted => (Flags & 4u) != 0;
}

[StructLayout(LayoutKind.Sequential)]
public struct DmProgress
{
    public ulong Dirs;
    public ulong Files;
    public ulong Logical;
    public ulong Disk;
    public ulong Errors;
    public double ElapsedMs;
    public uint State;
    public uint ErrorCode;
}

[StructLayout(LayoutKind.Sequential)]
public struct DmResult
{
    public IntPtr NodesPtr;
    public ulong NodeCount;
    public IntPtr PathsPtr;
    public ulong PathsLen;
    public int RootIndex;
    public ulong TotalDirs;
    public ulong TotalFiles;
    public ulong TotalLogical;
    public ulong TotalDisk;
    public ulong ClusterSize;
    public double ScanMs;
    public double BuildMs;
}

[StructLayout(LayoutKind.Sequential)]
public struct DmDelta
{
    public IntPtr NodesPtr;
    public ulong NodeCount;
    public IntPtr PathsPtr;
    public ulong PathsLen;
    public ulong TotalNodes;
}

public static class DmNative
{
    private const string Lib = "diskmapper_core.dll";

    public const uint StateRunning = 0;
    public const uint StateDone = 1;
    public const uint StateCancelled = 2;
    public const uint StateError = 3;

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern IntPtr dm_scan_start(IntPtr rootUtf8, nuint rootLen, uint threads, ulong guiCoreMask);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint dm_progress(IntPtr handle, out DmProgress progress);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int dm_live_poll(IntPtr handle, ulong since, out DmDelta delta);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern int dm_result(IntPtr handle, out DmResult result);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void dm_cancel(IntPtr handle);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern void dm_free(IntPtr handle);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    public static extern uint dm_version();
}
