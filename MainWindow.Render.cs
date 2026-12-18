using System;
using DiskMap.Services;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;

namespace DiskMap;

public sealed partial class MainWindow
{
    private TreemapPalette _palette;
    private int _hoverBoxIndex = -1;
    private Point _hoverPos;
    // Tooltip height is measured by real layout once per hovered node and cached: calling
    // HoverTip.Measure(..., infinity) on every pointer move made DesiredSize.Height alternate
    // between two cached values (264 <-> 394), which made the clamped y jump every frame.
    private int _hoverTipNode = -1;
    private double _hoverTipHeight;
    private CanvasTextFormat _fmtFolderHeader;
    private CanvasTextFormat _fmtFileLabel;
    private CanvasTextFormat _fmtCenter;

    // ---- temporary hover diagnostics (log only, no behavior change) ----
    private static readonly object HoverLogLock = new();
    private static System.IO.StreamWriter _hoverLog;
    private static bool _hoverLogInit;

    internal static void HoverLog(string msg)
    {
        try
        {
            lock (HoverLogLock)
            {
                if (!_hoverLogInit)
                {
                    _hoverLogInit = true;
                    string dir = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskMap");
                    System.IO.Directory.CreateDirectory(dir);
                    string path = System.IO.Path.Combine(dir, "hover.log");
                    var fs = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.ReadWrite);
                    _hoverLog = new System.IO.StreamWriter(fs, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
                }
                _hoverLog?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {msg}");
            }
        }
        catch
        {
            // ignore diagnostics failures
        }
    }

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

    private void PlaceHoverTip(string source = "move")
    {
        if (HoverTip.Visibility != Visibility.Visible) return;
        const double gap = 16;
        const double edge = 6;
        double cw = TreemapCanvas.ActualWidth;
        double ch = TreemapCanvas.ActualHeight;
        double tw = double.IsNaN(HoverTip.Width) ? 372 : HoverTip.Width;
        double th = _hoverTipHeight > 0 ? _hoverTipHeight : HoverTip.ActualHeight;
        double px = _hoverPos.X;
        double py = _hoverPos.Y;
        double minX = edge;
        double minY = edge;
        double maxX = Math.Max(minX, cw - tw - edge);
        double maxY = Math.Max(minY, ch - th - edge);

        // Candidate placements in priority order: bottom-right, top-right, bottom-left, top-left.
        // dx = +1 right / -1 left, dy = +1 below / -1 above.
        ReadOnlySpan<(int dx, int dy, string tag)> dirs = new[]
        {
            (1, 1, "BR"), (1, -1, "TR"), (-1, 1, "BL"), (-1, -1, "TL"),
        };
        double x = 0;
        double y = 0;
        string chosen = "";
        bool fallback = false;
        bool placed = false;
        for (int i = 0; i < dirs.Length; i++)
        {
            var d = dirs[i];
            double cx = d.dx > 0 ? px + gap : px - gap - tw;
            double cy = d.dy > 0 ? py + gap : py - gap - th;
            if (cx >= minX && cx <= maxX && cy >= minY && cy <= maxY)
            {
                x = cx;
                y = cy;
                chosen = d.tag;
                placed = true;
                break;
            }
        }
        if (!placed)
        {
            // Nothing fits (e.g. a tiny window): pick the quadrant with the largest available area.
            fallback = true;
            double bestScore = double.NegativeInfinity;
            int best = 0;
            for (int i = 0; i < dirs.Length; i++)
            {
                var d = dirs[i];
                double availW = d.dx > 0 ? cw - px : px;
                double availH = d.dy > 0 ? ch - py : py;
                double score = Math.Max(0, availW) * Math.Max(0, availH);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }
            var bd = dirs[best];
            chosen = bd.tag;
            x = bd.dx > 0 ? px + gap : px - gap - tw;
            y = bd.dy > 0 ? py + gap : py - gap - th;
            x = Math.Clamp(x, minX, maxX);
            y = Math.Clamp(y, minY, maxY);
        }
        HoverTip.Margin = new Thickness(x, y, 0, 0);
        HoverLog(
            $"place[{source}] ptr=({px:0.0},{py:0.0}) canvas=({cw:0.0}x{ch:0.0}) " +
            $"tip=(w{tw:0.0},h{th:0.0},actualH{HoverTip.ActualHeight:0.0}) " +
            $"pos=({x:0.0},{y:0.0}) side={chosen} fallback={fallback} " +
            $"maxPos=({maxX:0.0},{maxY:0.0}) idx={_hoverBoxIndex}");
    }

