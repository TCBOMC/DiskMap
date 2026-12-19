using System;
using System.Collections.Generic;

namespace DiskMap.Services;

public struct LayoutRect
{
    public float X, Y, W, H;
    public LayoutRect(float x, float y, float w, float h) { X = x; Y = y; W = w; H = h; }
}

public struct TreemapBox
{
    public float X, Y, W, H;
    public int Node;
    public byte Kind;       // 0 = file, 1 = directory
    public byte Depth;      // visual depth from current view root
    public byte HasHeader;  // directory box with a header bar
    public byte Category;   // file category for coloring
    public float HeaderH;
}

/// <summary>Squarified treemap layout with nested directory headers. Pure computation, no UI deps.</summary>
public sealed class TreemapLayout
{
    private const int MaxBoxes = 40000;
    private const float MinDraw = 1.5f;
    private const float OuterMargin = 4f;

    public readonly List<TreemapBox> Boxes = new();
    public int ViewRoot { get; private set; }
    public float Width { get; private set; }
    public float Height { get; private set; }
    public ulong TotalDisk { get; private set; }
    // 剩余空间占位节点的 Node 值与 Kind 值（不对应真实扫描节点）
    public const int FreeSpaceNode = -1;
    public const byte FreeSpaceKind = 2;

    private struct Weighted
    {
        public int Node;
        public double Weight;
    }

    private ScanView _view;
    private ulong _freeBytes;

    /// <summary>freeBytes 仅在根视图（viewRoot==0）时作为占位块参与布局；传 0 表示不显示。</summary>
    public void Build(ScanView view, int viewRoot, float width, float height, ulong freeBytes = 0)
    {
        Boxes.Clear();
        ViewRoot = viewRoot;
        Width = width;
        Height = height;
        TotalDisk = 0;
        _freeBytes = 0;
        if (view == null || viewRoot < 0 || viewRoot >= view.Count) return;
        _view = view;
        TotalDisk = view.Disk[viewRoot];
        if (viewRoot == 0) _freeBytes = freeBytes;
        if (width < 8 || height < 8) return;
        var inner = new LayoutRect(OuterMargin, OuterMargin, width - OuterMargin * 2, height - OuterMargin * 2);
        LayoutChildren(viewRoot, inner, 0, 0);
    }

    private void LayoutChildren(int node, LayoutRect rect, int depth, int visualDepth)
    {
        if (rect.W < 2f || rect.H < 2f || Boxes.Count >= MaxBoxes || depth > 40) return;
        var view = _view;
        var items = new List<Weighted>(32);
        double total = 0;
        var data = view.Data;
        for (int c = data.GetNode(node).FirstChild; c >= 0; c = data.GetNode(c).NextSibling)
        {
            if (view.Excluded[c] != 0) continue;
            ulong w = view.Disk[c];
            if (w == 0)
            {
                if (view.Size[c] == 0) continue;
                w = 1;
            }
            items.Add(new Weighted { Node = c, Weight = w });
            total += w;
        }
        // 剩余空间占位：只在根视图作为一个兄弟块参与布局，权重为可用字节数
        if (node == ViewRoot && ViewRoot == 0 && _freeBytes > 0)
        {
            items.Add(new Weighted { Node = FreeSpaceNode, Weight = _freeBytes });
            total += _freeBytes;
        }
        if (items.Count == 0 || total <= 0) return;
        items.Sort((a, b) => b.Weight.CompareTo(a.Weight));
        Squarify(items, total, rect, (nodeIdx, r) => Emit(nodeIdx, r, depth, visualDepth));
    }

