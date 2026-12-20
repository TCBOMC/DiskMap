using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace DiskMap.Services;

/// <summary>
/// 扫描完成后可增量修改的树数据源。节点数组按 parent 先于 child 的顺序存放；
/// 删除的节点保留槽位并标记 FLAG_DELETED（tombstone），新节点追加到末尾，
/// 因此已有节点索引保持稳定，视图/布局只需重建聚合数组即可。
/// </summary>
public sealed unsafe class MutableScanData : IScanData, IDisposable
{
    public const uint FlagDeleted = 4u;

    private DmNode[] _nodes;
    private byte[] _paths;
    private int _pathsLen;
    private int _count;
    private GCHandle _pin;
    private DmNode* _ptr;

    public int Count => _count;
    public DmNode* NodePtr => _ptr;
    public DmResult Info { get; }
    public string RootPath { get; }
    public string RootName { get; }

    private MutableScanData(DmNode[] nodes, byte[] paths, int pathsLen, int count, DmResult info, string rootPath, string rootName)
    {
        _nodes = nodes;
        _paths = paths;
        _pathsLen = pathsLen;
        _count = count;
        _pin = GCHandle.Alloc(_nodes, GCHandleType.Pinned);
        _ptr = (DmNode*)_pin.AddrOfPinnedObject();
        Info = info;
        RootPath = rootPath;
        RootName = rootName;
    }

    public static MutableScanData FromScanResult(ScanResult src)
    {
        int count = src.Count;
        var nodes = new DmNode[Math.Max(count, 1024)];
        if (count > 0)
        {
            var span = new ReadOnlySpan<DmNode>(src.NodePtr, count);
            span.CopyTo(nodes);
        }
        int pathsLen = checked((int)src.Info.PathsLen);
        var paths = new byte[Math.Max(pathsLen, 4096)];
        if (pathsLen > 0)
            Marshal.Copy((IntPtr)src.PathsPtr, paths, 0, pathsLen);
        DmResult info = src.Info;
        info.NodesPtr = IntPtr.Zero;
        info.PathsPtr = IntPtr.Zero;
        return new MutableScanData(nodes, paths, pathsLen, count, info, src.RootPath, src.RootName);
    }

    private void EnsureNodeCapacity(int need)
    {
        if (need <= _nodes.Length) return;
        int cap = Math.Max(need, _nodes.Length * 2);
        var next = new DmNode[cap];
        Array.Copy(_nodes, next, _count);
        _pin.Free();
        _nodes = next;
        _pin = GCHandle.Alloc(_nodes, GCHandleType.Pinned);
        _ptr = (DmNode*)_pin.AddrOfPinnedObject();
    }

    private void EnsurePathCapacity(int need)
    {
        if (need <= _paths.Length) return;
        int cap = Math.Max(need, _paths.Length * 2);
        Array.Resize(ref _paths, cap);
    }

    private long AppendPath(string fullPath, out int byteLen)
    {
        byteLen = Encoding.UTF8.GetByteCount(fullPath);
        EnsurePathCapacity(_pathsLen + byteLen);
        int offset = _pathsLen;
        if (byteLen > 0) Encoding.UTF8.GetBytes(fullPath, 0, fullPath.Length, _paths, offset);
        _pathsLen += byteLen;
        return offset;
    }

    public ref readonly DmNode GetNode(int index)
    {
        if ((uint)index >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(index));
        return ref _nodes[index];
    }

    public string GetPath(int index)
    {
        if ((uint)index >= (uint)_count) return string.Empty;
        var n = _nodes[index];
        if (n.PathLen <= 0) return string.Empty;
        return Encoding.UTF8.GetString(_paths, checked((int)n.PathOffset), (int)n.PathLen);
    }

    public string GetName(int index)
    {
        if ((uint)index >= (uint)_count) return string.Empty;
        var n = _nodes[index];
        if (n.PathLen <= 0) return string.Empty;
        int start = checked((int)n.PathOffset);
        int len = (int)n.PathLen;
        if ((n.Flags & 2u) != 0) return Encoding.UTF8.GetString(_paths, start, len);
        int i = start + len - 1;
        while (i >= start && _paths[i] != (byte)'\\') i--;
        int nameStart = i + 1;
        if (nameStart >= start + len) return Encoding.UTF8.GetString(_paths, start, len);
        return Encoding.UTF8.GetString(_paths, nameStart, start + len - nameStart);
    }