    private void HideHoverTip()
    {
        if (HoverTip.Visibility == Visibility.Visible)
        {
            HoverLog($"hide ptr=({_hoverPos.X:0.0},{_hoverPos.Y:0.0}) idx={_hoverBoxIndex} margin=({HoverTip.Margin.Left:0.0},{HoverTip.Margin.Top:0.0})");
        }
        HoverTip.Visibility = Visibility.Collapsed;
        _hoverTipNode = -1;
        _hoverTipHeight = 0;
    }

    private void UpdateHoverTip()
    {
        if (_hoverBoxIndex < 0 || _hoverBoxIndex >= _layout.Boxes.Count || _view == null)
        {
            HideHoverTip();
            return;
        }
        int node = _layout.Boxes[_hoverBoxIndex].Node;
        if (node < 0 || node >= _view.Count)
        {
            HideHoverTip();
            return;
        }
        string nodeName = _view.Data.GetName(node);
        HoverLog($"show idx={_hoverBoxIndex} node={node} name=\"{nodeName}\" ptr=({_hoverPos.X:0.0},{_hoverPos.Y:0.0})");
        FillHoverTip(node);
        HoverTip.Visibility = Visibility.Visible;
        if (_hoverTipNode != node || _hoverTipHeight <= 0)
        {
            _hoverTipNode = node;
            HoverTip.UpdateLayout();
            double th = HoverTip.ActualHeight;
            if (th <= 0) th = HoverTip.DesiredSize.Height;
            if (th > 0) _hoverTipHeight = th;
            HoverLog($"measure node={node} actual={HoverTip.ActualHeight:0.0} desired=({HoverTip.DesiredSize.Width:0.0},{HoverTip.DesiredSize.Height:0.0}) cached={_hoverTipHeight:0.0}");
        }
        else if (HoverTip.ActualHeight > 0 && Math.Abs(HoverTip.ActualHeight - _hoverTipHeight) > 0.5)
        {
            // Live scan updates values; text wrapping may add/remove a line. ActualHeight comes
            // from real layout so it is stable (unlike Measure inside a pointer move).
            _hoverTipHeight = HoverTip.ActualHeight;
            HoverLog($"sync-height node={node} actual={HoverTip.ActualHeight:0.0} cached={_hoverTipHeight:0.0}");
        }
        PlaceHoverTip("node");
    }

