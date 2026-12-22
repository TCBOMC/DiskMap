using System;
using System.Collections.Generic;
using DiskMap.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DiskMap;

public sealed partial class MainWindow
{
    /// <summary>一个顶层标签页工作区：包含自己的面板树（可继续分屏）与当前激活面板。</summary>
    private sealed class Workspace
    {
        public TabViewItem Item;
        public TextBlock HeaderTitle;
        public Button SplitButton;
        public readonly Grid Root = new();
        public readonly List<PaneView> Panes = new();
        public PaneView ActivePane;
    }

    private readonly List<Workspace> _tabs = new();
    private Workspace _active;
    private bool _switchingTab;
    private bool _tabDragging;

    private PaneView ActivePane => _active?.ActivePane;

    private static string PaneDisplayTitle(PaneView pane)
    {
        var st = pane?.State;
        if (st == null) return L10n.Get("新标签页");
        string src = !string.IsNullOrEmpty(st.RootPath) ? st.RootPath : st.PathInput;
        if (string.IsNullOrWhiteSpace(src)) return L10n.Get("新标签页");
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

    private void RefreshTabHeader(Workspace ws)
    {
        if (ws?.Item == null) return;
        var pane = ws.ActivePane;
        var st = pane?.State;
        string title = PaneDisplayTitle(pane);
        if (st != null && st.Scanning) title += L10n.Get("· 扫描中");
        if (ws.HeaderTitle != null) ws.HeaderTitle.Text = title;
        else ws.Item.Header = title;
        string tip = st == null ? L10n.Get("新标签页")
            : !string.IsNullOrEmpty(st.RootPath) ? st.RootPath
            : !string.IsNullOrEmpty(st.PathInput) ? st.PathInput : L10n.Get("新标签页");
        ToolTipService.SetToolTip(ws.Item, tip);
    }

    private void CreateTabHeader(Workspace ws)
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
  <Button Grid.Column="1" ToolTipService.ToolTip="x">
    <Viewbox Width="16" Height="16" Stretch="Uniform">
      <PathIcon Width="24" Height="24"
                Data="M6.25 3 H17.75 A3.25 3.25 0 0 1 21 6.25 V17.75 A3.25 3.25 0 0 1 17.75 21 H6.25 A3.25 3.25 0 0 1 3 17.75 V6.25 A3.25 3.25 0 0 1 6.25 3 Z M6.25 4.5 C5.28 4.5 4.5 5.28 4.5 6.25 V17.75 C4.5 18.72 5.28 19.5 6.25 19.5 H11.25 V4.5 Z M17.75 19.5 C18.72 19.5 19.5 18.72 19.5 17.75 V12.75 H12.75 V19.5 Z M19.5 11.25 V6.25 C19.5 5.28 18.72 4.5 17.75 4.5 H12.75 V11.25 Z" />
    </Viewbox>
  </Button>
</Grid>
""";
        var root = (Grid)Microsoft.UI.Xaml.Markup.XamlReader.Load(xaml);
        ws.HeaderTitle = (TextBlock)root.Children[0];
        ws.SplitButton = (Button)root.Children[1];
        // 悬停/按下样式与 TabViewItem 关闭按钮一致（SubtleFill 次级/三级底色）
        try
        {
            if (RootGrid.Resources["TabSplitButtonStyle"] is Style splitStyle)
                ws.SplitButton.Style = splitStyle;
        }
        catch
        {
            ws.SplitButton.Width = 24;
            ws.SplitButton.Height = 24;
            ws.SplitButton.Padding = new Thickness(0);
            ws.SplitButton.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            ws.SplitButton.BorderThickness = new Thickness(0);
            ws.SplitButton.HorizontalContentAlignment = HorizontalAlignment.Center;
            ws.SplitButton.VerticalContentAlignment = VerticalAlignment.Center;
        }
        Microsoft.UI.Xaml.Controls.ToolTipService.SetToolTip(ws.SplitButton, L10n.Get("向右分屏"));
        ws.SplitButton.Click += SplitButton_Click;
        ws.SplitButton.PointerPressed += (_, _) => _splitButtonPressed = true;
        ws.Item.Header = root;
    }

    private Workspace CreateWorkspace(string pathInput, string filterText)
    {
        var ws = new Workspace();
        var item = new TabViewItem
        {
            IsClosable = true,
            IconSource = new FontIconSource { Glyph = "\uE8B7" },
        };
        // 关闭按钮改为正方形 24×24，并去掉与分屏按钮之间的间距
        item.Resources["TabViewItemHeaderCloseButtonWidth"] = 24.0;
        item.Resources["TabViewItemHeaderCloseButtonHeight"] = 24.0;
        item.Resources["TabViewItemHeaderCloseMargin"] = new Thickness(0);
        ws.Item = item;
        CreateTabHeader(ws);

        var pane = new PaneView(this);
        pane.SetInputTexts(pathInput ?? string.Empty, filterText ?? string.Empty);
        pane.SyncTextsToState();
        ws.Root.Children.Add(pane.Root);
        ws.Panes.Add(pane);
        ws.ActivePane = pane;

        RefreshTabHeader(ws);
        return ws;
    }

    private void InitializeTabs(string initialPath, string initialFilter)
    {
        var ws = CreateWorkspace(initialPath, initialFilter);
        _tabs.Add(ws);
        _switchingTab = true;
        Tabs.TabItems.Add(ws.Item);
        Tabs.SelectedItem = ws.Item;
        _active = ws;
        _switchingTab = false;
        LoadWorkspaceIntoUi(ws);
    }

    private void SaveActiveEdits()
    {
        var pane = ActivePane;
        if (pane == null) return;
        pane.SyncTextsToState();
    }

    private void Tabs_AddTabButtonClick(TabView sender, object args)
    {
        var ws = CreateWorkspace(string.Empty, string.Empty);
        _tabs.Add(ws);
        Tabs.TabItems.Add(ws.Item);
        Tabs.SelectedItem = ws.Item;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (ReferenceEquals(_active, ws) && ws.ActivePane != null)
            {
                ws.ActivePane.PathBox.Focus(FocusState.Programmatic);
            }
        });
    }

    private void Tabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        if (args?.Item is TabViewItem item) CloseTab(item);
    }

    private void CloseTab(TabViewItem item)
    {
        var ws = _tabs.Find(t => ReferenceEquals(t.Item, item));
        if (ws == null) return;
        if (_tabs.Count <= 1)
        {
            Close();
            return;
        }
        if (ReferenceEquals(ws, _active)) SaveActiveEdits();
        int idx = _tabs.IndexOf(ws);
        bool wasActive = ReferenceEquals(ws, _active);
        _tabs.RemoveAt(idx);
        _switchingTab = true;
        Tabs.TabItems.Remove(item);
        if (wasActive)
        {
            var next = _tabs[Math.Min(idx, _tabs.Count - 1)];
            _active = next;
            Tabs.SelectedItem = next.Item;
            _switchingTab = false;
            LoadWorkspaceIntoUi(next);
        }
        else
        {
            _switchingTab = false;
        }
        DisposeWorkspace(ws);
    }

    private void Tabs_TabDragStarting(TabView sender, TabViewTabDragStartingEventArgs args)
    {
        _tabDragging = true;
    }

    private void Tabs_TabDragCompleted(TabView sender, TabViewTabDragCompletedEventArgs args)
    {
        _tabDragging = false;
        SyncActiveTabWithSelection();
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(UpdateTabStripBackdrop);
        // 拖动标签排序期间 TabView 会连续触发临时选中变化，忽略它们，等拖拽结束再同步最终选中项
        if (_tabDragging || _switchingTab) return;
        SyncActiveTabWithSelection();
    }

    private void SyncActiveTabWithSelection()
    {
        if (_tabDragging || _switchingTab) return;
        if (Tabs.SelectedItem is not TabViewItem item) return;
        var ws = _tabs.Find(t => ReferenceEquals(t.Item, item));
        if (ws == null || ReferenceEquals(ws, _active)) return;
        SaveActiveEdits();
        _active = ws;
        LoadWorkspaceIntoUi(ws);
    }

    private void LoadWorkspaceIntoUi(Workspace ws)
    {
        ExitSplitMode();
        if (SplitRoot.Children.Count > 0 && !ReferenceEquals(SplitRoot.Children[0], ws.Root))
        {
            SplitRoot.Children.Clear();
        }
        if (!ReferenceEquals(ws.Root.Parent, SplitRoot))
        {
            SplitRoot.Children.Clear();
            SplitRoot.Children.Add(ws.Root);
        }
        RebuildSplitLeaves();
        RefreshTabHeader(ws);
        NotifyPaneStatus(ws.ActivePane);
        var pane = ws.ActivePane;
        if (pane != null && pane.State.PendingFullRescan && pane.State.Result != null && !pane.State.Scanning)
        {
            pane.State.PendingFullRescan = false;
            DispatcherQueue.TryEnqueue(() =>
            {
                if (ReferenceEquals(_active, ws) && !pane.State.Scanning && pane.State.Result != null && pane.State.View != null)
                    pane.FullRescanInPlace();
            });
        }
    }

    private void DisposeWorkspace(Workspace ws)
    {
        if (ws == null) return;
        foreach (var p in ws.Panes) p.Dispose();
        ws.Panes.Clear();
        ws.Root.Children.Clear();
    }
}