    /// <summary>按完整路径查找节点；找不到返回 -1，根节点返回 0。</summary>
    public int FindNodeByPath(string path)
    {
        if (_count == 0 || string.IsNullOrEmpty(path)) return -1;
        string norm = path.Replace('/', '\\').TrimEnd('\\');
        string rootNorm = RootPath.Replace('/', '\\').TrimEnd('\\');
        if (norm.Equals(rootNorm, StringComparison.OrdinalIgnoreCase)) return 0;
        string prefix = rootNorm + "\\";
        if (!norm.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return -1;
        string rest = norm.Substring(prefix.Length);
        if (rest.Length == 0) return 0;
        string[] parts = rest.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        int cur = 0;
        foreach (string part in parts)
        {
            int found = -1;
            for (int c = _nodes[cur].FirstChild; c >= 0; c = _nodes[c].NextSibling)
            {
                if ((_nodes[c].Flags & FlagDeleted) != 0) continue;
                if (string.Equals(GetName(c), part, StringComparison.OrdinalIgnoreCase))
                {
                    found = c;
                    break;
                }
            }
            if (found < 0) return -1;
            cur = found;
        }
        return cur;
    }

    private static string GetParentPath(string fullPath)
    {
        string p = fullPath.TrimEnd('\\', '/');
        if (p.Length == 0) return null;
        if (p.Length == 2 && p[1] == ':') return null;
        int idx = p.LastIndexOf('\\');
        if (idx < 0) return null;
        if (idx == 2 && p[1] == ':') return p.Substring(0, 3);
        return p.Substring(0, idx);
    }

    private static string GetLeafName(string fullPath)
    {
        string p = fullPath.TrimEnd('\\', '/');
        int idx = p.LastIndexOf('\\');
        return idx >= 0 && idx + 1 < p.Length ? p.Substring(idx + 1) : p;
    }

    private static string NormalizePath(string path)
    {
        string p = path.Replace('/', '\\').TrimEnd('\\');
        if (p.Length == 2 && p[1] == ':') p += "\\";
        return p;
    }

    private int AddNode(int parent, string name, string fullPath, bool isDir, ulong size, ulong disk,
        ushort attributes = 0, ulong created = 0, ulong modified = 0, ulong accessed = 0)
    {
        if (parent < 0 || parent >= _count) return -1;
        EnsureNodeCapacity(_count + 1);
        int id = _count;
        long offset = AppendPath(fullPath, out int byteLen);
        _nodes[id] = new DmNode
        {
            PathOffset = offset,
            PathLen = byteLen,
            Flags = isDir ? 1u : 0u,
            Parent = parent,
            FirstChild = -1,
            NextSibling = _nodes[parent].FirstChild,
            Depth = (ushort)Math.Min((int)_nodes[parent].Depth + 1, ushort.MaxValue),
            Attributes = attributes,
            Size = isDir ? 0 : size,
            Disk = isDir ? 0 : disk,
            FileCount = isDir ? 0ul : 1ul,
            DirCount = 0,
            Created = created,
            Modified = modified,
            Accessed = accessed,
        };
        _nodes[parent].FirstChild = id;
        _count++;
        if (isDir)
        {
            int a = parent;
            while (a >= 0)
            {
                _nodes[a].DirCount += 1;
                a = _nodes[a].Parent;
            }
        }
        else
        {
            int a = parent;
            while (a >= 0)
            {
                _nodes[a].Size += size;
                _nodes[a].Disk += disk;
                _nodes[a].FileCount += 1;
                a = _nodes[a].Parent;
            }
        }
        return id;
    }

    private void UpdateFile(int index, ulong newSize, ulong newDisk,
        ushort attributes, ulong created, ulong modified, ulong accessed)
    {
        ref DmNode node = ref _nodes[index];
        node.Attributes = attributes;
        node.Created = created;
        node.Modified = modified;
        node.Accessed = accessed;
        ulong oldSize = node.Size;
        ulong oldDisk = node.Disk;
        if (oldSize == newSize && oldDisk == newDisk) return;
        node.Size = newSize;
        node.Disk = newDisk;
        int a = node.Parent;
        while (a >= 0)
        {
            _nodes[a].Size = _nodes[a].Size - oldSize + newSize;
            _nodes[a].Disk = _nodes[a].Disk - oldDisk + newDisk;
            a = _nodes[a].Parent;
        }
    }

    private void RemoveNode(int index)
    {
        if (index <= 0 || index >= _count) return;
        if ((_nodes[index].Flags & FlagDeleted) != 0) return;

        int parent = _nodes[index].Parent;
        bool isDir = _nodes[index].IsDir;
        ulong size = _nodes[index].Size;
        ulong disk = _nodes[index].Disk;
        ulong files = _nodes[index].FileCount;
        ulong subDirs = _nodes[index].DirCount;

        if (parent >= 0)
        {
            int prev = -1;
            for (int c = _nodes[parent].FirstChild; c >= 0; c = _nodes[c].NextSibling)
            {
                if (c == index)
                {
                    if (prev < 0) _nodes[parent].FirstChild = _nodes[c].NextSibling;
                    else _nodes[prev].NextSibling = _nodes[c].NextSibling;
                    break;
                }
                prev = c;
            }
            int a = parent;
            while (a >= 0)
            {
                _nodes[a].Size -= size;
                _nodes[a].Disk -= disk;
                _nodes[a].FileCount -= files;
                if (isDir) _nodes[a].DirCount -= (subDirs + 1);
                a = _nodes[a].Parent;
            }
        }

        var stack = new Stack<int>();
        stack.Push(index);
        while (stack.Count > 0)
        {
            int cur = stack.Pop();
            for (int c = _nodes[cur].FirstChild; c >= 0; c = _nodes[c].NextSibling)
                stack.Push(c);
            _nodes[cur].PathOffset = 0;
            _nodes[cur].PathLen = 0;
            _nodes[cur].Flags = FlagDeleted;
            _nodes[cur].Parent = -1;
            _nodes[cur].FirstChild = -1;
            _nodes[cur].NextSibling = -1;
            _nodes[cur].Size = 0;
            _nodes[cur].Disk = 0;
            _nodes[cur].FileCount = 0;
            _nodes[cur].DirCount = 0;
            _nodes[cur].Attributes = 0;
            _nodes[cur].Created = 0;
            _nodes[cur].Modified = 0;
            _nodes[cur].Accessed = 0;
        }
    }

    private void RemoveByPath(string fullPath)
    {
        int idx = FindNodeByPath(fullPath);
        if (idx > 0) RemoveNode(idx);
    }

    private void ScanChildren(int dirNode, string dirFullPath, ulong cluster)
    {
        var stack = new Stack<(int node, string path)>();
        stack.Push((dirNode, dirFullPath));
        while (stack.Count > 0)
        {
            var (pnode, pdir) = stack.Pop();
            var entries = IncrementalScanner.EnumerateDirectory(pdir, cluster);
            for (int i = 0; i < entries.Count; i++)
            {
                DirEntry e = entries[i];
                if (e.IsDir)
                {
                    int child = AddNode(pnode, e.Name, e.FullPath, true, 0, 0, e.Attributes, e.Created, e.Modified, e.Accessed);
                    if (child >= 0) stack.Push((child, e.FullPath));
                }
                else
                {
                    AddNode(pnode, e.Name, e.FullPath, false, e.Size, e.Disk, e.Attributes, e.Created, e.Modified, e.Accessed);
                }
            }
        }
    }

    private void RescanRootChildren(ulong cluster)
    {
        int c = _nodes[0].FirstChild;
        while (c >= 0)
        {
            int next = _nodes[c].NextSibling;
            RemoveNode(c);
            c = next;
        }
        _nodes[0].Size = 0;
        _nodes[0].Disk = 0;
        _nodes[0].FileCount = 0;
        _nodes[0].DirCount = 0;
        _nodes[0].FirstChild = -1;
        ScanChildren(0, RootPath, cluster);
    }

    /// <summary>重新枚举整棵根目录树（就地更新现有数据源，用于监听缓冲溢出后的全量校准）。</summary>
    public void RescanRoot(ulong cluster)
    {
        if (_count == 0) return;
        RescanRootChildren(cluster);
    }

    private void RescanNearestAncestor(string path, ulong cluster)
    {
        string cur = path;
        int guard = 0;
        while (!string.IsNullOrEmpty(cur) && guard++ < 256)
        {
            int idx = FindNodeByPath(cur);
            if (idx == 0)
            {
                RescanRootChildren(cluster);
                return;
            }
            if (idx > 0 && _nodes[idx].IsDir)
            {
                RescanDirectoryOrAncestor(cur, cluster);
                return;
            }
            string parent = GetParentPath(cur);
            if (parent == null || parent.Equals(cur, StringComparison.OrdinalIgnoreCase)) break;
            cur = parent;
        }
    }

    /// <summary>重新扫描指定目录的整棵子树（只读该目录），不存在则按父节点新增。</summary>
    public void RescanDirectoryOrAncestor(string dirFullPath, ulong cluster)
    {
        if (_count == 0) return;
        string trimmed = NormalizePath(dirFullPath);
        int existing = FindNodeByPath(trimmed);
        if (existing == 0) return; // 根目录本身不重建
        if (existing > 0)
        {
            int parent = _nodes[existing].Parent;
            string name = GetName(existing);
            RemoveNode(existing);
            if (parent >= 0 && (_nodes[parent].Flags & FlagDeleted) == 0 && _nodes[parent].IsDir)
            {
                IncrementalScanner.TryStatDirectory(trimmed, out ushort attrs, out ulong created, out ulong modified, out ulong accessed);
                int node = AddNode(parent, name, trimmed, true, 0, 0, attrs, created, modified, accessed);
                if (node >= 0) ScanChildren(node, trimmed, cluster);
                return;
            }
        }
        string parentPath = GetParentPath(trimmed);
        if (parentPath != null)
        {
            int pnode = FindNodeByPath(parentPath);
            if (pnode >= 0 && (_nodes[pnode].Flags & FlagDeleted) == 0 && _nodes[pnode].IsDir)
            {
                IncrementalScanner.TryStatDirectory(trimmed, out ushort attrs, out ulong created, out ulong modified, out ulong accessed);
                int node = AddNode(pnode, GetLeafName(trimmed), trimmed, true, 0, 0, attrs, created, modified, accessed);
                if (node >= 0) ScanChildren(node, trimmed, cluster);
                return;
            }
        }
        RescanNearestAncestor(parentPath, cluster);
    }

    /// <summary>文件新增/大小变化时更新节点；文件已消失则移除。</summary>
    public void UpsertFileByPath(string fullPath, ulong cluster)
    {
        if (_count == 0) return;
        string trimmed = NormalizePath(fullPath);
        if (!IncrementalScanner.TryStatFile(trimmed, cluster, out ulong size, out ulong disk,
                out ushort attrs, out ulong created, out ulong modified, out ulong accessed))
        {
            RemoveByPath(trimmed);
            return;
        }
        int existing = FindNodeByPath(trimmed);
        if (existing > 0)
        {
            if (_nodes[existing].IsDir)
            {
                RemoveNode(existing);
            }
            else
            {
                UpdateFile(existing, size, disk, attrs, created, modified, accessed);
                return;
            }
        }
        else if (existing == 0)
        {
            return;
        }
        string parentPath = GetParentPath(trimmed);
        if (parentPath != null)
        {
            int parent = FindNodeByPath(parentPath);
            if (parent >= 0 && (_nodes[parent].Flags & FlagDeleted) == 0 && _nodes[parent].IsDir)
            {
                AddNode(parent, GetLeafName(trimmed), trimmed, false, size, disk, attrs, created, modified, accessed);
                return;
            }
        }
        RescanNearestAncestor(parentPath, cluster);
    }

    /// <summary>按当前磁盘状态处理一个变化路径：目录则重扫该子树，文件则更新，不存在则删除节点。</summary>
    public void ApplyPathChange(string fullPath, ulong cluster)
    {
        if (_count == 0 || string.IsNullOrWhiteSpace(fullPath)) return;
        string trimmed = NormalizePath(fullPath);
        if (Directory.Exists(trimmed))
        {
            RescanDirectoryOrAncestor(trimmed, cluster);
        }
        else if (File.Exists(trimmed))
        {
            UpsertFileByPath(trimmed, cluster);
        }
        else
        {
            RemoveByPath(trimmed);
        }
    }

    public void Dispose()
    {
        if (_pin.IsAllocated) _pin.Free();
        _ptr = null;
        _count = 0;
    }
}