    private void TreemapCanvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(TreemapCanvas).Position;
        _hoverPos = pt;
        _pointerInCanvas = true;
        if (_view == null || _view.Count == 0)
        {
            HoverLog($"move ptr=({pt.X:0.0},{pt.Y:0.0}) no-view");
            return;
        }
        int idx = _layout.HitTest((float)pt.X, (float)pt.Y);
        if (idx != _hoverBoxIndex)
        {
            _hoverBoxIndex = idx;
            UpdateHoverTip();
            TreemapCanvas.Invalidate();
        }
        else if (idx >= 0 && HoverTip.Visibility == Visibility.Visible)
        {
            PlaceHoverTip("move");
        }
        else
        {
            HoverLog($"move ptr=({pt.X:0.0},{pt.Y:0.0}) idx={idx} tipHidden");
        }
    }

    private void TreemapCanvas_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        HoverLog($"exit ptr=({_hoverPos.X:0.0},{_hoverPos.Y:0.0}) idx={_hoverBoxIndex}");
        _pointerInCanvas = false;
        if (_hoverBoxIndex != -1)
        {
            _hoverBoxIndex = -1;
            HideHoverTip();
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
        string shellPath = _view.Data.GetPath(node);
        ShellContextMenu.TryGetCursorPos(out int sx, out int sy);
        var flyout = BuildNodeContextMenu(node, isDir, shellPath, sx, sy);
        flyout.ShowAt(TreemapCanvas, new FlyoutShowOptions { Position = pt });
    }

    /// <summary>
    /// 仿 Win11 新式右键菜单：顶部一排图标快捷按钮，中间为完整选项列表，底部为「显示更多选项」。
    /// </summary>
    private Flyout BuildNodeContextMenu(int node, bool isDir, string shellPath, int screenX, int screenY)
    {
        var flyout = new Flyout
        {
            Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft,
        };
        if (RootGrid.Resources.TryGetValue("NodeContextFlyoutPresenterStyle", out object styleObj) &&
            styleObj is Style presenterStyle)
            flyout.FlyoutPresenterStyle = presenterStyle;

        var dividerStyle = (Style)RootGrid.Resources["CtxMenuDividerStyle"];
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        var panel = new StackPanel();

        // ---- 顶部快捷图标按钮行：剪切 / 复制 / 粘贴 / 重命名 / 删除（左对齐，宽度随内容自适应） ----
        var topRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(6, 4, 6, 4),
        };
        void AddQuick(string glyph, string label, string tip, Action action)
        {
            var content = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new FontIcon
            {
                Glyph = glyph,
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            content.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            var btn = new Button
            {
                Content = content,
                Width = 54,
                Height = 58,
                Padding = new Thickness(2),
                Background = transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(4),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
            };
            ToolTipService.SetToolTip(btn, tip);
            btn.Click += (_, _) => { flyout.Hide(); action(); };
            topRow.Children.Add(btn);
        }
        AddQuick("\uE8C6", "剪切", "剪切", () => CutNode(node));
        AddQuick("\uE8C8", "复制", "复制", () => CopyNodeToClipboard(node));
        // 粘贴只在剪贴板中有可粘贴的文件/文件夹、且右键点击的是文件夹时出现
        if (isDir && FileClipboard.HasFiles())
            AddQuick("\uE77F", "粘贴", "粘贴到此文件夹", () => PasteIntoNode(node));
        AddQuick("\uE8AC", "重命名", "重命名", () => RenameNode(node));
        AddQuick("\uE74D", "删除", "删除到回收站", () => DeleteNode(node));
        panel.Children.Add(topRow);
        panel.Children.Add(new Border { Style = dividerStyle });

        // ---- 中间列表区 ----
        void AddRow(string glyph, string label, Action action)
        {
            var row = new Grid { ColumnSpacing = 10, Padding = new Thickness(10, 0, 10, 0) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = new FontIcon { Glyph = glyph, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(icon, 0);
            row.Children.Add(icon);
            var text = new TextBlock { Text = label, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(text, 1);
            row.Children.Add(text);
            var btn = new Button
            {
                Content = row,
                Height = 36,
                Margin = new Thickness(4, 0, 4, 0),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Center,
                Background = transparent,
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(4),
            };
            btn.Click += (_, _) => { flyout.Hide(); action(); };
            panel.Children.Add(btn);
        }
        if (isDir) AddRow("\uE8A3", "放大查看", () => NavigateTo(node, true));
        AddRow("\uE838", isDir ? "在资源管理器中打开" : "在资源管理器中显示", () => OpenSelectedInExplorer());
        AddRow("\uE8C8", "复制路径", () => CopyNodePath(node));
        panel.Children.Add(new Border { Style = dividerStyle });
        AddRow("\uE712", "显示更多选项", () => ShowShellContextMenu(shellPath, screenX, screenY));

        flyout.Content = panel;
        return flyout;
    }

    private void ShowShellContextMenu(string path, int screenX, int screenY)
    {
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        // 等右键菜单完全收起后再弹出模态的 Shell 菜单，避免首次点击被 flyout 的关闭逻辑吞掉。
        DispatcherQueue.TryEnqueue(async () =>
        {
            await System.Threading.Tasks.Task.Delay(80);
            try
            {
                bool ok = ShellContextMenu.Show(hwnd, path, screenX, screenY);
                if (!ok)
                    ShowMessage("无法打开系统右键菜单", "该项目可能已被移动、删除或无法访问。", InfoBarSeverity.Warning);
            }
            catch (Exception ex)
            {
                ShowMessage("无法打开系统右键菜单", ex.Message, InfoBarSeverity.Warning);
            }
        });
    }
}
