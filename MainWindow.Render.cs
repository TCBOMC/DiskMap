using System;
using DiskMap.Services;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;

namespace DiskMap;

public sealed partial class MainWindow
{
    private TreemapPalette _palette;
    private int _hoverBoxIndex = -1;
    private Point _hoverPos;
    private CanvasTextFormat _fmtFolderHeader;
    private CanvasTextFormat _fmtFileLabel;
    private CanvasTextFormat _fmtCenter;

    private void EnsureFormats()
    {
        if (_fmtFolderHeader != null) return;
        const string family = "Segoe UI Variable Text";
        _fmtFolderHeader = MakeFormat(family, 12f, Microsoft.UI.Text.FontWeights.SemiBold);
        _fmtFileLabel = MakeFormat(family, 11f, Microsoft.UI.Text.FontWeights.Normal);
        _fmtCenter = MakeFormat(family, 14f, Microsoft.UI.Text.FontWeights.Normal);
    }

    private static CanvasTextFormat MakeFormat(string family, float size, FontWeight weight)
    {
        var fmt = new CanvasTextFormat
        {
            FontFamily = family,
            FontSize = size,
            FontWeight = weight,
            WordWrapping = CanvasWordWrapping.NoWrap,
            VerticalAlignment = CanvasVerticalAlignment.Center,
        };
        try
        {
            fmt.TrimmingGranularity = CanvasTextTrimmingGranularity.Character;
            fmt.TrimmingSign = CanvasTrimmingSign.Ellipsis;
        }
        catch
        {
            // older Win2D: text is clipped to the layout rect instead
        }
        return fmt;
    }

