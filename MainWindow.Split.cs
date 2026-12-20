using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DiskMap;

public sealed partial class MainWindow
{
    private enum SnapSide { None, Left, Right, Top, Bottom }

    private sealed class SplitLeaf
    {
        public FrameworkElement Visual;
        public PaneView Pane;
    }

    // 分屏缝隙上的透明拖动条：位于两个面板之间的固定缝隙轨道中，负责光标与拖动事件
    private sealed class SplitSeam : Grid
    {
        private static readonly InputCursor ColumnCursor =
            InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        private static readonly InputCursor RowCursor =
            InputSystemCursor.Create(InputSystemCursorShape.SizeNorthSouth);

        public SplitSeam(bool columnSplit)
        {
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            ProtectedCursor = columnSplit ? ColumnCursor : RowCursor;
            HorizontalAlignment = HorizontalAlignment.Stretch;
            VerticalAlignment = VerticalAlignment.Stretch;
        }
    }

    private SplitSeam _activeSeam;
    private Grid _seamPanel;
    private bool _seamColumnSplit;
    private double _seamStartCoord;
    private double _seamStartRatio;

    private bool _splitMode;
    private DispatcherTimer _splitTimer;
    private SplitLeaf _splitTargetLeaf;
    private SnapSide _splitSide = SnapSide.None;
    private readonly Dictionary<FrameworkElement, SplitLeaf> _splitLeaves = new();
    private bool _splitInitialized;
    private bool _splitButtonPressed;
    private bool _splitButtonReentryBlocked;
    private const double SplitButtonCooldownMs = 350;
    private long _splitButtonCooldownUntil;
    private bool _splitClickHandled;
    private bool _splitPrevLeft;
    private bool _splitPrevRight;
    private bool _splitPrevEsc;

    // 悬停贴靠预览：真实改变布局，原面板让出半边，新侧为完整面板（工具栏 + 加号页）
    private bool _previewActive;
    private SplitLeaf _previewLeaf;
    private PaneView _previewPane;
    private SnapSide _previewSide;
    private Rect _previewRect;
    private Grid _previewPanel;
    private Panel _previewParent;
    private int _previewIndex;
    private int _previewOrigRow;
    private int _previewOrigCol;
    private int _previewOrigRowSpan;
    private int _previewOrigColSpan;

