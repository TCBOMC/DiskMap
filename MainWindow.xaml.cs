using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using DiskMap.Models;
using DiskMap.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using XamlPath = Microsoft.UI.Xaml.Shapes.Path;
using Windows.Graphics;
using Windows.Storage.Pickers;

namespace DiskMap;

public sealed partial class MainWindow : Window
{
    private static MainWindow _instance;
    private readonly AppSettings _settings;
    private readonly List<DriveInfo> _drives = new();
    private TreemapPalette _palette;
    private uint _scanThreads;
    private int _refreshFps;
    private bool _initialized;
    private bool _titleBarRootHooked;
    // 上一次指针/焦点是否落在文本输入控件内；为 true 时不拦截文件操作快捷键，交给文本框自身处理
    private bool _shortcutsBlockedByText;
    private double _backdropW = -1, _backdropLineY = -1, _backdropHoleX = double.NaN, _backdropHoleY = -1, _backdropHoleW = -1, _backdropHoleH = -1;
    private readonly DispatcherTimer _messageTimer;
    private MenuFlyout _settingsMenu;
    private readonly Dictionary<int, ToggleMenuFlyoutItem> _threadItems = new();
    private readonly Dictionary<int, ToggleMenuFlyoutItem> _fpsItems = new();
    private readonly Dictionary<int, ToggleMenuFlyoutItem> _themeItems = new();
    private readonly Dictionary<int, ToggleMenuFlyoutItem> _detailModeItems = new();
    private readonly Dictionary<string, ToggleMenuFlyoutItem> _languageItems = new();
    private MenuFlyoutSubItem _languageSub;
    private MenuFlyoutSubItem _detailModeSub;
    private ToggleMenuFlyoutItem _freeSpaceItem;
    private ToggleMenuFlyoutItem _checkUpdatesItem;
    private bool _updateCheckStarted;

    public LocalizationService Loc => LocalizationService.Instance;

    internal List<DriveInfo> Drives => _drives;
    internal uint ScanThreads => _scanThreads;
    // GUI 线程绑定的物理核心掩码（0 表示未绑定/不避让），扫描线程会避开该核心的全部逻辑处理器
    internal ulong GuiCoreMask { get; }
    internal int RefreshFps => _refreshFps;
    internal int DetailMode => Math.Clamp(_settings.DetailMode, 0, 1);
    internal bool ShowFreeSpace => _settings.ShowFreeSpace;
    internal TreemapPalette Palette => _palette;
    internal ResourceDictionary RootResources => RootGrid.Resources;
    internal Grid HostRoot => RootGrid;
    internal Canvas HoverTipHost => HoverTipLayer;

