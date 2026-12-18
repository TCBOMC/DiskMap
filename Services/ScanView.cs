using System;

namespace DiskMap.Services;

/// <summary>
/// Filtered size view over scan data (final result or live mirror). Values are indexed by
/// node index; parent always precedes children, so totals propagate along parent links.
/// Live scans use SyncLive() to ingest appended nodes incrementally. Storage is chunked so
/// growth never copies large arrays.
/// </summary>
public sealed class ScanView
{
    private readonly ChunkedArray<ulong> _size = new();
    private readonly ChunkedArray<ulong> _disk = new();
    private readonly ChunkedArray<ulong> _files = new();
    private readonly ChunkedArray<byte> _excluded = new();
    private readonly ChunkedArray<byte> _incDir = new();
    private int _count;

    public IScanData Data { get; private set; }
    public int Count => _count;
    public ChunkedArray<ulong> Size => _size;
    public ChunkedArray<ulong> Disk => _disk;
    public ChunkedArray<ulong> Files => _files;
    public ChunkedArray<byte> Excluded => _excluded;
    public FilterSpec Filter { get; private set; } = FilterSpec.Empty;
    public bool IsFiltered => !Filter.IsEmpty;

    public ScanView()
    {
    }

    public ScanView(IScanData data)
    {
        Reset(data);
    }

    public ulong TotalSize => _count > 0 ? _size[0] : 0;
    public ulong TotalDisk => _count > 0 ? _disk[0] : 0;
    public ulong TotalFiles => _count > 0 ? _files[0] : 0;

    public void Reset(IScanData data)
    {
        Data = data ?? throw new ArgumentNullException(nameof(data));
        _count = data.Count;
        EnsureCapacity(_count);
        Filter = FilterSpec.Empty;
        FillUnfiltered();
    }

    public void BeginLive(IScanData data, FilterSpec spec, int capacityHint = 0)
    {
        Data = data ?? throw new ArgumentNullException(nameof(data));
        Filter = spec ?? FilterSpec.Empty;
        _count = 0;
        EnsureCapacity(Math.Max(1, capacityHint));
    }

    private void EnsureCapacity(int need)
    {
        _size.EnsureCapacity(need);
        _disk.EnsureCapacity(need);
        _files.EnsureCapacity(need);
        _excluded.EnsureCapacity(need);
        _incDir.EnsureCapacity(need);
    }

    private void FillUnfiltered()
    {
        var data = Data;
        var size = _size;
        var disk = _disk;
        var files = _files;
        var excl = _excluded;
        int count = _count;
        for (int i = 0; i < count; i++)
        {
            ref readonly DmNode n = ref data.GetNode(i);
            bool deleted = (n.Flags & MutableScanData.FlagDeleted) != 0;
            size[i] = n.Size;
            disk[i] = n.Disk;
            files[i] = n.FileCount;
            excl[i] = deleted ? (byte)1 : (byte)0;
        }
    }

    public void ApplyFilter(FilterSpec spec)
    {
        Filter = spec ?? FilterSpec.Empty;
        if (Data == null) return;
        _count = Data.Count;
        EnsureCapacity(_count);
        if (Filter.IsEmpty)
        {
            FillUnfiltered();
            return;
        }
        FillFiltered(Filter);
    }

