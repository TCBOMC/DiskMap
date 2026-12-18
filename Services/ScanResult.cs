using System;
using System.Text;

namespace DiskMap.Services;

/// <summary>Owns a finished native scan result. Valid until Dispose().</summary>
public sealed unsafe class ScanResult : IScanData, IDisposable
{
    private IntPtr _handle;
    private readonly DmNode* _nodes;
    private readonly byte* _paths;

    public int Count { get; }
    public DmNode* NodePtr => _nodes;
    public byte* PathsPtr => _paths;
    public DmResult Info { get; }
    public string RootPath { get; }
    public string RootName { get; }

    private ScanResult(IntPtr handle, DmResult info, DmNode* nodes, byte* paths, string requestedRoot)
    {
        _handle = handle;
        Info = info;
        _nodes = nodes;
        _paths = paths;
        Count = checked((int)info.NodeCount);
        string actual = GetPath(0);
        RootPath = string.IsNullOrEmpty(actual) ? requestedRoot : actual;
        RootName = GetName(0);
    }

    public static ScanResult FromHandle(IntPtr handle, DmResult info, string requestedRoot)
    {
        unsafe
        {
            return new ScanResult(handle, info, (DmNode*)info.NodesPtr, (byte*)info.PathsPtr,
                ScanSession.NormalizeRoot(requestedRoot));
        }
    }

    public ref readonly DmNode GetNode(int index)
    {
        if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
        return ref _nodes[index];
    }

    /// <summary>Resolves a full path in the finished tree by walking sorted child links.</summary>
    public int FindNodeByPath(string path)
    {
        if (Count == 0 || string.IsNullOrEmpty(path)) return 0;
        string rootPath = RootPath;
        if (string.Equals(path, rootPath, StringComparison.OrdinalIgnoreCase)) return 0;
        string prefix = rootPath.EndsWith('\\') ? rootPath : rootPath + "\\";
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return 0;
        string[] parts = path[prefix.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
        int cur = 0;
        foreach (string part in parts)
        {
            int found = -1;
            for (int c = _nodes[cur].FirstChild; c >= 0; c = _nodes[c].NextSibling)
            {
                if (string.Equals(GetName(c), part, StringComparison.OrdinalIgnoreCase))
                {
                    found = c;
                    break;
                }
            }
            if (found < 0) return 0;
            cur = found;
        }
        return cur;
    }

    public string GetPath(int index)
    {
        var n = _nodes[index];
        if (n.PathLen <= 0) return string.Empty;
        return Encoding.UTF8.GetString(new ReadOnlySpan<byte>(_paths + n.PathOffset, n.PathLen));
    }

    public string GetName(int index)
    {
        var n = _nodes[index];
        if (n.PathLen <= 0) return string.Empty;
        byte* p = _paths + n.PathOffset;
        int len = (int)n.PathLen;
        if ((n.Flags & 2u) != 0)
            return Encoding.UTF8.GetString(new ReadOnlySpan<byte>(p, len));
        int i = len - 1;
        while (i >= 0 && p[i] != (byte)'\\') i--;
        int start = i + 1;
        if (start >= len) return Encoding.UTF8.GetString(new ReadOnlySpan<byte>(p, len));
        return Encoding.UTF8.GetString(new ReadOnlySpan<byte>(p + start, len - start));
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
