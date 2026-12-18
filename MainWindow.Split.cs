using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using DiskMap.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;

namespace DiskMap;

public sealed partial class MainWindow
{
    private enum SnapSide { None, Left, Right, Top, Bottom }

    private sealed class SplitLeaf
    {
        public FrameworkElement Visual;
        public bool IsPlaceholder;
    }

    private bool _splitMode;
    private DispatcherTimer _splitTimer;
    private SplitLeaf _splitTargetLeaf;
    private SnapSide _splitSide = SnapSide.None;
    private readonly Dictionary<FrameworkElement, SplitLeaf> _splitLeaves = new();
    private bool _splitInitialized;
    private bool _splitButtonPressed;
    private bool _splitClickHandled;
    private bool _splitPrevLeft;
    private bool _splitPrevRight;
    private bool _splitPrevEsc;

    private const double SplitGhostWidth = 240;
    private const double SplitGhostHeight = 160;
    private const double SplitGhostGap = 18;

    [StructLayout(LayoutKind.Sequential)]
    private struct SplitPOINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out SplitPOINT lpPoint);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr hWnd, ref SplitPOINT lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private static bool SplitKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private void InitSplitHost()
    {
        if (_splitInitialized) return;
        _splitInitialized = true;
        var primary = new SplitLeaf { Visual = CanvasCard };
        _splitLeaves[CanvasCard] = primary;
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(RootGrid_SplitPointerPressed), true);
    }

    private void SplitButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn)
        {
            var source = _tabs.Find(t => ReferenceEquals(t.SplitButton, btn));
            if (source != null && !ReferenceEquals(source, _active))
            {
                Tabs.SelectedItem = source.Item;
            }
        }
        if (_splitMode) ExitSplitMode();
        else EnterSplitMode();
    }

    private void EnterSplitMode()
    {
        if (_splitMode) return;
        InitSplitHost();
        _splitMode = true;
        _splitTargetLeaf = null;
        _splitSide = SnapSide.None;
        _splitPrevLeft = SplitKeyDown(0x01);
        _splitPrevRight = SplitKeyDown(0x02);
        _splitPrevEsc = SplitKeyDown(0x1B);
        SplitInputOverlay.Visibility = Visibility.Visible;
        if (_splitTimer == null)
        {
            _splitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _splitTimer.Tick += (_, _) => UpdateSplitPointer();
        }
        _splitTimer.Start();
        UpdateSplitPointer();
    }

    private void ExitSplitMode()
    {
        if (!_splitMode) return;
        _splitMode = false;
        _splitTimer?.Stop();
        SplitInputOverlay.Visibility = Visibility.Collapsed;
        SnapPreview.Visibility = Visibility.Collapsed;
        SplitGhostPopup.IsOpen = false;
        _splitTargetLeaf = null;
        _splitSide = SnapSide.None;
    }

    private void UpdateSplitPointer()
    {
        if (!_splitMode) return;
        if (!GetCursorPos(out SplitPOINT pt)) return;
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        if (!ScreenToClient(hwnd, ref pt)) return;
        double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
        if (scale <= 0) scale = 1.0;
        double wx = pt.X / scale;
        double wy = pt.Y / scale;

        bool left = SplitKeyDown(0x01);
        bool right = SplitKeyDown(0x02);
        bool esc = SplitKeyDown(0x1B);
        bool leftPressed = left && !_splitPrevLeft;
        bool rightPressed = right && !_splitPrevRight;
        bool escPressed = esc && !_splitPrevEsc;
        _splitPrevLeft = left;
        _splitPrevRight = right;
        _splitPrevEsc = esc;

        if (escPressed)
        {
            ExitSplitMode();
            return;
        }

        double winW = RootGrid.ActualWidth;
        double winH = RootGrid.ActualHeight;
        bool outsideWindow = wx < 0 || wy < 0 || wx > winW || wy > winH;
        if (outsideWindow)
        {
            if (leftPressed || rightPressed)
            {
                ExitSplitMode();
                return;
            }
            HideSnapPreview();
            ShowGhostNearCursor(wx, wy, winW, winH);
            return;
        }

        // 光标在窗口内：换算到 SplitHost 坐标并检测是否位于某个叶容器（矩形树图区域）内
        Point hostPoint;
        try
        {
            hostPoint = RootGrid.TransformToVisual(SplitHost).TransformPoint(new Point(wx, wy));
        }
        catch
        {
            hostPoint = new Point(wx, wy);
        }

        SplitLeaf hitLeaf = null;
        Rect hitRect = default;
        double hitArea = double.MaxValue;
        foreach (var kv in _splitLeaves)
        {
            var visual = kv.Key;
            if (visual.ActualWidth <= 0 || visual.ActualHeight <= 0) continue;
            Rect r;
            try
            {
                r = visual.TransformToVisual(SplitHost).TransformBounds(
                    new Rect(0, 0, visual.ActualWidth, visual.ActualHeight));
            }
            catch
            {
                continue;
            }
            if (hostPoint.X < r.X || hostPoint.Y < r.Y ||
                hostPoint.X > r.X + r.Width || hostPoint.Y > r.Y + r.Height) continue;
            double area = r.Width * r.Height;
            if (area < hitArea)
            {
                hitArea = area;
                hitLeaf = kv.Value;
                hitRect = r;
            }
        }

        if (hitLeaf == null || hitRect.Width <= 0 || hitRect.Height <= 0)
        {
            HideSnapPreview();
            ShowGhostNearCursor(wx, wy, winW, winH);
            return;
        }

        // “H”形四等分贴靠区域：左 25% 宽、右 25% 宽，中间 50% 宽再上下各半
        double rx = (hostPoint.X - hitRect.X) / hitRect.Width;
        double ry = (hostPoint.Y - hitRect.Y) / hitRect.Height;
        SnapSide side;
        if (rx < 0.25) side = SnapSide.Left;
        else if (rx > 0.75) side = SnapSide.Right;
        else side = ry < 0.5 ? SnapSide.Top : SnapSide.Bottom;

        Rect zone;
        switch (side)
        {
            case SnapSide.Left:
                zone = new Rect(hitRect.X, hitRect.Y, hitRect.Width / 2, hitRect.Height);
                break;
            case SnapSide.Right:
                zone = new Rect(hitRect.X + hitRect.Width / 2, hitRect.Y, hitRect.Width / 2, hitRect.Height);
                break;
            case SnapSide.Top:
                zone = new Rect(hitRect.X, hitRect.Y, hitRect.Width, hitRect.Height / 2);
                break;
            default:
                zone = new Rect(hitRect.X, hitRect.Y + hitRect.Height / 2, hitRect.Width, hitRect.Height / 2);
                break;
        }

        _splitTargetLeaf = hitLeaf;
        _splitSide = side;
        SplitGhostPopup.IsOpen = false;
        SnapPreview.Margin = new Thickness(zone.X, zone.Y, 0, 0);
        SnapPreview.Width = Math.Max(0, zone.Width);
        SnapPreview.Height = Math.Max(0, zone.Height);
        SnapPreview.Visibility = Visibility.Visible;
    }

    private void ShowGhostNearCursor(double wx, double wy, double winW, double winH)
    {
        // 以主窗口中心为参照，浮层出现在光标的对角方向：
        // 光标在中心左下 → 浮层在光标右上，其它同理。
        double gx;
        double gy;
        if (wx < winW / 2) gx = wx + SplitGhostGap;
        else gx = wx - SplitGhostGap - SplitGhostWidth;
        if (wy > winH / 2) gy = wy - SplitGhostGap - SplitGhostHeight;
        else gy = wy + SplitGhostGap;
        SplitGhostPopup.HorizontalOffset = gx;
        SplitGhostPopup.VerticalOffset = gy;
        if (!SplitGhostPopup.IsOpen) SplitGhostPopup.IsOpen = true;
    }

    private void HideSnapPreview()
    {
        _splitTargetLeaf = null;
        _splitSide = SnapSide.None;
        if (SnapPreview.Visibility != Visibility.Collapsed) SnapPreview.Visibility = Visibility.Collapsed;
    }

    private void RootGrid_SplitPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        bool wasSplitButton = _splitButtonPressed;
        bool wasOverlayClick = _splitClickHandled;
        _splitButtonPressed = false;
        _splitClickHandled = false;
        if (!_splitMode) return;
        if (wasSplitButton || wasOverlayClick) return;
        // 点击主内容区之外（如工具栏）时取消分屏
        ExitSplitMode();
    }

    private void SplitOverlay_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!_splitMode) return;
        _splitClickHandled = true;
        e.Handled = true;
        var props = e.GetCurrentPoint(SplitHost).Properties;
        if (props.IsRightButtonPressed)
        {
            ExitSplitMode();
            return;
        }
        UpdateSplitPointer();
        if (_splitTargetLeaf != null && _splitSide != SnapSide.None)
        {
            var leaf = _splitTargetLeaf;
            var side = _splitSide;
            ExitSplitMode();
            PerformSplit(leaf, side);
        }
        else
        {
            ExitSplitMode();
        }
    }

    private void PerformSplit(SplitLeaf leaf, SnapSide side)
    {
        if (leaf?.Visual == null) return;
        if (leaf.Visual.Parent is not Panel parent) return;
        int index = parent.Children.IndexOf(leaf.Visual);
        if (index < 0) return;
        parent.Children.RemoveAt(index);

        FrameworkElement newVisual = CreatePlaceholderLeaf();
        var splitPanel = new Grid();
        if (side == SnapSide.Left || side == SnapSide.Right)
        {
            splitPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            splitPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (side == SnapSide.Left)
            {
                Grid.SetColumn(newVisual, 0);
                Grid.SetColumn(leaf.Visual, 1);
            }
            else
            {
                Grid.SetColumn(leaf.Visual, 0);
                Grid.SetColumn(newVisual, 1);
            }
        }
        else
        {
            splitPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            splitPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            if (side == SnapSide.Top)
            {
                Grid.SetRow(newVisual, 0);
                Grid.SetRow(leaf.Visual, 1);
            }
            else
            {
                Grid.SetRow(leaf.Visual, 0);
                Grid.SetRow(newVisual, 1);
            }
        }
        splitPanel.Children.Add(leaf.Visual);
        splitPanel.Children.Add(newVisual);
        parent.Children.Insert(index, splitPanel);
        _splitLeaves[newVisual] = new SplitLeaf { Visual = newVisual, IsPlaceholder = true };
    }

    private Border CreatePaneShell()
    {
        return new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            BorderBrush = ThemeBrush("CardStrokeColorDefaultBrush"),
            Background = ThemeBrush("CardBackgroundFillColorDefaultBrush"),
        };
    }

    private FrameworkElement CreatePlaceholderLeaf()
    {
        var shell = CreatePaneShell();
        var icon = new FontIcon { Glyph = "\uE710", FontSize = 52 };
        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            Content = icon,
            Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0)),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(8),
        };
        ToolTipService.SetToolTip(button, "新建页面");
        button.Click += (_, _) =>
        {
            if (ReferenceEquals(shell.Child, button))
            {
                shell.Child = CreateEmptyPageContent();
                if (_splitLeaves.TryGetValue(shell, out var lf)) lf.IsPlaceholder = false;
            }
        };
        shell.Child = button;
        return shell;
    }

    private UIElement CreateEmptyPageContent()
    {
        var panel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 12,
            Padding = new Thickness(16),
        };

        var art = new Grid
        {
            Width = 150,
            Height = 90,
            HorizontalAlignment = HorizontalAlignment.Center,
            ColumnSpacing = 3,
            RowSpacing = 3,
        };
        art.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(86) });
        art.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        art.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        art.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var b1 = new Border { CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(Color.FromArgb(255, 0x6B, 0x5C, 0xE7)) };
        Grid.SetRowSpan(b1, 2);
        var b2 = new Border { CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(Color.FromArgb(255, 0x27, 0xB5, 0xA3)) };
        Grid.SetColumn(b2, 1);
        var b3 = new Border { CornerRadius = new CornerRadius(7), Background = new SolidColorBrush(Color.FromArgb(255, 0xE6, 0xA2, 0x3C)) };
        Grid.SetColumn(b3, 1);
        Grid.SetRow(b3, 1);
        art.Children.Add(b1);
        art.Children.Add(b2);
        art.Children.Add(b3);
        panel.Children.Add(art);

        panel.Children.Add(new TextBlock
        {
            Text = "选择一个磁盘或文件夹开始扫描",
            FontSize = 18,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
        });
        panel.Children.Add(new TextBlock
        {
            Text = "Rust 多线程极速扫描 · 矩形树图直观展示空间占用",
            FontSize = 13,
            Foreground = ThemeBrush("TextFillColorSecondaryBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        });

        var quick = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };
        foreach (var d in _drives)
        {
            string label = d.Name.TrimEnd('\\');
            string content;
            try
            {
                ulong free = (ulong)Math.Max(0L, d.AvailableFreeSpace);
                ulong total = (ulong)Math.Max(0L, d.TotalSize);
                content = total > 0
                    ? $"{label}  ·  {Fmt.Human(total - free)} / {Fmt.Human(total)}"
                    : $"{label}  ·  空闲 {Fmt.Human(free)}";
            }
            catch
            {
                content = label;
            }
            var btn = new Button
            {
                Content = content,
                Tag = d.Name,
                MinWidth = 0,
                HorizontalAlignment = HorizontalAlignment.Center,
            };
            btn.Click += NewPageDrive_Click;
            quick.Children.Add(btn);
        }
        panel.Children.Add(quick);
        return panel;
    }

    private void NewPageDrive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string path)
        {
            OpenPathInNewTab(path);
        }
    }

    private void OpenPathInNewTab(string path)
    {
        SaveActiveEdits();
        var tab = CreateTabCore(path, string.Empty);
        _tabs.Add(tab);
        Tabs.TabItems.Add(tab.Item);
        Tabs.SelectedItem = tab.Item;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!ReferenceEquals(_active, tab) || _scanning) return;
            PathBox.Text = path;
            StartScan(path);
        });
    }
}
