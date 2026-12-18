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
    private readonly DispatcherTimer _messageTimer;
    private readonly TreemapLayout _layout = new();
    private readonly List<int> _crumbNodes = new();
    private bool _pointerInCanvas;
    private uint _scanThreads;
    private int _refreshFps;
    private bool _initialized;
    private bool _syncingDrive;
    private readonly List<Button> _driveQuickButtons = new();
    private double _driveQuickAvail = -1;

    // Active-tab state lives on ScanTab; these forward so all existing UI code keeps working.
    private ScanSession _session { get => T.Session; set => T.Session = value; }
    private MutableScanData _result { get => T.Result; set => T.Result = value; }
    private LiveScanData _live { get => T.Live; set => T.Live = value; }
    private ScanView _view { get => T.View; set => T.View = value; }
    private FilterSpec _filter { get => T.Filter; set => T.Filter = value; }
    private Stopwatch _wallWatch { get => T.Watch; set => T.Watch = value; }
    private double _wallMs { get => T.WallMs; set => T.WallMs = value; }
    private bool _scanning { get => T.Scanning; set => T.Scanning = value; }
    private int _viewRoot { get => T.ViewRoot; set => T.ViewRoot = value; }
    private List<int> _navBack => T.NavBack;
    private int _selectedNode { get => T.SelectedNode; set => T.SelectedNode = value; }

    public MainWindow()
    {
        InitializeComponent();
        HoverLog("=== session start ===");
        _settings = AppSettings.Load();
        RootGrid.RequestedTheme = _settings.Theme == 1 ? ElementTheme.Light
            : _settings.Theme == 2 ? ElementTheme.Dark : ElementTheme.Default;
        _scanThreads = (uint)Math.Clamp(_settings.Threads, 0, 64);
        _refreshFps = Math.Clamp(_settings.RefreshFps <= 0 ? 10 : _settings.RefreshFps, 1, 60);
        _palette = TreemapPalette.Create(IsDarkTheme());
        ApplyHoverTipPalette();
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
        _messageTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _messageTimer.Tick += (_, _) => HideMessage();

        string initialPath = string.IsNullOrWhiteSpace(_settings.LastPath) ? DefaultPath() : _settings.LastPath;
        _switchingTab = true;
        PathBox.Text = initialPath;
        FilterBox.Text = _settings.LastFilter ?? string.Empty;
        _switchingTab = false;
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

        _driveQuickButtons.Clear();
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
            };
            btn.Click += QuickDrive_Click;
            _driveQuickButtons.Add(btn);
        }
        LayoutDriveQuickPanel(true);
    }

    private void LayoutDriveQuickPanel(bool force = false)
    {
        if (DriveQuickPanel == null) return;
        double avail = RootGrid.ActualWidth > 200 ? RootGrid.ActualWidth - 80 : 1200;
        if (!force && Math.Abs(avail - _driveQuickAvail) < 1.0) return;
        _driveQuickAvail = avail;
        foreach (var child in DriveQuickPanel.Children)
        {
            if (child is Panel p) p.Children.Clear();
        }
        DriveQuickPanel.Children.Clear();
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
                DriveQuickPanel.Children.Add(row);
                used = 0;
            }
            row.Children.Add(b);
            used += (used > 0 ? gap : 0) + w;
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
        LayoutDriveQuickPanel(true);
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
        ApplyHoverTipPalette();
        ApplyToastAppearance();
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

    private void ApplyHoverTipPalette()
    {
        var pal = _palette ?? TreemapPalette.Create(IsDarkTheme());
        // 与右键菜单（FlyoutPresenterBackground）使用同一套系统亚克力笔刷
        HoverTip.Background = TryThemeBrush("AcrylicInAppFillColorDefaultBrush")
                              ?? TryThemeBrush("AcrylicBackgroundFillColorDefaultBrush")
                              ?? CreateFallbackAcrylic();
        HoverTip.BorderBrush = TryThemeBrush("SurfaceStrokeColorFlyoutBrush")
                               ?? new SolidColorBrush(pal.TooltipBorder);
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

    private bool _pathSuggestSuppress;

    private void PathBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_pathSuggestSuppress) return;
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput)
        {
            // 程序设置路径（启动、切换标签、浏览选择、扫描完成归一化）时不弹出提示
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
            // 选中后补上分隔符，便于继续输入更深的子目录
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

    /// <summary>按当前输入给出磁盘 / 子文件夹路径提示。</summary>
    private List<string> BuildPathSuggestions(string raw)
    {
        var result = new List<string>();
        string text = (raw ?? string.Empty).Trim().Trim('"').Replace('/', '\\');
        if (text.Length == 0)
        {
            foreach (var d in _drives) result.Add(d.Name);
            return result;
        }
        // 只输入了盘符（如 "D" 或 "D:"）：提示匹配的磁盘根目录
        if (text.Length <= 2 && (text.Length == 1 || text[1] == ':'))
        {
            foreach (var d in _drives)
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
        if (_switchingTab) return;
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
        if (_switchingTab) return;
        if (_view == null || _scanning || _view.Count == 0) return;
        T.FilterText = FilterBox.Text ?? string.Empty;
        var spec = FilterSpec.Parse(T.FilterText);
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
        }
        RebuildLayout();
        UpdateBreadcrumb();
        UpdateNavButtons();
        UpdateStatusAfterScan();
        _settings.LastFilter = FilterBox.Text ?? string.Empty;
        _settings.Save();
    }

    private void StopPolling()
    {
        if (_pollTimer != null)
        {
            _pollTimer.Stop();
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
        StopWatcher(T);
        HideMessage();
        _filterTimer.Stop();
        _resizeTimer.Stop();
        if (_session != null)
        {
            _session.Dispose();
            _session = null;
        }
        DisposeScanData();

        PathBox.Text = root;
        SyncDriveComboWithPath();
        T.PathInput = root;
        T.RootPath = root;
        T.FilterText = FilterBox.Text ?? string.Empty;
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
        _pointerInCanvas = false;
        PathBar.ItemsSource = Array.Empty<string>();
        HideHoverTip();
        SetScanningUi(true, root);
        T.LatestStatus = $"正在扫描 {root} ...";
        RefreshTabHeader(T);
        EnsurePollTimer();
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
        _pointerInCanvas = false;
        _filter = FilterSpec.Empty;
        PathBar.ItemsSource = Array.Empty<string>();
        HideHoverTip();
    }

    private void AbortScanState(string status)
    {
        AbortTab(T, status);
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
            StatusRight.Text = string.Empty;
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

    private void RebuildLayout()
    {
        if (_view == null)
        {
            _hoverBoxIndex = -1;
            HideHoverTip();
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
        HoverLog($"rebuild ptrIn={_pointerInCanvas} view={_view.Count} boxes={_layout.Boxes.Count} canvas=({w:0.0}x{h:0.0}) ptr=({_hoverPos.X:0.0},{_hoverPos.Y:0.0})");
        if (_pointerInCanvas && _view.Count > 0)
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
        TreemapCanvas.Invalidate();
    }

    private void TreemapCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        LayoutDriveQuickPanel();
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
            StatusRight.Text = string.Empty;
    }

    private void UpdateBreadcrumb()
    {
        if (_view == null || _view.Count == 0 || _viewRoot < 0 || _viewRoot >= _view.Count)
        {
            PathBar.ItemsSource = Array.Empty<string>();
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
        TreemapCanvas.Invalidate();
    }

    private void UpdateStatusAfterScan()
    {
        if (_result == null || _view == null) return;
        string text = ComputeStatusAfterScan(T);
        T.LatestStatus = text;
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
        CopyNodePath(_selectedNode);
    }

    private void CopyNodePath(int node)
    {
        if (_view == null || node < 0 || node >= _view.Count) return;
        try
        {
            var dp = new DataPackage();
            dp.SetText(_view.Data.GetPath(node));
            Clipboard.SetContent(dp);
            StatusRight.Text = "已复制路径";
        }
        catch
        {
            // clipboard busy: ignore
        }
    }

    // ---- 右键菜单文件操作：剪切 / 复制 / 粘贴 / 重命名 / 删除 ----

    private void CutNode(int node)
    {
        if (_view == null || node < 0 || node >= _view.Count) return;
        string path = _view.Data.GetPath(node);
        string name = _view.Data.GetName(node);
        try
        {
            FileClipboard.SetFiles(new[] { path }, move: true);
            StatusRight.Text = $"已剪切：{name}";
        }
        catch (Exception ex)
        {
            ShowMessage("无法剪切", ex.Message, InfoBarSeverity.Warning);
        }
    }

    private void CopyNodeToClipboard(int node)
    {
        if (_view == null || node < 0 || node >= _view.Count) return;
        string path = _view.Data.GetPath(node);
        string name = _view.Data.GetName(node);
        try
        {
            FileClipboard.SetFiles(new[] { path }, move: false);
            StatusRight.Text = $"已复制：{name}";
        }
        catch (Exception ex)
        {
            ShowMessage("无法复制", ex.Message, InfoBarSeverity.Warning);
        }
    }

    private async void PasteIntoNode(int node)
    {
        if (_view == null || node < 0 || node >= _view.Count) return;
        if (!_view.Data.GetNode(node).IsDir) return;
        string destDir = _view.Data.GetPath(node);
        if (!FileClipboard.TryGetFiles(out string[] sources, out bool move) || sources.Length == 0)
        {
            ShowMessage("无法粘贴", "剪贴板中没有可粘贴的文件或文件夹。", InfoBarSeverity.Warning);
            return;
        }
        StatusText.Text = "正在粘贴...";
        try
        {
            PasteResult res = await Task.Run(() => FileOperations.Paste(sources, destDir, move));
            if (move && res.Done > 0 && res.Errors.Count == 0)
                FileClipboard.Clear();
            if (res.Done == 0 && res.Errors.Count > 0)
            {
                ShowMessage("粘贴失败", res.Errors[0], InfoBarSeverity.Error);
                return;
            }
            string summary = $"{(move ? "移动" : "复制")}了 {res.Done} 个项目到 {destDir}";
            if (res.Errors.Count > 0)
                summary += $"；{res.Errors.Count} 个失败：{res.Errors[0]}";
            var changed = new List<string>(res.Destinations);
            if (move) changed.AddRange(sources);
            RefreshAfterFileOperation("粘贴完成", summary, changed.ToArray(),
                res.Errors.Count > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowMessage("粘贴失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void RenameNode(int node)
    {
        if (_view == null || node < 0 || node >= _view.Count) return;
        string path = _view.Data.GetPath(node);
        string oldName = _view.Data.GetName(node);
        bool isDir = _view.Data.GetNode(node).IsDir;
        string parent = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(parent)) return;

        var box = new TextBox { Text = oldName, PlaceholderText = "输入新名称" };
        var errorText = new TextBlock
        {
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Visibility = Visibility.Collapsed,
            Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 196, 43, 28)),
        };
        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(box);
        panel.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "重命名",
            Content = panel,
            PrimaryButtonText = "确定",
            CloseButtonText = "取消",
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
                errorText.Text = "名称无效：不能为空，且不能包含 \\ / : * ? \" < > | 等字符。";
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
                errorText.Text = "已存在同名文件或文件夹。";
                errorText.Visibility = Visibility.Visible;
                return;
            }
            newName = candidate;
        };

        ContentDialogResult result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary || newName == null) return;
        try
        {
            string finalName = newName;
            await Task.Run(() => FileOperations.Rename(path, finalName));
            RefreshAfterFileOperation("重命名完成", $"已将“{oldName}”重命名为“{newName}”",
                new[] { path, Path.Combine(parent, finalName) });
        }
        catch (Exception ex)
        {
            ShowMessage("重命名失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    private async void DeleteNode(int node)
    {
        if (_view == null || node < 0 || node >= _view.Count) return;
        string path = _view.Data.GetPath(node);
        string name = _view.Data.GetName(node);
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "删除",
            Content = $"确定要将“{name}”移到回收站吗？",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        ContentDialogResult result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        try
        {
            await Task.Run(() => FileOperations.DeleteToRecycleBin(path));
            RefreshAfterFileOperation("已删除", $"已将“{name}”移到回收站", new[] { path });
        }
        catch (Exception ex)
        {
            ShowMessage("删除失败", ex.Message, InfoBarSeverity.Error);
        }
    }

    /// <summary>
    /// 文件操作完成后刷新当前标签页：正常情况下只按变化路径做增量更新，
    /// 保留当前缩放视图与选中项（不整盘重扫，也不会闪回根视图）；
    /// 仅当增量监听不可用时才退化为重新扫描，并在扫描结束后恢复视图。
    /// </summary>
    private void RefreshAfterFileOperation(string title, string message, string[] changedPaths = null,
        InfoBarSeverity severity = InfoBarSeverity.Success)
    {
        if (T.Result != null && T.View != null && T.Watcher != null && !T.Scanning &&
            changedPaths != null && changedPaths.Length > 0)
        {
            ApplyIncrementalChanges(T, changedPaths, true);
            ShowMessage(title, message, severity);
            return;
        }
        string root = T.RootPath;
        if (_view != null && _view.Count > 0)
        {
            if (_viewRoot > 0 && _viewRoot < _view.Count)
                T.PendingViewRootPath = _view.Data.GetPath(_viewRoot);
            if (_selectedNode >= 0 && _selectedNode < _view.Count)
                T.PendingSelectPath = _view.Data.GetPath(_selectedNode);
        }
        if (!_scanning && !string.IsNullOrEmpty(root) && Directory.Exists(root))
            StartScan(root);
        ShowMessage(title, message, severity);
    }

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
            ApplyHoverTipPalette();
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
            if (_watchTimer != null) _watchTimer.Stop();
            StopPolling();
            for (int i = 0; i < _tabs.Count; i++)
            {
                DisposeTabState(_tabs[i]);
            }
            _tabs.Clear();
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
