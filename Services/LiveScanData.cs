using System;
using System.Runtime.InteropServices;
using System.Text;

namespace DiskMap.Services;

/// <summary>
/// Managed mirror of the native live tree, fed incrementally by dm_live_poll.
/// Node indices are stable and every parent precedes its children. Child links are
/// maintained here (newest first) so layout can walk the partially scanned tree.
/// </summary>
public sealed unsafe class LiveScanData : IScanData, IDisposable
{
    private DmNode[] _nodes;
    private byte[] _paths;
    private int _pathsLen;
    private int _count;
    private GCHandle _pin;
    private DmNode* _ptr;

    public int Count => _count;
    public DmNode* NodePtr => _ptr;
    public bool HasData => _count > 0;

    public LiveScanData()
    {
        _nodes = new DmNode[1024];
        _paths = new byte[4096];
        _pin = GCHandle.Alloc(_nodes, GCHandleType.Pinned);
        _ptr = (DmNode*)_pin.AddrOfPinnedObject();
    }

    public void AppendDelta(ref DmDelta delta)
    {
        int add = checked((int)delta.NodeCount);
        int total = checked((int)delta.TotalNodes);
        if (total == _count) return;
        EnsureNodeCapacity(total);
        int addPaths = checked((int)delta.PathsLen);
        EnsurePathCapacity(_pathsLen + addPaths);
        if (addPaths > 0) Marshal.Copy(delta.PathsPtr, _paths, _pathsLen, addPaths);
        _pathsLen += addPaths;
        if (add <= 0)
        {
            _count = total;
            return;
        }
        var incoming = new ReadOnlySpan<DmNode>((void*)delta.NodesPtr, add);
        incoming.CopyTo(_nodes.AsSpan(_count, add));
        int old = _count;
        for (int i = old; i < total; i++)
        {
            int p = _nodes[i].Parent;
            if (p < 0) continue;
            _nodes[i].NextSibling = _nodes[p].FirstChild;
            _nodes[p].FirstChild = i;
            if (_nodes[i].IsDir)
            {
                int a = p;
                while (a >= 0)
                {
                    _nodes[a].DirCount++;
                    a = _nodes[a].Parent;
                }
            }
        }
        _count = total;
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

    public void Dispose()
    {
        if (_pin.IsAllocated) _pin.Free();
        _ptr = null;
        _count = 0;
    }
}
