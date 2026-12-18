using System;
using System.Text;

namespace DiskMap.Services;

/// <summary>
/// Managed mirror of the native live tree, fed incrementally by dm_live_poll.
/// Node indices are stable and every parent precedes its children. Child links are
/// maintained here (newest first) so layout can walk the partially scanned tree.
/// Storage is chunked so growth never copies or re-pins large arrays.
/// </summary>
public sealed unsafe class LiveScanData : IScanData, IDisposable
{
    private ChunkedArray<DmNode> _nodes = new();
    private ChunkedArray<byte> _paths = new();
    private int _pathsLen;
    private int _count;

    public int Count => _count;
    public bool HasData => _count > 0;

    public void AppendDelta(ref DmDelta delta)
    {
        int add = checked((int)delta.NodeCount);
        int total = checked((int)delta.TotalNodes);
        if (total == _count) return;
        _nodes.EnsureCapacity(total);
        int addPaths = checked((int)delta.PathsLen);
        if (addPaths > 0)
        {
            _paths.EnsureCapacity(_pathsLen + addPaths);
            byte* src = (byte*)delta.PathsPtr;
            int dst = _pathsLen;
            int remaining = addPaths;
            while (remaining > 0)
            {
                int chunk = dst >> ChunkedArray<byte>.Shift;
                int off = dst & (ChunkedArray<byte>.ChunkSize - 1);
                int take = Math.Min(remaining, ChunkedArray<byte>.ChunkSize - off);
                new ReadOnlySpan<byte>(src, take).CopyTo(_paths.Chunk(chunk).AsSpan(off, take));
                src += take;
                dst += take;
                remaining -= take;
            }
            _pathsLen += addPaths;
        }
        if (add <= 0)
        {
            _count = total;
            return;
        }
        DmNode* incoming = (DmNode*)delta.NodesPtr;
        for (int k = 0; k < add; k++)
        {
            _nodes[_count + k] = incoming[k];
        }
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

    public ref readonly DmNode GetNode(int index)
    {
        if ((uint)index >= (uint)_count) throw new ArgumentOutOfRangeException(nameof(index));
        return ref _nodes[index];
    }

    public string GetPath(int index)
    {
        if ((uint)index >= (uint)_count) return string.Empty;
        ref readonly DmNode n = ref _nodes[index];
        if (n.PathLen <= 0) return string.Empty;
        int len = (int)n.PathLen;
        int start = checked((int)n.PathOffset);
        if (len <= 512)
        {
            Span<byte> buf = stackalloc byte[len];
            CopyPath(start, len, buf);
            return Encoding.UTF8.GetString(buf);
        }
        var arr = new byte[len];
        CopyPath(start, len, arr);
        return Encoding.UTF8.GetString(arr);
    }

    public string GetName(int index)
    {
        if ((uint)index >= (uint)_count) return string.Empty;
        ref readonly DmNode n = ref _nodes[index];
        if (n.PathLen <= 0) return string.Empty;
        int start = checked((int)n.PathOffset);
        int len = (int)n.PathLen;
        if ((n.Flags & 2u) != 0) return Encoding.UTF8.GetString(ReadPathToArray(start, len));
        int i = len - 1;
        while (i >= 0 && _paths[start + i] != (byte)'\\') i--;
        int nameStart = i + 1;
        if (nameStart >= len) return Encoding.UTF8.GetString(ReadPathToArray(start, len));
        int nameLen = len - nameStart;
        if (nameLen <= 512)
        {
            Span<byte> buf = stackalloc byte[nameLen];
            CopyPath(start + nameStart, nameLen, buf);
            return Encoding.UTF8.GetString(buf);
        }
        return Encoding.UTF8.GetString(ReadPathToArray(start + nameStart, nameLen));
    }

    private byte[] ReadPathToArray(int offset, int length)
    {
        var arr = new byte[length];
        CopyPath(offset, length, arr);
        return arr;
    }

    private void CopyPath(int offset, int length, Span<byte> dst)
    {
        int remaining = length;
        int src = offset;
        int di = 0;
        while (remaining > 0)
        {
            int chunk = src >> ChunkedArray<byte>.Shift;
            int off = src & (ChunkedArray<byte>.ChunkSize - 1);
            int take = Math.Min(remaining, ChunkedArray<byte>.ChunkSize - off);
            _paths.Chunk(chunk).AsSpan(off, take).CopyTo(dst.Slice(di, take));
            src += take;
            di += take;
            remaining -= take;
        }
    }

    public void Dispose()
    {
        _nodes = new ChunkedArray<DmNode>();
        _paths = new ChunkedArray<byte>();
        _pathsLen = 0;
        _count = 0;
    }
}
