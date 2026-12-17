using System;

namespace DiskMap.Services;

/// <summary>
/// Filtered view over an immutable ScanResult. Arrays are indexed by node index.
/// Parent always precedes children (DFS preorder), so forward passes propagate flags
/// and reverse passes accumulate totals.
/// </summary>
public sealed unsafe class ScanView
{
    public ScanResult Data { get; }
    public int Count { get; }
    public ulong[] Size { get; }
    public ulong[] Disk { get; }
    public ulong[] Files { get; }
    public byte[] Excluded { get; }
    public FilterSpec Filter { get; private set; } = FilterSpec.Empty;
    public bool IsFiltered => !Filter.IsEmpty;

    public ScanView(ScanResult data)
    {
        Data = data;
        Count = data.Count;
        Size = new ulong[Count];
        Disk = new ulong[Count];
        Files = new ulong[Count];
        Excluded = new byte[Count];
        FillUnfiltered();
    }

    public ulong TotalSize => Size[0];
    public ulong TotalDisk => Disk[0];
    public ulong TotalFiles => Files[0];

    private void FillUnfiltered()
    {
        DmNode* np = Data.NodePtr;
        var size = Size;
        var disk = Disk;
        var files = Files;
        int count = Count;
        for (int i = 0; i < count; i++)
        {
            DmNode n = np[i];
            size[i] = n.Size;
            disk[i] = n.Disk;
            files[i] = n.FileCount;
        }
        Array.Clear(Excluded, 0, count);
    }

    public void ApplyFilter(FilterSpec spec)
    {
        Filter = spec ?? FilterSpec.Empty;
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
        var size = Size;
        var disk = Disk;
        var files = Files;
        var excl = Excluded;
        var incDir = spec.IncludeDirs.Count > 0 ? new byte[Count] : null;
        int count = Count;

        // Root is never excluded.
        excl[0] = 0;
        size[0] = 0;
        disk[0] = 0;
        files[0] = 0;
        if (incDir != null)
            incDir[0] = (byte)(spec.DirMatchesInclude(Data.GetName(0)) ? 1 : 0);

        for (int i = 1; i < count; i++)
        {
            DmNode n = np[i];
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
                    if (incDir != null) incDir[i] = 1;
                    continue;
                }
                string name = Data.GetName(i);
                excl[i] = (byte)(spec.DirExcluded(name) ? 1 : 0);
                if (incDir != null)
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
                if (ok && incDir != null && incDir[parent] == 0) ok = false;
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
}
