using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using DiskMap.Models;
using DiskMap.Services;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.Text;

namespace DiskMap;

/// <summary>单个面板的扫描与视图状态（每个分屏面板独立持有）。</summary>
internal sealed class ScanState
{
    public string PathInput = "";
    public string RootPath = "";
    public string FilterText = "";
    public ScanSession Session;
    public MutableScanData Result;
    public LiveScanData Live;
    public ScanView View;
    public FilterSpec Filter = FilterSpec.Empty;
    public Stopwatch Watch;
    public double WallMs;
    public bool Scanning;
    public int ViewRoot;
    public readonly List<int> NavBack = new();
    public readonly List<int> NavForward = new();
    public int SelectedNode = -1;
    // 多选：SelectedNodes 保存全部选中节点（含主选项 SelectedNode），SelectionAnchor 为 Shift 范围选择的锚点
    public readonly HashSet<int> SelectedNodes = new();
    public int SelectionAnchor = -1;
    public string LatestStatus = L10n.Get("就绪");
    public string StatusRight = "";
    // 状态文本保存原文 key 与参数，切换语言时据此重新生成，避免界面残留旧语言的字符串
    public string StatusKey = "就绪";
    public object[] StatusArgs;
    public bool StatusComputed;
    public string StatusRightKey = "";
    public object[] StatusRightArgs;

    public void SetStatus(string key, params object[] args)
    {
        StatusKey = string.IsNullOrEmpty(key) ? "就绪" : key;
        StatusArgs = args;
        StatusComputed = false;
        LatestStatus = args == null || args.Length == 0 ? L10n.Get(StatusKey) : L10n.Fmt(StatusKey, args);
    }

    public void SetStatusComputed()
    {
        StatusKey = "";
        StatusArgs = null;
        StatusComputed = true;
        LatestStatus = "";
    }

    public void SetStatusRight(string key, params object[] args)
    {
        StatusRightKey = key ?? "";
        StatusRightArgs = args;
        StatusRight = string.IsNullOrEmpty(StatusRightKey) ? ""
            : args == null || args.Length == 0 ? L10n.Get(StatusRightKey) : L10n.Fmt(StatusRightKey, args);
    }

    public string PendingViewRootPath;
    public string PendingSelectPath;
    public FileSystemWatcher Watcher;
    public readonly ConcurrentQueue<WatchEvent> WatchQueue = new();
    public volatile bool WatchOverflow;
    public bool PendingFullRescan;
}

internal readonly struct WatchEvent
{
    public readonly byte Kind;
    public readonly string Path;

    public WatchEvent(byte kind, string path)
    {
        Kind = kind;
        Path = path;
    }
}

/// <summary>
/// 一个完整的扫描面板：顶部工具栏 + 矩形树图画布（含悬停详情、空状态页）。
/// 每个分屏容器都持有一份独立的面板实例。
/// </summary>
internal sealed class PaneView
{
    private readonly MainWindow _host;

    private bool _disposed;
    private bool _switchingText;
    private bool _pathSuggestSuppress;

    public ScanState State { get; } = new();
    public Grid Root { get; }
    public Border ContentCard { get; }
    public CanvasControl Canvas { get; private set; }
    private bool _canvasLoaded;
    private bool _rehostQueued;
    private DispatcherTimer _canvasWatchTimer;
    private int _canvasDrawSeq;
    private int _canvasWatchSeq;
    private int _canvasRecreateAttempts;
    public Border HoverTip { get; }

    // 工具栏控件
    public Button BackButton { get; }
    public Button ForwardButton { get; }
    public Button UpButton { get; }
    public Button HomeButton { get; }
    public AutoSuggestBox PathBox { get; }
    public Button BrowseButton { get; }
    public TextBox FilterBox { get; }
    public Button ScanButton { get; }
    public Button CloseButton { get; }
    public Button CancelButton { get; }

    // 工具栏布局：路径框占满剩余空间；过滤框宽度在 [扫描按钮宽度, 200] 之间随可用空间变化
    private const double ToolbarColumnSpacing = 8;
    private const int ToolbarColumnCount = 6;
    private const double FilterBoxMaxWidth = 200;
    private Grid _toolbar;
    private StackPanel _navPanel;
    private Border _navGroup;
    private Grid _navGroupItems;

    // 内容区
    private readonly Grid _contentGrid;
    private readonly StackPanel _emptyState;
    private readonly StackPanel _driveQuickPanel;
    private readonly List<Button> _driveQuickButtons = new();
    private double _driveQuickAvail = -1;
    private Border _plusPreview;

    // 悬停 / 选中
    private readonly TreemapLayout _layout = new();
    private float _layoutW;
    private float _layoutH;
    // 分屏布局过渡期间：面板实际宽高逐帧变化（工具栏实时重排），内容区暂不重算树图布局，只把旧布局按新尺寸缩放绘制
    private bool _splitScaleHold;
    private readonly Stopwatch _splitRefreshWatch = new();
    private bool _splitRefreshDue;
    private int _hoverBoxIndex = -1;
    private Point _hoverPos;
    private bool _pointerInCanvas;
    private int _hoverTipNode = -1;
    private double _hoverTipHeight;
    // 缩放动画：进入文件夹时从旧视图中该文件夹的方框放大铺满视口，退出时缩回父视图中的方框
    private const double ZoomAnimInMs = 280;
    private const double ZoomAnimOutMs = 200;
    private enum ZoomMode { None, In, Out, Fade }
    private DispatcherTimer _zoomTimer;
    private readonly Stopwatch _zoomWatch = new();
    private ZoomMode _zoomMode;
    private List<TreemapBox> _zoomOldBoxes = new();
    private Rect _zoomOldViewport;
    private Rect _zoomAnchor;
    private ulong _zoomOldFreeBytes;

    private sealed class ZoomSnapshot
    {
        public List<TreemapBox> Boxes;
        public Dictionary<int, Rect> Rects;
        public float W;
        public float H;
        public int Root;
        public ulong FreeBytes;
    }
    // 详情显示方式：0=悬停显示（默认），1=点击显示。点击模式下钉住的节点索引
    private int _clickDetailNode = -1;
    private bool ClickDetailMode => _host.DetailMode == 1;
    // 剩余空间占位：仅盘符根视图显示，用 DriveInfo 的可用字节数
    private ulong _freeBytes;
    private bool FreeSpaceApplicable => _host.ShowFreeSpace && State.ViewRoot == 0
        && State.View != null && IsDriveRoot(State.RootPath);