    public MainWindow()
    {
        InitializeComponent();
        _instance = this;
        GuiCoreMask = PinGuiThreadToCore();
        InitSplitHost();
        _settings = AppSettings.Load();
        RootGrid.RequestedTheme = _settings.Theme == 1 ? ElementTheme.Light
            : _settings.Theme == 2 ? ElementTheme.Dark : ElementTheme.Default;
        TitleBarHelper.ApplySystemThemeToCaptionButtons(this, RootGrid.ActualTheme);
        _settings.Threads = NormalizeThreadSetting(_settings.Threads);
        _scanThreads = (uint)_settings.Threads;
        _refreshFps = Math.Clamp(_settings.RefreshFps <= 0 ? 10 : _settings.RefreshFps, 1, 60);
        _palette = TreemapPalette.Create(IsDarkTheme());
        ConfigureWindow();
        SetupDrives();
        UpdateLegend();
        BuildSettingsMenu();

        RootGrid.ActualThemeChanged += RootGrid_ActualThemeChanged;
        RootGrid.Loaded += RootGrid_Loaded;
        // 文件操作快捷键统一挂在窗口根节点：无论焦点在画布、按钮还是其他控件上，KeyDown 都会冒泡到这里
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(RootGrid_AnyPointerPressed), true);
        RootGrid.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler(RootGrid_KeyDown), true);
        AppTitleBar.SizeChanged += (_, _) => FixTitleBarPadding();
        Tabs.LayoutUpdated += (_, _) => UpdateTabStripBackdrop();
        Tabs.SizeChanged += (_, _) => UpdateTabStripBackdrop();
        Closed += MainWindow_Closed;

        _messageTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _messageTimer.Tick += (_, _) => HideMessage();

        string initialPath = string.IsNullOrWhiteSpace(_settings.LastPath) ? DefaultPath() : _settings.LastPath;
        InitializeTabs(initialPath, _settings.LastFilter ?? string.Empty);
    }

    private void ConfigureWindow()
    {
        try
        {
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
            var aw = AppWindow;
            aw.Resize(new SizeInt32(1380, 900));
            var area = DisplayArea.GetFromWindowId(aw.Id, DisplayAreaFallback.Primary);
            var wa = area.WorkArea;
            aw.Move(new PointInt32(wa.X + Math.Max(0, (wa.Width - 1380) / 2),
                wa.Y + Math.Max(0, (wa.Height - 900) / 2)));
        }
        catch
        {
            // keep default size
        }
    }

    private static string DefaultPath()
    {
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady) return d.Name;
            }
        }
        catch
        {
        }
        return "C:\\";
    }

    private void SetupDrives()
    {
        var found = new List<DriveInfo>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (string.IsNullOrEmpty(d.Name)) continue;
                    found.Add(d);
                }
                catch
                {
                    // skip unavailable drive
                }
            }
        }
        catch
        {
        }
        found.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        _drives.Clear();
        _drives.AddRange(found);
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        FixTitleBarPadding();
        UpdateTabStripBackdrop();
        TitleBarHelper.ApplySystemThemeToCaptionButtons(this, RootGrid.ActualTheme);
        RefreshTitleBarDragRegions();
        if (!_titleBarRootHooked && RootGrid.XamlRoot != null)
        {
            _titleBarRootHooked = true;
            RootGrid.XamlRoot.Changed += (_, _) => FixTitleBarPadding();
        }
        if (_initialized) return;
        _initialized = true;

        // 每次启动清理下载目录里的旧安装包（<= 当前版本全删，> 当前版本只留版本号最高的一个）
        UpdateService.CleanupDownloadedInstallers();

        if (!string.IsNullOrWhiteSpace(App.StartupPath))
        {
            var pane = ActivePane;
            if (pane != null)
            {
                string path = App.StartupPath;
                pane.SetInputTexts(path, pane.FilterBox.Text ?? string.Empty);
                DispatcherQueue.TryEnqueue(() => pane.StartScan(path));
            }
        }

        if (!_updateCheckStarted)
        {
            _updateCheckStarted = true;
            _ = CheckForUpdatesOnStartupAsync();
        }
    }

    /// <summary>启动时静默检查更新：无更新或连接失败不提示，有新版本才弹窗。</summary>
    private async Task CheckForUpdatesOnStartupAsync()
    {
        try
        {
            if (!AppSettings.Load().CheckForUpdates) return;

            UpdateInfo info = await UpdateService.CheckForUpdateAsync();
            if (info == null) return;

            // 检查期间用户可能在设置里关闭了检查更新
            if (!AppSettings.Load().CheckForUpdates) return;
            if (RootGrid.XamlRoot == null) return;

            await UpdateDialog.ShowAsync(RootGrid.XamlRoot, RootGrid.ActualTheme, info);
        }
        catch
        {
            // 更新检查的任何异常都不应影响正常启动
        }
    }

    private void RootGrid_AnyPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        _shortcutsBlockedByText = IsTextInput(e.OriginalSource as DependencyObject);
        if (DetailMode != 1) return;
        // 点击模式下找到被点击画布所属面板：点击画布交给画布自己弹新详情，其余面板旧详情关闭；点击画布外则全部关闭
        PaneView clickedPane = null;
        for (var d = e.OriginalSource as DependencyObject; d != null && clickedPane == null; d = VisualTreeHelper.GetParent(d))
        {
            foreach (var tab in _tabs)
            {
                foreach (var p in tab.Panes)
                {
                    if (ReferenceEquals(p.Canvas, d)) { clickedPane = p; break; }
                }
                if (clickedPane != null) break;
            }
        }
        DismissAllPinnedDetails(clickedPane);
    }

    private void DismissAllPinnedDetails(PaneView except = null)
    {
        if (DetailMode != 1) return;
        foreach (var tab in _tabs)
        {
            foreach (var p in tab.Panes)
            {
                if (!ReferenceEquals(p, except)) p.DismissPinnedDetail();
            }
        }
    }

    internal void NotifyTextInputFocused() => _shortcutsBlockedByText = true;

    private static bool IsTextInput(DependencyObject d)
    {
        for (int i = 0; i < 32 && d != null; i++)
        {
            if (d is TextBox || d is PasswordBox || d is RichEditBox || d is AutoSuggestBox) return true;
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    // 文件操作快捷键（Ctrl+X/C/V、F2、Delete）：在窗口根节点接收后分发给当前活动面板
    private void RootGrid_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Esc 在点击模式下关闭详情浮窗；放在文本输入拦截之前，保证输入框有焦点时也能关闭
        if (e.Key == Windows.System.VirtualKey.Escape && DetailMode == 1)
        {
            DismissAllPinnedDetails();
            e.Handled = true;
            return;
        }
        if (_shortcutsBlockedByText) return;
        bool ctrl = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control)
            & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        var pane = ActivePane;
        if (pane == null) return;
        if (pane.HandleShortcut(e.Key, ctrl)) e.Handled = true;
    }

    // WinUI TitleBar 仅在自身尺寸/属性变化时重算 Passthrough（可交互）区域：
    // 左侧标签条宽度变化或右侧占位列宽度被修改后，旧的 Passthrough 矩形会残留在空白处，
    // 导致原本应该可拖动的标题栏区域无法拖动窗口。切换一个无关的布尔属性触发其内部重算。
    private bool _titleBarDragNudge;
    private void RefreshTitleBarDragRegions()
    {
        try
        {
            _titleBarDragNudge = !_titleBarDragNudge;
            AppTitleBar.IsBackButtonEnabled = _titleBarDragNudge;
        }
        catch
        {
        }
    }

    internal bool IsDarkTheme() => RootGrid.ActualTheme == ElementTheme.Dark;

    private void FixTitleBarPadding()
    {
        try
        {
            // WinUI TitleBar 模板的右侧占位列直接使用了物理像素的 RightInset，
            // 在高 DPI 下会比系统标题栏按钮实际宽度多出一截；这里换算成逻辑像素，
            // 让 RightHeader 紧贴最小化按钮左侧。
            double scale = RootGrid.XamlRoot?.RasterizationScale ?? 1.0;
            if (scale <= 0) scale = 1.0;
            double logical = AppWindow.TitleBar.RightInset / scale;
            if (logical < 0) return;
            Microsoft.UI.Xaml.DependencyObject d = SettingsButton;
            while (d != null)
            {
                if (d is Grid g && g.Name == "PART_LayoutRoot" && g.ColumnDefinitions.Count >= 12)
                {
                    var col = g.ColumnDefinitions[11];
                    if (Math.Abs(col.Width.Value - logical) > 0.5)
                    {
                        col.Width = new GridLength(logical);
                        RefreshTitleBarDragRegions();
                    }
                    break;
                }
                d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d);
            }
        }
        catch
        {
        }
    }

    // 标题栏背景：整条标题栏宽度、从窗口顶部铺到标签条下方分割线，颜色与新建页背景一致（浅色 #F2F2F2），
    // 并在已激活标签的形状处镂空以透出云母背景。
    // 镂空形状按 WinUI TabViewItem 选中背景几何构建（顶部圆角 8、底部外扩圆角 4、水平各外扩 4）。
    // 官方描边（TabView 的左右底部分割线、TabViewItem 的 SelectedBackgroundPath 描边）全部禁用，
    // 改由 TabStripLines 自绘完整描边：底部分割线在激活标签开口处断开 + 激活标签完整轮廓（含顶部圆角与底部外扩圆角）。
    private void UpdateTabStripBackdrop()
    {
        try
        {
            if (TabStripBackdrop == null || Tabs == null || RootGrid == null) return;
            double w = RootGrid.ActualWidth;
            if (w <= 0) return;

            DisableOfficialTabStrokes();

            // 与新建页（空状态页）背景同色：浅色 #F2F2F2；深色取卡片背景在深色云母上的等效色
            var backdropColor = IsDarkTheme()
                ? Windows.UI.Color.FromArgb(255, 0x2B, 0x2B, 0x2B)
                : Windows.UI.Color.FromArgb(255, 0xF2, 0xF2, 0xF2);
            if (TabStripBackdrop.Fill is not SolidColorBrush backdropBrush || !backdropBrush.Color.Equals(backdropColor))
                TabStripBackdrop.Fill = new SolidColorBrush(backdropColor);

            double lineY = -1, lineH = 1;
            Brush lineBrush = null;
            if (FindDescendantByName(Tabs, "LeftBottomBorderLine") is FrameworkElement line && line.ActualHeight > 0)
            {
                var lb = line.TransformToVisual(RootGrid).TransformBounds(new Windows.Foundation.Rect(0, 0, line.ActualWidth, line.ActualHeight));
                lineY = lb.Y + lb.Height;
                lineH = lb.Height;
                if (line is Border lbBorder) lineBrush = lbBorder.Background;
            }
            if (lineBrush == null && FindDescendantByName(Tabs, "RightBottomBorderLine") is Border rbBorder)
                lineBrush = rbBorder.Background;
            if (lineY <= 0)
            {
                var tb = Tabs.TransformToVisual(RootGrid).TransformBounds(new Windows.Foundation.Rect(0, 0, Tabs.ActualWidth, Tabs.ActualHeight));
                lineY = tb.Y + tb.Height;
            }
            if (lineY <= 0) return;
            if (lineH <= 0) lineH = 1;

            if (TabStripLines != null)
            {
                if (lineBrush != null && !ReferenceEquals(TabStripLines.Stroke, lineBrush))
                    TabStripLines.Stroke = lineBrush;
                if (Math.Abs(TabStripLines.StrokeThickness - lineH) > 0.01)
                    TabStripLines.StrokeThickness = lineH;
                if (TabStripLines.StrokeLineJoin != PenLineJoin.Round)
                    TabStripLines.StrokeLineJoin = PenLineJoin.Round;
            }

            Geometry hole = null;
            bool hasItem = false;
            double hx = double.NaN, hy = 0, hw = 0, hh = 0;
            if (Tabs.SelectedItem is TabViewItem item && item.ActualWidth > 0)
            {
                var b = item.TransformToVisual(RootGrid).TransformBounds(new Windows.Foundation.Rect(0, 0, item.ActualWidth, item.ActualHeight));
                hasItem = true;
                double l = b.X - 4, r = b.X + b.Width + 4, top = b.Y, bottom = b.Y + b.Height;
                hole = BuildTabHoleGeometry(l, top, r, bottom, 8, 4);
                hx = l; hy = top; hw = r - l; hh = bottom - top;
            }

            bool same = Math.Abs(w - _backdropW) < 0.25 && Math.Abs(lineY - _backdropLineY) < 0.25
                && ((double.IsNaN(hx) && double.IsNaN(_backdropHoleX))
                    || (Math.Abs(hx - _backdropHoleX) < 0.25 && Math.Abs(hy - _backdropHoleY) < 0.25
                        && Math.Abs(hw - _backdropHoleW) < 0.25 && Math.Abs(hh - _backdropHoleH) < 0.25));
            if (same) return;
            _backdropW = w;
            _backdropLineY = lineY;
            _backdropHoleX = hx;
            _backdropHoleY = hy;
            _backdropHoleW = hw;
            _backdropHoleH = hh;

            var group = new GeometryGroup { FillRule = FillRule.EvenOdd };
            group.Children.Add(new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, w, lineY) });
            if (hole != null)
            {
                group.Children.Add(hole);
                // 镂空形状超出分割线的部分再覆盖一次，使其在 EvenOdd 下恢复为不填充
                if (hy + hh > lineY + 0.1)
                    group.Children.Add(new RectangleGeometry { Rect = new Windows.Foundation.Rect(hx, lineY, hw, hy + hh - lineY) });
            }
            TabStripBackdrop.Data = group;

            if (TabStripLines != null)
            {
                var lines = new GeometryGroup();
                double midY = lineY - lineH / 2;
                if (hasItem)
                {
                    // 底部分割线在激活标签的开口（外扩后的左右边界）处断开，与标签底部外扩圆角衔接
                    double leftEnd = Math.Clamp(hx, 0, w);
                    if (leftEnd > 0.05)
                        lines.Children.Add(new LineGeometry { StartPoint = new Windows.Foundation.Point(0, midY), EndPoint = new Windows.Foundation.Point(leftEnd, midY) });
                    double rightStart = Math.Clamp(hx + hw, 0, w);
                    if (w - rightStart > 0.05)
                        lines.Children.Add(new LineGeometry { StartPoint = new Windows.Foundation.Point(rightStart, midY), EndPoint = new Windows.Foundation.Point(w, midY) });
                    // 激活标签完整轮廓：左侧底部外扩圆角 → 左竖线 → 顶部左圆角 → 顶部横线 → 顶部右圆角 → 右竖线 → 右侧底部外扩圆角
                    lines.Children.Add(BuildTabOutlineGeometry(hx, hy, hx + hw, hy + hh, 8, 4));
                }
                else
                {
                    lines.Children.Add(new LineGeometry { StartPoint = new Windows.Foundation.Point(0, midY), EndPoint = new Windows.Foundation.Point(w, midY) });
                }
                TabStripLines.Data = lines;
            }
            RefreshTitleBarDragRegions();
        }
        catch
        {
        }
    }

    // 禁用 TabView 与 TabViewItem 模板自带的全部描边，统一由 TabStripLines 自绘：
    // TabView / TabViewListView / ScrollViewer 模板里的 LeftBottomBorderLine、RightBottomBorderLine，
    // TabViewItem 模板里的 BottomBorderLine、LeftRadiusRenderArc、RightRadiusRenderArc（官方圆角描边），
    // 以及 SelectedBackgroundPath 可能存在的 Stroke。
    private void DisableOfficialTabStrokes()
    {
        if (Tabs == null) return;
        DisableOfficialTabStrokesRecursive(Tabs);
    }

    private static void DisableOfficialTabStrokesRecursive(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe)
            {
                switch (fe.Name)
                {
                    case "LeftBottomBorderLine":
                    case "RightBottomBorderLine":
                    case "BottomBorderLine":
                    case "LeftRadiusRenderArc":
                    case "RightRadiusRenderArc":
                        if (fe.Opacity != 0) fe.Opacity = 0;
                        break;
                    case "SelectedBackgroundPath":
                        if (fe is XamlPath path)
                        {
                            if (path.StrokeThickness != 0) path.StrokeThickness = 0;
                            if (path.Stroke != null) path.Stroke = null;
                        }
                        break;
                }
            }
            DisableOfficialTabStrokesRecursive(child);
        }
    }

    // 与 WinUI TabViewItem 选中背景（TabViewItem::UpdateTabGeometry）一致的几何：
    // 顶部左右圆角 lc（OverlayCornerRadius.TopLeft=8），底部左右为半径 4 的外扩圆角，水平方向各外扩 4px。
    private static Geometry BuildTabHoleGeometry(double l, double top, double r, double bottom, double lc, double bottomRadius)
    {
        var figure = new PathFigure
        {
            StartPoint = new Windows.Foundation.Point(l, bottom),
            IsClosed = true,
        };
        var segs = figure.Segments;
        segs.Add(new ArcSegment { Point = new Windows.Foundation.Point(l + bottomRadius, bottom - bottomRadius), Size = new Windows.Foundation.Size(bottomRadius, bottomRadius), SweepDirection = SweepDirection.Counterclockwise });
        segs.Add(new LineSegment { Point = new Windows.Foundation.Point(l + bottomRadius, top + lc) });
        segs.Add(new ArcSegment { Point = new Windows.Foundation.Point(l + bottomRadius + lc, top), Size = new Windows.Foundation.Size(lc, lc), SweepDirection = SweepDirection.Clockwise });
        segs.Add(new LineSegment { Point = new Windows.Foundation.Point(r - bottomRadius - lc, top) });
        segs.Add(new ArcSegment { Point = new Windows.Foundation.Point(r - bottomRadius, top + lc), Size = new Windows.Foundation.Size(lc, lc), SweepDirection = SweepDirection.Clockwise });
        segs.Add(new LineSegment { Point = new Windows.Foundation.Point(r - bottomRadius, bottom - bottomRadius) });
        segs.Add(new ArcSegment { Point = new Windows.Foundation.Point(r, bottom), Size = new Windows.Foundation.Size(bottomRadius, bottomRadius), SweepDirection = SweepDirection.Counterclockwise });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    // 激活标签的描边轮廓（不闭合，底部开口与分割线衔接）：几何与镂空形状一致，供 Stroke 自绘描边使用
    private static Geometry BuildTabOutlineGeometry(double l, double top, double r, double bottom, double lc, double bottomRadius)
    {
        var figure = new PathFigure
        {
            StartPoint = new Windows.Foundation.Point(l, bottom),
            IsClosed = false,
        };
        var segs = figure.Segments;
        segs.Add(new ArcSegment { Point = new Windows.Foundation.Point(l + bottomRadius, bottom - bottomRadius), Size = new Windows.Foundation.Size(bottomRadius, bottomRadius), SweepDirection = SweepDirection.Counterclockwise });
        segs.Add(new LineSegment { Point = new Windows.Foundation.Point(l + bottomRadius, top + lc) });
        segs.Add(new ArcSegment { Point = new Windows.Foundation.Point(l + bottomRadius + lc, top), Size = new Windows.Foundation.Size(lc, lc), SweepDirection = SweepDirection.Clockwise });
        segs.Add(new LineSegment { Point = new Windows.Foundation.Point(r - bottomRadius - lc, top) });
        segs.Add(new ArcSegment { Point = new Windows.Foundation.Point(r - bottomRadius, top + lc), Size = new Windows.Foundation.Size(lc, lc), SweepDirection = SweepDirection.Clockwise });
        segs.Add(new LineSegment { Point = new Windows.Foundation.Point(r - bottomRadius, bottom - bottomRadius) });
        segs.Add(new ArcSegment { Point = new Windows.Foundation.Point(r, bottom), Size = new Windows.Foundation.Size(bottomRadius, bottomRadius), SweepDirection = SweepDirection.Counterclockwise });
        var geometry = new PathGeometry();
        geometry.Figures.Add(figure);
        return geometry;
    }

    private static DependencyObject FindDescendantByName(DependencyObject root, string name)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && fe.Name == name) return child;
            var found = FindDescendantByName(child, name);
            if (found != null) return found;
        }
        return null;
    }

    private void RootGrid_ActualThemeChanged(FrameworkElement sender, object args)
    {
        TitleBarHelper.ApplySystemThemeToCaptionButtons(this, RootGrid.ActualTheme);
        _backdropW = -1;
        UpdateTabStripBackdrop();
        DispatcherQueue.TryEnqueue(() => { _backdropW = -1; UpdateTabStripBackdrop(); });
        _palette = TreemapPalette.Create(IsDarkTheme());
        ApplyToastAppearance();
        UpdateLegend();
        foreach (var ws in _tabs)
        {
            foreach (var p in ws.Panes) p.OnThemeChanged();
        }
    }

    // 按窗口当前实际主题（RootGrid.ActualTheme，受应用内主题设置影响）解析主题画刷。
    // 直接读 Application.Current.Resources 只会按系统主题解析，应用内切深色时仍返回浅色值。
    internal static Brush ThemeBrush(string key) =>
        TryThemeBrush(key) ?? new SolidColorBrush(Windows.UI.Color.FromArgb(255, 128, 128, 128));

    internal static Brush ThemeBrushStatic(string key) => ThemeBrush(key);

    internal static Brush TryThemeBrush(string key)
    {
        try
        {
            bool dark = _instance != null
                ? _instance.IsDarkTheme()
                : Application.Current.RequestedTheme == ApplicationTheme.Dark;
            string themeKey = dark ? "Default" : "Light";
            var resources = Application.Current.Resources;
            var brush = LookupThemeBrush(resources, key, themeKey);
            if (brush != null) return brush;
            if (resources[key] is Brush fallback) return fallback;
        }
        catch
        {
        }
        return null;
    }

    private static Brush LookupThemeBrush(ResourceDictionary dict, string key, string themeKey)
    {
        try
        {
            if (dict.ThemeDictionaries.TryGetValue(themeKey, out var themeObj) && themeObj is ResourceDictionary themeDict)
            {
                if (themeDict.TryGetValue(key, out var value) && value is Brush brush) return brush;
                foreach (var md in themeDict.MergedDictionaries)
                {
                    var b = LookupThemeBrush(md, key, themeKey);
                    if (b != null) return b;
                }
            }
            foreach (var md in dict.MergedDictionaries)
            {
                var b = LookupThemeBrush(md, key, themeKey);
                if (b != null) return b;
            }
        }
        catch
        {
        }
        return null;
    }

    internal void StyleHoverTip(Border tip)
    {
        if (tip == null) return;
        tip.Background = TryThemeBrush("AcrylicInAppFillColorDefaultBrush")
                         ?? TryThemeBrush("AcrylicBackgroundFillColorDefaultBrush")
                         ?? CreateFallbackAcrylic();
        tip.BorderBrush = TryThemeBrush("SurfaceStrokeColorFlyoutBrush")
                          ?? ThemeBrush("CardStrokeColorDefaultBrush");
    }

    private void UpdateLegend()
    {
        LegendPanel.Children.Clear();
        var pal = _palette ?? TreemapPalette.Create(IsDarkTheme());
        Brush fg = ThemeBrush("TextFillColorSecondaryBrush");
        for (int c = 0; c < FileCategories.Count; c++)
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            sp.Children.Add(new Border
            {
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(pal.CategoryColors[c]),
                VerticalAlignment = VerticalAlignment.Center,
            });
            sp.Children.Add(new TextBlock
            {
                Text = FileCategories.DisplayName((byte)c),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = fg,
            });
            LegendPanel.Children.Add(sp);
        }
        if (ShowFreeSpace)
        {
            var sp = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
            };
            sp.Children.Add(new Border
            {
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(pal.FreeSpaceFill),
                BorderBrush = new SolidColorBrush(pal.FreeStroke),
                BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Center,
            });
            sp.Children.Add(new TextBlock
            {
                Text = L10n.Get("剩余空间"),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = fg,
            });
            LegendPanel.Children.Add(sp);
        }
    }

    // ==================== 面板状态同步 ====================

    internal void NotifyPaneStatus(PaneView pane)
    {
        if (pane == null || _active == null || !ReferenceEquals(pane, _active.ActivePane)) return;
        var st = pane.State;
        StatusText.Text = string.IsNullOrEmpty(st.LatestStatus) ? L10n.Get("就绪") : st.LatestStatus;
        StatusRight.Text = st.StatusRight ?? string.Empty;
    }

    internal void NotifyPaneTitle(PaneView pane)
    {
        if (pane == null || _active == null) return;
        if (ReferenceEquals(pane, _active.ActivePane)) RefreshTabHeader(_active);
    }

    internal void ActivatePane(PaneView pane)
    {
        if (pane == null) return;
        Workspace owner = null;
        foreach (var ws in _tabs)
        {
            if (ws.Panes.Contains(pane))
            {
                owner = ws;
                break;
            }
        }
        if (owner == null) return;
        if (!ReferenceEquals(owner, _active))
        {
            SaveActiveEdits();
            _active = owner;
            _switchingTab = true;
            Tabs.SelectedItem = owner.Item;
            _switchingTab = false;
            LoadWorkspaceIntoUi(owner);
        }
        if (!ReferenceEquals(owner.ActivePane, pane))
        {
            SaveActiveEdits();
            owner.ActivePane = pane;
            RefreshTabHeader(owner);
        }
        NotifyPaneStatus(pane);
    }

    internal void SaveLastPath(string path)
    {
        _settings.LastPath = path;
        _settings.Save();
    }

    internal void SaveLastFilter(string filter)
    {
        _settings.LastFilter = filter ?? string.Empty;
        _settings.Save();
    }

    // ==================== 设置菜单 ====================

    // 设置菜单所有项统一使用去掉打勾列的样式：勾与图标共用图标列，文字左距 28px，所有行文字对齐
    private ToggleMenuFlyoutItem NewSettingsToggleItem(string text, object tag = null)
    {
        var item = new ToggleMenuFlyoutItem { Text = text, Tag = tag };
        if (RootResources["SettingsToggleMenuFlyoutItemStyle"] is Style s) item.Style = s;
        return item;
    }

    private MenuFlyoutSubItem NewSettingsSubItem(string text)
    {
        var sub = new MenuFlyoutSubItem { Text = text };
        if (RootResources["SettingsMenuFlyoutSubItemStyle"] is Style s) sub.Style = s;
        return sub;
    }

    private MenuFlyoutItem NewSettingsMenuItem(string text)
    {
        var item = new MenuFlyoutItem { Text = text };
        if (RootResources["SettingsMenuFlyoutItemStyle"] is Style s) item.Style = s;
        return item;
    }

    // 扫描线程选项：自动(0)、1、2、4、8、12...（从 4 起每次 +4），按本机逻辑线程数裁切，末尾必须包含最大线程数
    private static List<int> BuildThreadOptions()
    {
        int max = Math.Max(1, Environment.ProcessorCount);
        var options = new List<int> { 0 };
        foreach (int t in new[] { 1, 2 })
        {
            if (t <= max) options.Add(t);
        }
        for (int t = 4; t <= max; t += 4) options.Add(t);
        if (max > 2 && options[^1] != max) options.Add(max);
        return options;
    }

    // 将保存的线程设置对齐到当前机器可用的线程选项：合法则保留，否则取不超过它的最大选项（至少 1）
    private static int NormalizeThreadSetting(int threads)
    {
        if (threads <= 0) return 0;
        int best = 1;
        foreach (int t in BuildThreadOptions())
        {
            if (t > 0 && t <= threads) best = t;
        }
        return best;
    }

    private void BuildSettingsMenu()
    {
        _threadItems.Clear();
        _fpsItems.Clear();
        _themeItems.Clear();
        _detailModeItems.Clear();
        _languageItems.Clear();
        _settingsMenu = new MenuFlyout { Placement = Microsoft.UI.Xaml.Controls.Primitives.FlyoutPlacementMode.BottomEdgeAlignedRight };

        var threadSub = NewSettingsSubItem(L10n.Get("扫描线程"));
        foreach (int t in BuildThreadOptions())
        {
            var item = NewSettingsToggleItem(t == 0 ? L10n.Get("自动") : L10n.Fmt("{0} 线程", t), t);
            item.Click += ThreadItem_Click;
            _threadItems[t] = item;
            threadSub.Items.Add(item);
        }
        _settingsMenu.Items.Add(threadSub);

        var fpsSub = NewSettingsSubItem(L10n.Get("实时刷新率"));
        foreach (int fps in new[] { 1, 5, 10, 15, 20, 30, 60 })
        {
            var item = NewSettingsToggleItem(fps == 10 ? L10n.Get("10 fps（默认）") : L10n.Fmt("{0} fps", fps), fps);
            item.Click += FpsItem_Click;
            _fpsItems[fps] = item;
            fpsSub.Items.Add(item);
        }
        _settingsMenu.Items.Add(fpsSub);

        var themeSub = NewSettingsSubItem(L10n.Get("外观主题"));
        foreach (int th in new[] { 0, 1, 2 })
        {
            var item = NewSettingsToggleItem(th == 0 ? L10n.Get("跟随系统") : th == 1 ? L10n.Get("浅色") : L10n.Get("深色"), th);
            item.Click += ThemeItem_Click;
            _themeItems[th] = item;
            themeSub.Items.Add(item);
        }
        _settingsMenu.Items.Add(themeSub);

        var detailModeSub = NewSettingsSubItem(L10n.Get("详情显示方式"));
        foreach (int m in new[] { 0, 1 })
        {
            var item = NewSettingsToggleItem(m == 0 ? L10n.Get("悬停时显示详情") : L10n.Get("点击时显示详情"), m);
            item.Click += DetailModeItem_Click;
            _detailModeItems[m] = item;
            detailModeSub.Items.Add(item);
        }
        _settingsMenu.Items.Add(detailModeSub);
        _detailModeSub = detailModeSub;

        _freeSpaceItem = NewSettingsToggleItem(L10n.Get("显示剩余空间"));
        _freeSpaceItem.Click += FreeSpaceItem_Click;
        _settingsMenu.Items.Add(_freeSpaceItem);

        _checkUpdatesItem = NewSettingsToggleItem(L10n.Get("启动时自动检查更新"));
        _checkUpdatesItem.Click += CheckUpdatesItem_Click;
        _settingsMenu.Items.Add(_checkUpdatesItem);

        var langSub = NewSettingsSubItem(L10n.Get("界面语言"));
        foreach (var option in LocalizationService.Instance.Languages)
        {
            var item = NewSettingsToggleItem(option.DisplayName, option.Code);
            item.Click += LanguageItem_Click;
            _languageItems[option.Code] = item;
            langSub.Items.Add(item);
        }
        _settingsMenu.Items.Add(langSub);
        _languageSub = langSub;

        _settingsMenu.Items.Add(new MenuFlyoutSeparator());

        var exportItem = NewSettingsMenuItem(L10n.Get("导出当前视图为 TSV..."));
        exportItem.Icon = new FontIcon { Glyph = "\uE74E" };
        exportItem.Click += ExportTsv_Click;
        _settingsMenu.Items.Add(exportItem);

        var aboutItem = NewSettingsMenuItem(L10n.Get("关于 DiskMap"));
        aboutItem.Icon = new FontIcon { Glyph = "\uE946" };
        aboutItem.Click += About_Click;
        _settingsMenu.Items.Add(aboutItem);

        UpdateThreadMenuChecks();
        UpdateFpsMenuChecks();
        UpdateThemeMenuChecks();
        UpdateDetailModeMenuChecks();
        UpdateFreeSpaceMenuCheck();
        UpdateCheckUpdatesMenuCheck();
        UpdateLanguageMenuChecks();
    }

    private void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement anchor) ShowSettingsMenu(anchor);
    }

    internal void ShowSettingsMenu(FrameworkElement anchor)
    {
        if (_settingsMenu == null) return;
        RefreshLanguageMenuItems();
        UpdateThreadMenuChecks();
        UpdateFpsMenuChecks();
        UpdateThemeMenuChecks();
        UpdateDetailModeMenuChecks();
        UpdateFreeSpaceMenuCheck();
        UpdateCheckUpdatesMenuCheck();
        UpdateLanguageMenuChecks();
        _settingsMenu.ShowAt(anchor);
    }

    private void UpdateThreadMenuChecks()
    {
        int t = Math.Clamp(_settings.Threads, 0, 64);
        foreach (var kv in _threadItems) kv.Value.IsChecked = kv.Key == t;
    }

    private void UpdateFpsMenuChecks()
    {
        foreach (var kv in _fpsItems) kv.Value.IsChecked = kv.Key == _refreshFps;
    }

    private void UpdateThemeMenuChecks()
    {
        int t = Math.Clamp(_settings.Theme, 0, 2);
        foreach (var kv in _themeItems) kv.Value.IsChecked = kv.Key == t;
    }

    private void UpdateDetailModeMenuChecks()
    {
        int m = Math.Clamp(_settings.DetailMode, 0, 1);
        foreach (var kv in _detailModeItems) kv.Value.IsChecked = kv.Key == m;
    }

    private void UpdateFreeSpaceMenuCheck()
    {
        if (_freeSpaceItem != null) _freeSpaceItem.IsChecked = _settings.ShowFreeSpace;
    }

    private void UpdateCheckUpdatesMenuCheck()
    {
        if (_checkUpdatesItem != null) _checkUpdatesItem.IsChecked = _settings.CheckForUpdates;
    }

    private void UpdateLanguageMenuChecks()
    {
        string cur = LocalizationService.Instance.CurrentLanguage;
        string sel = string.IsNullOrEmpty(_settings.Language) ? LocalizationService.SystemLanguage : cur;
        foreach (var kv in _languageItems) kv.Value.IsChecked = string.Equals(kv.Key, sel, StringComparison.OrdinalIgnoreCase);
    }

    // 语言列表可能变化（用户在 lang 目录放入新文件），每次打开菜单时增量同步下拉项
    private void RefreshLanguageMenuItems()
    {
        LocalizationService.Instance.ReloadLanguages();
        foreach (var kv in _languageItems.ToList())
        {
            if (!LocalizationService.Instance.Languages.Any(o => string.Equals(o.Code, kv.Key, StringComparison.OrdinalIgnoreCase)))
            {
                _languageSub?.Items.Remove(kv.Value);
                _languageItems.Remove(kv.Key);
            }
        }
        foreach (var option in LocalizationService.Instance.Languages)
        {
            if (_languageItems.ContainsKey(option.Code)) continue;
            var item = NewSettingsToggleItem(option.DisplayName, option.Code);
            item.Click += LanguageItem_Click;
            _languageItems[option.Code] = item;
            int idx = _languageSub.Items.Count > 0 ? 0 : 0;
            _languageSub.Items.Insert(idx, item);
        }
        foreach (var option in LocalizationService.Instance.Languages)
        {
            if (_languageItems.TryGetValue(option.Code, out var item)) item.Text = option.DisplayName;
        }
        if (_languageSub != null) _languageSub.Text = L10n.Get("界面语言");
    }

    private void LanguageItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe)
        {
            string code = fe.Tag?.ToString() ?? LocalizationService.SystemLanguage;
            _settings.Language = code;
            _settings.Save();
            LocalizationService.Instance.SetLanguage(code);
            ApplyLocalizationToUI();
            UpdateLanguageMenuChecks();
            // 底部状态栏是 x:Bind 一次性绑定，运行期切换语言不会自动重算，这里手动刷新一次
            RefreshBottomStatusBar();
        }
    }

    /// <summary>手动刷新底部状态栏文本（含“就绪”及右侧提示）。</summary>
    private void RefreshBottomStatusBar()
    {
        ScanState st = _active?.ActivePane?.State;
        StatusText.Text = st == null || string.IsNullOrEmpty(st.LatestStatus)
            ? L10n.Get("就绪")
            : st.LatestStatus;
        StatusRight.Text = st?.StatusRight ?? string.Empty;
    }

    /// <summary>语言切换后刷新所有已构建的界面文本。</summary>
    private void ApplyLocalizationToUI()
    {
        Bindings?.Update();
        UpdateLegend();
        foreach (var ws in _tabs)
        {
            RefreshTabHeader(ws);
            foreach (var p in ws.Panes) p.RefreshLocalization();
        }
        if (_languageSub != null) _languageSub.Text = L10n.Get("界面语言");
        if (_settingsMenu != null)
        {
            // 重建菜单以刷新各项文本
            BuildSettingsMenu();
        }
    }

    private void DetailModeItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && int.TryParse(fe.Tag?.ToString(), out int m))
        {
            _settings.DetailMode = Math.Clamp(m, 0, 1);
            _settings.Save();
            UpdateDetailModeMenuChecks();
            // 立即让所有已打开的面板应用新模式（隐藏当前详情浮层）
            foreach (var ws in _tabs)
                foreach (var p in ws.Panes)
                    p.ApplyDetailMode();
        }
    }

    private void FreeSpaceItem_Click(object sender, RoutedEventArgs e)
    {
        _settings.ShowFreeSpace = !_settings.ShowFreeSpace;
        _settings.Save();
        UpdateFreeSpaceMenuCheck();
        UpdateLegend();
        // 立即让所有已打开的面板重新布局（占位块按新开关显示/隐藏）
        foreach (var ws in _tabs)
            foreach (var p in ws.Panes)
                p.ApplyFreeSpaceOption();
    }

    private void CheckUpdatesItem_Click(object sender, RoutedEventArgs e)
    {
        _settings.CheckForUpdates = !_settings.CheckForUpdates;
        _settings.Save();
        UpdateCheckUpdatesMenuCheck();
    }

    private void ThemeItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && int.TryParse(fe.Tag?.ToString(), out int t))
        {
            _settings.Theme = Math.Clamp(t, 0, 2);
            RootGrid.RequestedTheme = _settings.Theme == 1 ? ElementTheme.Light
                : _settings.Theme == 2 ? ElementTheme.Dark : ElementTheme.Default;
            // ActualTheme 未变化时不会触发 ActualThemeChanged，这里显式同步一次
            TitleBarHelper.ApplySystemThemeToCaptionButtons(this, RootGrid.ActualTheme);
            _settings.Save();
            UpdateThemeMenuChecks();
        }
    }

    private void ThreadItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && int.TryParse(fe.Tag?.ToString(), out int t))
        {
            _settings.Threads = Math.Clamp(t, 0, 64);
            _scanThreads = (uint)_settings.Threads;
            _settings.Save();
            UpdateThreadMenuChecks();
        }
    }

    private void FpsItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && int.TryParse(fe.Tag?.ToString(), out int fps))
        {
            _refreshFps = Math.Clamp(fps <= 0 ? 10 : fps, 1, 60);
            _settings.RefreshFps = _refreshFps;
            _settings.Save();
            UpdateFpsMenuChecks();
            foreach (var ws in _tabs)
            {
                foreach (var p in ws.Panes) p.ApplyFps(_refreshFps);
            }
        }
    }

    private static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "scan";
        var chars = name.TrimEnd('\\', '/').ToCharArray();
        var invalid = Path.GetInvalidFileNameChars();
        for (int i = 0; i < chars.Length; i++)
        {
            if (Array.IndexOf(invalid, chars[i]) >= 0 || chars[i] == ':') chars[i] = '_';
        }
        string s = new string(chars).Trim('_', ' ');
        return s.Length == 0 ? "scan" : s;
    }

    private async void ExportTsv_Click(object sender, RoutedEventArgs e)
    {
        var pane = ActivePane;
        var st = pane?.State;
        if (st?.View == null || st.Result == null)
        {
            ShowMessage(L10n.Get("无法导出"), L10n.Get("请先完成一次扫描。"), InfoBarSeverity.Warning);
            return;
        }
        try
        {
            var picker = new FileSavePicker();
            picker.SuggestedFileName = "DiskMap_" + SanitizeFileName(st.Result.RootName);
            picker.FileTypeChoices.Add(L10n.Get("TSV 报告"), new List<string> { ".tsv" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            var view = st.View;
            string path = file.Path;
            st.SetStatus("正在导出 TSV...");
            NotifyPaneStatus(pane);
            await Task.Run(() => ReportWriter.WriteTsv(view, path));
            st.SetStatus("已导出 TSV：{0}（{1} 字节）", path, $"{new FileInfo(path).Length:N0}");
            NotifyPaneStatus(pane);
        }
        catch (Exception ex)
        {
            ShowMessage(L10n.Get("导出失败"), ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void About_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = L10n.Fmt("关于 DiskMap {0}", UpdateService.CurrentVersionText),
            Content = string.Join("\n\n",
                L10n.Get("极速磁盘空间分析工具"),
                L10n.Get("· 扫描核心：Rust 多线程 FindFirstFileExW，稀疏/压缩文件按实际占用统计") + "\n" +
                L10n.Get("· 扫描过程中按已扫描内容实时重排矩形树图（刷新率可在设置中调整，默认 10 fps）") + "\n" +
                L10n.Get("· 界面：WinUI 3 (Fluent Design) + Win2D 矩形树图") + "\n" +
                L10n.Get("· 分屏：每个容器都是完整独立面板（自带工具栏与树图）"),
                L10n.Get("命令行用法（同一可执行文件）：") + "\n" +
                "DiskMap.exe scan <path> [--out report.tsv] [--filter expr] [--threads N] [--top N] [--json file] [--csv file]",
                L10n.Get("双击文件夹方块放大查看；右键方块打开资源管理器或复制路径。")),
            CloseButtonText = L10n.Get("关闭"),
            DefaultButton = ContentDialogButton.Close,
        };
        await dialog.ShowAsync();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemLogicalProcessorInformation
    {
        public UIntPtr ProcessorMask;
        public int Relationship;
        public long Union1;
        public long Union2;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentThread();

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentProcessorNumber();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr SetThreadAffinityMask(IntPtr hThread, UIntPtr dwThreadAffinityMask);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref uint returnedLength);

    // 返回包含指定逻辑处理器的物理核心的全部逻辑处理器掩码；失败返回 0
    private static ulong GetPhysicalCoreMask(int cpu)
    {
        uint len = 0;
        GetLogicalProcessorInformation(IntPtr.Zero, ref len);
        if (len == 0) return 0;
        IntPtr buf = Marshal.AllocHGlobal((int)len);
        try
        {
            if (!GetLogicalProcessorInformation(buf, ref len)) return 0;
            int size = Marshal.SizeOf<SystemLogicalProcessorInformation>();
            int count = (int)(len / (uint)size);
            for (int i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<SystemLogicalProcessorInformation>(IntPtr.Add(buf, i * size));
                if (info.Relationship != 0) continue;
                ulong mask = info.ProcessorMask.ToUInt64();
                if ((mask & (1UL << cpu)) != 0) return mask;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
        return 0;
    }

    // 把 GUI 线程绑定到当前所在的物理核心（核心内的逻辑处理器都可用），并返回该核心的掩码：
    // 扫描线程据此避开这个核心的全部线程（核心有 1 个或 2 个逻辑线程都一样）；扫描线程数等于最大线程数时不避让。
    // 单逻辑处理器、超过 64 逻辑处理器（多处理器组）或设置失败时返回 0，扫描线程不限制亲和性。
    private static ulong PinGuiThreadToCore()
    {
        int max = Environment.ProcessorCount;
        if (max <= 1 || max > 64) return 0;
        int cpu = (int)GetCurrentProcessorNumber();
        if (cpu < 0 || cpu >= max) return 0;
        ulong coreMask = GetPhysicalCoreMask(cpu);
        if (coreMask == 0) coreMask = 1UL << cpu;
        if (SetThreadAffinityMask(GetCurrentThread(), (UIntPtr)coreMask) == UIntPtr.Zero) return 0;
        return coreMask;
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        try
        {
            _messageTimer.Stop();
            foreach (var ws in _tabs)
            {
                foreach (var p in ws.Panes) p.Dispose();
                ws.Panes.Clear();
            }
            _tabs.Clear();
            _settings.Save();
        }
        catch
        {
            // shutting down
        }
    }
}
