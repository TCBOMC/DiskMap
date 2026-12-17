using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using DiskMap.Models;
using DiskMap.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage.Pickers;
using Windows.System;

namespace DiskMap;

public sealed partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly List<DriveInfo> _drives = new();
    private DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _filterTimer;
    private readonly DispatcherTimer _resizeTimer;
    private readonly TreemapLayout _layout = new();
    private ScanSession _session;
    private ScanResult _result;
    private LiveScanData _live;
    private ScanView _view;
    private FilterSpec _filter = FilterSpec.Empty;
    private Stopwatch _wallWatch;
    private double _wallMs;
    private bool _scanning;
    private int _viewRoot;
    private readonly List<int> _navBack = new();
    private readonly List<int> _crumbNodes = new();
    private int _selectedNode = -1;
    private uint _scanThreads;
    private int _refreshFps;
    private bool _initialized;
    private bool _syncingDrive;

    public MainWindow()
    {
        InitializeComponent();
        _settings = AppSettings.Load();
        RootGrid.RequestedTheme = _settings.Theme == 1 ? ElementTheme.Light
            : _settings.Theme == 2 ? ElementTheme.Dark : ElementTheme.Default;
        _scanThreads = (uint)Math.Clamp(_settings.Threads, 0, 64);
        _refreshFps = Math.Clamp(_settings.RefreshFps <= 0 ? 10 : _settings.RefreshFps, 1, 60);
        _palette = TreemapPalette.Create(IsDarkTheme());
        ConfigureWindow();
        SetupDrives();
        UpdateLegend();
        UpdateThreadMenuChecks();
        UpdateFpsMenuChecks();
        UpdateThemeMenuChecks();

        RootGrid.ActualThemeChanged += RootGrid_ActualThemeChanged;
        RootGrid.Loaded += RootGrid_Loaded;
        Closed += MainWindow_Closed;

        _filterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _filterTimer.Tick += FilterTimer_Tick;
        _resizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(70) };
        _resizeTimer.Tick += ResizeTimer_Tick;

        PathBox.Text = string.IsNullOrWhiteSpace(_settings.LastPath) ? DefaultPath() : _settings.LastPath;
        FilterBox.Text = _settings.LastFilter ?? string.Empty;
        StatusRight.Text = ThreadStatusText();
    }

    private string ThreadStatusText()
    {
        string t = _scanThreads == 0 ? "线程 自动" : $"线程 {_scanThreads}";
        return _scanning || _viewRoot == 0 ? $"{t} · {_refreshFps} fps" : t;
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
            if (Directory.Exists("D:\\")) return "D:\\";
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
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    _drives.Add(d);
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
        var names = new List<string>();
        foreach (var d in _drives)
        {
            try
            {
                ulong free = (ulong)Math.Max(0L, d.AvailableFreeSpace);
                names.Add($"{d.Name.TrimEnd('\\')}  ·  空闲 {Fmt.Human(free)}");
            }
            catch
            {
                names.Add(d.Name);
            }
        }
        DriveCombo.ItemsSource = names;

        DriveQuickPanel.Children.Clear();
        int shown = 0;
        foreach (var d in _drives)
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || shown >= 4) continue;
                ulong free = (ulong)Math.Max(0L, d.AvailableFreeSpace);
                ulong total = (ulong)Math.Max(0L, d.TotalSize);
                var btn = new Button
                {
                    Content = $"{d.Name.TrimEnd('\\')}  ·  {Fmt.Human(total - free)} / {Fmt.Human(total)}",
                    Tag = d.Name,
                };
                btn.Click += QuickDrive_Click;
                DriveQuickPanel.Children.Add(btn);
                shown++;
            }
            catch
            {
                // skip drive
            }
        }
    }

    private void QuickDrive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string path)
        {
            PathBox.Text = path;
            SyncDriveComboWithPath();
            StartScan(path);
        }
    }

    private void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        SyncDriveComboWithPath();
        if (!string.IsNullOrWhiteSpace(App.StartupPath))
        {
            PathBox.Text = App.StartupPath;
            SyncDriveComboWithPath();
            string path = App.StartupPath;
            DispatcherQueue.TryEnqueue(() => StartScan(path));
        }
    }

    private bool IsDarkTheme() => RootGrid.ActualTheme == ElementTheme.Dark;

    private void RootGrid_ActualThemeChanged(FrameworkElement sender, object args)
    {
        _palette = TreemapPalette.Create(IsDarkTheme());
        UpdateLegend();
        TreemapCanvas.Invalidate();
    }

    private static Brush ThemeBrush(string key)
    {
        try
        {
            if (Application.Current.Resources[key] is Brush b) return b;
        }
        catch
        {
        }
        return new SolidColorBrush(Windows.UI.Color.FromArgb(255, 128, 128, 128));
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
                Text = FileCategories.Names[c],
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = fg,
            });
            LegendPanel.Children.Add(sp);
        }
    }

    private void SyncDriveComboWithPath()
    {
        string root = ScanSession.NormalizeRoot(PathBox.Text ?? string.Empty);
        int idx = -1;
        for (int i = 0; i < _drives.Count; i++)
        {
            if (string.Equals(ScanSession.NormalizeRoot(_drives[i].Name), root, StringComparison.OrdinalIgnoreCase))
            {
                idx = i;
                break;
            }
        }
        _syncingDrive = true;
        DriveCombo.SelectedIndex = idx;
        _syncingDrive = false;
    }

    private void DriveCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingDrive) return;
        int idx = DriveCombo.SelectedIndex;
        if (idx >= 0 && idx < _drives.Count)
        {
            PathBox.Text = _drives[idx].Name;
        }
    }

    private void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        MessageBar.Title = title;
        MessageBar.Message = message;
        MessageBar.Severity = severity;
        MessageBar.IsOpen = true;
        MessageBar.Visibility = Visibility.Visible;
    }

    private void HideMessage()
    {
        MessageBar.IsOpen = false;
        MessageBar.Visibility = Visibility.Collapsed;
    }

    private void PathBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            StartScan(PathBox.Text);
        }
    }

    private void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        StartScan(PathBox.Text);
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_session != null)
        {
            _session.Cancel();
            CancelButton.IsEnabled = false;
            StatusText.Text = "正在取消扫描...";
        }
    }

    private async void BrowseButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var picker = new FolderPicker();
            picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var folder = await picker.PickSingleFolderAsync();
            if (folder != null)
            {
                PathBox.Text = folder.Path;
                SyncDriveComboWithPath();
            }
        }
        catch (Exception ex)
        {
            ShowMessage("无法选择文件夹", ex.Message, InfoBarSeverity.Warning);
        }
    }

    private void FilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_view == null || _scanning) return;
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

    private void FilterTimer_Tick(object sender, object e)
    {
        _filterTimer.Stop();
        ApplyFilterNow();
    }

    private void ApplyFilterNow()
    {
        _filterTimer.Stop();
        if (_view == null || _scanning || _view.Count == 0) return;
        var spec = FilterSpec.Parse(FilterBox.Text ?? string.Empty);
        if (spec.Expression == _filter.Expression) return;
        _filter = spec;
        _view.ApplyFilter(_filter);
        if (_viewRoot >= _view.Count || _view.Excluded[_viewRoot] != 0)
        {
            _viewRoot = 0;
            _navBack.Clear();
        }
        if (_selectedNode >= 0 && (_selectedNode >= _view.Count || _view.Excluded[_selectedNode] != 0))
        {
            _selectedNode = -1;
            DetailsPane.Visibility = Visibility.Collapsed;
        }
        RebuildLayout();
        UpdateBreadcrumb();
        UpdateNavButtons();
        if (_selectedNode >= 0) FillItemDetails(_selectedNode);
        UpdateStatusAfterScan();
        _settings.LastFilter = FilterBox.Text ?? string.Empty;
        _settings.Save();
    }

    private void StopPolling()
    {
        if (_pollTimer != null)
        {
            _pollTimer.Stop();
            _pollTimer = null;
        }
    }

    private void StartScan(string rawPath)
    {
        if (_scanning) return;
        string root = ScanSession.NormalizeRoot(rawPath ?? string.Empty);
        if (root.Length == 0)
        {
            ShowMessage("无法扫描", "请输入要扫描的磁盘或文件夹路径。", InfoBarSeverity.Warning);
            return;
        }
        if (!Directory.Exists(root))
        {
            ShowMessage("无法扫描", $"找不到目录：{root}", InfoBarSeverity.Error);
            return;
        }
        HideMessage();
        _filterTimer.Stop();
        _resizeTimer.Stop();
        StopPolling();
        if (_session != null)
        {
            _session.Dispose();
            _session = null;
        }
        DisposeScanData();

        PathBox.Text = root;
        SyncDriveComboWithPath();
        _settings.LastPath = root;
        _settings.Save();

        ScanSession session;
        try
        {
            session = ScanSession.Start(root, _scanThreads);
        }
        catch (Exception ex)
        {
            ShowMessage("无法扫描", ex.Message, InfoBarSeverity.Error);
            return;
        }
        _session = session;
        _scanning = true;
        _wallWatch = Stopwatch.StartNew();
        _live = new LiveScanData();
        _filter = FilterSpec.Parse(FilterBox.Text ?? string.Empty);
        _view = new ScanView();
        _view.BeginLive(_live, _filter, 1024);
        _viewRoot = 0;
        _navBack.Clear();
        _crumbNodes.Clear();
        _selectedNode = -1;
        _hoverBoxIndex = -1;
        PathBar.ItemsSource = null;
        DetailsPane.Visibility = Visibility.Collapsed;
        SetScanningUi(true, root);
        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000.0 / _refreshFps) };
        _pollTimer.Tick += PollTimer_Tick;
        _pollTimer.Start();
    }

    private void DisposeScanData()
    {
        if (_result != null)
        {
            _result.Dispose();
            _result = null;
        }
        if (_live != null)
        {
            _live.Dispose();
            _live = null;
        }
        _view = null;
        _layout.Boxes.Clear();
        _viewRoot = 0;
        _navBack.Clear();
        _crumbNodes.Clear();
        _selectedNode = -1;
        _hoverBoxIndex = -1;
        _filter = FilterSpec.Empty;
        PathBar.ItemsSource = null;
        DetailsPane.Visibility = Visibility.Collapsed;
    }

    private void AbortScanState(string status)
    {
        if (_session != null)
        {
            _session.Dispose();
            _session = null;
        }
        if (_live != null)
        {
            _live.Dispose();
            _live = null;
        }
        _view = null;
        _result = null;
        _layout.Boxes.Clear();
        _viewRoot = 0;
        _navBack.Clear();
        _crumbNodes.Clear();
        _selectedNode = -1;
        _hoverBoxIndex = -1;
        PathBar.ItemsSource = null;
        DetailsPane.Visibility = Visibility.Collapsed;
        _scanning = false;
        SetScanningUi(false, null);
        EmptyState.Visibility = Visibility.Visible;
        StatusText.Text = status;
        StatusRight.Text = ThreadStatusText();
        TreemapCanvas.Invalidate();
    }

    private void SetScanningUi(bool scanning, string root)
    {
        ScanButton.IsEnabled = !scanning;
        CancelButton.IsEnabled = true;
        CancelButton.Visibility = scanning ? Visibility.Visible : Visibility.Collapsed;
        DriveCombo.IsEnabled = !scanning;
        PathBox.IsEnabled = !scanning;
        BrowseButton.IsEnabled = !scanning;
        FilterBox.IsEnabled = !scanning;
        if (scanning)
        {
            EmptyState.Visibility = Visibility.Collapsed;
            StatusText.Text = $"正在扫描 {root} ...";
            StatusRight.Text = ThreadStatusText();
            BackButton.IsEnabled = false;
            UpButton.IsEnabled = false;
            HomeButton.IsEnabled = false;
            TreemapCanvas.Invalidate();
        }
        else
        {
            EmptyState.Visibility = _view == null ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void PollTimer_Tick(object sender, object e)
    {
        try
        {
            PollTimerTickCore();
        }
        catch (Exception ex)
        {
            StopPolling();
            CrashLog.Write("PollTimer_Tick", ex);
            AbortScanState("扫描失败");
            ShowMessage("扫描后处理失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private void PollTimerTickCore()
    {
        if (_session == null)
        {
            StopPolling();
            return;
        }
        string currentRoot = _session.Root;
        DmProgress p;
        try
        {
            p = _session.Poll();
        }
        catch
        {
            StopPolling();
            AbortScanState("就绪");
            return;
        }
        if (p.State == DmNative.StateRunning)
        {
            if (_live != null && _view != null && _session.RefreshLive(_live) && _live.Count > _view.Count)
            {
                _view.SyncLive();
                if (_view.Count > 0)
                {
                    if (_viewRoot >= _view.Count || _view.Excluded[_viewRoot] != 0)
                    {
                        _viewRoot = 0;
                        _navBack.Clear();
                    }
                    if (_selectedNode >= _view.Count || (_selectedNode >= 0 && _view.Excluded[_selectedNode] != 0))
                    {
                        _selectedNode = -1;
                        DetailsPane.Visibility = Visibility.Collapsed;
                    }
                    RebuildLayout();
                    UpdateBreadcrumb();
                    UpdateNavButtons();
                    if (_selectedNode >= 0) FillItemDetails(_selectedNode);
                    UpdateStatusRightView();
                }
            }
            StatusText.Text = $"正在扫描 {currentRoot} · 文件夹 {Fmt.Count(p.Dirs)} · 文件 {Fmt.Count(p.Files)} · 占用 {Fmt.Human(p.Disk)} · {p.ElapsedMs / 1000.0:0.0} 秒";
            return;
        }
        StopPolling();
        _wallWatch?.Stop();
        if (p.State == DmNative.StateCancelled)
        {
            AbortScanState("已取消扫描");
            return;
        }
        if (p.State == DmNative.StateError)
        {
            AbortScanState("就绪");
            ShowMessage("扫描失败", p.ErrorCode == 1 ? "路径无效或不是文件夹：" + currentRoot : "扫描线程启动失败。", InfoBarSeverity.Error);
            return;
        }

        string keepRootPath = _view != null && _view.Count > 0 && _viewRoot >= 0 && _viewRoot < _view.Count ? _view.Data.GetPath(_viewRoot) : null;
        bool hadSelection = _view != null && _selectedNode >= 0 && _selectedNode < _view.Count;
        string keepSelPath = hadSelection ? _view.Data.GetPath(_selectedNode) : null;

        ScanResult result = _session.TakeResult();
        _session.Dispose();
        _session = null;
        if (result == null)
        {
            AbortScanState("扫描失败");
            ShowMessage("扫描失败", "无法读取扫描结果。", InfoBarSeverity.Error);
            return;
        }
        if (_live != null)
        {
            _live.Dispose();
            _live = null;
        }
        _result = result;
        _wallMs = _wallWatch != null ? _wallWatch.Elapsed.TotalMilliseconds : 0;
        _scanning = false;
        _view = new ScanView(result);
        _filter = FilterSpec.Parse(FilterBox.Text ?? string.Empty);
        if (!_filter.IsEmpty) _view.ApplyFilter(_filter);
        _viewRoot = 0;
        if (!string.IsNullOrEmpty(keepRootPath))
        {
            int mapped = result.FindNodeByPath(keepRootPath);
            if (mapped > 0 && mapped < _view.Count && (_filter.IsEmpty || _view.Excluded[mapped] == 0)) _viewRoot = mapped;
        }
        _selectedNode = -1;
        if (hadSelection && !string.IsNullOrEmpty(keepSelPath))
        {
            int m = result.FindNodeByPath(keepSelPath);
            if (m >= 0 && m < _view.Count && (_filter.IsEmpty || _view.Excluded[m] == 0)) _selectedNode = m;
        }
        _navBack.Clear();
        _hoverBoxIndex = -1;
        SetScanningUi(false, null);
        RebuildLayout();
        UpdateBreadcrumb();
        UpdateNavButtons();
        if (_selectedNode >= 0 && DetailsPane.Visibility == Visibility.Visible) FillItemDetails(_selectedNode);
        else
        {
            _selectedNode = -1;
            DetailsPane.Visibility = Visibility.Collapsed;
        }
        UpdateStatusAfterScan();
        _settings.LastFilter = FilterBox.Text ?? string.Empty;
        _settings.Save();
    }

    private void RebuildLayout()
    {
        if (_view == null)
        {
            TreemapCanvas.Invalidate();
            return;
        }
        float w = (float)TreemapCanvas.ActualWidth;
        float h = (float)TreemapCanvas.ActualHeight;
        if (w < 8f || h < 8f)
        {
            w = 900f;
            h = 560f;
        }
        _layout.Build(_view, _viewRoot, w, h);
        _hoverBoxIndex = -1;
        TreemapCanvas.Invalidate();
    }

    private void TreemapCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_view == null) return;
        _resizeTimer.Stop();
        _resizeTimer.Start();
    }

    private void ResizeTimer_Tick(object sender, object e)
    {
        _resizeTimer.Stop();
        if (_view != null) RebuildLayout();
    }

    private void NavigateTo(int node, bool pushBack)
    {
        if (_view == null || node < 0 || node >= _view.Count) return;
        if (node == _viewRoot) return;
        if (pushBack) _navBack.Add(_viewRoot);
        _viewRoot = node;
        _selectedNode = -1;
        DetailsPane.Visibility = Visibility.Collapsed;
        RebuildLayout();
        UpdateBreadcrumb();
        UpdateNavButtons();
        UpdateStatusRightView();
    }

    private void GoBack()
    {
        if (_navBack.Count == 0 || _view == null) return;
        int prev = _navBack[^1];
        _navBack.RemoveAt(_navBack.Count - 1);
        if (prev < 0 || prev >= _view.Count) return;
        _viewRoot = prev;
        _selectedNode = -1;
        DetailsPane.Visibility = Visibility.Collapsed;
        RebuildLayout();
        UpdateBreadcrumb();
        UpdateNavButtons();
        UpdateStatusRightView();
    }

    private void GoUp()
    {
        if (_view == null || _viewRoot == 0 || _view.Count == 0) return;
        int parent = _view.Data.GetNode(_viewRoot).Parent;
        if (parent >= 0) NavigateTo(parent, true);
    }

    private void BackButton_Click(object sender, RoutedEventArgs e) => GoBack();

    private void UpButton_Click(object sender, RoutedEventArgs e) => GoUp();

    private void HomeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_view != null && _viewRoot != 0) NavigateTo(0, true);
    }

    private void UpdateNavButtons()
    {
        bool hasData = _view != null && _view.Count > 0;
        BackButton.IsEnabled = hasData && _navBack.Count > 0;
        UpButton.IsEnabled = hasData && _viewRoot != 0;
        HomeButton.IsEnabled = hasData && _viewRoot != 0;
    }

    private void UpdateStatusRightView()
    {
        if (_view == null || _view.Count == 0) return;
        if (_viewRoot != 0 && _viewRoot < _view.Count)
            StatusRight.Text = $"当前视图：{_view.Data.GetName(_viewRoot)}（占根目录 {Fmt.Percent(_view.Disk[_viewRoot], _view.Disk[0])}）";
        else
            StatusRight.Text = ThreadStatusText();
    }

    private void UpdateBreadcrumb()
    {
        if (_view == null || _view.Count == 0 || _viewRoot < 0 || _viewRoot >= _view.Count)
        {
            PathBar.ItemsSource = null;
            _crumbNodes.Clear();
            return;
        }
        var chain = new List<int>();
        int cur = _viewRoot;
        int guard = 0;
        while (cur >= 0 && guard++ < 4096)
        {
            chain.Add(cur);
            if (cur == 0) break;
            cur = _view.Data.GetNode(cur).Parent;
        }
        chain.Reverse();
        _crumbNodes.Clear();
        var labels = new List<string>(chain.Count);
        foreach (int n in chain)
        {
            _crumbNodes.Add(n);
            labels.Add(_view.Data.GetName(n));
        }
        PathBar.ItemsSource = labels;
    }

    private void PathBar_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        int idx = args.Index;
        if (idx >= 0 && idx < _crumbNodes.Count) NavigateTo(_crumbNodes[idx], true);
    }

    private void HideDetailsPane()
    {
        _selectedNode = -1;
        DetailsPane.Visibility = Visibility.Collapsed;
        TreemapCanvas.Invalidate();
    }

    private void SelectNode(int node)
    {
        if (_view == null || node < 0 || node >= _view.Count)
        {
            HideDetailsPane();
            return;
        }
        _selectedNode = node;
        DetailsPane.Visibility = Visibility.Visible;
        FillItemDetails(node);
        TreemapCanvas.Invalidate();
    }

    private void FillItemDetails(int node)
    {
        if (_view == null || node < 0 || node >= _view.Count) return;
        var n = _view.Data.GetNode(node);
        bool isDir = n.IsDir;
        string name = _view.Data.GetName(node);
        string path = _view.Data.GetPath(node);
        if (isDir)
        {
            ItemKind.Text = "文件夹";
            ItemExtra.Text = $"包含 {Fmt.Count(_view.Files[node])} 个文件 · {Fmt.Count(n.DirCount)} 个子文件夹";
            OpenItemText.Text = "在资源管理器中打开";
            ZoomItemButton.Visibility = node != _viewRoot ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            byte cat = FileCategories.Of(name);
            int dot = name.LastIndexOf('.');
            string ext = dot >= 0 && dot < name.Length - 1 ? name[(dot + 1)..].ToUpperInvariant() : "无扩展名";
            ItemKind.Text = $"文件 · {FileCategories.DisplayName(cat)} · {ext}";
            int parent = n.Parent;
            string parentName = parent >= 0 && parent < _view.Count ? _view.Data.GetName(parent) : string.Empty;
            ItemExtra.Text = $"位于 {parentName} · 实际分配 {Fmt.Count(_view.Disk[node])} 字节";
            OpenItemText.Text = "在资源管理器中显示";
            ZoomItemButton.Visibility = Visibility.Collapsed;
        }
        ItemName.Text = name;
        ItemPath.Text = path;
        ItemDisk.Text = $"{Fmt.Human(_view.Disk[node])}（{Fmt.Count(_view.Disk[node])} B）";
        ItemLogical.Text = $"{Fmt.Human(_view.Size[node])}（{Fmt.Count(_view.Size[node])} B）";
        ulong viewTotal = _view.Disk[_viewRoot];
        ulong rootTotal = _view.Disk[0];
        ItemShare.Text = Fmt.Percent(_view.Disk[node], viewTotal);
        ItemShareRoot.Text = Fmt.Percent(_view.Disk[node], rootTotal);
        ItemShareBar.Value = viewTotal > 0 ? Math.Min(100.0, _view.Disk[node] * 100.0 / viewTotal) : 0;
    }

    private void UpdateStatusAfterScan()
    {
        if (_result == null || _view == null) return;
        string text = $"{Fmt.Count(_result.Info.TotalDirs)} 个文件夹 · {Fmt.Count(_result.Info.TotalFiles)} 个文件 · 占用 {Fmt.Human(_view.TotalDisk)} · 逻辑 {Fmt.Human(_view.TotalSize)} · 耗时 {_wallMs / 1000.0:0.00} 秒";
        if (_view.IsFiltered) text += $" · 已过滤：{_filter.Expression}（匹配文件 {Fmt.Count(_view.TotalFiles)} 个）";
        StatusText.Text = text;
        UpdateStatusRightView();
    }

    private void OpenSelectedInExplorer()
    {
        if (_view == null || _selectedNode < 0 || _selectedNode >= _view.Count) return;
        string path = _view.Data.GetPath(_selectedNode);
        bool isDir = _view.Data.GetNode(_selectedNode).IsDir;
        try
        {
            var psi = new ProcessStartInfo { FileName = "explorer.exe", UseShellExecute = false };
            psi.Arguments = isDir ? $"\"{path}\"" : $"/select,\"{path}\"";
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            ShowMessage("无法打开资源管理器", ex.Message, InfoBarSeverity.Warning);
        }
    }

    private void CopySelectedPath()
    {
        if (_view == null || _selectedNode < 0 || _selectedNode >= _view.Count) return;
        try
        {
            var dp = new DataPackage();
            dp.SetText(_view.Data.GetPath(_selectedNode));
            Clipboard.SetContent(dp);
            StatusRight.Text = "已复制路径";
        }
        catch
        {
            // clipboard busy: ignore
        }
    }

    private void OpenItemButton_Click(object sender, RoutedEventArgs e) => OpenSelectedInExplorer();

    private void ZoomItemButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedNode >= 0 && _view != null && _selectedNode < _view.Count && _view.Data.GetNode(_selectedNode).IsDir)
            NavigateTo(_selectedNode, true);
    }

    private void CopyPathButton_Click(object sender, RoutedEventArgs e) => CopySelectedPath();

    private void UpdateThreadMenuChecks()
    {
        int t = Math.Clamp(_settings.Threads, 0, 64);
        ThreadAutoItem.IsChecked = t == 0;
        Thread4Item.IsChecked = t == 4;
        Thread8Item.IsChecked = t == 8;
        Thread16Item.IsChecked = t == 16;
        Thread32Item.IsChecked = t == 32;
    }

    private void UpdateFpsMenuChecks()
    {
        Fps1Item.IsChecked = _refreshFps == 1;
        Fps5Item.IsChecked = _refreshFps == 5;
        Fps10Item.IsChecked = _refreshFps == 10;
        Fps15Item.IsChecked = _refreshFps == 15;
        Fps20Item.IsChecked = _refreshFps == 20;
        Fps30Item.IsChecked = _refreshFps == 30;
        Fps60Item.IsChecked = _refreshFps == 60;
    }

    private void UpdateThemeMenuChecks()
    {
        int t = Math.Clamp(_settings.Theme, 0, 2);
        ThemeSystemItem.IsChecked = t == 0;
        ThemeLightItem.IsChecked = t == 1;
        ThemeDarkItem.IsChecked = t == 2;
    }

    private void ThemeItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement fe && int.TryParse(fe.Tag?.ToString(), out int t))
        {
            _settings.Theme = Math.Clamp(t, 0, 2);
            RootGrid.RequestedTheme = _settings.Theme == 1 ? ElementTheme.Light
                : _settings.Theme == 2 ? ElementTheme.Dark : ElementTheme.Default;
            _settings.Save();
            UpdateThemeMenuChecks();
            _palette = TreemapPalette.Create(IsDarkTheme());
            UpdateLegend();
            TreemapCanvas.Invalidate();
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
            if (_scanning) StatusRight.Text = ThreadStatusText();
            else UpdateStatusRightView();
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
            if (_pollTimer != null) _pollTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / _refreshFps);
            if (_scanning) StatusRight.Text = ThreadStatusText();
            else UpdateStatusRightView();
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
        if (_view == null || _result == null)
        {
            ShowMessage("无法导出", "请先完成一次扫描。", InfoBarSeverity.Warning);
            return;
        }
        try
        {
            var picker = new FileSavePicker();
            picker.SuggestedFileName = "DiskMap_" + SanitizeFileName(_result.RootName);
            picker.FileTypeChoices.Add("TSV 报告", new List<string> { ".tsv" });
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(this));
            var file = await picker.PickSaveFileAsync();
            if (file == null) return;
            var view = _view;
            string path = file.Path;
            StatusText.Text = "正在导出 TSV...";
            await Task.Run(() => ReportWriter.WriteTsv(view, path));
            StatusText.Text = $"已导出 TSV：{path}（{new FileInfo(path).Length:N0} 字节）";
        }
        catch (Exception ex)
        {
            ShowMessage("导出失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void About_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "关于 DiskMap 1.1.0",
            Content = "极速磁盘空间分析工具\n\n· 扫描核心：Rust 多线程 FindFirstFileExW，稀疏/压缩文件按实际占用统计\n· 扫描过程中按已扫描内容实时重排矩形树图（刷新率可在设置中调整，默认 10 fps）\n· 界面：WinUI 3 (Fluent Design) + Win2D 矩形树图\n\n命令行用法（同一可执行文件）：\nDiskMap.exe scan <路径> [--out report.tsv] [--filter 表达式] [--threads N] [--top N] [--json file] [--csv file]\n\n双击文件夹方块放大查看；右键方块打开资源管理器或复制路径。",
            CloseButtonText = "关闭",
            DefaultButton = ContentDialogButton.Close,
        };
        await dialog.ShowAsync();
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        try
        {
            _filterTimer.Stop();
            _resizeTimer.Stop();
            StopPolling();
            if (_session != null)
            {
                _session.Cancel();
                _session.Dispose();
                _session = null;
            }
            if (_live != null)
            {
                _live.Dispose();
                _live = null;
            }
            if (_result != null)
            {
                _result.Dispose();
                _result = null;
            }
            _view = null;
            _settings.Save();
            TreemapCanvas.RemoveFromVisualTree();
        }
        catch
        {
            // shutting down
        }
    }
}
