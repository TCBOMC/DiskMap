using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using DiskMap.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DiskMap;

public sealed partial class MainWindow
{
    /// <summary>Per-tab scan/view state. The active tab is mirrored by MainWindow's forwarding properties.</summary>
    private sealed class ScanTab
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
        public int SelectedNode = -1;
        public string LatestStatus = "就绪";
        public string PendingViewRootPath;
        public string PendingSelectPath;
        public FileSystemWatcher Watcher;
        public readonly ConcurrentQueue<WatchEvent> WatchQueue = new();
        public volatile bool WatchOverflow;
        public bool PendingFullRescan;
        public TabViewItem Item;
        public TextBlock HeaderTitle;
        public Button SplitButton;
    }

    private readonly List<ScanTab> _tabs = new();
    private ScanTab _active = new();
    private bool _switchingTab;

    private ScanTab T => _active;

    private static string TabDisplayTitle(ScanTab tab)
    {
        string src = !string.IsNullOrEmpty(tab.RootPath) ? tab.RootPath : tab.PathInput;
        if (string.IsNullOrWhiteSpace(src)) return "新标签页";
        try
        {
            string trimmed = src.Trim().Trim('"').TrimEnd('\\');
            if (trimmed.Length == 2 && trimmed[1] == ':') return trimmed;
            string name = System.IO.Path.GetFileName(trimmed);
            if (!string.IsNullOrEmpty(name)) return name;
            return trimmed;
        }
        catch
        {
            return src;
        }
    }

    private void RefreshTabHeader(ScanTab tab)
    {
        if (tab?.Item == null) return;
        string title = TabDisplayTitle(tab);
        if (tab.Scanning) title += " · 扫描中";
        if (tab.HeaderTitle != null) tab.HeaderTitle.Text = title;
        else tab.Item.Header = title;
        string tip = !string.IsNullOrEmpty(tab.RootPath) ? tab.RootPath
            : !string.IsNullOrEmpty(tab.PathInput) ? tab.PathInput : "新标签页";
        ToolTipService.SetToolTip(tab.Item, tip);
    }

    private void CreateTabHeader(ScanTab tab)
    {
        // 标签标题 + 关闭按钮左侧的「向右分屏」图标按钮（Fluent Layout Column Two Split Right）
        const string xaml = """
<Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
      xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
      VerticalAlignment="Center" ColumnSpacing="6">
  <Grid.ColumnDefinitions>
    <ColumnDefinition Width="Auto" />
    <ColumnDefinition Width="Auto" />
  </Grid.ColumnDefinitions>
  <TextBlock Grid.Column="0" VerticalAlignment="Center" />
  <Button Grid.Column="1" ToolTipService.ToolTip="向右分屏">
    <Viewbox Width="14" Height="14" Stretch="Uniform">
      <PathIcon Width="24" Height="24"
                Data="M6.25 3 H17.75 A3.25 3.25 0 0 1 21 6.25 V17.75 A3.25 3.25 0 0 1 17.75 21 H6.25 A3.25 3.25 0 0 1 3 17.75 V6.25 A3.25 3.25 0 0 1 6.25 3 Z M6.25 4.5 C5.28 4.5 4.5 5.28 4.5 6.25 V17.75 C4.5 18.72 5.28 19.5 6.25 19.5 H11.25 V4.5 Z M17.75 19.5 C18.72 19.5 19.5 18.72 19.5 17.75 V12.75 H12.75 V19.5 Z M19.5 11.25 V6.25 C19.5 5.28 18.72 4.5 17.75 4.5 H12.75 V11.25 Z" />
    </Viewbox>
  </Button>
</Grid>
""";
        var root = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load(xaml);
        tab.HeaderTitle = (TextBlock)root.Children[0];
        tab.SplitButton = (Button)root.Children[1];
        // 悬停/按下样式与 TabViewItem 关闭按钮一致（SubtleFill 次级/三级底色）
        try
        {
            if (RootGrid.Resources["TabSplitButtonStyle"] is Style splitStyle)
                tab.SplitButton.Style = splitStyle;
        }
        catch
        {
            tab.SplitButton.Width = 24;
            tab.SplitButton.Height = 24;
            tab.SplitButton.Padding = new Thickness(0);
            tab.SplitButton.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            tab.SplitButton.BorderThickness = new Thickness(0);
            tab.SplitButton.HorizontalContentAlignment = HorizontalAlignment.Center;
            tab.SplitButton.VerticalContentAlignment = VerticalAlignment.Center;
        }
        tab.SplitButton.Click += SplitButton_Click;
        tab.SplitButton.PointerPressed += (_, _) => _splitButtonPressed = true;
        tab.Item.Header = root;
    }

    private ScanTab CreateTabCore(string pathInput, string filterText)
    {
        var tab = new ScanTab
        {
            PathInput = pathInput ?? string.Empty,
            FilterText = filterText ?? string.Empty,
        };
        var item = new TabViewItem
        {
            IsClosable = true,
            IconSource = new FontIconSource { Glyph = "\uE8B7" },
        };
        // 关闭按钮改为正方形 24×24，并去掉与分屏按钮之间的间距
        item.Resources["TabViewItemHeaderCloseButtonWidth"] = 24.0;
        item.Resources["TabViewItemHeaderCloseButtonHeight"] = 24.0;
        item.Resources["TabViewItemHeaderCloseMargin"] = new Thickness(0);
        tab.Item = item;
        CreateTabHeader(tab);
        RefreshTabHeader(tab);
        return tab;
    }

    private void InitializeTabs(string initialPath, string initialFilter)
    {
        var tab = CreateTabCore(initialPath, initialFilter);
        _tabs.Add(tab);
        _switchingTab = true;
        Tabs.TabItems.Add(tab.Item);
        Tabs.SelectedItem = tab.Item;
        _active = tab;
        _switchingTab = false;
        LoadTabIntoUi(tab);
    }

    private void SaveActiveEdits()
    {
        if (_active == null) return;
        _active.PathInput = PathBox.Text ?? string.Empty;
        _active.FilterText = FilterBox.Text ?? string.Empty;
    }

    private void Tabs_AddTabButtonClick(TabView sender, object args)
    {
        var tab = CreateTabCore(string.Empty, string.Empty);
        _tabs.Add(tab);
        Tabs.TabItems.Add(tab.Item);
        Tabs.SelectedItem = tab.Item;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ReferenceEquals(_active, tab))
            {
                PathBox.Focus(FocusState.Programmatic);
            }
        });
    }

    private void Tabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (args?.Item is TabViewItem item) CloseTab(item);
    }

    private void CloseTab(TabViewItem item)
    {
        var tab = _tabs.Find(t => ReferenceEquals(t.Item, item));
        if (tab == null) return;
        if (_tabs.Count <= 1)
        {
            Close();
            return;
        }
        if (ReferenceEquals(tab, _active)) SaveActiveEdits();
        int idx = _tabs.IndexOf(tab);
        bool wasActive = ReferenceEquals(tab, _active);
        _tabs.RemoveAt(idx);
        _switchingTab = true;
        Tabs.TabItems.Remove(item);
        if (wasActive)
        {
            var next = _tabs[Math.Min(idx, _tabs.Count - 1)];
            _active = next;
            Tabs.SelectedItem = next.Item;
            _switchingTab = false;
            LoadTabIntoUi(next);
        }
        else
        {
            _switchingTab = false;
        }
        DisposeTabState(tab);
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_switchingTab) return;
        if (Tabs.SelectedItem is not TabViewItem item) return;
        var tab = _tabs.Find(t => ReferenceEquals(t.Item, item));
        if (tab == null || ReferenceEquals(tab, _active)) return;
        SaveActiveEdits();
        _active = tab;
        LoadTabIntoUi(tab);
    }

    private void LoadTabIntoUi(ScanTab tab)
    {
        _hoverBoxIndex = -1;
        _pointerInCanvas = false;
        _selectedNode = -1;
        HideHoverTip();
        _filterTimer.Stop();
        _resizeTimer.Stop();
        _switchingTab = true;
        PathBox.Text = tab.PathInput ?? string.Empty;
        FilterBox.Text = tab.FilterText ?? string.Empty;
        _switchingTab = false;

        if (tab.View != null)
        {
            EmptyState.Visibility = Visibility.Collapsed;
            SetScanningUi(tab.Scanning, tab.RootPath);
            RebuildLayout();
            UpdateNavButtons();
            if (tab.Scanning)
            {
                StatusText.Text = string.IsNullOrEmpty(tab.LatestStatus)
                    ? $"正在扫描 {tab.RootPath} ..."
                    : tab.LatestStatus;
                StatusRight.Text = string.Empty;
            }
            else if (tab.Result != null)
            {
                StatusText.Text = ComputeStatusAfterScan(tab);
                UpdateStatusRightView();
            }
            else
            {
                StatusText.Text = string.IsNullOrEmpty(tab.LatestStatus) ? "就绪" : tab.LatestStatus;
                UpdateStatusRightView();
            }
        }
        else
        {
            CancelButton.Visibility = Visibility.Collapsed;
            CancelButton.IsEnabled = true;
            ScanButton.IsEnabled = true;
            PathBox.IsEnabled = true;
            BrowseButton.IsEnabled = true;
            FilterBox.IsEnabled = true;
            EmptyState.Visibility = Visibility.Visible;
            _layout.Boxes.Clear();
            BackButton.IsEnabled = false;
            UpButton.IsEnabled = false;
            HomeButton.IsEnabled = false;
            StatusText.Text = string.IsNullOrEmpty(tab.LatestStatus) ? "就绪" : tab.LatestStatus;
            StatusRight.Text = string.Empty;
            TreemapCanvas.Invalidate();
        }
        if (tab.PendingFullRescan && tab.Result != null && !tab.Scanning)
        {
            tab.PendingFullRescan = false;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (ReferenceEquals(_active, tab) && !_scanning && tab.Result != null && tab.View != null)
                    FullRescanInPlace(tab);
            });
        }
    }

    private void DisposeTabState(ScanTab tab)
    {
        if (tab == null) return;
        try
        {
            StopWatcher(tab);
            if (tab.Session != null)
            {
                tab.Session.Cancel();
                tab.Session.Dispose();
                tab.Session = null;
            }
            if (tab.Live != null)
            {
                tab.Live.Dispose();
                tab.Live = null;
            }
            if (tab.Result != null)
            {
                tab.Result.Dispose();
                tab.Result = null;
            }
            tab.View = null;
            tab.Watch = null;
            tab.Scanning = false;
            tab.NavBack.Clear();
            tab.PendingViewRootPath = null;
            tab.PendingSelectPath = null;
        }
        catch
        {
            // closing
        }
    }

    private string ComputeStatusAfterScan(ScanTab tab)
    {
        if (tab.Result == null || tab.View == null) return string.IsNullOrEmpty(tab.LatestStatus) ? "就绪" : tab.LatestStatus;
        ulong totalFiles = tab.View.Count > 0 ? tab.View.Data.GetNode(0).FileCount : 0;
        ulong totalDirs = tab.View.Count > 0 ? tab.View.Data.GetNode(0).DirCount + 1 : 0;
        string text = $"{Fmt.Count(totalDirs)} 个文件夹 · {Fmt.Count(totalFiles)} 个文件 · 占用 {Fmt.Human(tab.View.TotalDisk)} · 逻辑 {Fmt.Human(tab.View.TotalSize)} · 耗时 {tab.WallMs / 1000.0:0.00} 秒";
        if (tab.View.IsFiltered) text += $" · 已过滤：{tab.Filter.Expression}（匹配文件 {Fmt.Count(tab.View.TotalFiles)} 个）";
        return text;
    }

    private void AbortTab(ScanTab tab, string status)
    {
        if (tab == null) return;
        StopWatcher(tab);
        if (tab.Result != null)
        {
            try { tab.Result.Dispose(); } catch { }
            tab.Result = null;
        }
        if (tab.Session != null)
        {
            try { tab.Session.Dispose(); } catch { }
            tab.Session = null;
        }
        if (tab.Live != null)
        {
            try { tab.Live.Dispose(); } catch { }
            tab.Live = null;
        }
        tab.View = null;
        tab.Watch = null;
        tab.ViewRoot = 0;
        tab.NavBack.Clear();
        tab.SelectedNode = -1;
        tab.Filter = FilterSpec.Empty;
        tab.WallMs = 0;
        tab.Scanning = false;
        tab.LatestStatus = status;
        tab.PendingViewRootPath = null;
        tab.PendingSelectPath = null;
        RefreshTabHeader(tab);

        if (ReferenceEquals(tab, _active))
        {
            _layout.Boxes.Clear();
            _hoverBoxIndex = -1;
            _pointerInCanvas = false;
            HideHoverTip();
            SetScanningUi(false, null);
            EmptyState.Visibility = Visibility.Visible;
            StatusText.Text = status;
            StatusRight.Text = string.Empty;
            TreemapCanvas.Invalidate();
        }
    }

    private void EnsurePollTimer()
    {
        bool any = false;
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (_tabs[i].Scanning) { any = true; break; }
        }
        if (!any)
        {
            if (_pollTimer != null && _pollTimer.IsEnabled) _pollTimer.Stop();
            return;
        }
        if (_pollTimer == null)
        {
            _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000.0 / _refreshFps) };
            _pollTimer.Tick += PollTimer_Tick;
        }
        var iv = TimeSpan.FromMilliseconds(1000.0 / _refreshFps);
        if (_pollTimer.Interval != iv) _pollTimer.Interval = iv;
        if (!_pollTimer.IsEnabled) _pollTimer.Start();
    }

    private void PollTimer_Tick(object sender, object e)
    {
        var snapshot = _tabs.ToArray();
        for (int i = 0; i < snapshot.Length; i++)
        {
            var tab = snapshot[i];
            if (!tab.Scanning) continue;
            bool active = ReferenceEquals(tab, _active);
            try
            {
                PollTab(tab, active);
            }
            catch (Exception ex)
            {
                CrashLog.Write("PollTimer_Tick", ex);
                AbortTab(tab, "扫描失败");
                if (active)
                {
                    StatusText.Text = "扫描失败";
                    ShowMessage("扫描后处理失败", ex.Message, InfoBarSeverity.Error);
                }
            }
        }
        EnsurePollTimer();
    }

    private void PollTab(ScanTab tab, bool active)
    {
        if (tab.Session == null)
        {
            tab.Scanning = false;
            RefreshTabHeader(tab);
            return;
        }
        string currentRoot = tab.Session.Root;
        DmProgress p;
        try
        {
            p = tab.Session.Poll();
        }
        catch
        {
            AbortTab(tab, "就绪");
            return;
        }
        if (p.State == DmNative.StateRunning)
        {
            if (tab.Live != null && tab.View != null && tab.Session.RefreshLive(tab.Live) && tab.Live.Count > tab.View.Count)
            {
                tab.View.SyncLive();
                if (tab.View.Count > 0)
                {
                    if (tab.ViewRoot >= tab.View.Count || tab.View.Excluded[tab.ViewRoot] != 0)
                    {
                        tab.ViewRoot = 0;
                        tab.NavBack.Clear();
                    }
                    if (tab.SelectedNode >= tab.View.Count || (tab.SelectedNode >= 0 && tab.View.Excluded[tab.SelectedNode] != 0))
                    {
                        tab.SelectedNode = -1;
                    }
                    if (active)
                    {
                        RebuildLayout();
                        UpdateNavButtons();
                        UpdateStatusRightView();
                    }
                }
            }
            tab.LatestStatus = $"正在扫描 {currentRoot} · 文件夹 {Fmt.Count(p.Dirs)} · 文件 {Fmt.Count(p.Files)} · 占用 {Fmt.Human(p.Disk)} · {p.ElapsedMs / 1000.0:0.0} 秒";
            if (active) StatusText.Text = tab.LatestStatus;
            return;
        }

        tab.Watch?.Stop();
        if (p.State == DmNative.StateCancelled)
        {
            AbortTab(tab, "已取消扫描");
            return;
        }
        if (p.State == DmNative.StateError)
        {
            string message = p.ErrorCode == 1 ? "路径无效或不是文件夹：" + currentRoot : "扫描线程启动失败。";
            AbortTab(tab, "就绪");
            tab.LatestStatus = "扫描失败";
            if (active)
            {
                StatusText.Text = tab.LatestStatus;
                ShowMessage("扫描失败", message, InfoBarSeverity.Error);
            }
            RefreshTabHeader(tab);
            return;
        }

        string keepRootPath = tab.PendingViewRootPath ?? (tab.View != null && tab.View.Count > 0 && tab.ViewRoot >= 0 && tab.ViewRoot < tab.View.Count ? tab.View.Data.GetPath(tab.ViewRoot) : null);
        bool hadSelection = tab.View != null && tab.SelectedNode >= 0 && tab.SelectedNode < tab.View.Count;
        string keepSelPath = tab.PendingSelectPath ?? (hadSelection ? tab.View.Data.GetPath(tab.SelectedNode) : null);
        tab.PendingViewRootPath = null;
        tab.PendingSelectPath = null;

        ScanResult nativeResult = tab.Session.TakeResult();
        tab.Session.Dispose();
        tab.Session = null;
        if (nativeResult == null)
        {
            AbortTab(tab, "扫描失败");
            if (active) ShowMessage("扫描失败", "无法读取扫描结果。", InfoBarSeverity.Error);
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
        if (tab.Live != null)
        {
            tab.Live.Dispose();
            tab.Live = null;
        }
        tab.Result = result;
        tab.WallMs = tab.Watch != null ? tab.Watch.Elapsed.TotalMilliseconds : 0;
        tab.Watch = null;
        tab.Scanning = false;
        tab.View = new ScanView(result);
        tab.Filter = FilterSpec.Parse(tab.FilterText ?? string.Empty);
        if (!tab.Filter.IsEmpty) tab.View.ApplyFilter(tab.Filter);
        tab.ViewRoot = 0;
        if (!string.IsNullOrEmpty(keepRootPath))
        {
            int mapped = result.FindNodeByPath(keepRootPath);
            if (mapped > 0 && mapped < tab.View.Count && (tab.Filter.IsEmpty || tab.View.Excluded[mapped] == 0))
            {
                tab.ViewRoot = mapped;
            }
        }
        tab.SelectedNode = -1;
        if (!string.IsNullOrEmpty(keepSelPath))
        {
            int mapped = result.FindNodeByPath(keepSelPath);
            if (mapped >= 0 && mapped < tab.View.Count && (tab.Filter.IsEmpty || tab.View.Excluded[mapped] == 0))
            {
                tab.SelectedNode = mapped;
            }
        }
        tab.NavBack.Clear();
        tab.LatestStatus = ComputeStatusAfterScan(tab);
        RefreshTabHeader(tab);
        StartWatcher(tab);
        EnsureWatchTimer();
        if (active)
        {
            SetScanningUi(false, null);
            RebuildLayout();
            UpdateNavButtons();
            UpdateStatusAfterScan();
            _settings.LastFilter = tab.FilterText ?? string.Empty;
            _settings.Save();
        }
    }
}
