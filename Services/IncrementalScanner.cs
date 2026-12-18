using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DiskMap.Services;

internal struct DirEntry
{
    public string Name;
    public string FullPath;
    public bool IsDir;
    public ulong Size;
    public ulong Disk;
}

/// <summary>
/// 增量扫描用的轻量目录枚举/文件属性读取，语义与 Rust 扫描核一致：
/// 跳过 reparse point，稀疏/压缩文件用 GetCompressedFileSizeW，0 字节文件计 1 簇。
/// </summary>
internal static unsafe class IncrementalScanner
{
    private const uint ATTR_DIRECTORY = 0x10;
    private const uint ATTR_SPARSE = 0x200;
    private const uint ATTR_REPARSE = 0x400;
    private const uint ATTR_COMPRESSED = 0x800;
    private const uint FIND_EX_INFO_BASIC = 1;
    private const uint FIND_FIRST_EX_LARGE_FETCH = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint Low;
        public uint High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WIN32_FIND_DATAW
    {
        public uint Attributes;
        public FILETIME CreationTime;
        public FILETIME LastAccessTime;
        public FILETIME LastWriteTime;
        public uint SizeHigh;
        public uint SizeLow;
        public uint Reserved0;
        public uint Reserved1;
        public fixed char FileName[260];
        public fixed char AlternateFileName[14];
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindFirstFileExW(string lpFileName, uint fInfoLevelId, WIN32_FIND_DATAW* lpFindFileData,
        uint fSearchOp, IntPtr lpSearchFilter, uint dwAdditionalFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool FindNextFileW(IntPtr hFindFile, WIN32_FIND_DATAW* lpFindFileData);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FindClose(IntPtr hFindFile);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetCompressedFileSizeW(string lpFileName, out uint lpFileSizeHigh);

    private static string Prefixed(string path)
    {
        if (path.StartsWith("\\\\?\\", StringComparison.Ordinal)) return path;
        return "\\\\?\\" + path;
    }

    private static ulong CompressedSize(string path)
    {
        uint lo = GetCompressedFileSizeW(Prefixed(path), out uint hi);
        if (lo == 0xFFFFFFFF)
        {
            int err = Marshal.GetLastWin32Error();
            if (err != 0) return ulong.MaxValue;
        }
        return ((ulong)hi << 32) | lo;
    }

    private static ulong ComputeDisk(string path, uint attrs, ulong size, ulong cluster)
    {
        if (cluster == 0) cluster = 4096;
        if ((attrs & (ATTR_SPARSE | ATTR_COMPRESSED)) != 0)
        {
            ulong cs = CompressedSize(path);
            if (cs != ulong.MaxValue) return cs;
        }
        if (size == 0) return cluster;
        return (size + cluster - 1) / cluster * cluster;
    }

    private static string ReadName(WIN32_FIND_DATAW* data)
    {
        char* p = data->FileName;
        int len = 0;
        while (len < 260 && p[len] != '\0') len++;
        return len == 0 ? string.Empty : new string(p, 0, len);
    }

    private static string Combine(string dir, string name)
    {
        if (dir.EndsWith('\\')) return dir + name;
        return dir + "\\" + name;
    }

    /// <summary>枚举单个目录的直接子项（不递归）。</summary>
    public static List<DirEntry> EnumerateDirectory(string dir, ulong cluster)
    {
        var list = new List<DirEntry>();
        string pattern = dir.EndsWith('\\') ? dir + "*" : dir + "\\*";
        if (pattern.Length >= 248) pattern = Prefixed(pattern);

        WIN32_FIND_DATAW data = default;
        IntPtr h = FindFirstFileExW(pattern, FIND_EX_INFO_BASIC, &data, 0, IntPtr.Zero, FIND_FIRST_EX_LARGE_FETCH);
        if (h == new IntPtr(-1)) return list;
        try
        {
            do
            {
                uint attrs = data.Attributes;
                string name = ReadName(&data);
                if (name.Length == 0 || name == "." || name == "..") continue;
                if ((attrs & ATTR_REPARSE) != 0) continue;
                string full = Combine(dir, name);
                if ((attrs & ATTR_DIRECTORY) != 0)
                {
                    list.Add(new DirEntry { Name = name, FullPath = full, IsDir = true });
                }
                else
                {
                    ulong size = ((ulong)data.SizeHigh << 32) | data.SizeLow;
                    ulong disk = ComputeDisk(full, attrs, size, cluster);
                    list.Add(new DirEntry { Name = name, FullPath = full, IsDir = false, Size = size, Disk = disk });
                }
            } while (FindNextFileW(h, &data));
        }
        finally
        {
            FindClose(h);
        }
        return list;
    }

    /// <summary>读取单个文件的逻辑大小与实际占用；文件不存在、是目录或 reparse point 时返回 false。</summary>
    public static bool TryStatFile(string fullPath, ulong cluster, out ulong size, out ulong disk)
    {
        size = 0;
        disk = 0;
        string target = fullPath.Length >= 248 ? Prefixed(fullPath) : fullPath;
        WIN32_FIND_DATAW data = default;
        IntPtr h = FindFirstFileExW(target, FIND_EX_INFO_BASIC, &data, 0, IntPtr.Zero, FIND_FIRST_EX_LARGE_FETCH);
        if (h == new IntPtr(-1)) return false;
        try
        {
            uint attrs = data.Attributes;
            if ((attrs & ATTR_DIRECTORY) != 0 || (attrs & ATTR_REPARSE) != 0) return false;
            size = ((ulong)data.SizeHigh << 32) | data.SizeLow;
            disk = ComputeDisk(fullPath, attrs, size, cluster);
            return true;
        }
        finally
        {
            FindClose(h);
        }
    }
}
