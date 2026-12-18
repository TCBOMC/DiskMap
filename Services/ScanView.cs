using System;

namespace DiskMap.Services;

/// <summary>
/// Filtered size view over scan data (final result or live mirror). Arrays are indexed by
/// node index; parent always precedes children, so totals propagate along parent links.
/// Live scans use SyncLive() to ingest appended nodes incrementally.
/// </summary>
public sealed unsafe class ScanView
{
    private ulong[] _size = Array.Empty<ulong>();
    private ulong[] _disk = Array.Empty<ulong>();
    private ulong[] _files = Array.Empty<ulong>();
    private byte[] _excluded = Array.Empty<byte>();
    private byte[] _incDir = Array.Empty<byte>();
    private int _count;

    public IScanData Data { get; private set; }
    public int Count => _count;
    public ulong[] Size => _size;
    public ulong[] Disk => _disk;
    public ulong[] Files => _files;
    public byte[] Excluded => _excluded;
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
        if (need <= _size.Length) return;
        int cap = Math.Max(need, Math.Max(1024, _size.Length * 2));
        Array.Resize(ref _size, cap);
        Array.Resize(ref _disk, cap);
        Array.Resize(ref _files, cap);
        Array.Resize(ref _excluded, cap);
        Array.Resize(ref _incDir, cap);
    }

    private void FillUnfiltered()
    {
        DmNode* np = Data.NodePtr;
        var size = _size;
        var disk = _disk;
        var files = _files;
        int count = _count;
        for (int i = 0; i < count; i++)
        {
            DmNode n = np[i];
            bool deleted = (n.Flags & MutableScanData.FlagDeleted) != 0;
            size[i] = n.Size;
            disk[i] = n.Disk;
            files[i] = n.FileCount;
            _excluded[i] = deleted ? (byte)1 : (byte)0;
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
        DmNode* np = Data.NodePtr;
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
            incDir[0] = (byte)(spec.DirMatchesInclude(Data.GetName(0)) ? 1 : 0);

        for (int i = 1; i < count; i++)
        {
            DmNode n = np[i];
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
                string name = Data.GetName(i);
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
                bool ok = spec.FileMatches(Data.GetName(i), n.Size);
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
            int p = np[i].Parent;
            size[p] += size[i];
            disk[p] += disk[i];
            files[p] += files[i];
        }
    }

    /// <summary>Ingests nodes appended to the live mirror since the previous call.</summary>
    public void SyncLive()
    {
        if (Data == null) return;
        int newCount = Data.Count;
        int old = _count;
        if (newCount <= old) return;
        EnsureCapacity(newCount);
        DmNode* np = Data.NodePtr;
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
                DmNode n = np[i];
                excl[i] = 0;
                if (n.IsDir)
                {
                    size[i] = 0;
                    disk[i] = 0;
                    files[i] = 0;
                    continue;
                }
                size[i] = n.Size;
                disk[i] = n.Disk;
                files[i] = 1;
                int p = n.Parent;
                while (p >= 0)
                {
                    size[p] += n.Size;
                    disk[p] += n.Disk;
                    files[p] += 1;
                    p = np[p].Parent;
                }
            }
            _count = newCount;
            return;
        }

        for (int i = old; i < newCount; i++)
        {
            DmNode n = np[i];
            if (i == 0)
            {
                size[0] = 0;
                disk[0] = 0;
                files[0] = 0;
                excl[0] = 0;
                if (needInc) incDir[0] = (byte)(spec.DirMatchesInclude(Data.GetName(0)) ? 1 : 0);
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
                    string name = Data.GetName(i);
                    excl[i] = (byte)(spec.DirExcluded(name) ? 1 : 0);
                    if (needInc)
                        incDir[i] = (byte)((incDir[parent] != 0 || spec.DirMatchesInclude(name)) ? 1 : 0);
                }
                continue;
            }
            bool ok = !parentExcl;
            if (ok)
            {
                string name = Data.GetName(i);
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
            size[i] = n.Size;
            disk[i] = n.Disk;
            files[i] = 1;
            int a = parent;
            while (a >= 0)
            {
                size[a] += n.Size;
                disk[a] += n.Disk;
                files[a] += 1;
                a = np[a].Parent;
            }
        }
        _count = newCount;
    }
}