    private void Emit(int node, LayoutRect r, int depth, int visualDepth)
    {
        if (r.W < MinDraw || r.H < MinDraw) return;
        if (Boxes.Count >= MaxBoxes) return;
        if (node == FreeSpaceNode)
        {
            Boxes.Add(new TreemapBox
            {
                X = r.X, Y = r.Y, W = r.W, H = r.H, Node = FreeSpaceNode,
                Kind = FreeSpaceKind, Depth = (byte)Math.Min(visualDepth, 255)
            });
            return;
        }
        var view = _view;
        bool isDir = view.Data.GetNode(node).IsDir;
        byte d = (byte)Math.Min(visualDepth, 255);
        if (isDir)
        {
            bool header = r.W >= 44f && r.H >= 24f;
            float headerH = 0f;
            if (header)
            {
                headerH = r.H >= 40f ? 20f : 16f;
                if (r.H - headerH < 6f)
                {
                    header = false;
                    headerH = 0f;
                }
            }
            Boxes.Add(new TreemapBox
            {
                X = r.X, Y = r.Y, W = r.W, H = r.H, Node = node,
                Kind = 1, Depth = d, HasHeader = (byte)(header ? 1 : 0), HeaderH = headerH
            });
            if (Boxes.Count >= MaxBoxes) return;
            float pad = r.W >= 120f && r.H >= 90f ? 4f : 2f;
            float ix = r.X + pad;
            float iy = r.Y + headerH + pad;
            float iw = r.W - pad * 2f;
            float ih = r.H - headerH - pad * 2f;
            if (iw >= 8f && ih >= 8f && visualDepth < 24)
            {
                LayoutChildren(node, new LayoutRect(ix, iy, iw, ih), depth + 1, visualDepth + 1);
            }
        }
        else
        {
            byte cat = FileCategories.Of(view.Data.GetName(node));
            Boxes.Add(new TreemapBox
            {
                X = r.X, Y = r.Y, W = r.W, H = r.H, Node = node,
                Kind = 0, Depth = d, Category = cat
            });
        }
    }

    private static void Squarify(List<Weighted> items, double totalWeight, LayoutRect rect,
        Action<int, LayoutRect> emit)
    {
        int n = items.Count;
        if (n == 0 || totalWeight <= 0) return;
        var arr = new Weighted[n];
        for (int k = 0; k < n; k++) arr[k] = items[k];
        double remaining = totalWeight;
        int idx = 0;
        double rx = rect.X, ry = rect.Y, rw = rect.W, rh = rect.H;
        while (idx < n && rw > 0.01 && rh > 0.01 && remaining > 0)
        {
            double s = (rw * rh) / remaining;
            bool vertical = rw >= rh;
            double shortSide = vertical ? rh : rw;
            int rowStart = idx;
            double rowArea = 0, minA = double.MaxValue, maxA = 0, worst = double.PositiveInfinity;
            int end = idx;
            while (end < n)
            {
                double a = arr[end].Weight * s;
                if (a <= 0) { end++; continue; }
                double newArea = rowArea + a;
                double newMin = Math.Min(minA, a);
                double newMax = Math.Max(maxA, a);
                double thickness = newArea / shortSide;
                double wnew = Math.Max((thickness * thickness) / newMin, newMax / (thickness * thickness));
                if (end > rowStart && wnew > worst) break;
                rowArea = newArea;
                minA = newMin;
                maxA = newMax;
                worst = wnew;
                end++;
            }
            if (end == rowStart) break;
            double rowThickness = rowArea / shortSide;
            if (rowThickness <= 0) break;
            if (vertical)
            {
                double y = ry;
                for (int i = rowStart; i < end; i++)
                {
                    double a = arr[i].Weight * s;
                    double h = a / rowThickness;
                    emit(arr[i].Node, new LayoutRect((float)rx, (float)y, (float)rowThickness, (float)h));
                    y += h;
                }
                rx += rowThickness;
                rw -= rowThickness;
            }
            else
            {
                double x = rx;
                for (int i = rowStart; i < end; i++)
                {
                    double a = arr[i].Weight * s;
                    double w = a / rowThickness;
                    emit(arr[i].Node, new LayoutRect((float)x, (float)ry, (float)w, (float)rowThickness));
                    x += w;
                }
                ry += rowThickness;
                rh -= rowThickness;
            }
            for (int i = rowStart; i < end; i++) remaining -= arr[i].Weight;
            idx = end;
        }
    }

    /// <summary>Returns the index into Boxes of the deepest box containing the point, or -1.</summary>
    public int HitTest(float x, float y)
    {
        for (int i = Boxes.Count - 1; i >= 0; i--)
        {
            var b = Boxes[i];
            if (x >= b.X && x <= b.X + b.W && y >= b.Y && y <= b.Y + b.H) return i;
        }
        return -1;
    }

    public int FindBoxForNode(int node)
    {
        for (int i = 0; i < Boxes.Count; i++)
            if (Boxes[i].Node == node) return i;
        return -1;
    }
}