    private void TreemapCanvas_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        var pal = _palette ??= TreemapPalette.Create(IsDarkTheme());
        float w = (float)sender.ActualWidth;
        float h = (float)sender.ActualHeight;
        ds.Clear(pal.CanvasBg);
        if (_view == null) return;
        if (_layout.Boxes.Count == 0)
        {
            DrawCenterMessage(ds, _scanning ? "正在扫描…" : "当前视图没有可显示的占用项", w, h, pal);
            return;
        }
        EnsureFormats();
        var boxes = _layout.Boxes;
        for (int i = 0; i < boxes.Count; i++)
        {
            DrawBox(ds, boxes[i], pal);
        }
        if (_selectedNode >= 0)
        {
            int si = _layout.FindBoxForNode(_selectedNode);
            if (si >= 0) DrawHighlight(ds, boxes[si], pal.SelectBorder, 2.5f, 0);
        }
        if (_hoverBoxIndex >= 0 && _hoverBoxIndex < boxes.Count)
        {
            var hb = boxes[_hoverBoxIndex];
            DrawHighlight(ds, hb, pal.HoverBorder, 2f, 0x1E);
        }
    }

    private void DrawBox(CanvasDrawingSession ds, in TreemapBox b, TreemapPalette pal)
    {
        var rect = new Rect(b.X, b.Y, b.W, b.H);
        if (b.Kind == 1)
        {
            var accents = pal.FolderAccents;
            Color accent = accents[b.Depth % accents.Length];
            ds.FillRectangle(rect, pal.FolderFill);
            if (b.HasHeader == 1)
            {
                var hr = new Rect(b.X, b.Y, b.W, b.HeaderH);
                byte ha = (byte)(pal.Dark ? 0x66 : 0x40);
                ds.FillRectangle(hr, TreemapPalette.WithAlpha(accent, ha));
                string name = _view.Data.GetName(b.Node);
                string label = b.W >= 150f ? name + "   " + Fmt.Human(_view.Disk[b.Node]) : name;
                var tr = new Rect(b.X + 6, b.Y, Math.Max(0, b.W - 12), b.HeaderH);
                ds.DrawText(label, tr, pal.HeaderText, _fmtFolderHeader);
            }
            float thickness = b.W > 80f ? 1.3f : 1f;
            byte ba = (byte)(pal.Dark ? 0xB0 : 0x90);
            ds.DrawRectangle(rect, TreemapPalette.WithAlpha(accent, ba), thickness);
        }
        else
        {
            Color fill = pal.CategoryColors[b.Category % pal.CategoryColors.Length];
            ds.FillRectangle(rect, fill);
            if (b.W >= 64f && b.H >= 18f)
            {
                string name = _view.Data.GetName(b.Node);
                var tr = new Rect(b.X + 4, b.Y, b.W - 8, b.H);
                ds.DrawText(name, tr, pal.FileLabel, _fmtFileLabel);
            }
            if (b.W >= 3f && b.H >= 3f)
            {
                ds.DrawRectangle(rect, pal.TileStroke, 1f);
            }
        }
    }

    private static void DrawHighlight(CanvasDrawingSession ds, in TreemapBox b, Color color, float stroke, byte overlayAlpha)
    {
        if (b.W < 2f || b.H < 2f) return;
        if (overlayAlpha > 0)
        {
            ds.FillRectangle(new Rect(b.X, b.Y, b.W, b.H), Color.FromArgb(overlayAlpha, 255, 255, 255));
        }
        float inset = stroke / 2f;
        var r = new Rect(b.X + inset, b.Y + inset, Math.Max(0, b.W - stroke), Math.Max(0, b.H - stroke));
        ds.DrawRectangle(r, color, stroke);
    }

    private void DrawCenterMessage(CanvasDrawingSession ds, string text, float w, float h, TreemapPalette pal)
    {
        EnsureFormats();
        using var layout = new CanvasTextLayout(ds, text, _fmtCenter, 1000f, 100f);
        Rect bounds = layout.LayoutBounds;
        float x = Math.Max(0f, (w - (float)bounds.Width) / 2f);
        float y = Math.Max(0f, (h - (float)bounds.Height) / 2f);
        ds.DrawText(text, new Rect(x, y, (float)bounds.Width + 12f, (float)bounds.Height + 12f), pal.TooltipBody, _fmtCenter);
    }

    private void FillHoverTip(int node)
    {
        if (_view == null || node < 0 || node >= _view.Count) return;
        var n = _view.Data.GetNode(node);
        bool isDir = n.IsDir;
        string name = _view.Data.GetName(node);
        string path = _view.Data.GetPath(node);
        if (isDir)
        {
            TipKind.Text = "文件夹";
            TipExtra.Text = $"包含 {Fmt.Count(_view.Files[node])} 个文件 · {Fmt.Count(n.DirCount)} 个子文件夹";
        }
        else
        {
            byte cat = FileCategories.Of(name);
            int dot = name.LastIndexOf('.');
            string ext = dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..].ToUpperInvariant() : "无扩展名";
            TipKind.Text = $"文件 · {FileCategories.DisplayName(cat)} · {ext}";
            int parent = n.Parent;
            string parentName = parent >= 0 && parent < _view.Count ? _view.Data.GetName(parent) : string.Empty;
            TipExtra.Text = $"位于 {parentName} · 实际分配 {Fmt.Count(_view.Disk[node])} 字节";
        }
        TipName.Text = name;
        TipPath.Text = path;
        TipDisk.Text = $"{Fmt.Human(_view.Disk[node])}（{Fmt.Count(_view.Disk[node])} B）";
        TipLogical.Text = $"{Fmt.Human(_view.Size[node])}（{Fmt.Count(_view.Size[node])} B）";
        ulong viewTotal = _view.Disk[_viewRoot];
        ulong rootTotal = _view.Disk[0];
        TipShare.Text = Fmt.Percent(_view.Disk[node], viewTotal);
        TipShareRoot.Text = Fmt.Percent(_view.Disk[node], rootTotal);
        TipShareBar.Value = viewTotal > 0 ? Math.Min(100.0, _view.Disk[node] * 100.0 / viewTotal) : 0;
    }

    private void PlaceHoverTip()
    {
        if (HoverTip.Visibility != Visibility.Visible) return;
        const double gap = 16;
        double cw = TreemapCanvas.ActualWidth;
        double ch = TreemapCanvas.ActualHeight;
        double tw = double.IsNaN(HoverTip.Width) ? 372 : HoverTip.Width;
        HoverTip.Measure(new Size(tw, double.PositiveInfinity));
        double th = HoverTip.DesiredSize.Height;
        double x = _hoverPos.X + gap;
        double y = _hoverPos.Y + gap + 4;
        if (x + tw > cw - 6) x = _hoverPos.X - tw - gap + 2;
        if (y + th > ch - 6) y = _hoverPos.Y - th - gap - 4;
        x = Math.Max(6, Math.Min(x, Math.Max(6, cw - tw - 6)));
        y = Math.Max(6, Math.Min(y, Math.Max(6, ch - th - 6)));
        HoverTip.Margin = new Thickness(x, y, 0, 0);
    }

    private void UpdateHoverTip()
    {
        if (_hoverBoxIndex < 0 || _hoverBoxIndex >= _layout.Boxes.Count || _view == null)
        {
            HoverTip.Visibility = Visibility.Collapsed;
            return;
        }
        int node = _layout.Boxes[_hoverBoxIndex].Node;
        if (node < 0 || node >= _view.Count)
        {
            HoverTip.Visibility = Visibility.Collapsed;
            return;
        }
        FillHoverTip(node);
        HoverTip.Visibility = Visibility.Visible;
        PlaceHoverTip();
    }

    private void TreemapCanvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(TreemapCanvas).Position;
        _hoverPos = pt;
        _pointerInCanvas = true;
        if (_view == null || _view.Count == 0) return;
        int idx = _layout.HitTest((float)pt.X, (float)pt.Y);
        if (idx != _hoverBoxIndex)
        {
            _hoverBoxIndex = idx;
            UpdateHoverTip();
            TreemapCanvas.Invalidate();
        }
        else if (idx >= 0)
        {
            PlaceHoverTip();
            TreemapCanvas.Invalidate();
        }
    }

    private void TreemapCanvas_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerInCanvas = false;
        if (_hoverBoxIndex != -1)
        {
            _hoverBoxIndex = -1;
            HoverTip.Visibility = Visibility.Collapsed;
            TreemapCanvas.Invalidate();
        }
    }

    private void TreemapCanvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_view == null || _view.Count == 0) return;
        var cp = e.GetCurrentPoint(TreemapCanvas);
        if (!cp.Properties.IsLeftButtonPressed) return;
        int idx = _layout.HitTest((float)cp.Position.X, (float)cp.Position.Y);
        SelectNode(idx >= 0 ? _layout.Boxes[idx].Node : -1);
    }

    private void TreemapCanvas_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (_view == null || _view.Count == 0) return;
        var pt = e.GetPosition(TreemapCanvas);
        int idx = _layout.HitTest((float)pt.X, (float)pt.Y);
        if (idx < 0) return;
        int node = _layout.Boxes[idx].Node;
        if (_view.Data.GetNode(node).IsDir)
        {
            NavigateTo(node, true);
        }
        else
        {
            SelectNode(node);
            OpenSelectedInExplorer();
        }
    }

    private void TreemapCanvas_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (_view == null || _view.Count == 0) return;
        var pt = e.GetPosition(TreemapCanvas);
        int idx = _layout.HitTest((float)pt.X, (float)pt.Y);
        if (idx < 0) return;
        int node = _layout.Boxes[idx].Node;
        SelectNode(node);
        bool isDir = _view.Data.GetNode(node).IsDir;
        var menu = new MenuFlyout();
        if (isDir)
        {
            var zoom = new MenuFlyoutItem { Text = "放大查看" };
            zoom.Icon = new FontIcon { Glyph = "\uE8A3" };
            zoom.Click += (_, _) => NavigateTo(node, true);
            menu.Items.Add(zoom);
        }
        var open = new MenuFlyoutItem { Text = isDir ? "在资源管理器中打开" : "在资源管理器中显示" };
        open.Icon = new FontIcon { Glyph = "\uE838" };
        open.Click += (_, _) => OpenSelectedInExplorer();
        menu.Items.Add(open);
        var copy = new MenuFlyoutItem { Text = "复制路径" };
        copy.Icon = new FontIcon { Glyph = "\uE8C8" };
        copy.Click += (_, _) => CopySelectedPath();
        menu.Items.Add(copy);
        menu.ShowAt(TreemapCanvas, pt);
    }
}