    private static bool IsDriveRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try
        {
            string root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root)) return false;
            // 仅当路径本身就是驱动器根（如 C:\）时显示，进入子文件夹后隐藏（与 SpaceSniffer 一致）
            string p = path.TrimEnd('\\', '/');
            string r = root.TrimEnd('\\', '/');
            return string.Equals(p, r, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private ulong GetFreeBytes()
    {
        try
        {
            string root = Path.GetPathRoot(State.RootPath);
            if (string.IsNullOrEmpty(root)) return 0;
            return (ulong)Math.Max(0L, new DriveInfo(root).AvailableFreeSpace);
        }
        catch
        {
            return 0;
        }
    }

    // 悬停详情控件
    private readonly TextBlock _tipKind;
    private readonly TextBlock _tipName;
    private readonly TextBlock _tipPath;
    private readonly ProgressBar _tipShareBar;
    private readonly TextBlock _tipDisk;
    private readonly TextBlock _tipLogical;
    private readonly TextBlock _tipShare;
    private readonly TextBlock _tipShareRoot;
    private readonly TextBlock _tipModified;
    private readonly TextBlock _tipCreated;
    private readonly TextBlock _tipAccessed;
    private readonly TextBlock _tipExtra;
    private readonly List<TextBlock> _tipSecondaryTexts = new();
    private TextBlock _emptySubtitle;
    private TextBlock _emptyTitle;

    private CanvasTextFormat _fmtFolderHeader;
    private CanvasTextFormat _fmtFileLabel;
    private CanvasTextFormat _fmtCenter;

    // 刷新排程由独立后台线程驱动（到点后向 UI 线程投递一次刷新，完成后再排下一次）。
    // 不使用 DispatcherTimer：高负载扫描时 WinUI 的 DispatcherTimer 在高 CPU 占用下会被延迟数百毫秒到数秒。
    private sealed class PollPump
    {
        public Microsoft.UI.Dispatching.DispatcherQueue Queue;
        public readonly System.Threading.AutoResetEvent Wake = new(false);
        public readonly System.Threading.AutoResetEvent Done = new(false);
        public volatile bool Stop;
    }
    private PollPump _pollPump;
    private double _pollIntervalMs = 100;
    private double _pollWaitMs = 100;
    private DispatcherTimer _filterTimer;
    private DispatcherTimer _resizeTimer;
    private DispatcherTimer _watchTimer;

    public PaneView(MainWindow host)
    {
        _host = host;

        Root = new Grid();
        Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Root.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        // ---- 工具栏 ----
        _toolbar = new Grid
        {
            ColumnSpacing = ToolbarColumnSpacing,
            Margin = new Thickness(0, 2, 0, 8),
        };
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        // 列：导航 / 路径(*) / 浏览 / 过滤 / 扫描(取消) / 关闭
        for (int i = 0; i < 4; i++) _toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _navPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
        };
        BackButton = MakeButtonGroupItem("\uE72B", 13, L10n.Get("后退"));
        ForwardButton = MakeButtonGroupItem("\uE72A", 13, L10n.Get("前进"));
        UpButton = MakeButtonGroupItem("\uE74A", 13, L10n.Get("上一级文件夹"));
        HomeButton = MakeButtonGroupItem("\uE80F", 13, L10n.Get("返回扫描根目录"));
        BackButton.Click += (_, _) => GoBack();
        ForwardButton.Click += (_, _) => GoForward();
        UpButton.Click += (_, _) => GoUp();
        HomeButton.Click += (_, _) => { if (State.View != null && State.ViewRoot != 0) NavigateTo(0, true); };

        // 左上角导航按钮组（后退 / 前进 / 上一级 / Home）：外框沿用普通按钮样式，
        // 宽度 = 高度 × 按钮数量，内部按钮等宽平分、无边框、紧贴相邻
        if (_host.RootResources["ButtonGroupItemStyle"] is Style navItemStyle)
        {
            BackButton.Style = navItemStyle;
            ForwardButton.Style = navItemStyle;
            UpButton.Style = navItemStyle;
            HomeButton.Style = navItemStyle;
        }
        _navGroup = new Border
        {
            Height = 32,
            Width = 32 * 4,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };
        if (_host.RootResources["ButtonGroupOuterStyle"] is Style navOuterStyle) _navGroup.Style = navOuterStyle;
        _navGroupItems = new Grid();
        for (int i = 0; i < 4; i++)
            _navGroupItems.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(BackButton, 0);
        Grid.SetColumn(ForwardButton, 1);
        Grid.SetColumn(UpButton, 2);
        Grid.SetColumn(HomeButton, 3);
        _navGroupItems.Children.Add(BackButton);
        _navGroupItems.Children.Add(ForwardButton);
        _navGroupItems.Children.Add(UpButton);
        _navGroupItems.Children.Add(HomeButton);
        _navGroup.Child = _navGroupItems;
        _navGroup.SizeChanged += NavGroup_SizeChanged;
        _navPanel.Children.Add(_navGroup);
        Grid.SetColumn(_navPanel, 0);
        _toolbar.Children.Add(_navPanel);

        PathBox = new AutoSuggestBox
        {
            Height = 32,
            PlaceholderText = L10n.Get("输入或选择要扫描的磁盘 / 文件夹路径"),
            MaxSuggestionListHeight = 320,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(PathBox, L10n.Get("输入路径自动提示子文件夹，按 Enter 开始扫描"));
        PathBox.TextChanged += PathBox_TextChanged;
        PathBox.SuggestionChosen += PathBox_SuggestionChosen;
        PathBox.QuerySubmitted += PathBox_QuerySubmitted;
        PathBox.GotFocus += (_, _) => _host.NotifyTextInputFocused();
        Grid.SetColumn(PathBox, 1);
        _toolbar.Children.Add(PathBox);

        BrowseButton = MakeToolbarButton("\uE8B7", 15, L10n.Get("浏览文件夹"));
        BrowseButton.Width = 40;
        BrowseButton.Click += BrowseButton_Click;
        Grid.SetColumn(BrowseButton, 2);
        _toolbar.Children.Add(BrowseButton);

        FilterBox = new TextBox
        {
            Width = FilterBoxMaxWidth,
            MaxWidth = FilterBoxMaxWidth,
            Height = 32,
            PlaceholderText = L10n.Get("搜索: kind:video size:>1GB"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        ToolTipService.SetToolTip(FilterBox,
            L10n.Get("资源管理器搜索语法：名称或通配符(* ?)；ext: 扩展名；kind: video/picture/music/document/folder 等；size: >1GB、100MB..1GB、large 等；datemodified:/created:/date: today、last week、2026-01-01..2026-12-31；folder:/path:；空格为 AND，支持 OR、NOT、- 与括号、引号"));
        FilterBox.TextChanged += FilterBox_TextChanged;
        FilterBox.KeyDown += FilterBox_KeyDown;
        FilterBox.GotFocus += (_, _) => _host.NotifyTextInputFocused();
        Grid.SetColumn(FilterBox, 3);
        _toolbar.Children.Add(FilterBox);

        // 扫描按钮：文字“扫描”，宽度适应内容
        ScanButton = new Button
        {
            Height = 32,
            Padding = new Thickness(12, 0, 12, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new TextBlock { Text = L10n.Get("扫描") },
        };
        if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out object accentStyle) && accentStyle is Style st)
            ScanButton.Style = st;
        ToolTipService.SetToolTip(ScanButton, L10n.Get("开始扫描 (路径框中按 Enter 也可开始)"));
        ScanButton.Click += (_, _) => StartScan(PathBox.Text);
        Grid.SetColumn(ScanButton, 4);
        _toolbar.Children.Add(ScanButton);

        CloseButton = MakeToolbarButton("\uE8BB", 12, L10n.Get("关闭当前页面（分屏时关闭此容器）"));
        CloseButton.Click += (_, _) => _host.ClosePane(this);
        Grid.SetColumn(CloseButton, 5);
        _toolbar.Children.Add(CloseButton);

        CancelButton = new Button
        {
            Height = 32,
            Padding = new Thickness(12, 0, 12, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
            Content = new TextBlock { Text = L10n.Get("取消") },
        };
        CancelButton.Click += (_, _) =>
        {
            if (State.Session != null)
            {
                State.Session.Cancel();
                CancelButton.IsEnabled = false;
                State.SetStatus("正在取消扫描...");
                _host.NotifyPaneStatus(this);
            }
        };
        // 与扫描按钮同列：扫描开始时扫描按钮隐藏、取消按钮显示，即替换扫描按钮
        Grid.SetColumn(CancelButton, 4);
        _toolbar.Children.Add(CancelButton);

        // 过滤框与路径框的最小宽度与扫描按钮一致，过滤框最大宽度保持 200；
        // 过滤框列是 Auto，必须按可用空间显式设置 Width 才能在 [最小, 最大] 范围内伸缩
        _toolbar.SizeChanged += (_, _) => UpdateToolbarWidths();
        ScanButton.SizeChanged += (_, _) => SyncToolbarMinWidths();
        CancelButton.SizeChanged += (_, _) => UpdateToolbarWidths();
        Root.Loaded += (_, _) =>
        {
            SyncToolbarMinWidths();
            UpdateToolbarWidths();
        };

        Grid.SetRow(_toolbar, 0);
        Root.Children.Add(_toolbar);

        // ---- 内容区 ----
        ContentCard = new Border
        {
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            BorderBrush = MainWindow.ThemeBrushStatic("CardStrokeColorDefaultBrush"),
            Background = MainWindow.ThemeBrushStatic("CardBackgroundFillColorDefaultBrush"),
        };
        Grid.SetRow(ContentCard, 1);
        Root.Children.Add(ContentCard);

        _contentGrid = new Grid();
        ContentCard.Child = _contentGrid;

        Canvas = new CanvasControl();
        AttachCanvas(Canvas);
        _contentGrid.Children.Add(Canvas);

        // 悬停详情面板
        _tipKind = new TextBlock { Text = L10n.Get("文件夹"), FontSize = 12, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
        _tipKind.Foreground = MainWindow.ThemeBrushStatic("AccentTextFillColorPrimaryBrush");
        _tipName = new TextBlock { Text = "", FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        _tipPath = new TextBlock { Text = "", FontSize = 11, TextWrapping = TextWrapping.Wrap };
        _tipPath.Foreground = MainWindow.ThemeBrushStatic("TextFillColorSecondaryBrush");
        _tipShareBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0, Height = 6 };

        var tipGrid = new Grid { ColumnSpacing = 10, RowSpacing = 6 };
        tipGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tipGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < 7; i++) tipGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var sec = MainWindow.ThemeBrushStatic("TextFillColorSecondaryBrush");
        void AddTipRow(int row, string label, out TextBlock value)
        {
            var lb = new TextBlock { Text = label, FontSize = 12, Foreground = sec };
            _tipSecondaryTexts.Add(lb);
            Grid.SetRow(lb, row);
            tipGrid.Children.Add(lb);
            var vb = new TextBlock
            {
                Text = "—",
                FontSize = 12,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            Grid.SetRow(vb, row);
            Grid.SetColumn(vb, 1);
            tipGrid.Children.Add(vb);
            value = vb;
        }
        AddTipRow(0, L10n.Get("占用空间"), out _tipDisk);
        AddTipRow(1, L10n.Get("逻辑大小"), out _tipLogical);
        AddTipRow(2, L10n.Get("占当前视图"), out _tipShare);
        AddTipRow(3, L10n.Get("占扫描根目录"), out _tipShareRoot);
        AddTipRow(4, L10n.Get("修改时间"), out _tipModified);
        AddTipRow(5, L10n.Get("创建时间"), out _tipCreated);
        AddTipRow(6, L10n.Get("访问时间"), out _tipAccessed);
        _tipExtra = new TextBlock { Text = "", FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = sec };

        var tipStack = new StackPanel { Spacing = 8 };
        tipStack.Children.Add(_tipKind);
        tipStack.Children.Add(_tipName);
        tipStack.Children.Add(_tipPath);
        tipStack.Children.Add(_tipShareBar);
        tipStack.Children.Add(tipGrid);
        tipStack.Children.Add(_tipExtra);

        HoverTip = new Border
        {
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Width = 372,
            Padding = new Thickness(14, 12, 14, 12),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            BorderBrush = MainWindow.ThemeBrushStatic("CardStrokeColorDefaultBrush"),
            Background = MainWindow.ThemeBrushStatic("CardBackgroundFillColorSecondaryBrush"),
            Child = tipStack,
        };
        _host.HoverTipHost.Children.Add(HoverTip);
        _host.StyleHoverTip(HoverTip);

        // 空状态页
        _emptyState = BuildEmptyState(out _driveQuickPanel);
        _contentGrid.Children.Add(_emptyState);
        BuildDriveQuickButtons();

        // 计时器
        _filterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _filterTimer.Tick += (_, _) => { _filterTimer.Stop(); ApplyFilterNow(); };
        _resizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
        _resizeTimer.Tick += (_, _) =>
        {
            _resizeTimer.Stop();
            if (State.View != null) RebuildLayout();
        };
        _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _watchTimer.Tick += (_, _) => WatchTick();
        _canvasWatchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _canvasWatchTimer.Tick += (_, _) => VerifyCanvasAlive();

        Root.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, _) => _host.ActivatePane(this)), true);
        Root.Loaded += (_, _) => { LayoutDriveQuickPanel(true); ScheduleCanvasCheck(); };
        Root.Unloaded += (_, _) => HideHoverTip();
        UpdateNavButtons();
    }

    private void AttachCanvas(CanvasControl canvas)
    {
        canvas.Draw += Canvas_Draw;
        canvas.IsTabStop = true;
        canvas.Loaded += (_, _) =>
        {
            if (!ReferenceEquals(Canvas, canvas)) return;
            _canvasLoaded = true;
            _canvasWatchSeq = _canvasDrawSeq;
            _canvasWatchTimer.Stop();
            _canvasWatchTimer.Start();
            canvas.DispatcherQueue?.TryEnqueue(() =>
            {
                if (_disposed || !ReferenceEquals(Canvas, canvas)) return;
                RebuildLayout();
            });
        };
        canvas.Unloaded += (_, _) =>
        {
            if (!ReferenceEquals(Canvas, canvas)) return;
            _canvasLoaded = false;
            _canvasWatchTimer.Stop();
            ScheduleCanvasCheck();
        };
        canvas.PointerMoved += Canvas_PointerMoved;
        canvas.PointerExited += Canvas_PointerExited;
        canvas.PointerPressed += Canvas_PointerPressed;
        canvas.DoubleTapped += Canvas_DoubleTapped;
        canvas.RightTapped += Canvas_RightTapped;
        canvas.SizeChanged += Canvas_SizeChanged;
    }

    private void ScheduleCanvasCheck()
    {
        if (_disposed || _rehostQueued) return;
        var dq = Root.DispatcherQueue;
        if (dq == null) return;
        _rehostQueued = true;
        dq.TryEnqueue(() =>
        {
            _rehostQueued = false;
            if (_disposed || _canvasLoaded) return;
            // 面板仍在可视树中，但 CanvasControl 处于卸载状态（快速重挂载时 Loaded/Unloaded 事件乱序导致 Win2D 停止绘制），重建控件
            if (Root.XamlRoot == null || !IsConnectedToRoot(Canvas)) return;
            RecreateCanvas();
        });
    }

    private void VerifyCanvasAlive()
    {
        _canvasWatchTimer.Stop();
        if (_disposed || !_canvasLoaded || !IsConnectedToRoot(Canvas)) return;
        var canvas = Canvas;
        if (canvas.ActualWidth < 8 || canvas.ActualHeight < 8) return;
        if (_canvasDrawSeq != _canvasWatchSeq) return;
        // Win2D CanvasControl 在快速卸载/重载后可能 Loaded 正常但不再出帧：重建控件恢复绘制
        if (_canvasRecreateAttempts >= 2) return;
        _canvasRecreateAttempts++;
        RecreateCanvas();
    }

    private bool IsConnectedToRoot(DependencyObject element)
    {
        var cur = element;
        for (int i = 0; i < 64; i++)
        {
            if (ReferenceEquals(cur, Root)) return true;
            cur = VisualTreeHelper.GetParent(cur);
            if (cur == null) return false;
        }
        return false;
    }

    private void RecreateCanvas()
    {
        _canvasWatchTimer.Stop();
        var old = Canvas;
        try
        {
            old.Draw -= Canvas_Draw;
            old.PointerMoved -= Canvas_PointerMoved;
            old.PointerExited -= Canvas_PointerExited;
            old.PointerPressed -= Canvas_PointerPressed;
            old.DoubleTapped -= Canvas_DoubleTapped;
            old.RightTapped -= Canvas_RightTapped;
            old.SizeChanged -= Canvas_SizeChanged;
            _contentGrid.Children.Remove(old);
            old.RemoveFromVisualTree();
        }
        catch
        {
        }
        _canvasLoaded = false;
        var fresh = new CanvasControl();
        Canvas = fresh;
        AttachCanvas(fresh);
        _contentGrid.Children.Insert(0, fresh);
        fresh.DispatcherQueue?.TryEnqueue(() =>
        {
            if (_disposed || !ReferenceEquals(Canvas, fresh)) return;
            RebuildLayout();
        });
    }

    private void SyncToolbarMinWidths()
    {
        double w = ScanButton.ActualWidth;
        if (w <= 0 || double.IsNaN(w) || double.IsInfinity(w)) return;
        if (Math.Abs(FilterBox.MinWidth - w) > 0.5) FilterBox.MinWidth = w;
        if (Math.Abs(PathBox.MinWidth - w) > 0.5) PathBox.MinWidth = w;
        UpdateToolbarWidths();
    }

    // 过滤框宽度随面板可用宽度变化：优先保持最大宽度 200；
    // 当路径框宽度降到过滤框最大宽度（200）时，保持路径框不再继续变窄，优先压缩过滤框，
    // 直到过滤框降到最小宽度（与扫描按钮一致），之后才继续压缩路径框。
    private void UpdateToolbarWidths()
    {
        double available = _toolbar.ActualWidth;
        if (available <= 0 || double.IsNaN(available) || double.IsInfinity(available)) return;
        double minW = ScanButton.ActualWidth;
        if (minW <= 0 || double.IsNaN(minW) || double.IsInfinity(minW))
            minW = CancelButton.Visibility == Visibility.Visible ? CancelButton.ActualWidth : 0;
        if (minW <= 0 || double.IsNaN(minW) || double.IsInfinity(minW)) minW = FilterBox.MinWidth;
        if (minW <= 0) return;

        double scanW = ScanButton.Visibility == Visibility.Visible ? ScanButton.ActualWidth : 0;
        double cancelW = CancelButton.Visibility == Visibility.Visible ? CancelButton.ActualWidth : 0;
        double fixedW = _navPanel.ActualWidth + BrowseButton.ActualWidth + scanW + cancelW + CloseButton.ActualWidth
            + ToolbarColumnSpacing * (ToolbarColumnCount - 1);
        double free = available - fixedW;

        double width = Math.Min(FilterBoxMaxWidth, Math.Max(minW, free - FilterBoxMaxWidth));
        if (double.IsNaN(width) || double.IsInfinity(width) || width <= 0) return;
        if (Math.Abs(FilterBox.Width - width) > 0.5) FilterBox.Width = width;
    }

    private static Button MakeToolbarButton(string glyph, double iconSize, string tip)
    {
        var btn = new Button
        {
            Width = 32,
            Height = 32,
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Content = new FontIcon { Glyph = glyph, FontSize = iconSize },
        };
        ToolTipService.SetToolTip(btn, tip);
        return btn;
    }

    // 按钮组内按钮：尺寸与样式完全交给 ButtonGroupItemStyle（Stretch 填满等分列）
    private static Button MakeButtonGroupItem(string glyph, double iconSize, string tip)
    {
        var btn = new Button
        {
            Padding = new Thickness(0),
            Content = new FontIcon { Glyph = glyph, FontSize = iconSize },
        };
        ToolTipService.SetToolTip(btn, tip);
        return btn;
    }

    // 按钮组宽度始终等于 高度 × 按钮数量，内部按钮等宽平分后即为正方形并紧贴相邻按钮
    private void NavGroup_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not Border group || _navGroupItems == null) return;
        if (group.ActualHeight <= 0) return;
        double targetWidth = group.ActualHeight * _navGroupItems.Children.Count;
        if (Math.Abs(group.Width - targetWidth) > 0.01) group.Width = targetWidth;
    }

    private StackPanel BuildEmptyState(out StackPanel drivePanel)
    {
        var panel = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 12,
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

        _emptyTitle = new TextBlock
        {
            Text = L10n.Get("选择一个磁盘或文件夹开始扫描"),
            FontSize = 18,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
        };
        panel.Children.Add(_emptyTitle);
        _emptySubtitle = new TextBlock
        {
            Text = L10n.Get("Rust 多线程极速扫描 · 矩形树图直观展示空间占用"),
            FontSize = 13,
            Foreground = MainWindow.ThemeBrushStatic("TextFillColorSecondaryBrush"),
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        };
        panel.Children.Add(_emptySubtitle);

        drivePanel = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };
        panel.Children.Add(drivePanel);
        return panel;
    }

    private void BuildDriveQuickButtons()
    {
        _driveQuickButtons.Clear();
        var drives = _host.Drives;
        foreach (var d in drives)
        {
            string label = d.Name.TrimEnd('\\');
            string content;
            try
            {
                ulong free = (ulong)Math.Max(0L, d.AvailableFreeSpace);
                ulong total = (ulong)Math.Max(0L, d.TotalSize);
                content = total > 0
                    ? $"{label}  ·  {Fmt.Human(total - free)} / {Fmt.Human(total)}"
                    : L10n.Fmt("{0}  ·  空闲 {1}", label, Fmt.Human(free));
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
            btn.Click += (_, _) =>
            {
                if (btn.Tag is string path)
                {
                    PathBox.Text = path;
                    StartScan(path);
                }
            };
            _driveQuickButtons.Add(btn);
        }
        LayoutDriveQuickPanel(true);
    }

    private void LayoutDriveQuickPanel(bool force = false)
    {
        if (_driveQuickPanel == null) return;
        double avail = Root.ActualWidth > 200 ? Root.ActualWidth - 60 : 1100;
        if (!force && Math.Abs(avail - _driveQuickAvail) < 1.0) return;
        _driveQuickAvail = avail;
        // 先解除旧行对按钮的父子关系，否则重新分组时会因按钮仍有父级而抛异常
        foreach (var child in _driveQuickPanel.Children)
        {
            if (child is Panel p) p.Children.Clear();
        }
        _driveQuickPanel.Children.Clear();
        const double gap = 8;
        StackPanel row = null;
        double used = 0;
        foreach (var b in _driveQuickButtons)
        {
            b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = b.DesiredSize.Width;
            if (row == null || (used > 0 && used + gap + w > avail))
            {
                row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = gap,
                    HorizontalAlignment = HorizontalAlignment.Center,
                };
                _driveQuickPanel.Children.Add(row);
                used = 0;
            }
            row.Children.Add(b);
            used += (used > 0 ? gap : 0) + w;
        }
    }

    // ==================== 空状态 / 预览页 ====================

    public void ShowEmptyPage()
    {
        EmptyStateVisibility(true);
        _emptyState.Visibility = Visibility.Visible;
        UpdateNavButtons();
        Canvas.Invalidate();
    }

    private void EmptyStateVisibility(bool visible)
    {
        _emptyState.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>分屏布局动画开始：内容区树图按设置里的实时刷新率逐次重排，两次重排之间把现有布局缩放到当前尺寸绘制。</summary>
    public void BeginSplitScaleHold()
    {
        _splitScaleHold = true;
        _splitRefreshDue = true;
        _splitRefreshWatch.Restart();
        _resizeTimer.Stop();
    }

    /// <summary>分屏布局动画结束：取消持有并按最终尺寸重建树图布局。</summary>
    public void EndSplitScaleHold()
    {
        if (!_splitScaleHold) return;
        _splitScaleHold = false;
        _resizeTimer.Stop();
        RebuildLayout();
    }

    /// <summary>分屏悬停预览：整个面板（含工具栏）已就位，内容区显示大加号页。</summary>
    public void ShowPlusPreview()
    {
        _emptyState.Visibility = Visibility.Collapsed;
        if (_plusPreview == null)
        {
            _plusPreview = new Border
            {
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                Child = new FontIcon
                {
                    Glyph = "\uE710",
                    FontSize = 52,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                },
            };
            _contentGrid.Children.Add(_plusPreview);
        }
        _plusPreview.Visibility = Visibility.Visible;
        ContentCard.BorderThickness = new Thickness(2);
        ContentCard.BorderBrush = new SolidColorBrush(Color.FromArgb(0xCC, 0x60, 0xCD, 0xFF));
    }

    /// <summary>点击确认分屏：加号页原地变为新建页，面板恢复正常边框。</summary>
    public void CommitNewPage()
    {
        if (_plusPreview != null)
        {
            _contentGrid.Children.Remove(_plusPreview);
            _plusPreview = null;
        }
        ContentCard.BorderThickness = new Thickness(1);
        ContentCard.BorderBrush = MainWindow.ThemeBrushStatic("CardStrokeColorDefaultBrush");
        State.View = null;
        State.SetStatus("就绪");
        State.SetStatusRight("");
        _emptyState.Visibility = Visibility.Visible;
        CancelButton.Visibility = Visibility.Collapsed;
        ScanButton.Visibility = Visibility.Visible;
        UpdateToolbarWidths();
        CancelButton.IsEnabled = true;
        ScanButton.IsEnabled = true;
        PathBox.IsEnabled = true;
        BrowseButton.IsEnabled = true;
        FilterBox.IsEnabled = true;
        UpdateNavButtons();
        LayoutDriveQuickPanel(true);
        Canvas.Invalidate();
    }

    // ==================== 主题 ====================

    public void OnThemeChanged()
    {
        _host.StyleHoverTip(HoverTip);
        var sec = MainWindow.ThemeBrushStatic("TextFillColorSecondaryBrush");
        if (_emptySubtitle != null) _emptySubtitle.Foreground = sec;
        if (_tipKind != null) _tipKind.Foreground = MainWindow.ThemeBrushStatic("AccentTextFillColorPrimaryBrush");
        if (_tipPath != null) _tipPath.Foreground = sec;
        if (_tipExtra != null) _tipExtra.Foreground = sec;
        foreach (var tb in _tipSecondaryTexts) tb.Foreground = sec;
        if (_plusPreview == null)
        {
            ContentCard.Background = MainWindow.ThemeBrushStatic("CardBackgroundFillColorDefaultBrush");
            ContentCard.BorderBrush = MainWindow.ThemeBrushStatic("CardStrokeColorDefaultBrush");
        }
        Canvas.Invalidate();
    }

    public void ApplyFps(int fps)
    {
        _pollIntervalMs = 1000.0 / Math.Max(1, fps);
        if (State.Scanning && _pollWaitMs > _pollIntervalMs) _pollWaitMs = _pollIntervalMs;
    }

    // ==================== 路径框 ====================

    private void PathBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_switchingText || _pathSuggestSuppress) return;
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            sender.IsSuggestionListOpen = false;
            return;
        }
        var suggestions = BuildPathSuggestions(sender.Text);
        sender.ItemsSource = suggestions;
        sender.IsSuggestionListOpen = suggestions.Count > 0;
    }

    private void PathBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string s)
        {
            _pathSuggestSuppress = true;
            sender.Text = s.EndsWith('\\') ? s : s + "\\";
            _pathSuggestSuppress = false;
        }
    }

    private void PathBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        string path = args.ChosenSuggestion as string ?? args.QueryText ?? sender.Text;
        StartScan(path);
    }

    private List<string> BuildPathSuggestions(string raw)
    {
        var result = new List<string>();
        string text = (raw ?? string.Empty).Trim().Trim('"').Replace('/', '\\');
        if (text.Length == 0)
        {
            foreach (var d in _host.Drives) result.Add(d.Name);
            return result;
        }
        if (text.Length <= 2 && (text.Length == 1 || text[1] == ':'))
        {
            foreach (var d in _host.Drives)
            {
                if (d.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase)) result.Add(d.Name);
            }
            return result;
        }
        int sep = text.LastIndexOf('\\');
        if (sep < 0) return result;
        string dirPart;
        string prefix;
        if (sep == text.Length - 1)
        {
            dirPart = text;
            prefix = string.Empty;
        }
        else
        {
            dirPart = text[..(sep + 1)];
            prefix = text[(sep + 1)..];
        }
        if (dirPart.Length == 2 && dirPart[1] == ':') dirPart += "\\";
        try
        {
            if (!Directory.Exists(dirPart)) return result;
            foreach (string dir in Directory.EnumerateDirectories(dirPart))
            {
                string name = Path.GetFileName(dir);
                if (name.Length == 0) continue;
                if (prefix.Length > 0 && !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                result.Add(dir.EndsWith('\\') ? dir : dir + "\\");
            }
        }
        catch
        {
            // 无权限 / 路径不可访问时不提示
        }
        result.Sort(StringComparer.OrdinalIgnoreCase);
        if (result.Count > 15) result.RemoveRange(15, result.Count - 15);
        return result;
    }

    private async void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new Windows.Storage.Pickers.FolderPicker();
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(_host));
            var folder = await picker.PickSingleFolderAsync();
            if (_disposed) return;
            if (folder != null)
            {
                PathBox.Text = folder.Path;
            }
        }
        catch (Exception ex)
        {
            _host.ShowMessage(L10n.Get("无法选择文件夹"), ex.Message, InfoBarSeverity.Warning);
        }
    }

    // ==================== 过滤 ====================

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_switchingText) return;
        if (State.View == null || State.Scanning) return;
        _filterTimer.Stop();
        _filterTimer.Start();
    }

    private void FilterBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            ApplyFilterNow();
        }
    }

    private void ApplyFilterNow()
    {
        if (_disposed) return;
        _filterTimer.Stop();
        if (State.View == null || State.Scanning || State.View.Count == 0) return;
        State.FilterText = FilterBox.Text ?? string.Empty;
        var spec = FilterSpec.Parse(State.FilterText);
        if (spec.Expression == State.Filter.Expression) return;
        State.Filter = spec;
        State.View.ApplyFilter(State.Filter);
        if (State.ViewRoot >= State.View.Count || State.View.Excluded[State.ViewRoot] != 0)
        {
            State.ViewRoot = 0;
            State.NavBack.Clear();
            State.NavForward.Clear();
        }
        PruneSelection();
        RebuildLayout();
        UpdateNavButtons();
        UpdateStatusAfterScan();
        _host.SaveLastFilter(State.FilterText);
    }

    // ==================== 扫描生命周期 ====================

    public void StartScan(string rawPath)
    {
        if (_disposed || State.Scanning) return;
        string root = ScanSession.NormalizeRoot(rawPath ?? string.Empty);
        if (root.Length == 0)
        {
            _host.ShowMessage(L10n.Get("无法扫描"), L10n.Get("请输入要扫描的磁盘或文件夹路径。"), InfoBarSeverity.Warning);
            return;
        }
        if (!Directory.Exists(root))
        {
            _host.ShowMessage(L10n.Get("无法扫描"), L10n.Fmt("找不到目录：{0}", root), InfoBarSeverity.Error);
            return;
        }
        StopWatcher();
        _filterTimer.Stop();
        _resizeTimer.Stop();
        if (State.Session != null)
        {
            State.Session.Dispose();
            State.Session = null;
        }
        DisposeScanData();

        SetPathText(root);
        State.PathInput = root;
        State.RootPath = root;
        State.FilterText = FilterBox.Text ?? string.Empty;
        _host.SaveLastPath(root);

        ScanSession session;
        try
        {
            session = ScanSession.Start(root, _host.ScanThreads, _host.GuiCoreMask);
        }
        catch (Exception ex)
        {
            _host.ShowMessage(L10n.Get("无法扫描"), ex.Message, InfoBarSeverity.Error);
            return;
        }
        State.Session = session;
        State.Scanning = true;
        State.Watch = Stopwatch.StartNew();
        State.Live = new LiveScanData();
        State.Filter = FilterSpec.Parse(FilterBox.Text ?? string.Empty);
        State.View = new ScanView();
        State.View.BeginLive(State.Live, State.Filter, 1024);
        State.ViewRoot = 0;
        State.NavBack.Clear();
        State.NavForward.Clear();
        ClearSelection();
        _hoverBoxIndex = -1;
        _pointerInCanvas = false;
        HideHoverTip();
        SetScanningUi(true, root);
        State.SetStatus("正在扫描 {0} ...", root);
        State.SetStatusRight("");
        _host.NotifyPaneTitle(this);
        _host.NotifyPaneStatus(this);
        StartPollTimer();
    }

    private void SetPathText(string text)
    {
        _switchingText = true;
        PathBox.Text = text ?? string.Empty;
        _switchingText = false;
    }

    public void SetInputTexts(string path, string filter)
    {
        _switchingText = true;
        PathBox.Text = path ?? string.Empty;
        FilterBox.Text = filter ?? string.Empty;
        _switchingText = false;
    }

    public void SyncTextsToState()
    {
        State.PathInput = PathBox.Text ?? string.Empty;
        State.FilterText = FilterBox.Text ?? string.Empty;
    }

    private void DisposeScanData()
    {
        if (State.Result != null)
        {
            State.Result.Dispose();
            State.Result = null;
        }
        if (State.Live != null)
        {
            State.Live.Dispose();
            State.Live = null;
        }
        State.View = null;
        _layout.Boxes.Clear();
        State.ViewRoot = 0;
        State.NavBack.Clear();
        State.NavForward.Clear();
        ClearSelection();
        _hoverBoxIndex = -1;
        _pointerInCanvas = false;
        State.Filter = FilterSpec.Empty;
        HideHoverTip();
    }

    /// <summary>语言切换后刷新本面板已构建的静态文本（工具栏提示、占位符、按钮、悬停标签、空状态、状态栏）。</summary>
    internal void RefreshLocalization()
    {
        if (_disposed) return;
        ToolTipService.SetToolTip(BackButton, L10n.Get("后退"));
        ToolTipService.SetToolTip(ForwardButton, L10n.Get("前进"));
        ToolTipService.SetToolTip(UpButton, L10n.Get("上一级文件夹"));
        ToolTipService.SetToolTip(HomeButton, L10n.Get("返回扫描根目录"));
        PathBox.PlaceholderText = L10n.Get("输入或选择要扫描的磁盘 / 文件夹路径");
        ToolTipService.SetToolTip(PathBox, L10n.Get("输入路径自动提示子文件夹，按 Enter 开始扫描"));
        ToolTipService.SetToolTip(BrowseButton, L10n.Get("浏览文件夹"));
        FilterBox.PlaceholderText = L10n.Get("搜索: kind:video size:>1GB");
        ToolTipService.SetToolTip(FilterBox,
            L10n.Get("资源管理器搜索语法：名称或通配符(* ?)；ext: 扩展名；kind: video/picture/music/document/folder 等；size: >1GB、100MB..1GB、large 等；datemodified:/created:/date: today、last week、2026-01-01..2026-12-31；folder:/path:；空格为 AND，支持 OR、NOT、- 与括号、引号"));
        if (ScanButton.Content is TextBlock scanLbl) scanLbl.Text = L10n.Get("扫描");
        ToolTipService.SetToolTip(ScanButton, L10n.Get("开始扫描 (路径框中按 Enter 也可开始)"));
        ToolTipService.SetToolTip(CloseButton, L10n.Get("关闭当前页面（分屏时关闭此容器）"));
        if (CancelButton.Content is TextBlock cancelLbl) cancelLbl.Text = L10n.Get("取消");

        _tipKind.Text = L10n.Get("文件夹");
        if (_tipSecondaryTexts.Count >= 7)
        {
            _tipSecondaryTexts[0].Text = L10n.Get("占用空间");
            _tipSecondaryTexts[1].Text = L10n.Get("逻辑大小");
            _tipSecondaryTexts[2].Text = L10n.Get("占当前视图");
            _tipSecondaryTexts[3].Text = L10n.Get("占扫描根目录");
            _tipSecondaryTexts[4].Text = L10n.Get("修改时间");
            _tipSecondaryTexts[5].Text = L10n.Get("创建时间");
            _tipSecondaryTexts[6].Text = L10n.Get("访问时间");
        }
        if (_emptySubtitle != null) _emptySubtitle.Text = L10n.Get("Rust 多线程极速扫描 · 矩形树图直观展示空间占用");
        if (_emptyTitle != null) _emptyTitle.Text = L10n.Get("选择一个磁盘或文件夹开始扫描");

        RefreshStatusText();
    }

    /// <summary>按当前语言重新生成左下/右下状态文本。</summary>
    private void RefreshStatusText()
    {
        if (State.StatusComputed)
        {
            State.LatestStatus = ComputeStatusAfterScan();
            if (State.View == null || State.View.Count == 0) State.SetStatusRight("");
        }
        else
        {
            State.LatestStatus = string.IsNullOrEmpty(State.StatusKey) ? ""
                : State.StatusArgs == null || State.StatusArgs.Length == 0
                    ? L10n.Get(State.StatusKey)
                    : L10n.Fmt(State.StatusKey, State.StatusArgs);
        }

        if (!string.IsNullOrEmpty(State.StatusRightKey))
        {
            State.StatusRight = State.StatusRightArgs == null || State.StatusRightArgs.Length == 0
                ? L10n.Get(State.StatusRightKey)
                : L10n.Fmt(State.StatusRightKey, State.StatusRightArgs);
        }
        else if (State.View != null && State.View.Count > 0) UpdateStatusRightView();
        else State.SetStatusRight("");

        _host.NotifyPaneStatus(this);
    }

    private void SetScanningUi(bool scanning, string root)
    {
        ScanButton.IsEnabled = !scanning;
        ScanButton.Visibility = scanning ? Visibility.Collapsed : Visibility.Visible;
        CancelButton.IsEnabled = true;
        CancelButton.Visibility = scanning ? Visibility.Visible : Visibility.Collapsed;
        UpdateToolbarWidths();
        PathBox.IsEnabled = !scanning;
        BrowseButton.IsEnabled = !scanning;
        FilterBox.IsEnabled = !scanning;
        if (scanning)
        {
            _emptyState.Visibility = Visibility.Collapsed;
            State.SetStatus("正在扫描 {0} ...", root);
            State.SetStatusRight("");
            BackButton.IsEnabled = false;
            ForwardButton.IsEnabled = false;
            UpButton.IsEnabled = false;
            HomeButton.IsEnabled = false;
            Canvas.Invalidate();
        }
        else
        {
            _emptyState.Visibility = State.View == null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void StartPollTimer()
    {
        StopPollTimer();
        _pollIntervalMs = 1000.0 / Math.Max(1, _host.RefreshFps);
        _pollWaitMs = _pollIntervalMs;
        var pump = new PollPump { Queue = _host.DispatcherQueue };
        _pollPump = pump;
        var t = new System.Threading.Thread(() => PollPumpLoop(pump))
        {
            IsBackground = true,
            Name = "DiskMapPoll",
            Priority = System.Threading.ThreadPriority.Normal,
        };
        t.Start();
    }

    private void StopPollTimer()
    {
        var pump = _pollPump;
        _pollPump = null;
        if (pump == null) return;
        pump.Stop = true;
        pump.Wake.Set();
        pump.Done.Set();
    }

    private void PollPumpLoop(PollPump pump)
    {
        while (!pump.Stop)
        {
            int wait = (int)Math.Ceiling(_pollWaitMs);
            if (wait < 1) wait = 1;
            if (pump.Wake.WaitOne(wait)) { if (pump.Stop) return; }
            if (pump.Stop) return;
            if (!pump.Queue.TryEnqueue(() => OnPollTimerTick(pump)))
            {
                pump.Wake.WaitOne(5);
                continue;
            }
            // 等本次 UI 刷新完成后再计算并等待下一次，保证不会堆积刷新请求
            pump.Done.WaitOne();
        }
    }

    private void OnPollTimerTick(PollPump pump)
    {
        if (!ReferenceEquals(pump, _pollPump) || pump.Stop) { pump.Done.Set(); return; }
        if (_disposed)
        {
            StopPollTimer();
            pump.Done.Set();
            return;
        }
        var swCycle = Stopwatch.StartNew();
        PollTick();
        if (_disposed || !State.Scanning)
        {
            StopPollTimer();
            pump.Done.Set();
            return;
        }
        // 刷新率作为上限：一次刷新耗时短于最小间隔则补足等待，已经超时则立即进行下一次
        double remain = _pollIntervalMs - swCycle.Elapsed.TotalMilliseconds;
        if (remain < 1) remain = 1;
        _pollWaitMs = remain;
        pump.Done.Set();
    }

    private void PollTick()
    {
        if (_disposed) return;
        try
        {
            PollOnce();
        }
        catch (Exception ex)
        {
            CrashLog.Write("PollTimer_Tick", ex);
            Abort("扫描失败");
            _host.ShowMessage(L10n.Get("扫描后处理失败"), ex.Message, InfoBarSeverity.Error);
        }
    }

    private void PollOnce()
    {
        if (!State.Scanning) return;
        if (State.Session == null)
        {
            State.Scanning = false;
            _host.NotifyPaneTitle(this);
            return;
        }
        string currentRoot = State.Session.Root;
        DmProgress p;
        try
        {
            p = State.Session.Poll();
        }
        catch
        {
            Abort("就绪");
            return;
        }
        if (p.State == DmNative.StateRunning)
        {
            if (State.Live != null && State.View != null)
            {
                bool got = State.Session.RefreshLive(State.Live);
                if (got && State.Live.Count > State.View.Count)
                {
                    State.View.SyncLive();
                    if (State.View.Count > 0)
                    {
                        if (State.ViewRoot >= State.View.Count || State.View.Excluded[State.ViewRoot] != 0)
                        {
                            State.ViewRoot = 0;
                            State.NavBack.Clear();
                            State.NavForward.Clear();
                        }
                        PruneSelection();
                        RebuildLayout();
                        UpdateNavButtons();
                        UpdateStatusRightView();
                    }
                }
            }
            State.SetStatus("正在扫描 {0} · 文件夹 {1} · 文件 {2} · 占用 {3} · {4} 秒",
                currentRoot, Fmt.Count(p.Dirs), Fmt.Count(p.Files), Fmt.Human(p.Disk), $"{p.ElapsedMs / 1000.0:0.0}");
            _host.NotifyPaneStatus(this);
            return;
        }

        if (p.State == DmNative.StateCancelled)
        {
            Abort("已取消扫描");
            return;
        }
        if (p.State == DmNative.StateError)
        {
            string message = p.ErrorCode == 1 ? L10n.Fmt("路径无效或不是文件夹：{0}", currentRoot) : L10n.Get("扫描线程启动失败。");
            Abort("就绪");
            State.SetStatus("扫描失败");
            _host.NotifyPaneStatus(this);
            _host.ShowMessage(L10n.Get("扫描失败"), message, InfoBarSeverity.Error);
            _host.NotifyPaneTitle(this);
            return;
        }

        string keepRootPath = State.PendingViewRootPath ??
            (State.View != null && State.View.Count > 0 && State.ViewRoot >= 0 && State.ViewRoot < State.View.Count
                ? State.View.Data.GetPath(State.ViewRoot) : null);
        bool hadSelection = State.View != null && State.SelectedNode >= 0 && State.SelectedNode < State.View.Count;
        string keepSelPath = State.PendingSelectPath ??
            (hadSelection ? State.View.Data.GetPath(State.SelectedNode) : null);
        State.PendingViewRootPath = null;
        State.PendingSelectPath = null;

        ScanResult nativeResult = State.Session.TakeResult();
        State.Session.Dispose();
        State.Session = null;
        if (nativeResult == null)
        {
            Abort("扫描失败");
            _host.ShowMessage(L10n.Get("扫描失败"), L10n.Get("无法读取扫描结果。"), InfoBarSeverity.Error);
            return;
        }
        MutableScanData result;
        try
        {
            result = MutableScanData.FromScanResult(nativeResult);
        }
        finally
        {
            nativeResult.Dispose();
        }
        if (State.Live != null)
        {
            State.Live.Dispose();
            State.Live = null;
        }
        State.Result = result;
        State.WallMs = State.Watch != null ? State.Watch.Elapsed.TotalMilliseconds : 0;
        State.Watch = null;
        State.Scanning = false;
        State.View = new ScanView(result);
        State.Filter = FilterSpec.Parse(State.FilterText ?? string.Empty);
        if (!State.Filter.IsEmpty) State.View.ApplyFilter(State.Filter);
        State.ViewRoot = 0;
        if (!string.IsNullOrEmpty(keepRootPath))
        {
            int mapped = result.FindNodeByPath(keepRootPath);
            if (mapped > 0 && mapped < State.View.Count && (State.Filter.IsEmpty || State.View.Excluded[mapped] == 0))
                State.ViewRoot = mapped;
        }
        ClearSelection();
        if (!string.IsNullOrEmpty(keepSelPath))
        {
            int mapped = result.FindNodeByPath(keepSelPath);
            if (mapped >= 0 && mapped < State.View.Count && (State.Filter.IsEmpty || State.View.Excluded[mapped] == 0))
                SetSingleSelection(mapped, invalidate: false);
        }
        State.NavBack.Clear();
        State.NavForward.Clear();
        State.SetStatusComputed();
        State.LatestStatus = ComputeStatusAfterScan();
        _host.NotifyPaneTitle(this);
        StartWatcher();
        SetScanningUi(false, null);
        RebuildLayout();
        UpdateNavButtons();
        UpdateStatusAfterScan();
        _host.SaveLastFilter(State.FilterText);
    }

    /// <param name="status">状态原文的翻译 key（如 "就绪"、"扫描失败"）。</param>
    public void Abort(string status)
    {
        StopWatcher();
        if (State.Result != null)
        {
            try { State.Result.Dispose(); } catch { }
            State.Result = null;
        }
        if (State.Session != null)
        {
            try { State.Session.Dispose(); } catch { }
            State.Session = null;
        }
        if (State.Live != null)
        {
            try { State.Live.Dispose(); } catch { }
            State.Live = null;
        }
        State.View = null;
        State.Watch = null;
        State.ViewRoot = 0;
        State.NavBack.Clear();
        State.NavForward.Clear();
        ClearSelection();
        State.Filter = FilterSpec.Empty;
        State.WallMs = 0;
        State.Scanning = false;
        State.SetStatus(status);
        State.SetStatusRight("");
        State.PendingViewRootPath = null;
        State.PendingSelectPath = null;
        _host.NotifyPaneTitle(this);

        _layout.Boxes.Clear();
        _hoverBoxIndex = -1;
        _pointerInCanvas = false;
        HideHoverTip();
        SetScanningUi(false, null);
        _emptyState.Visibility = Visibility.Visible;
        _host.NotifyPaneStatus(this);
        Canvas.Invalidate();
    }

    public string ComputeStatusAfterScan()
    {
        if (State.Result == null || State.View == null)
            return L10n.Get("就绪");
        ulong totalFiles = State.View.Count > 0 ? State.View.Data.GetNode(0).FileCount : 0;
        ulong totalDirs = State.View.Count > 0 ? State.View.Data.GetNode(0).DirCount + 1 : 0;
        string text =
            L10n.Fmt("{0} 个文件夹 · {1} 个文件 · 占用 {2} · 逻辑 {3} · 耗时 {4} 秒", Fmt.Count(totalDirs), Fmt.Count(totalFiles), Fmt.Human(State.View.TotalDisk), Fmt.Human(State.View.TotalSize), $"{State.WallMs / 1000.0:0.00}");
        if (State.View.IsFiltered)
            text += L10n.Fmt(" · 已过滤：{0}（匹配文件 {1} 个）", State.Filter.Expression, Fmt.Count(State.View.TotalFiles));
        return text;
    }

    // ==================== 增量监听 ====================

    private void StartWatcher()
    {
        StopWatcher();
        if (State.Result == null || State.View == null) return;
        string root = State.Result.RootPath;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
        FileSystemWatcher w = null;
        try
        {
            w = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                               NotifyFilters.Size | NotifyFilters.LastWrite | NotifyFilters.CreationTime,
                InternalBufferSize = 64 * 1024,
            };
            w.Created += (_, e) => EnqueueWatch(0, e.FullPath);
            w.Changed += (_, e) => EnqueueWatch(1, e.FullPath);
            w.Deleted += (_, e) => EnqueueWatch(2, e.FullPath);
            w.Renamed += (_, e) =>
            {
                EnqueueWatch(3, e.OldFullPath);
                EnqueueWatch(4, e.FullPath);
            };
            w.Error += (_, _) => { State.WatchOverflow = true; };
            State.Watcher = w;
            w.EnableRaisingEvents = true;
            if (!_watchTimer.IsEnabled) _watchTimer.Start();
        }
        catch
        {
            State.Watcher = null;
            if (w != null)
            {
                try { w.Dispose(); } catch { }
            }
        }
    }

    private void StopWatcher()
    {
        var w = State.Watcher;
        State.Watcher = null;
        if (w != null)
        {
            try
            {
                w.EnableRaisingEvents = false;
                w.Dispose();
            }
            catch
            {
                // ignore
            }
        }
        while (State.WatchQueue.TryDequeue(out _)) { }
        State.WatchOverflow = false;
        State.PendingFullRescan = false;
        if (_watchTimer != null && _watchTimer.IsEnabled) _watchTimer.Stop();
    }

    private void EnqueueWatch(byte kind, string path)
    {
        if (string.IsNullOrEmpty(path)) return;
        if (State.Watcher == null) return;
        State.WatchQueue.Enqueue(new WatchEvent(kind, path));
    }

    private void WatchTick()
    {
        if (_disposed) return;
        if (State.Watcher == null && !State.WatchOverflow)
        {
            _watchTimer.Stop();
            return;
        }
        try
        {
            if (State.WatchOverflow)
            {
                State.WatchOverflow = false;
                while (State.WatchQueue.TryDequeue(out _)) { }
                if (State.Scanning)
                {
                    State.PendingFullRescan = true;
                    return;
                }
                FullRescanInPlace();
                return;
            }
            if (State.WatchQueue.IsEmpty) return;
            ProcessWatchEvents();
        }
        catch (Exception ex)
        {
            CrashLog.Write("WatchTimer_Tick", ex);
        }
    }

    private void ProcessWatchEvents()
    {
        var affected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (State.WatchQueue.TryDequeue(out WatchEvent ev))
        {
            string p = ev.Path;
            if (string.IsNullOrEmpty(p)) continue;
            if (ev.Kind == 1 && Directory.Exists(p)) continue;
            affected.Add(p);
        }
        if (affected.Count == 0) return;
        ApplyIncrementalChanges(affected);
    }

    public void ApplyIncrementalChanges(IEnumerable<string> changedPaths)
    {
        if (changedPaths == null || State.Result == null || State.View == null) return;
        var data = State.Result;
        ulong cluster = data.Info.ClusterSize > 0 ? data.Info.ClusterSize : 4096;

        string viewRootPath = State.ViewRoot > 0 && State.ViewRoot < State.View.Count ? data.GetPath(State.ViewRoot) : null;
        string[] selPaths = CaptureSelectedPaths(data);

        var paths = new List<string>(changedPaths);
        paths.Sort((a, b) => a.Length.CompareTo(b.Length));
        var rescannedDirs = new List<string>();
        foreach (string path in paths)
        {
            string norm = path.TrimEnd('\\', '/');
            bool covered = false;
            for (int i = 0; i < rescannedDirs.Count; i++)
            {
                string d = rescannedDirs[i];
                if (norm.Equals(d, StringComparison.OrdinalIgnoreCase) ||
                    norm.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    covered = true;
                    break;
                }
            }
            if (covered) continue;

            if (Directory.Exists(path))
            {
                rescannedDirs.Add(norm);
                data.RescanDirectoryOrAncestor(path, cluster);
            }
            else if (File.Exists(path))
            {
                data.UpsertFileByPath(path, cluster);
            }
            else
            {
                data.ApplyPathChange(path, cluster);
            }
        }

        State.View.ApplyFilter(State.Filter);
        RestoreViewAndSelection(data, viewRootPath, selPaths);
        State.SetStatusComputed();
        State.LatestStatus = ComputeStatusAfterScan();
        RebuildLayout();
        UpdateNavButtons();
        UpdateStatusAfterScan();
    }

    public void FullRescanInPlace()
    {
        if (State.Result == null || State.View == null) return;
        var data = State.Result;
        ulong cluster = data.Info.ClusterSize > 0 ? data.Info.ClusterSize : 4096;
        string viewRootPath = State.ViewRoot > 0 && State.ViewRoot < State.View.Count ? data.GetPath(State.ViewRoot) : null;
        string[] selPaths = CaptureSelectedPaths(data);
        data.RescanRoot(cluster);
        State.View.ApplyFilter(State.Filter);
        RestoreViewAndSelection(data, viewRootPath, selPaths);
        State.SetStatusComputed();
        State.LatestStatus = ComputeStatusAfterScan();
        RebuildLayout();
        UpdateNavButtons();
        UpdateStatusAfterScan();
    }

    // 按路径记录当前全部选中项（主选项排在最前），用于数据变更后恢复多选状态
    private string[] CaptureSelectedPaths(MutableScanData data)
    {
        if (State.View == null) return Array.Empty<string>();
        var list = new List<string>();
        void AddPath(int n)
        {
            if (n < 0 || n >= State.View.Count) return;
            if ((data.GetNode(n).Flags & MutableScanData.FlagDeleted) != 0) return;
            string p = data.GetPath(n);
            if (!list.Contains(p)) list.Add(p);
        }
        AddPath(State.SelectedNode);
        foreach (int n in State.SelectedNodes) AddPath(n);
        return list.ToArray();
    }

    private void RestoreViewAndSelection(MutableScanData data, string viewRootPath, string[] selPaths)
    {
        int newRoot = 0;
        if (!string.IsNullOrEmpty(viewRootPath))
        {
            int mapped = data.FindNodeByPath(viewRootPath);
            if (mapped > 0 && mapped < State.View.Count && (State.Filter.IsEmpty || State.View.Excluded[mapped] == 0))
                newRoot = mapped;
        }
        if (newRoot != State.ViewRoot)
        {
            State.ViewRoot = newRoot;
            State.NavBack.Clear();
            State.NavForward.Clear();
        }
        ClearSelection();
        if (selPaths != null)
        {
            foreach (string p in selPaths)
            {
                if (string.IsNullOrEmpty(p)) continue;
                int mapped = data.FindNodeByPath(p);
                if (mapped >= 0 && mapped < State.View.Count && (State.Filter.IsEmpty || State.View.Excluded[mapped] == 0))
                {
                    State.SelectedNodes.Add(mapped);
                    if (State.SelectedNode < 0) State.SelectedNode = mapped;
                }
            }
            State.SelectionAnchor = State.SelectedNode;
        }
    }

    // ==================== 导航 / 状态 ====================

    private void NavigateTo(int node, bool pushBack)
    {
        if (State.View == null || node < 0 || node >= State.View.Count) return;
        if (node == State.ViewRoot) return;
        if (pushBack)
        {
            State.NavBack.Add(State.ViewRoot);
            State.NavForward.Clear();
        }
        ZoomSnapshot snap = CaptureZoomSnapshot();
        State.ViewRoot = node;
        ClearSelection();
        HideHoverTip();
        RebuildLayout();
        StartZoomAnimation(snap);
        UpdateNavButtons();
        UpdateStatusRightView();
        _host.NotifyPaneStatus(this);
    }

    private void GoBack()
    {
        if (State.NavBack.Count == 0 || State.View == null) return;
        int prev = State.NavBack[^1];
        State.NavBack.RemoveAt(State.NavBack.Count - 1);
        if (prev < 0 || prev >= State.View.Count) return;
        ZoomSnapshot snap = CaptureZoomSnapshot();
        State.NavForward.Add(State.ViewRoot);
        State.ViewRoot = prev;
        ClearSelection();
        HideHoverTip();
        RebuildLayout();
        StartZoomAnimation(snap);
        UpdateNavButtons();
        UpdateStatusRightView();
        _host.NotifyPaneStatus(this);
    }

    private void GoForward()
    {
        if (State.NavForward.Count == 0 || State.View == null) return;
        int next = State.NavForward[^1];
        State.NavForward.RemoveAt(State.NavForward.Count - 1);
        if (next < 0 || next >= State.View.Count) return;
        ZoomSnapshot snap = CaptureZoomSnapshot();
        State.NavBack.Add(State.ViewRoot);
        State.ViewRoot = next;
        ClearSelection();
        HideHoverTip();
        RebuildLayout();
        StartZoomAnimation(snap);
        UpdateNavButtons();
        UpdateStatusRightView();
        _host.NotifyPaneStatus(this);
    }

    private void GoUp()
    {
        if (State.View == null || State.ViewRoot == 0 || State.View.Count == 0) return;
        int parent = State.View.Data.GetNode(State.ViewRoot).Parent;
        if (parent >= 0) NavigateTo(parent, true);
    }

    private void UpdateNavButtons()
    {
        bool hasData = State.View != null && State.View.Count > 0;
        BackButton.IsEnabled = hasData && State.NavBack.Count > 0;
        ForwardButton.IsEnabled = hasData && State.NavForward.Count > 0;
        UpButton.IsEnabled = hasData && State.ViewRoot != 0;
        HomeButton.IsEnabled = hasData && State.ViewRoot != 0;
    }

    private void UpdateStatusRightView()
    {
        if (State.View == null || State.View.Count == 0) return;
        if (State.ViewRoot != 0 && State.ViewRoot < State.View.Count)
            State.SetStatusRight("当前视图：{0}（占根目录 {1}）", State.View.Data.GetName(State.ViewRoot), Fmt.Percent(State.View.Disk[State.ViewRoot], State.View.Disk[0]));
        else
            State.SetStatusRight("");
    }

    private void UpdateStatusAfterScan()
    {
        if (State.Result == null || State.View == null) return;
        State.SetStatusComputed();
        State.LatestStatus = ComputeStatusAfterScan();
        UpdateStatusRightView();
        _host.NotifyPaneStatus(this);
    }

    // ==================== 渲染 ====================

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

    private void RebuildLayout()
    {
        if (_disposed) return;
        if (_splitScaleHold) return;
        CancelZoomAnimation();
        if (State.View == null)
        {
            _hoverBoxIndex = -1;
            HideHoverTip();
            Canvas.Invalidate();
            return;
        }
        float w = (float)Canvas.ActualWidth;
        float h = (float)Canvas.ActualHeight;
        if (w < 8f || h < 8f)
        {
            // 尚未完成布局测量：不按占位尺寸建树，等 SizeChanged 后再重建，避免错误尺寸的布局被绘制出来
            Canvas.Invalidate();
            return;
        }
        _freeBytes = FreeSpaceApplicable ? GetFreeBytes() : 0;
        _layout.Build(State.View, State.ViewRoot, w, h, _freeBytes);
        _layoutW = w;
        _layoutH = h;
        if (ClickDetailMode && _clickDetailNode >= 0 && _clickDetailNode < State.View.Count)
        {
            // 点击模式：布局刷新后重新定位已钉住的详情
            _hoverBoxIndex = _layout.FindBoxForNode(_clickDetailNode);
            ShowPinnedDetail(_clickDetailNode);
        }
        else if (_pointerInCanvas && State.View.Count > 0 && !ClickDetailMode)
        {
            _hoverBoxIndex = _layout.HitTest((float)_hoverPos.X, (float)_hoverPos.Y);
            if (_hoverBoxIndex >= 0) UpdateHoverTip();
            else HideHoverTip();
        }
        else
        {
            _hoverBoxIndex = -1;
            HideHoverTip();
        }
        Canvas.Invalidate();
    }

    private void Canvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        LayoutDriveQuickPanel();
        if (State.View == null) return;
        if (_splitScaleHold)
        {
            Canvas.Invalidate();
            return;
        }
        _resizeTimer.Stop();
        _resizeTimer.Start();
    }

    private void Canvas_Draw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        try
        {
            Canvas_DrawCore(sender, args);
        }
        catch (Exception)
        {
        }
    }

    private void Canvas_DrawCore(CanvasControl sender, CanvasDrawEventArgs args)
    {
        _canvasDrawSeq++;
        _canvasRecreateAttempts = 0;
        if (_disposed) return;
        var ds = args.DrawingSession;
        var pal = _host.Palette ?? TreemapPalette.Create(_host.IsDarkTheme());
        float w = (float)sender.ActualWidth;
        float h = (float)sender.ActualHeight;
        ds.Clear(pal.CanvasBg);
        if (State.View == null) return;
        if (_splitScaleHold)
        {
            double intervalMs = 1000.0 / Math.Max(1, _host.RefreshFps);
            bool due = _splitRefreshDue || _splitRefreshWatch.Elapsed.TotalMilliseconds >= intervalMs;
            bool mismatch = w >= 8f && h >= 8f && (Math.Abs(w - _layoutW) > 0.5f || Math.Abs(h - _layoutH) > 0.5f);
            if (due && mismatch)
            {
                _freeBytes = FreeSpaceApplicable ? GetFreeBytes() : 0;
                _layout.Build(State.View, State.ViewRoot, w, h, _freeBytes);
                _layoutW = w;
                _layoutH = h;
                _hoverBoxIndex = -1;
                _splitRefreshDue = false;
                _splitRefreshWatch.Restart();
                mismatch = false;
            }
            if (mismatch)
            {
                float lw = _layoutW;
                float lh = _layoutH;
                var heldBoxes = _layout.Boxes;
                if (lw < 8f || lh < 8f || heldBoxes.Count == 0) return;
                EnsureFormats();
                ds.Transform = Matrix3x2.CreateScale(w / lw, h / lh);
                for (int i = 0; i < heldBoxes.Count; i++)
                {
                    DrawBox(ds, heldBoxes[i], pal);
                }
                ds.Transform = Matrix3x2.Identity;
                return;
            }
        }
        // 画布尺寸与布局尺寸不一致（分屏/缩放过程中）时立即按当前尺寸重建，避免旧尺寸的布局出现空隙或溢出
        if (w >= 8f && h >= 8f && (Math.Abs(w - _layoutW) > 0.5f || Math.Abs(h - _layoutH) > 0.5f))
        {
            _freeBytes = FreeSpaceApplicable ? GetFreeBytes() : 0;
            _layout.Build(State.View, State.ViewRoot, w, h, _freeBytes);
            _layoutW = w;
            _layoutH = h;
            _hoverBoxIndex = -1;
        }
        if (_layout.Boxes.Count == 0)
        {
            DrawCenterMessage(ds, State.Scanning ? L10n.Get("正在扫描…") : L10n.Get("当前视图没有可显示的占用项"), w, h, pal);
            return;
        }
        EnsureFormats();
        var boxes = _layout.Boxes;
        if (_zoomMode != ZoomMode.None)
        {
            DrawZoomFrame(ds, pal, boxes);
            return;
        }
        for (int i = 0; i < boxes.Count; i++)
        {
            DrawBox(ds, boxes[i], pal);
        }
        if (State.SelectedNodes.Count > 0 || State.SelectedNode >= 0)
        {
            int primary = State.SelectedNode;
            foreach (int n in State.SelectedNodes)
            {
                if (n == primary) continue;
                int si = _layout.FindBoxForNode(n);
                if (si >= 0) DrawHighlight(ds, boxes[si], pal.SelectBorder, 2f, 0);
            }
            if (primary >= 0)
            {
                int si = _layout.FindBoxForNode(primary);
                if (si >= 0) DrawHighlight(ds, boxes[si], pal.SelectBorder, 2.5f, 0);
            }
        }
        if (_hoverBoxIndex >= 0 && _hoverBoxIndex < boxes.Count)
        {
            var hb = boxes[_hoverBoxIndex];
            DrawHighlight(ds, hb, pal.HoverBorder, 2f, 0x1E);
        }
    }

    private void DrawBox(CanvasDrawingSession ds, in TreemapBox b, TreemapPalette pal)
    {
        DrawBoxRect(ds, b, new Rect(b.X, b.Y, b.W, b.H), pal, 255, true);
    }

    private static Color MulAlpha(Color c, byte alpha)
    {
        if (alpha == 255) return c;
        if (alpha == 0) return Color.FromArgb(0, c.R, c.G, c.B);
        return Color.FromArgb((byte)(c.A * alpha / 255), c.R, c.G, c.B);
    }

    private void DrawBoxRect(CanvasDrawingSession ds, in TreemapBox b, Rect rect, TreemapPalette pal, byte alpha, bool labels, ulong? freeBytesOverride = null)
    {
        if (rect.Width < 0.5 || rect.Height < 0.5 || alpha == 0) return;
        var view = State.View;
        if (b.Kind == TreemapLayout.FreeSpaceKind)
        {
            ds.FillRectangle(rect, MulAlpha(pal.FreeSpaceFill, alpha));
            if (rect.Width >= 2f && rect.Height >= 2f)
                ds.DrawRectangle(rect, MulAlpha(pal.FreeStroke, alpha), 1f);
            if (labels && rect.Width >= 90f && rect.Height >= 22f)
            {
                string label = L10n.Get("剩余空间") + "  " + Fmt.Human(freeBytesOverride ?? _freeBytes);
                var tr = new Rect(rect.X + 6, rect.Y, Math.Max(0, rect.Width - 12), rect.Height);
                ds.DrawText(label, tr, MulAlpha(pal.FreeLabel, alpha), _fmtFolderHeader);
            }
            return;
        }
        if (b.Kind == 1)
        {
            var accents = pal.FolderAccents;
            Color accent = accents[b.Depth % accents.Length];
            ds.FillRectangle(rect, MulAlpha(pal.FolderFill, alpha));
            float headerH = b.HeaderH > 0f && b.H > 0f ? (float)Math.Min(rect.Height, b.HeaderH * (rect.Height / b.H)) : b.HeaderH;
            if (b.HasHeader == 1 && headerH >= 2f && rect.Height >= headerH)
            {
                var hr = new Rect(rect.X, rect.Y, rect.Width, headerH);
                byte ha = (byte)(pal.Dark ? 0x66 : 0x40);
                ds.FillRectangle(hr, MulAlpha(accent, (byte)(ha * alpha / 255)));
                if (labels && headerH >= 12f)
                {
                    string name = view.Data.GetName(b.Node);
                    string label = rect.Width >= 150f ? name + "   " + Fmt.Human(view.Disk[b.Node]) : name;
                    var tr = new Rect(rect.X + 6, rect.Y, Math.Max(0, rect.Width - 12), headerH);
                    ds.DrawText(label, tr, MulAlpha(pal.HeaderText, alpha), _fmtFolderHeader);
                }
            }
            float thickness = rect.Width > 80f ? 1.3f : 1f;
            byte ba = (byte)(pal.Dark ? 0xB0 : 0x90);
            ds.DrawRectangle(rect, MulAlpha(accent, (byte)(ba * alpha / 255)), thickness);
        }
        else
        {
            Color fill = pal.CategoryColors[b.Category % pal.CategoryColors.Length];
            ds.FillRectangle(rect, MulAlpha(fill, alpha));
            if (labels && rect.Width >= 64f && rect.Height >= 18f)
            {
                string name = view.Data.GetName(b.Node);
                var tr = new Rect(rect.X + 4, rect.Y, rect.Width - 8, rect.Height);
                ds.DrawText(name, tr, MulAlpha(pal.FileLabel, alpha), _fmtFileLabel);
            }
            if (rect.Width >= 3f && rect.Height >= 3f)
            {
                ds.DrawRectangle(rect, MulAlpha(pal.TileStroke, alpha), 1f);
            }
        }
    }

    private ZoomSnapshot CaptureZoomSnapshot()
    {
        var snap = new ZoomSnapshot
        {
            Boxes = new List<TreemapBox>(_layout.Boxes.Count),
            Rects = new Dictionary<int, Rect>(_layout.Boxes.Count),
            W = _layoutW,
            H = _layoutH,
            Root = State.ViewRoot,
            FreeBytes = _freeBytes,
        };
        for (int i = 0; i < _layout.Boxes.Count; i++)
        {
            TreemapBox b = _layout.Boxes[i];
            snap.Boxes.Add(b);
            if (b.Node >= 0) snap.Rects[b.Node] = new Rect(b.X, b.Y, b.W, b.H);
        }
        return snap;
    }

    private static bool IsStrictDescendant(ScanView view, int node, int ancestor)
    {
        int p = view.Data.GetNode(node).Parent;
        int guard = 0;
        while (p >= 0 && guard++ < 512)
        {
            if (p == ancestor) return true;
            p = view.Data.GetNode(p).Parent;
        }
        return false;
    }

    private Rect FindOldAnchorRect(ZoomSnapshot snap, ScanView view, int newRoot)
    {
        int p = newRoot;
        int guard = 0;
        while (p >= 0 && guard++ < 512)
        {
            if (snap.Rects.TryGetValue(p, out Rect r)) return r;
            if (p == snap.Root) break;
            p = view.Data.GetNode(p).Parent;
        }
        return _zoomOldViewport;
    }

    private Rect FindNewAnchorRect(ScanView view, int oldRoot)
    {
        var rects = new Dictionary<int, Rect>(_layout.Boxes.Count);
        for (int i = 0; i < _layout.Boxes.Count; i++)
        {
            TreemapBox b = _layout.Boxes[i];
            if (b.Node >= 0) rects[b.Node] = new Rect(b.X, b.Y, b.W, b.H);
        }
        int p = oldRoot;
        int guard = 0;
        while (p >= 0 && guard++ < 512)
        {
            if (rects.TryGetValue(p, out Rect r)) return r;
            if (p == State.ViewRoot) break;
            p = view.Data.GetNode(p).Parent;
        }
        return new Rect(0, 0, _layoutW, _layoutH);
    }

    private void StartZoomAnimation(ZoomSnapshot snap)
    {
        if (snap == null || snap.Boxes.Count == 0 || _layout.Boxes.Count == 0) return;
        if (snap.W < 8f || snap.H < 8f || _layoutW < 8f || _layoutH < 8f) return;
        var view = State.View;
        int newRoot = State.ViewRoot;
        if (view == null || newRoot == snap.Root) return;
        _zoomOldBoxes = snap.Boxes;
        _zoomOldViewport = new Rect(0, 0, snap.W, snap.H);
        _zoomOldFreeBytes = snap.FreeBytes;
        if (IsStrictDescendant(view, newRoot, snap.Root))
        {
            // 进入子文件夹：新视图从旧视图中该文件夹的方框放大铺满视口
            _zoomMode = ZoomMode.In;
            _zoomAnchor = FindOldAnchorRect(snap, view, newRoot);
        }
        else if (IsStrictDescendant(view, snap.Root, newRoot))
        {
            // 退出到父文件夹：旧视图缩回新视图（父视图）中该文件夹的方框
            _zoomMode = ZoomMode.Out;
            _zoomAnchor = FindNewAnchorRect(view, snap.Root);
        }
        else
        {
            _zoomMode = ZoomMode.Fade;
            _zoomAnchor = _zoomOldViewport;
        }
        _zoomWatch.Restart();
        if (_zoomTimer == null)
        {
            _zoomTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            _zoomTimer.Tick += (_, _) =>
            {
                if (_zoomMode == ZoomMode.None)
                {
                    _zoomTimer.Stop();
                    return;
                }
                if (_zoomWatch.Elapsed.TotalMilliseconds >= ZoomDurationMs)
                {
                    StopZoomAnimation();
                }
                Canvas.Invalidate();
            };
        }
        _zoomTimer.Start();
        Canvas.Invalidate();
    }

    private void StopZoomAnimation()
    {
        _zoomMode = ZoomMode.None;
        _zoomTimer?.Stop();
        _zoomOldBoxes.Clear();
        _zoomAnchor = default;
        _zoomOldViewport = default;
    }

    private void CancelZoomAnimation()
    {
        if (_zoomMode == ZoomMode.None) return;
        StopZoomAnimation();
    }

    private double ZoomDurationMs => _zoomMode == ZoomMode.Out ? ZoomAnimOutMs : ZoomAnimInMs;

    // 进入与退出共用对称的强 S 形缓动 (0.85, 0, 0.15, 1)：更大加速度/减速度，
    // 加速段更短、中段高速行程更长、末段减速收得更快，仍保留起步与落位的缓入缓出
    private static double ZoomEase(double p)
    {
        return CubicBezierEase(p, 0.85, 0.0, 0.15, 1.0);
    }

    private static double CubicBezierEase(double x, double x1, double y1, double x2, double y2)
    {
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        double lo = 0, hi = 1, s = x;
        for (int i = 0; i < 24; i++)
        {
            s = (lo + hi) * 0.5;
            double bx = 3 * (1 - s) * (1 - s) * s * x1 + 3 * (1 - s) * s * s * x2 + s * s * s;
            if (bx < x) lo = s; else hi = s;
        }
        return 3 * (1 - s) * (1 - s) * s * y1 + 3 * (1 - s) * s * s * y2 + s * s * s;
    }

    private static Rect LerpRect(Rect a, Rect b, double t)
    {
        double x = a.X + (b.X - a.X) * t;
        double y = a.Y + (b.Y - a.Y) * t;
        double w = a.Width + (b.Width - a.Width) * t;
        double h = a.Height + (b.Height - a.Height) * t;
        return new Rect(x, y, Math.Max(0, w), Math.Max(0, h));
    }

    private static Rect MapRect(Rect src, Rect from, Rect to)
    {
        double sx = from.Width > 0.01 ? to.Width / from.Width : 1;
        double sy = from.Height > 0.01 ? to.Height / from.Height : 1;
        return new Rect(to.X + (src.X - from.X) * sx, to.Y + (src.Y - from.Y) * sy,
            Math.Max(0, src.Width * sx), Math.Max(0, src.Height * sy));
    }

    private void DrawOldZoomBoxes(CanvasDrawingSession ds, TreemapPalette pal, Rect to, byte alpha, bool labels)
    {
        if (alpha == 0) return;
        for (int i = 0; i < _zoomOldBoxes.Count; i++)
        {
            TreemapBox ob = _zoomOldBoxes[i];
            Rect r = MapRect(new Rect(ob.X, ob.Y, ob.W, ob.H), _zoomOldViewport, to);
            DrawBoxRect(ds, ob, r, pal, alpha, labels, _zoomOldFreeBytes);
        }
    }

    private void DrawZoomFrame(CanvasDrawingSession ds, TreemapPalette pal, List<TreemapBox> boxes)
    {
        double p = Math.Clamp(_zoomWatch.Elapsed.TotalMilliseconds / ZoomDurationMs, 0, 1);
        double ease = ZoomEase(p);
        Rect newViewport = new Rect(0, 0, _layoutW, _layoutH);
        if (_zoomMode == ZoomMode.In)
        {
            byte oldAlpha = (byte)Math.Round(255 * (1 - ease));
            DrawOldZoomBoxes(ds, pal, _zoomOldViewport, oldAlpha, true);
            Rect cur = LerpRect(_zoomAnchor, newViewport, ease);
            for (int i = 0; i < boxes.Count; i++)
            {
                TreemapBox nb = boxes[i];
                Rect r = MapRect(new Rect(nb.X, nb.Y, nb.W, nb.H), newViewport, cur);
                DrawBoxRect(ds, nb, r, pal, 255, ease > 0.6);
            }
            return;
        }
        if (_zoomMode == ZoomMode.Out)
        {
            byte newAlpha = (byte)Math.Round(255 * ease);
            if (newAlpha > 0)
            {
                for (int i = 0; i < boxes.Count; i++)
                {
                    TreemapBox nb = boxes[i];
                    DrawBoxRect(ds, nb, new Rect(nb.X, nb.Y, nb.W, nb.H), pal, newAlpha, true);
                }
            }
            Rect cur = LerpRect(_zoomOldViewport, _zoomAnchor, ease);
            byte oldAlpha = p > 0.85 ? (byte)Math.Round(255 * Math.Max(0, (1 - p) / 0.15)) : (byte)255;
            DrawOldZoomBoxes(ds, pal, cur, oldAlpha, true);
            return;
        }
        byte fadeOld = (byte)Math.Round(255 * (1 - ease));
        DrawOldZoomBoxes(ds, pal, _zoomOldViewport, fadeOld, true);
        byte fadeNew = (byte)Math.Round(255 * ease);
        if (fadeNew > 0)
        {
            for (int i = 0; i < boxes.Count; i++)
            {
                TreemapBox nb = boxes[i];
                DrawBoxRect(ds, nb, new Rect(nb.X, nb.Y, nb.W, nb.H), pal, fadeNew, true);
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

    // ==================== 悬停详情 ====================

    private void FillHoverTip(int node)
    {
        var view = State.View;
        if (view == null || node < 0 || node >= view.Count) return;
        var n = view.Data.GetNode(node);
        bool isDir = n.IsDir;
        string name = view.Data.GetName(node);
        string path = view.Data.GetPath(node);
        if (isDir)
        {
            _tipKind.Text = L10n.Get("文件夹");
            _tipExtra.Text = L10n.Fmt("包含 {0} 个文件 · {1} 个子文件夹", Fmt.Count(view.Files[node]), Fmt.Count(n.DirCount));
        }
        else
        {
            byte cat = FileCategories.Of(name);
            int dot = name.LastIndexOf('.');
            string ext = dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..].ToUpperInvariant() : L10n.Get("无扩展名");
            _tipKind.Text = L10n.Fmt("文件 · {0} · {1}", FileCategories.DisplayName(cat), ext);
            int parent = n.Parent;
            string parentName = parent >= 0 && parent < view.Count ? view.Data.GetName(parent) : string.Empty;
            _tipExtra.Text = L10n.Fmt("位于 {0} · 实际分配 {1} 字节", parentName, Fmt.Count(view.Disk[node]));
        }
        _tipName.Text = name;
        _tipPath.Text = path;
        _tipDisk.Text = $"{Fmt.Human(view.Disk[node])}（{Fmt.Count(view.Disk[node])} B）";
        _tipLogical.Text = $"{Fmt.Human(view.Size[node])}（{Fmt.Count(view.Size[node])} B）";
        ulong viewTotal = view.Disk[State.ViewRoot];
        ulong rootTotal = view.Disk[0];
        _tipShare.Text = Fmt.Percent(view.Disk[node], viewTotal);
        _tipShareRoot.Text = Fmt.Percent(view.Disk[node], rootTotal);
        _tipShareBar.Value = viewTotal > 0 ? Math.Min(100.0, view.Disk[node] * 100.0 / viewTotal) : 0;
        _tipModified.Text = FormatUnixTime(n.Modified);
        _tipCreated.Text = FormatUnixTime(n.Created);
        _tipAccessed.Text = FormatUnixTime(n.Accessed);
    }

    private static string FormatUnixTime(ulong unixSeconds)
    {
        if (unixSeconds == 0 || unixSeconds > 253402300799UL) return "—";
        try
        {
            return DateTimeOffset.FromUnixTimeSeconds((long)unixSeconds).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        }
        catch
        {
            return "—";
        }
    }

    private void PlaceHoverTip()
    {
        if (HoverTip.Visibility != Visibility.Visible) return;
        const double gap = 16;
        const double edge = 6;
        // 悬浮面板挂载在主窗口级浮层上：坐标换算到主窗口，限制范围为整个主窗口而非当前子容器
        var layer = _host.HoverTipHost;
        double cw = layer.ActualWidth;
        double ch = layer.ActualHeight;
        double tw = double.IsNaN(HoverTip.Width) ? 372 : HoverTip.Width;
        double th = _hoverTipHeight > 0 ? _hoverTipHeight : HoverTip.ActualHeight;
        double px = _hoverPos.X;
        double py = _hoverPos.Y;
        try
        {
            Point lp = Canvas.TransformToVisual(layer).TransformPoint(new Point(px, py));
            px = lp.X;
            py = lp.Y;
        }
        catch
        {
        }
        if (cw < 8 || ch < 8)
        {
            cw = Canvas.ActualWidth;
            ch = Canvas.ActualHeight;
        }
        double minX = edge;
        double minY = edge;
        double maxX = Math.Max(minX, cw - tw - edge);
        double maxY = Math.Max(minY, ch - th - edge);

        ReadOnlySpan<(int dx, int dy)> dirs = new[] { (1, 1), (1, -1), (-1, 1), (-1, -1) };
        double x = 0;
        double y = 0;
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
                placed = true;
                break;
            }
        }
        if (!placed)
        {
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
            x = bd.dx > 0 ? px + gap : px - gap - tw;
            y = bd.dy > 0 ? py + gap : py - gap - th;
            x = Math.Clamp(x, minX, maxX);
            y = Math.Clamp(y, minY, maxY);
        }
        Microsoft.UI.Xaml.Controls.Canvas.SetLeft(HoverTip, x);
        Microsoft.UI.Xaml.Controls.Canvas.SetTop(HoverTip, y);
    }

    private void HideHoverTip()
    {
        HoverTip.Visibility = Visibility.Collapsed;
        _hoverTipNode = -1;
        _hoverTipHeight = 0;
        _clickDetailNode = -1;
    }

    private void UpdateHoverTip()
    {
        if (_hoverBoxIndex < 0 || _hoverBoxIndex >= _layout.Boxes.Count || State.View == null)
        {
            HideHoverTip();
            return;
        }
        int node = _layout.Boxes[_hoverBoxIndex].Node;
        if (node < 0 || node >= State.View.Count)
        {
            HideHoverTip();
            return;
        }
        FillHoverTip(node);
        HoverTip.Visibility = Visibility.Visible;
        if (_hoverTipNode != node || _hoverTipHeight <= 0)
        {
            _hoverTipNode = node;
            HoverTip.UpdateLayout();
            double th = HoverTip.ActualHeight;
            if (th <= 0) th = HoverTip.DesiredSize.Height;
            if (th > 0) _hoverTipHeight = th;
        }
        else if (HoverTip.ActualHeight > 0 && Math.Abs(HoverTip.ActualHeight - _hoverTipHeight) > 0.5)
        {
            _hoverTipHeight = HoverTip.ActualHeight;
        }
        PlaceHoverTip();
    }

    /// <summary>点击模式下显示指定节点的详情，并固定其高度与位置。</summary>
    private void ShowPinnedDetail(int node)
    {
        if (node < 0 || node >= State.View.Count)
        {
            HideHoverTip();
            return;
        }
        FillHoverTip(node);
        HoverTip.Visibility = Visibility.Visible;
        if (_hoverTipNode != node || _hoverTipHeight <= 0)
        {
            _hoverTipNode = node;
            HoverTip.UpdateLayout();
            double th = HoverTip.ActualHeight;
            if (th <= 0) th = HoverTip.DesiredSize.Height;
            if (th > 0) _hoverTipHeight = th;
        }
        PlaceHoverTip();
    }

    /// <summary>点击模式下由外部点击触发：关闭当前已钉住的详情浮窗。</summary>
    internal void DismissPinnedDetail()
    {
        if (!ClickDetailMode || (_clickDetailNode < 0 && HoverTip.Visibility != Visibility.Visible)) return;
        HideHoverTip();
        Canvas.Invalidate();
    }

    /// <summary>设置里切换详情显示方式后调用：清掉当前详情，按新模式重建。</summary>
    internal void ApplyDetailMode()
    {
        _clickDetailNode = -1;
        _hoverBoxIndex = -1;
        HideHoverTip();
        Canvas.Invalidate();
    }

    /// <summary>设置里切换剩余空间显示后调用：立即重新布局。</summary>
    internal void ApplyFreeSpaceOption()
    {
        _hoverBoxIndex = -1;
        HideHoverTip();
        RebuildLayout();
    }

    private void Canvas_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        var pt = e.GetCurrentPoint(Canvas).Position;
        _hoverPos = pt;
        _pointerInCanvas = true;
        if (State.View == null || State.View.Count == 0) return;
        int idx = _layout.HitTest((float)pt.X, (float)pt.Y);

        if (ClickDetailMode)
        {
            // 点击模式：详情不随悬停变化；仅维护高亮索引，不动详情浮层
            if (idx != _hoverBoxIndex)
            {
                _hoverBoxIndex = idx;
                Canvas.Invalidate();
            }
            return;
        }

        if (idx != _hoverBoxIndex)
        {
            _hoverBoxIndex = idx;
            UpdateHoverTip();
            Canvas.Invalidate();
        }
        else if (idx >= 0 && HoverTip.Visibility == Visibility.Visible)
        {
            PlaceHoverTip();
        }
    }

    private void Canvas_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _pointerInCanvas = false;
        if (ClickDetailMode)
        {
            // 点击模式下详情是被“钉住”的，指针移出画布不隐藏；只清高亮
            if (_hoverBoxIndex != -1)
            {
                _hoverBoxIndex = -1;
                Canvas.Invalidate();
            }
            return;
        }
        if (_hoverBoxIndex != -1)
        {
            _hoverBoxIndex = -1;
            HideHoverTip();
            Canvas.Invalidate();
        }
    }

    private void Canvas_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (State.View == null || State.View.Count == 0) return;
        var cp = e.GetCurrentPoint(Canvas);
        if (!cp.Properties.IsLeftButtonPressed) return;
        // 点击树图后把键盘焦点交给画布，以便接收文件操作快捷键
        Canvas.Focus(FocusState.Pointer);
        int idx = _layout.HitTest((float)cp.Position.X, (float)cp.Position.Y);
        int node = idx >= 0 ? _layout.Boxes[idx].Node : -1;
        bool ctrl = (e.KeyModifiers & VirtualKeyModifiers.Control) != 0;
        bool shift = (e.KeyModifiers & VirtualKeyModifiers.Shift) != 0;

        if (ClickDetailMode)
        {
            // 点击模式：左键点击方块显示并钉住其详情，点击空白隐藏
            _hoverPos = cp.Position;
            if (node < 0 || node >= State.View.Count)
            {
                _clickDetailNode = -1;
                HideHoverTip();
            }
            else
            {
                _clickDetailNode = node;
                ShowPinnedDetail(node);
            }
            Canvas.Invalidate();
        }

        if (node < 0)
        {
            if (!ctrl && !shift)
            {
                ClearSelection();
                Canvas.Invalidate();
            }
            return;
        }

        if (shift)
        {
            int anchor = State.SelectionAnchor >= 0 ? State.SelectionAnchor : State.SelectedNode;
            int ai = anchor >= 0 ? _layout.FindBoxForNode(anchor) : -1;
            if (ai < 0)
            {
                SetSingleSelection(node);
                return;
            }
            int lo = Math.Min(ai, idx), hi = Math.Max(ai, idx);
            var picked = new HashSet<int>();
            if (State.SelectedNodes.Contains(anchor)) picked.Add(anchor);
            for (int i = lo; i <= hi; i++)
            {
                int n = _layout.Boxes[i].Node;
                if (n < 0 || n >= State.View.Count || State.View.Excluded[n] != 0) continue;
                picked.Add(n);
            }
            // 去掉被已选中文件夹包含的子项，避免同一分支同时选中（操作时会重复处理）
            var remove = new List<int>();
            foreach (int n in picked)
            {
                for (int p = State.View.Data.GetNode(n).Parent; p >= 0; p = State.View.Data.GetNode(p).Parent)
                {
                    if (picked.Contains(p)) { remove.Add(n); break; }
                }
            }
            foreach (int n in remove) picked.Remove(n);
            if (picked.Count == 0)
            {
                SetSingleSelection(node);
                return;
            }
            State.SelectedNodes.Clear();
            foreach (int n in picked) State.SelectedNodes.Add(n);
            State.SelectedNode = picked.Contains(node) ? node : (picked.Contains(anchor) ? anchor : FirstSelectionNode());
            // 锚点保持不变，便于继续按住 Shift 调整范围
            Canvas.Invalidate();
            return;
        }

        if (ctrl)
        {
            if (State.SelectedNodes.Contains(node))
            {
                State.SelectedNodes.Remove(node);
                if (State.SelectedNode == node) State.SelectedNode = FirstSelectionNode();
                if (State.SelectionAnchor == node) State.SelectionAnchor = State.SelectedNode;
            }
            else
            {
                int anc = FirstSelectedAncestor(node);
                if (anc >= 0)
                {
                    // 祖先文件夹已选中时不再单独加入其后代
                    State.SelectedNode = anc;
                    State.SelectionAnchor = anc;
                }
                else
                {
                    RemoveSelectedDescendants(node);
                    State.SelectedNodes.Add(node);
                    State.SelectedNode = node;
                    State.SelectionAnchor = node;
                }
            }
            Canvas.Invalidate();
            return;
        }

        SetSingleSelection(node);
    }

    // 画布键盘快捷键：Ctrl+X 剪切 / Ctrl+C 复制 / Ctrl+V 粘贴 / F2 重命名 / Delete 删除（与右键菜单一致）。
    // 由 MainWindow 在窗口根节点统一接收 KeyDown 后分发给当前活动面板，不依赖 CanvasControl 是否持有键盘焦点。
    internal bool HandleShortcut(VirtualKey key, bool ctrl)
    {
        if (_disposed || State.View == null || State.View.Count == 0) return false;
        int sel = State.SelectedNode;
        bool hasSel = sel >= 0 && sel < State.View.Count;
        int[] opNodes = GetEffectiveSelectedNodes();
        switch (key)
        {
            case VirtualKey.X when ctrl:
                if (opNodes.Length > 0) { CutNodes(opNodes); return true; }
                break;
            case VirtualKey.C when ctrl:
                if (opNodes.Length > 0) { CopyNodesToClipboard(opNodes); return true; }
                break;
            case VirtualKey.V when ctrl:
                return PasteIntoCurrentDirectory();
            case VirtualKey.F2:
                if (hasSel) { RenameNode(sel); return true; }
                break;
            case VirtualKey.Delete:
                if (opNodes.Length > 0) { DeleteNodes(opNodes); return true; }
                break;
        }
        return false;
    }

    private void Canvas_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if (State.View == null || State.View.Count == 0) return;
        var pt = e.GetPosition(Canvas);
        int idx = _layout.HitTest((float)pt.X, (float)pt.Y);
        if (idx < 0) return;
        int node = _layout.Boxes[idx].Node;
        if (node == TreemapLayout.FreeSpaceNode) return; // 剩余空间占位不可交互
        if (State.View.Data.GetNode(node).IsDir)
        {
            NavigateTo(node, true);
        }
        else
        {
            SetSingleSelection(node);
            OpenSelectedInExplorer();
        }
    }

    private void Canvas_RightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (State.View == null || State.View.Count == 0) return;
        Canvas.Focus(FocusState.Pointer);
        var pt = e.GetPosition(Canvas);
        int idx = _layout.HitTest((float)pt.X, (float)pt.Y);
        if (idx < 0) return;
        int node = _layout.Boxes[idx].Node;
        if (node == TreemapLayout.FreeSpaceNode) return; // 剩余空间占位不可交互
        if (State.SelectedNodes.Contains(node))
        {
            // 右键点在已有多选范围内：保留多选，仅把主选项切到该节点
            State.SelectedNode = node;
            State.SelectionAnchor = node;
            Canvas.Invalidate();
        }
        else
        {
            SetSingleSelection(node);
        }
        bool isDir = State.View.Data.GetNode(node).IsDir;
        string shellPath = State.View.Data.GetPath(node);
        ShellContextMenu.TryGetCursorPos(out int sx, out int sy);
        var flyout = BuildNodeContextMenu(node, isDir, shellPath, sx, sy);
        flyout.ShowAt(Canvas, new FlyoutShowOptions { Position = pt });
    }

    private void ClearSelection()
    {
        State.SelectedNode = -1;
        State.SelectedNodes.Clear();
        State.SelectionAnchor = -1;
    }

    private void SetSingleSelection(int node, bool invalidate = true)
    {
        State.SelectedNodes.Clear();
        State.SelectedNode = -1;
        State.SelectionAnchor = -1;
        if (State.View != null && node >= 0 && node < State.View.Count && State.View.Excluded[node] == 0)
        {
            State.SelectedNode = node;
            State.SelectedNodes.Add(node);
            State.SelectionAnchor = node;
        }
        if (invalidate) Canvas.Invalidate();
    }

    private int FirstSelectionNode()
    {
        foreach (int n in State.SelectedNodes) return n;
        return -1;
    }

    // 过滤条件变化 / 实时扫描数据增长后，剔除已隐藏或越界的选中项
    private void PruneSelection()
    {
        if (State.View == null)
        {
            ClearSelection();
            return;
        }
        var view = State.View;
        State.SelectedNodes.RemoveWhere(n => n < 0 || n >= view.Count || view.Excluded[n] != 0);
        if (State.SelectedNode < 0 || State.SelectedNode >= view.Count ||
            view.Excluded[State.SelectedNode] != 0 || !State.SelectedNodes.Contains(State.SelectedNode))
        {
            State.SelectedNode = FirstSelectionNode();
        }
        if (State.SelectionAnchor < 0 || State.SelectionAnchor >= view.Count ||
            view.Excluded[State.SelectionAnchor] != 0 || !State.SelectedNodes.Contains(State.SelectionAnchor))
        {
            State.SelectionAnchor = State.SelectedNode;
        }
    }

    private int FirstSelectedAncestor(int node)
    {
        if (State.View == null) return -1;
        var data = State.View.Data;
        for (int p = data.GetNode(node).Parent; p >= 0; p = data.GetNode(p).Parent)
            if (State.SelectedNodes.Contains(p)) return p;
        return -1;
    }

    private void RemoveSelectedDescendants(int node)
    {
        if (State.View == null) return;
        var data = State.View.Data;
        var stack = new Stack<int>();
        for (int c = data.GetNode(node).FirstChild; c >= 0; c = data.GetNode(c).NextSibling) stack.Push(c);
        while (stack.Count > 0)
        {
            int n = stack.Pop();
            State.SelectedNodes.Remove(n);
            for (int c = data.GetNode(n).FirstChild; c >= 0; c = data.GetNode(c).NextSibling) stack.Push(c);
        }
    }

    // 实际执行文件操作的节点集合：去掉被已选中文件夹包含的后代，避免重复处理同一分支
    private int[] GetEffectiveSelectedNodes()
    {
        if (State.View == null) return Array.Empty<int>();
        var list = new List<int>();
        foreach (int n in State.SelectedNodes)
        {
            if (n < 0 || n >= State.View.Count) continue;
            bool covered = false;
            for (int p = State.View.Data.GetNode(n).Parent; p >= 0; p = State.View.Data.GetNode(p).Parent)
            {
                if (State.SelectedNodes.Contains(p)) { covered = true; break; }
            }
            if (!covered) list.Add(n);
        }
        if (list.Count == 0 && State.SelectedNode >= 0 && State.SelectedNode < State.View.Count)
            list.Add(State.SelectedNode);
        return list.ToArray();
    }

    // ==================== 右键菜单 / 文件操作 ====================

    private Flyout BuildNodeContextMenu(int node, bool isDir, string shellPath, int screenX, int screenY)
    {
        var flyout = new Flyout { Placement = FlyoutPlacementMode.BottomEdgeAlignedLeft };
        if (_host.RootResources.TryGetValue("NodeContextFlyoutPresenterStyle", out object styleObj) &&
            styleObj is Style presenterStyle)
            flyout.FlyoutPresenterStyle = presenterStyle;

        var dividerStyle = (Style)_host.RootResources["CtxMenuDividerStyle"];
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
        var panel = new StackPanel();

        var topRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(6, 4, 6, 4),
        };
        void AddQuick(string glyph, string label, string tip, Action action)
        {
            var content = new StackPanel { Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            content.Children.Add(new FontIcon { Glyph = glyph, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new TextBlock { Text = label, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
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
        int[] opNodes = GetEffectiveSelectedNodes();
        if (opNodes.Length == 0) opNodes = new[] { node };
        bool single = opNodes.Length == 1;
        AddQuick("\uE8C6", L10n.Get("剪切"), single ? L10n.Get("剪切") : L10n.Fmt("剪切选中的 {0} 项", opNodes.Length), () => CutNodes(opNodes));
        AddQuick("\uE8C8", L10n.Get("复制"), single ? L10n.Get("复制") : L10n.Fmt("复制选中的 {0} 项", opNodes.Length), () => CopyNodesToClipboard(opNodes));
        if (isDir && FileClipboard.HasFiles())
            AddQuick("\uE77F", L10n.Get("粘贴"), L10n.Get("粘贴到此文件夹"), () => PasteIntoNode(node));
        if (single) AddQuick("\uE8AC", L10n.Get("重命名"), L10n.Get("重命名"), () => RenameNode(node));
        AddQuick("\uE74D", L10n.Get("删除"), single ? L10n.Get("删除到回收站") : L10n.Fmt("删除选中的 {0} 项到回收站", opNodes.Length), () => DeleteNodes(opNodes));
        panel.Children.Add(topRow);
        panel.Children.Add(new Border { Style = dividerStyle });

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
        if (isDir && single) AddRow("\uE8A3", L10n.Get("放大查看"), () => NavigateTo(node, true));
        AddRow("\uE838", isDir ? L10n.Get("在资源管理器中打开") : L10n.Get("在资源管理器中显示"), () => OpenSelectedInExplorer());
        AddRow("\uE8C8", L10n.Get("复制路径"), () => CopyNodePaths(opNodes));
        panel.Children.Add(new Border { Style = dividerStyle });
        AddRow("\uE712", L10n.Get("显示更多选项"), () => ShowShellContextMenu(shellPath, screenX, screenY));

        flyout.Content = panel;
        return flyout;
    }

    private void ShowShellContextMenu(string path, int screenX, int screenY)
    {
        IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_host);
        _host.DispatcherQueue.TryEnqueue(async () =>
        {
            await Task.Delay(80);
            try
            {
                bool ok = ShellContextMenu.Show(hwnd, path, screenX, screenY);
                if (!ok)
                    _host.ShowMessage(L10n.Get("无法打开系统右键菜单"), L10n.Get("该项目可能已被移动、删除或无法访问。"), InfoBarSeverity.Warning);
            }
            catch (Exception ex)
            {
                _host.ShowMessage(L10n.Get("无法打开系统右键菜单"), ex.Message, InfoBarSeverity.Warning);
            }
        });
    }

    private void OpenSelectedInExplorer()
    {
        if (State.View == null || State.SelectedNode < 0 || State.SelectedNode >= State.View.Count) return;
        string path = State.View.Data.GetPath(State.SelectedNode);
        bool isDir = State.View.Data.GetNode(State.SelectedNode).IsDir;
        try
        {
            var psi = new ProcessStartInfo { FileName = "explorer.exe", UseShellExecute = false };
            psi.Arguments = isDir ? $"\"{path}\"" : $"/select,\"{path}\"";
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            _host.ShowMessage(L10n.Get("无法打开资源管理器"), ex.Message, InfoBarSeverity.Warning);
        }
    }

    private void CopyNodePaths(int[] nodes)
    {
        if (State.View == null || nodes == null || nodes.Length == 0) return;
        var paths = new List<string>();
        foreach (int n in nodes)
        {
            if (n < 0 || n >= State.View.Count) continue;
            paths.Add(State.View.Data.GetPath(n));
        }
        if (paths.Count == 0) return;
        try
        {
            var dp = new DataPackage();
            dp.SetText(string.Join("\r\n", paths));
            Clipboard.SetContent(dp);
            if (paths.Count == 1) State.SetStatusRight("已复制路径");
            else State.SetStatusRight("已复制 {0} 个路径", paths.Count);
            _host.NotifyPaneStatus(this);
        }
        catch
        {
            // clipboard busy: ignore
        }
    }

    private void CutNodes(int[] nodes)
    {
        if (State.View == null || nodes == null || nodes.Length == 0) return;
        var paths = new List<string>();
        string firstName = null;
        foreach (int n in nodes)
        {
            if (n < 0 || n >= State.View.Count) continue;
            paths.Add(State.View.Data.GetPath(n));
            if (firstName == null) firstName = State.View.Data.GetName(n);
        }
        if (paths.Count == 0) return;
        try
        {
            FileClipboard.SetFiles(paths.ToArray(), move: true);
            if (paths.Count == 1) State.SetStatusRight("已剪切：{0}", firstName);
            else State.SetStatusRight("已剪切 {0} 个项目", paths.Count);
            _host.NotifyPaneStatus(this);
        }
        catch (Exception ex)
        {
            _host.ShowMessage(L10n.Get("无法剪切"), ex.Message, InfoBarSeverity.Warning);
        }
    }

    private void CopyNodesToClipboard(int[] nodes)
    {
        if (State.View == null || nodes == null || nodes.Length == 0) return;
        var paths = new List<string>();
        string firstName = null;
        foreach (int n in nodes)
        {
            if (n < 0 || n >= State.View.Count) continue;
            paths.Add(State.View.Data.GetPath(n));
            if (firstName == null) firstName = State.View.Data.GetName(n);
        }
        if (paths.Count == 0) return;
        try
        {
            FileClipboard.SetFiles(paths.ToArray(), move: false);
            if (paths.Count == 1) State.SetStatusRight("已复制：{0}", firstName);
            else State.SetStatusRight("已复制 {0} 个项目", paths.Count);
            _host.NotifyPaneStatus(this);
        }
        catch (Exception ex)
        {
            _host.ShowMessage(L10n.Get("无法复制"), ex.Message, InfoBarSeverity.Warning);
        }
    }

    // 快捷键粘贴：只有单选且选中的是文件夹时才粘贴进该文件夹；
    // 单选文件、多选（无论文件夹还是文件）或无选中时什么也不做。
    private bool PasteIntoCurrentDirectory()
    {
        if (State.View == null || State.View.Count == 0) return false;
        if (State.SelectedNodes.Count > 1) return false;
        int[] eff = GetEffectiveSelectedNodes();
        if (eff.Length != 1) return false;
        int sel = eff[0];
        if (sel < 0 || sel >= State.View.Count || !State.View.Data.GetNode(sel).IsDir) return false;
        PasteIntoNode(sel);
        return true;
    }

    private void PasteIntoNode(int node)
    {
        if (State.View == null || node < 0 || node >= State.View.Count) return;
        if (!State.View.Data.GetNode(node).IsDir) return;
        PasteIntoDir(State.View.Data.GetPath(node));
    }

    private async void PasteIntoDir(string destDir)
    {
        if (_disposed) return;
        if (!FileClipboard.TryGetFiles(out string[] sources, out bool move) || sources.Length == 0)
        {
            _host.ShowMessage(L10n.Get("无法粘贴"), L10n.Get("剪贴板中没有可粘贴的文件或文件夹。"), InfoBarSeverity.Warning);
            return;
        }
        State.SetStatus("正在粘贴...");
        _host.NotifyPaneStatus(this);
        try
        {
            PasteResult res = await Task.Run(() => FileOperations.Paste(sources, destDir, move));
            if (_disposed) return;
            if (move && res.Done > 0 && res.Errors.Count == 0)
                FileClipboard.Clear();
            if (res.Done == 0 && res.Errors.Count > 0)
            {
                _host.ShowMessage(L10n.Get("粘贴失败"), res.Errors[0], InfoBarSeverity.Error);
                return;
            }
            string summary = L10n.Fmt("{0}了 {1} 个项目到 {2}", move ? L10n.Get("移动") : L10n.Get("复制"), res.Done, destDir);
            if (res.Errors.Count > 0)
                summary += L10n.Fmt("；{0} 个失败：{1}", res.Errors.Count, res.Errors[0]);
            var changed = new List<string>(res.Destinations);
            if (move) changed.AddRange(sources);
            RefreshAfterFileOperation(L10n.Get("粘贴完成"), summary, changed.ToArray(),
                res.Errors.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            _host.ShowMessage(L10n.Get("粘贴失败"), ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void RenameNode(int node)
    {
        if (State.View == null || node < 0 || node >= State.View.Count) return;
        string path = State.View.Data.GetPath(node);
        string oldName = State.View.Data.GetName(node);
        bool isDir = State.View.Data.GetNode(node).IsDir;
        string parent = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(parent)) return;

        var box = new TextBox { Text = oldName, PlaceholderText = L10n.Get("输入新名称") };
        var errorText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Foreground = new SolidColorBrush(Color.FromArgb(255, 196, 43, 28)),
        };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(box);
        panel.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            XamlRoot = _host.HostRoot.XamlRoot,
            Title = L10n.Get("重命名"),
            Content = panel,
            PrimaryButtonText = L10n.Get("确定"),
            CloseButtonText = L10n.Get("取消"),
            DefaultButton = ContentDialogButton.Primary,
        };
        int selLen = isDir ? oldName.Length : Path.GetFileNameWithoutExtension(oldName).Length;
        dialog.Opened += (_, _) =>
        {
            box.Focus(FocusState.Programmatic);
            box.Select(0, Math.Max(0, Math.Min(selLen, box.Text.Length)));
        };
        string newName = null;
        dialog.PrimaryButtonClick += (_, args) =>
        {
            string candidate = (box.Text ?? string.Empty).Trim();
            if (!FileOperations.IsValidFileName(candidate))
            {
                args.Cancel = true;
                errorText.Text = L10n.Get("名称无效：不能为空，且不能包含 \\ / : * ? \" < > | 等字符。");
                errorText.Visibility = Visibility.Visible;
                return;
            }
            if (string.Equals(candidate, oldName, StringComparison.Ordinal))
            {
                newName = null;
                return;
            }
            string target = Path.Combine(parent, candidate);
            if (!string.Equals(target, path, StringComparison.OrdinalIgnoreCase) &&
                (File.Exists(target) || Directory.Exists(target)))
            {
                args.Cancel = true;
                errorText.Text = L10n.Get("已存在同名文件或文件夹。");
                errorText.Visibility = Visibility.Visible;
                return;
            }
            newName = candidate;
        };

        ContentDialogResult result = await dialog.ShowAsync();
        if (_disposed) return;
        if (result != ContentDialogResult.Primary || newName == null) return;
        try
        {
            string finalName = newName;
            await Task.Run(() => FileOperations.Rename(path, finalName));
            if (_disposed) return;
            RefreshAfterFileOperation(L10n.Get("重命名完成"), L10n.Fmt("已将“{0}”重命名为“{1}”", oldName, newName),
                new[] { path, Path.Combine(parent, finalName) });
        }
        catch (Exception ex)
        {
            _host.ShowMessage(L10n.Get("重命名失败"), ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void DeleteNodes(int[] nodes)
    {
        if (State.View == null || nodes == null || nodes.Length == 0) return;
        var targets = new List<(string Path, string Name)>();
        foreach (int n in nodes)
        {
            if (n < 0 || n >= State.View.Count) continue;
            targets.Add((State.View.Data.GetPath(n), State.View.Data.GetName(n)));
        }
        if (targets.Count == 0) return;
        string content;
        if (targets.Count == 1)
        {
            content = L10n.Fmt("确定要将“{0}”移到回收站吗？", targets[0].Name);
        }
        else
        {
            var lines = new List<string> { L10n.Fmt("确定要将选中的 {0} 个项目移到回收站吗？", targets.Count) };
            int shown = Math.Min(targets.Count, 5);
            for (int i = 0; i < shown; i++) lines.Add("• " + targets[i].Name);
            if (targets.Count > shown) lines.Add(L10n.Fmt("… 等共 {0} 项", targets.Count));
            content = string.Join("\n", lines);
        }
        var dialog = new ContentDialog
        {
            XamlRoot = _host.HostRoot.XamlRoot,
            Title = L10n.Get("删除"),
            Content = content,
            PrimaryButtonText = L10n.Get("删除"),
            CloseButtonText = L10n.Get("取消"),
            DefaultButton = ContentDialogButton.Close,
        };
        ContentDialogResult result = await dialog.ShowAsync();
        if (_disposed) return;
        if (result != ContentDialogResult.Primary) return;
        try
        {
            int done = 0;
            var errors = new List<string>();
            var changed = new List<string>();
            await Task.Run(() =>
            {
                foreach (var t in targets)
                {
                    try
                    {
                        FileOperations.DeleteToRecycleBin(t.Path);
                        done++;
                        changed.Add(t.Path);
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{t.Name}: {ex.Message}");
                    }
                }
            });
            if (_disposed) return;
            if (done == 0)
            {
                _host.ShowMessage(L10n.Get("删除失败"), errors.Count > 0 ? errors[0] : L10n.Get("未能删除任何项目"), InfoBarSeverity.Error);
                return;
            }
            string msg = targets.Count == 1
                ? L10n.Fmt("已将“{0}”移到回收站", targets[0].Name)
                : L10n.Fmt("已将 {0} 个项目移到回收站", done);
            if (errors.Count > 0) msg += L10n.Fmt("；{0} 个失败：{1}", errors.Count, errors[0]);
            RefreshAfterFileOperation(L10n.Get("已删除"), msg, changed.ToArray(),
                errors.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            _host.ShowMessage(L10n.Get("删除失败"), ex.Message, InfoBarSeverity.Error);
        }
    }

    private void RefreshAfterFileOperation(string title, string message, string[] changedPaths = null,
        InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        if (_disposed) return;
        if (State.Result != null && State.View != null && State.Watcher != null && !State.Scanning &&
            changedPaths != null && changedPaths.Length > 0)
        {
            ApplyIncrementalChanges(changedPaths);
            _host.ShowMessage(title, message, severity);
            return;
        }
        string root = State.RootPath;
        if (State.View != null && State.View.Count > 0)
        {
            if (State.ViewRoot > 0 && State.ViewRoot < State.View.Count)
                State.PendingViewRootPath = State.View.Data.GetPath(State.ViewRoot);
            if (State.SelectedNode >= 0 && State.SelectedNode < State.View.Count)
                State.PendingSelectPath = State.View.Data.GetPath(State.SelectedNode);
        }
        if (!State.Scanning && !string.IsNullOrEmpty(root) && Directory.Exists(root))
            StartScan(root);
        _host.ShowMessage(title, message, severity);
    }

    // ==================== 释放 ====================

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _filterTimer.Stop();
            _resizeTimer.Stop();
            _watchTimer.Stop();
            _canvasWatchTimer.Stop();
            CancelZoomAnimation();
            StopPollTimer();
            StopWatcher();
            if (State.Session != null)
            {
                State.Session.Cancel();
                State.Session.Dispose();
                State.Session = null;
            }
            State.Live?.Dispose();
            State.Live = null;
            State.Result?.Dispose();
            State.Result = null;
            State.View = null;
            Canvas.RemoveFromVisualTree();
            if (HoverTip.Parent is Panel tipParent) tipParent.Children.Remove(HoverTip);
        }
        catch
        {
            // shutting down
        }
    }
}
