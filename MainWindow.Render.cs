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
    private CanvasTextFormat _fmtTipTitle;
    private CanvasTextFormat _fmtTipBody;
    private CanvasTextFormat _fmtTipPath;
    private CanvasTextFormat _fmtCenter;

    private void EnsureFormats()
    {
        if (_fmtFolderHeader != null) return;
        const string family = "Segoe UI Variable Text";
        _fmtFolderHeader = MakeFormat(family, 12f, Microsoft.UI.Text.FontWeights.SemiBold);
        _fmtFileLabel = MakeFormat(family, 11f, Microsoft.UI.Text.FontWeights.Normal);
        _fmtTipTitle = MakeFormat(family, 14f, Microsoft.UI.Text.FontWeights.SemiBold);
        _fmtTipBody = MakeFormat(family, 12f, Microsoft.UI.Text.FontWeights.Normal);
        _fmtTipPath = MakeFormat(family, 11f, Microsoft.UI.Text.FontWeights.Normal);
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
            DrawTooltip(ds, hb, w, h, pal);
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

    private void DrawTooltip(CanvasDrawingSession ds, in TreemapBox b, float cw, float ch, TreemapPalette pal)
    {
        EnsureFormats();
        bool isDir = b.Kind == 1;
        string name = _view.Data.GetName(b.Node);
        string path = _view.Data.GetPath(b.Node);
        ulong disk = _view.Disk[b.Node];
        ulong size = _view.Size[b.Node];
        ulong viewTotal = _view.Disk[_viewRoot];
        string line2 = $"占用 {Fmt.Human(disk)} · 逻辑 {Fmt.Human(size)} · 占视图 {Fmt.Percent(disk, viewTotal)}";
        if (isDir)
            line2 += $" · {Fmt.Count(_view.Files[b.Node])} 个文件";
        else
            line2 += $" · {FileCategories.DisplayName(b.Category)}";
        const float tw = 420f, th = 88f, pad = 12f;
        float x = (float)_hoverPos.X + 16f;
        float y = (float)_hoverPos.Y + 20f;
        if (x + tw > cw - 6f) x = (float)_hoverPos.X - tw - 14f;
        if (y + th > ch - 6f) y = (float)_hoverPos.Y - th - 14f;
        x = Math.Max(6f, Math.Min(x, Math.Max(6f, cw - tw - 6f)));
        y = Math.Max(6f, Math.Min(y, Math.Max(6f, ch - th - 6f)));
        var tr = new Rect(x, y, tw, th);
        ds.FillRoundedRectangle(tr, 6f, 6f, pal.TooltipBg);
        ds.DrawRoundedRectangle(tr, 6f, 6f, pal.TooltipBorder, 1f);
        ds.DrawText(name, new Rect(x + pad, y + 8, tw - pad * 2, 22), pal.TooltipTitle, _fmtTipTitle);
        ds.DrawText(line2, new Rect(x + pad, y + 33, tw - pad * 2, 18), pal.TooltipBody, _fmtTipBody);
        ds.DrawText(path, new Rect(x + pad, y + 55, tw - pad * 2, 26), pal.TooltipPath, _fmtTipPath);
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

    private void TreemapCanvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_view == null || _view.Count == 0) return;
        var pt = e.GetCurrentPoint(TreemapCanvas).Position;
        _hoverPos = pt;
        int idx = _layout.HitTest((float)pt.X, (float)pt.Y);
        if (idx != _hoverBoxIndex)
        {
            _hoverBoxIndex = idx;
            TreemapCanvas.Invalidate();
        }
        else if (idx >= 0)
        {
            TreemapCanvas.Invalidate();
        }
    }

    private void TreemapCanvas_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (_hoverBoxIndex != -1)
        {
            _hoverBoxIndex = -1;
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