    private void FillFiltered(FilterSpec spec)
    {
        var data = Data;
        var size = _size;
        var disk = _disk;
        var files = _files;
        var excl = _excluded;
        bool needInc = spec.IncludeDirs.Count > 0;
        var incDir = _incDir;
        int count = _count;

        // Root is never excluded.
        excl[0] = 0;
        size[0] = 0;
        disk[0] = 0;
        files[0] = 0;
        if (needInc)
            incDir[0] = (byte)(spec.DirMatchesInclude(data.GetName(0)) ? 1 : 0);

        for (int i = 1; i < count; i++)
        {
            ref readonly DmNode n = ref data.GetNode(i);
            if ((n.Flags & MutableScanData.FlagDeleted) != 0)
            {
                size[i] = 0;
                disk[i] = 0;
                files[i] = 0;
                excl[i] = 1;
                if (needInc) incDir[i] = 1;
                continue;
            }
            int parent = n.Parent;
            bool parentExcl = excl[parent] != 0;
            if (n.IsDir)
            {
                size[i] = 0;
                disk[i] = 0;
                files[i] = 0;
                if (parentExcl)
                {
                    excl[i] = 1;
                    if (needInc) incDir[i] = 1;
                    continue;
                }
                string name = data.GetName(i);
                excl[i] = (byte)(spec.DirExcluded(name) ? 1 : 0);
                if (needInc)
                    incDir[i] = (byte)((incDir[parent] != 0 || spec.DirMatchesInclude(name)) ? 1 : 0);
            }
            else
            {
                if (parentExcl)
                {
                    excl[i] = 1;
                    size[i] = 0;
                    disk[i] = 0;
                    files[i] = 0;
                    continue;
                }
                excl[i] = 0;
                bool ok = spec.FileMatches(data.GetName(i), n.Size);
                if (ok && needInc && incDir[parent] == 0) ok = false;
                if (ok)
                {
                    size[i] = n.Size;
                    disk[i] = n.Disk;
                    files[i] = 1;
                }
                else
                {
                    excl[i] = 1;
                    size[i] = 0;
                    disk[i] = 0;
                    files[i] = 0;
                }
            }
        }

        for (int i = count - 1; i >= 1; i--)
        {
            if (excl[i] != 0)
            {
                size[i] = 0;
                disk[i] = 0;
                files[i] = 0;
                continue;
            }
            int p = data.GetNode(i).Parent;
            size[p] += size[i];
            disk[p] += disk[i];
            files[p] += files[i];
        }
    }

    /// <summary>Ingests nodes appended to the live mirror since the previous call.</summary>
    public void SyncLive()
    {
        if (Data == null) return;
        var data = Data;
        int newCount = data.Count;
        int old = _count;
        if (newCount <= old) return;
        EnsureCapacity(newCount);
        var size = _size;
        var disk = _disk;
        var files = _files;
        var excl = _excluded;
        var spec = Filter;
        bool needInc = !spec.IsEmpty && spec.IncludeDirs.Count > 0;
        var incDir = _incDir;

        if (spec.IsEmpty)
        {
            for (int i = old; i < newCount; i++)
            {
                ref readonly DmNode n = ref data.GetNode(i);
                excl[i] = 0;
                if (n.IsDir)
                {
                    size[i] = 0;
                    disk[i] = 0;
                    files[i] = 0;
                    continue;
                }
                ulong ns = n.Size;
                ulong nd = n.Disk;
                size[i] = ns;
                disk[i] = nd;
                files[i] = 1;
                int p = n.Parent;
                while (p >= 0)
                {
                    size[p] += ns;
                    disk[p] += nd;
                    files[p] += 1;
                    p = data.GetNode(p).Parent;
                }
            }
            _count = newCount;
            return;
        }

        for (int i = old; i < newCount; i++)
        {
            ref readonly DmNode n = ref data.GetNode(i);
            if (i == 0)
            {
                size[0] = 0;
                disk[0] = 0;
                files[0] = 0;
                excl[0] = 0;
                if (needInc) incDir[0] = (byte)(spec.DirMatchesInclude(data.GetName(0)) ? 1 : 0);
                continue;
            }
            int parent = n.Parent;
            bool parentExcl = excl[parent] != 0;
            if (n.IsDir)
            {
                size[i] = 0;
                disk[i] = 0;
                files[i] = 0;
                if (parentExcl)
                {
                    excl[i] = 1;
                    if (needInc) incDir[i] = 1;
                }
                else
                {
                    string name = data.GetName(i);
                    excl[i] = (byte)(spec.DirExcluded(name) ? 1 : 0);
                    if (needInc)
                        incDir[i] = (byte)((incDir[parent] != 0 || spec.DirMatchesInclude(name)) ? 1 : 0);
                }
                continue;
            }
            bool ok = !parentExcl;
            if (ok)
            {
                string name = data.GetName(i);
                ok = spec.FileMatches(name, n.Size);
                if (ok && needInc && incDir[parent] == 0) ok = false;
            }
            if (!ok)
            {
                excl[i] = 1;
                size[i] = 0;
                disk[i] = 0;
                files[i] = 0;
                continue;
            }
            excl[i] = 0;
            ulong ns2 = n.Size;
            ulong nd2 = n.Disk;
            size[i] = ns2;
            disk[i] = nd2;
            files[i] = 1;
            int a = parent;
            while (a >= 0)
            {
                size[a] += ns2;
                disk[a] += nd2;
                files[a] += 1;
                a = data.GetNode(a).Parent;
            }
        }
        _count = newCount;
    }
}