    private const double SplitGhostWidth = 240;
    private const double SplitGhostHeight = 160;
    private const double SplitGhostGap = 18;
    private const double SplitPaneGap = 8;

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
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(RootGrid_SplitPointerPressed), true);
    }

    private void RebuildSplitLeaves()
    {
        _splitLeaves.Clear();
        if (_active == null) return;
        foreach (var pane in _active.Panes)
        {
            _splitLeaves[pane.Root] = new SplitLeaf { Visual = pane.Root, Pane = pane };
        }
    }

    // 关闭指定面板：分屏时从布局树中移除该叶节点并让兄弟节点顶替父分屏区域；
    // 非分屏（仅剩一个面板）时按关闭当前标签页处理。
    internal void ClosePane(PaneView pane)
    {
        if (pane == null) return;
        Workspace ws = null;
        foreach (var t in _tabs)
        {
            if (t.Panes.Contains(pane)) { ws = t; break; }
        }
        if (ws == null) return;
        if (ws.Panes.Count <= 1)
        {
            CloseTab(ws.Item);
            return;
        }
        if (ReferenceEquals(ws, _active) && _previewActive) DismissPreview(false, null);

        bool animate = ReferenceEquals(ws, _active) && pane.Root != null;
        Dictionary<FrameworkElement, Rect> snap = null;
        if (animate)
        {
            snap = SnapshotSplitVisuals();
            CancelSplitAnim();
        }

        FrameworkElement visual = pane.Root;
        if (visual.Parent is Grid splitPanel && splitPanel.Children.Count >= 2)
        {
            FrameworkElement sibling = null;
            foreach (var child in splitPanel.Children)
            {
                if (!ReferenceEquals(child, visual) && child is FrameworkElement fe && child is not SplitSeam)
                {
                    sibling = fe;
                    break;
                }
            }
            if (sibling != null)
            {
                if (splitPanel.Parent is Panel parentPanel)
                {
                    int idx = parentPanel.Children.IndexOf(splitPanel);
                    int row = Grid.GetRow(splitPanel);
                    int col = Grid.GetColumn(splitPanel);
                    int rowSpan = Grid.GetRowSpan(splitPanel);
                    int colSpan = Grid.GetColumnSpan(splitPanel);

                    splitPanel.Children.Remove(visual);
                    splitPanel.Children.Remove(sibling);
                    parentPanel.Children.Remove(splitPanel);

                    Grid.SetRow(sibling, row);
                    Grid.SetColumn(sibling, col);
                    Grid.SetRowSpan(sibling, rowSpan);
                    Grid.SetColumnSpan(sibling, colSpan);
                    if (idx >= 0 && idx <= parentPanel.Children.Count) parentPanel.Children.Insert(idx, sibling);
                    else parentPanel.Children.Add(sibling);
                    splitPanel.Children.Clear();
                }
                else
                {
                    splitPanel.Children.Remove(visual);
                    splitPanel.Children.Remove(sibling);
                    Grid.SetRow(sibling, 0);
                    Grid.SetColumn(sibling, 0);
                    Grid.SetRowSpan(sibling, 1);
                    Grid.SetColumnSpan(sibling, 1);
                    ws.Root.Children.Add(sibling);
                }
            }
            else
            {
                splitPanel.Children.Remove(visual);
            }
        }
        else if (visual.Parent is Panel directParent)
        {
            directParent.Children.Remove(visual);
        }

        ws.Panes.Remove(pane);
        if (ReferenceEquals(ws.ActivePane, pane))
        {
            ws.ActivePane = ws.Panes[0];
        }
        if (ReferenceEquals(ws, _active))
        {
            RebuildSplitLeaves();
            RefreshTabHeader(ws);
            NotifyPaneStatus(ws.ActivePane);
        }
        if (animate && snap != null)
        {
            // 关闭面板缩回淡出，兄弟面板从旧区域平滑补满腾出的位置
            SplitHost.UpdateLayout();
            var entries = BuildSplitLayoutEntries(snap, null);
            AddSplitRetireEntry(entries, pane, snap, null);
            StartSplitAnim(entries, false, SplitAnimMoveMs);
        }
        else
        {
            pane.Dispose();
        }
    }

    private bool SplitButtonInCooldown()
    {
        return Environment.TickCount64 < _splitButtonCooldownUntil;
    }

    private void StartSplitButtonCooldown()
    {
        _splitButtonCooldownUntil = Environment.TickCount64 + (long)SplitButtonCooldownMs;
    }

    private void SplitButton_Click(object sender, RoutedEventArgs e)
    {
        if (SplitButtonInCooldown()) return;
        if (_splitMode) return;
        if (_splitButtonReentryBlocked)
        {
            _splitButtonReentryBlocked = false;
            return;
        }
        if (sender is Button btn)
        {
            var source = _tabs.Find(t => ReferenceEquals(t.SplitButton, btn));
            if (source != null && !ReferenceEquals(source, _active))
            {
                Tabs.SelectedItem = source.Item;
            }
        }
        EnterSplitMode();
    }

    private void EnterSplitMode()
    {
        if (_splitMode) return;
        StartSplitButtonCooldown();
        InitSplitHost();
        RebuildSplitLeaves();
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
        _splitButtonReentryBlocked = false;
        _splitTimer.Start();
        BeginGhostAppear();
        UpdateSplitPointer();
    }

    private void ExitSplitMode()
    {
        if (!_splitMode) return;
        StartSplitButtonCooldown();
        DismissPreview(true, null);
        _splitMode = false;
        _splitTimer?.Stop();
        SplitInputOverlay.Visibility = Visibility.Collapsed;
        if (SplitGhostPopup.IsOpen)
        {
            _ghostAppearPending = false;
            StartGhostVis(false);
        }
        else
        {
            ResetGhostVisual();
        }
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
            DismissPreview(true, GhostRectInSplitHost(wx, wy, winW, winH));
            HideSnapPreview();
            SplitSyncGhostFollow(wx, wy, winW, winH);
            return;
        }

        // 光标在窗口内：换算到 SplitHost 坐标并检测是否位于某个叶面板（矩形树图区域）内
        Point hostPoint;
        try
        {
            hostPoint = RootGrid.TransformToVisual(SplitHost).TransformPoint(new Point(wx, wy));
        }
        catch
        {
            hostPoint = new Point(wx, wy);
        }

        // 预览已生效且指针仍在原面板区域：以原面板区域为判定基准保持稳定，仅侧边变化时占位面板飞向新位置
        if (_previewActive && _previewLeaf != null && InSplitRect(hostPoint, _previewRect))
        {
            var sideNow = SideFromPoint(hostPoint, _previewRect);
            if (sideNow != _previewSide)
            {
                ShowPreview(_previewLeaf, sideNow, _previewRect, null, GhostRectInSplitHost(wx, wy, winW, winH));
            }
            _splitTargetLeaf = _previewLeaf;
            _splitSide = _previewSide;
            if (_ghostMorphEntry == null) SplitGhostPopup.IsOpen = false;
            return;
        }

        // 需要按原始布局重新命中：预览激活时先记录当前视觉快照并临时还原布局，占位面板实例保留用于复用
        Dictionary<FrameworkElement, Rect> snap = null;
        bool hadPreview = _previewActive && _previewLeaf != null;
        if (hadPreview)
        {
            snap = SnapshotSplitVisuals();
            CancelSplitAnim();
            TearDownPreviewLayout(keepPane: true);
            SplitHost.UpdateLayout();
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
            if (hadPreview)
            {
                var pane = _previewPane;
                _previewPane = null;
                Rect ghost = GhostRectInSplitHost(wx, wy, winW, winH);
                var entries = BuildSplitLayoutEntries(snap, null);
                if (pane != null) AddSplitRetireEntry(entries, pane, snap, ghost);
                StartSplitAnim(entries, true, SplitAnimExitMs);
            }
            HideSnapPreview();
            SplitSyncGhostFollow(wx, wy, winW, winH);
            return;
        }

        var side = SideFromPoint(hostPoint, hitRect);
        _splitTargetLeaf = hitLeaf;
        _splitSide = side;
        ShowPreview(hitLeaf, side, hitRect, snap, GhostRectInSplitHost(wx, wy, winW, winH));
    }

    private static bool InSplitRect(Point p, Rect r)
    {
        return p.X >= r.X && p.Y >= r.Y && p.X <= r.X + r.Width && p.Y <= r.Y + r.Height;
    }

    // “H”形四等分贴靠区域：左 25% 宽、右 25% 宽，中间 50% 宽再上下各半
    private static SnapSide SideFromPoint(Point hostPoint, Rect hitRect)
    {
        double rx = (hostPoint.X - hitRect.X) / hitRect.Width;
        double ry = (hostPoint.Y - hitRect.Y) / hitRect.Height;
        if (rx < 0.25) return SnapSide.Left;
        if (rx > 0.75) return SnapSide.Right;
        return ry < 0.5 ? SnapSide.Top : SnapSide.Bottom;
    }

    // 布局改为显式三轨道：面板A | 缝隙轨道(固定 SplitPaneGap，放置透明拖动条) | 面板B
    // 不再使用 ColumnSpacing/RowSpacing，缝隙轨道本身即分割线，拖动可改变两侧 Star 占比。
    private void PlaceInSplit(Grid splitPanel, FrameworkElement existing, FrameworkElement added, SnapSide side)
    {
        // 清除从旧父容器继承的行列/跨行列设置，避免嵌套分屏时元素被放到不存在的行列里
        static void ResetGridPos(FrameworkElement fe)
        {
            Grid.SetRow(fe, 0);
            Grid.SetColumn(fe, 0);
            Grid.SetRowSpan(fe, 1);
            Grid.SetColumnSpan(fe, 1);
        }
        ResetGridPos(existing);
        ResetGridPos(added);

        splitPanel.ColumnSpacing = 0;
        splitPanel.RowSpacing = 0;
        bool columnSplit = side == SnapSide.Left || side == SnapSide.Right;
        if (columnSplit)
        {
            splitPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            splitPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SplitPaneGap) });
            splitPanel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (side == SnapSide.Left)
            {
                Grid.SetColumn(added, 0);
                Grid.SetColumn(existing, 2);
            }
            else
            {
                Grid.SetColumn(existing, 0);
                Grid.SetColumn(added, 2);
            }
            var seam = new SplitSeam(true);
            Grid.SetColumn(seam, 1);
            Grid.SetRow(seam, 0);
            splitPanel.Children.Add(existing);
            splitPanel.Children.Add(added);
            splitPanel.Children.Add(seam);
            AttachSeamHandlers(seam, splitPanel, true);
        }
        else
        {
            splitPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            splitPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SplitPaneGap) });
            splitPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            if (side == SnapSide.Top)
            {
                Grid.SetRow(added, 0);
                Grid.SetRow(existing, 2);
            }
            else
            {
                Grid.SetRow(existing, 0);
                Grid.SetRow(added, 2);
            }
            var seam = new SplitSeam(false);
            Grid.SetRow(seam, 1);
            Grid.SetColumn(seam, 0);
            splitPanel.Children.Add(existing);
            splitPanel.Children.Add(added);
            splitPanel.Children.Add(seam);
            AttachSeamHandlers(seam, splitPanel, false);
        }
    }

    private void AttachSeamHandlers(SplitSeam seam, Grid splitPanel, bool columnSplit)
    {
        seam.PointerPressed += (_, e) => Seam_PointerPressed(seam, splitPanel, columnSplit, e);
        seam.PointerMoved += (_, e) => Seam_PointerMoved(seam, splitPanel, columnSplit, e);
        seam.PointerReleased += (_, e) => Seam_PointerReleased(seam, e);
        seam.PointerCanceled += (_, e) => Seam_PointerCanceled(seam, e);
        seam.PointerCaptureLost += (_, e) => Seam_PointerCaptureLost(seam, e);
    }

    private void Seam_PointerPressed(SplitSeam seam, Grid splitPanel, bool columnSplit, PointerRoutedEventArgs e)
    {
        if (_splitMode || _activeSeam != null) return;
        var pt = e.GetCurrentPoint(splitPanel);
        if (!pt.Properties.IsLeftButtonPressed) return;
        if (columnSplit)
        {
            if (splitPanel.ColumnDefinitions.Count < 3) return;
        }
        else if (splitPanel.RowDefinitions.Count < 3) return;

        double first = columnSplit ? splitPanel.ColumnDefinitions[0].Width.Value : splitPanel.RowDefinitions[0].Height.Value;
        double second = columnSplit ? splitPanel.ColumnDefinitions[2].Width.Value : splitPanel.RowDefinitions[2].Height.Value;
        if (first <= 0 || second <= 0) return;
        if (!seam.CapturePointer(e.Pointer)) return;

        _activeSeam = seam;
        _seamPanel = splitPanel;
        _seamColumnSplit = columnSplit;
        _seamStartCoord = columnSplit ? pt.Position.X : pt.Position.Y;
        _seamStartRatio = first / (first + second);
        e.Handled = true;
    }

    private void Seam_PointerMoved(SplitSeam seam, Grid splitPanel, bool columnSplit, PointerRoutedEventArgs e)
    {
        if (!ReferenceEquals(_activeSeam, seam) || !ReferenceEquals(_seamPanel, splitPanel)) return;
        double total = columnSplit ? splitPanel.ActualWidth : splitPanel.ActualHeight;
        double available = total - SplitPaneGap;
        if (available <= 1) return;
        var pt = e.GetCurrentPoint(splitPanel);
        double coord = columnSplit ? pt.Position.X : pt.Position.Y;
        double first = _seamStartRatio * available + (coord - _seamStartCoord);
        double minSide = Math.Min(80.0, available * 0.25);
        first = Math.Clamp(first, minSide, available - minSide);
        double ratio = first / available;
        if (columnSplit)
        {
            splitPanel.ColumnDefinitions[0].Width = new GridLength(ratio, GridUnitType.Star);
            splitPanel.ColumnDefinitions[2].Width = new GridLength(1 - ratio, GridUnitType.Star);
        }
        else
        {
            splitPanel.RowDefinitions[0].Height = new GridLength(ratio, GridUnitType.Star);
            splitPanel.RowDefinitions[2].Height = new GridLength(1 - ratio, GridUnitType.Star);
        }
        e.Handled = true;
    }

    private void Seam_PointerReleased(SplitSeam seam, PointerRoutedEventArgs e)
    {
        if (!ReferenceEquals(_activeSeam, seam)) return;
        seam.ReleasePointerCapture(e.Pointer);
        EndSeamDrag();
        e.Handled = true;
    }

    private void Seam_PointerCanceled(SplitSeam seam, PointerRoutedEventArgs e)
    {
        if (!ReferenceEquals(_activeSeam, seam)) return;
        seam.ReleasePointerCapture(e.Pointer);
        EndSeamDrag();
    }

    private void Seam_PointerCaptureLost(SplitSeam seam, PointerRoutedEventArgs e)
    {
        if (ReferenceEquals(_activeSeam, seam)) EndSeamDrag();
    }

    private void EndSeamDrag()
    {
        _activeSeam = null;
        _seamPanel = null;
        _seamColumnSplit = false;
        _seamStartCoord = 0;
        _seamStartRatio = 0;
    }

    // 悬停时真实执行布局变化：原面板让出半边并重新布局，新侧放入一个完整面板（工具栏 + 加号页）
    // snap 非空表示调用方已完成快照与旧预览拆除（占位面板在 _previewPane 中复用）
    private void ShowPreview(SplitLeaf leaf, SnapSide side, Rect rect, Dictionary<FrameworkElement, Rect> snap, Rect? ghostFrom)
    {
        if (leaf?.Visual == null) return;
        if (_previewActive && ReferenceEquals(_previewLeaf, leaf) && _previewSide == side && _previewRect == rect) return;
        if (leaf.Visual.Parent is not Panel) return;

        if (snap == null)
        {
            snap = SnapshotSplitVisuals();
            CancelSplitAnim();
            if (_previewActive)
            {
                TearDownPreviewLayout(keepPane: true);
                SplitHost.UpdateLayout();
            }
        }
        if (leaf.Visual.Parent is not Panel parent) return;
        int index = parent.Children.IndexOf(leaf.Visual);
        if (index < 0) return;

        // 在修改 leaf.Visual 的行列属性之前先记录原位置（支持容器套容器）
        int origRow = Grid.GetRow(leaf.Visual);
        int origCol = Grid.GetColumn(leaf.Visual);
        int origRowSpan = Grid.GetRowSpan(leaf.Visual);
        int origColSpan = Grid.GetColumnSpan(leaf.Visual);

        PaneView previewPane = _previewPane;
        bool reuse = previewPane != null;
        if (!reuse)
        {
            previewPane = new PaneView(this);
            previewPane.SetInputTexts(string.Empty, string.Empty);
            _previewPane = previewPane;
        }
        previewPane.ShowPlusPreview();

        parent.Children.RemoveAt(index);
        var splitPanel = new Grid();
        PlaceInSplit(splitPanel, leaf.Visual, previewPane.Root, side);

        Grid.SetRow(splitPanel, origRow);
        Grid.SetColumn(splitPanel, origCol);
        Grid.SetRowSpan(splitPanel, origRowSpan);
        Grid.SetColumnSpan(splitPanel, origColSpan);

        parent.Children.Insert(index, splitPanel);

        _previewActive = true;
        _previewLeaf = leaf;
        _previewSide = side;
        _previewRect = rect;
        _previewPanel = splitPanel;
        _previewParent = parent;
        _previewIndex = index;
        _previewOrigRow = origRow;
        _previewOrigCol = origCol;
        _previewOrigRowSpan = origRowSpan;
        _previewOrigColSpan = origColSpan;

        SplitHost.UpdateLayout();

        // 新建占位时：跟随鼠标的框从当前位置/尺寸变形飞到加号按钮容器（蓝框区域）矩形，加号与工具栏在目标位置原地渐显
        SplitAnimEntry ghostEntry = null;
        if (!reuse && ghostFrom != null && previewPane.Root != null)
        {
            Rect targetHost = default;
            if (previewPane.ContentCard != null) targetHost = SplitLayoutRect(previewPane.ContentCard);
            if (targetHost.Width < 2 || targetHost.Height < 2) targetHost = SplitLayoutRect(previewPane.Root);
            if (targetHost.Width > 1 && targetHost.Height > 1)
            {
                Rect fromWin = CurrentGhostWindowRect(ghostFrom.Value);
                ghostEntry = CreateGhostMorphEntry(fromWin, SplitHostToWindowRect(targetHost), true);
            }
        }
        if (ghostEntry == null) SplitGhostPopup.IsOpen = false;

        var entries = BuildSplitLayoutEntries(snap, ghostFrom);
        if (ghostEntry != null) entries.Add(ghostEntry);
        StartSplitAnim(entries, false, reuse ? SplitAnimMoveMs : SplitAnimEnterMs);
    }

    // 拆除预览布局：将原面板放回原位置，移除临时分屏容器；keepPane=true 时保留占位面板实例供复用或退场动画
    private void TearDownPreviewLayout(bool keepPane)
    {
        var panel = _previewPanel;
        var parent = _previewParent;
        var leafVisual = _previewLeaf?.Visual;
        var previewPane = _previewPane;
        int origRow = _previewOrigRow;
        int origCol = _previewOrigCol;
        int origRowSpan = _previewOrigRowSpan;
        int origColSpan = _previewOrigColSpan;
        int origIndex = _previewIndex;
        _previewActive = false;
        _previewPanel = null;
        _previewParent = null;
        _previewLeaf = null;
        _previewSide = SnapSide.None;

        if (panel != null && parent != null && leafVisual != null)
        {
            try
            {
                panel.Children.Remove(leafVisual);
                if (previewPane?.Root != null) panel.Children.Remove(previewPane.Root);
                Grid.SetRow(leafVisual, origRow);
                Grid.SetColumn(leafVisual, origCol);
                Grid.SetRowSpan(leafVisual, origRowSpan);
                Grid.SetColumnSpan(leafVisual, origColSpan);
                int cur = parent.Children.IndexOf(panel);
                if (cur >= 0) parent.Children.RemoveAt(cur);
                int insertAt = Math.Clamp(origIndex, 0, parent.Children.Count);
                parent.Children.Insert(insertAt, leafVisual);
            }
            catch
            {
            }
        }
        if (!keepPane)
        {
            previewPane?.Dispose();
            if (ReferenceEquals(_previewPane, previewPane)) _previewPane = null;
        }
    }

    // 撤销预览并播放收场动画：原面板从半边位置回满，占位面板缩回 ghostTarget（为空时原地缩小淡出）
    private void DismissPreview(bool animate, Rect? ghostTarget)
    {
        if (!_previewActive && _previewPane == null) return;
        Dictionary<FrameworkElement, Rect> snap = null;
        if (animate) snap = SnapshotSplitVisuals();
        CancelSplitAnim();
        PaneView pane = _previewPane;
        TearDownPreviewLayout(keepPane: true);
        _previewPane = null;
        if (pane == null)
        {
            if (animate && snap != null)
            {
                SplitHost.UpdateLayout();
                var onlyLeaves = BuildSplitLayoutEntries(snap, null);
                StartSplitAnim(onlyLeaves, true, SplitAnimExitMs);
            }
            return;
        }
        if (!animate)
        {
            pane.Dispose();
            return;
        }
        SplitHost.UpdateLayout();
        var entries = BuildSplitLayoutEntries(snap, null);
        AddSplitRetireEntry(entries, pane, snap, ghostTarget);
        StartSplitAnim(entries, true, SplitAnimExitMs);
    }

    // 确认预览：加号页原地变为新建页，完整面板保留在分屏布局中
    private bool CommitPreview()
    {
        if (!_previewActive || _previewPane == null) return false;
        CancelSplitAnim();
        var pane = _previewPane;
        // 先完成状态提交，避免后续 UI 更新异常导致分屏模式无法退出
        _previewActive = false;
        _previewPanel = null;
        _previewParent = null;
        _previewPane = null;
        _previewLeaf = null;
        _previewSide = SnapSide.None;

        pane.CommitNewPage();
        if (_active != null)
        {
            _active.Panes.Add(pane);
            _splitLeaves[pane.Root] = new SplitLeaf { Visual = pane.Root, Pane = pane };
            _active.ActivePane = pane;
            RefreshTabHeader(_active);
            NotifyPaneStatus(pane);
        }
        return true;
    }

    private void ShowGhostNearCursor(double wx, double wy, double winW, double winH)
    {
        // 以主窗口中心为参照，浮层出现在光标的对角方向
        Rect g = ComputeGhostRect(wx, wy, winW, winH);
        _ghostCurWinRect = g;
        SplitGhostPopup.HorizontalOffset = g.X;
        SplitGhostPopup.VerticalOffset = g.Y;
        if (!SplitGhostPopup.IsOpen)
        {
            if (_ghostAppearPending)
            {
                _ghostAppearPending = false;
                StartGhostVis(true);
            }
            SplitGhostPopup.IsOpen = true;
        }
    }

    private void HideSnapPreview()
    {
        _splitTargetLeaf = null;
        _splitSide = SnapSide.None;
    }

    private void RootGrid_SplitPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        bool wasSplitButton = _splitButtonPressed;
        bool wasOverlayClick = _splitClickHandled;
        _splitButtonPressed = false;
        _splitClickHandled = false;
        if (!_splitMode)
        {
            _splitButtonReentryBlocked = false;
            return;
        }
        if (wasOverlayClick) return;
        if (wasSplitButton)
        {
            if (SplitButtonInCooldown()) return;
            _splitButtonReentryBlocked = true;
        }
        // 点击分屏按钮同样走全局退出逻辑，并阻止随后的 Click 再次进入分屏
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
        try
        {
            UpdateSplitPointer();
            if (_previewActive) CommitPreview();
        }
        finally
        {
            ExitSplitMode();
        }
    }
}
