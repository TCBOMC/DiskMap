using System;
using System.Collections.Generic;
using System.IO;
using DiskMap.Services;
using Microsoft.UI.Xaml;

namespace DiskMap;

public sealed partial class MainWindow
{
    private readonly struct WatchEvent
    {
        public readonly byte Kind; // 0 Created, 1 Changed, 2 Deleted, 3 RenamedOld, 4 RenamedNew
        public readonly string Path;

        public WatchEvent(byte kind, string path)
        {
            Kind = kind;
            Path = path;
        }
    }

    private DispatcherTimer _watchTimer;

    private void StartWatcher(ScanTab tab)
    {
        if (tab == null) return;
        StopWatcher(tab);
        if (tab.Result == null || tab.View == null) return;
        string root = tab.Result.RootPath;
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
            w.Created += (_, e) => EnqueueWatch(tab, 0, e.FullPath);
            w.Changed += (_, e) => EnqueueWatch(tab, 1, e.FullPath);
            w.Deleted += (_, e) => EnqueueWatch(tab, 2, e.FullPath);
            w.Renamed += (_, e) =>
            {
                EnqueueWatch(tab, 3, e.OldFullPath);
                EnqueueWatch(tab, 4, e.FullPath);
            };
            w.Error += (_, _) => { tab.WatchOverflow = true; };
            tab.Watcher = w;
            w.EnableRaisingEvents = true;
        }
        catch
        {
            tab.Watcher = null;
            if (w != null)
            {
                try { w.Dispose(); } catch { }
            }
        }
    }

    private void StopWatcher(ScanTab tab)
    {
        if (tab == null) return;
        var w = tab.Watcher;
        tab.Watcher = null;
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
        while (tab.WatchQueue.TryDequeue(out _)) { }
        tab.WatchOverflow = false;
        tab.PendingFullRescan = false;
    }

    private void EnqueueWatch(ScanTab tab, byte kind, string path)
    {
        if (tab == null || string.IsNullOrEmpty(path)) return;
        if (tab.Watcher == null) return;
        tab.WatchQueue.Enqueue(new WatchEvent(kind, path));
    }

    private void EnsureWatchTimer()
    {
        bool any = false;
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (_tabs[i].Watcher != null || _tabs[i].WatchOverflow) { any = true; break; }
        }
        if (!any)
        {
            if (_watchTimer != null && _watchTimer.IsEnabled) _watchTimer.Stop();
            return;
        }
        if (_watchTimer == null)
        {
            _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _watchTimer.Tick += WatchTimer_Tick;
        }
        if (!_watchTimer.IsEnabled) _watchTimer.Start();
    }

    private void WatchTimer_Tick(object sender, object e)
    {
        var snapshot = _tabs.ToArray();
        for (int i = 0; i < snapshot.Length; i++)
        {
            var tab = snapshot[i];
            if (tab.Watcher == null && !tab.WatchOverflow) continue;
            if (tab.WatchOverflow)
            {
                tab.WatchOverflow = false;
                while (tab.WatchQueue.TryDequeue(out _)) { }
                if (tab.Scanning)
                {
                    tab.PendingFullRescan = true;
                    continue;
                }
                if (ReferenceEquals(tab, _active))
                {
                    FullRescanInPlace(tab);
                }
                else
                {
                    tab.PendingFullRescan = true;
                }
                continue;
            }
            if (tab.WatchQueue.IsEmpty) continue;
            try
            {
                ProcessWatchEvents(tab, ReferenceEquals(tab, _active));
            }
            catch (Exception ex)
            {
                CrashLog.Write("WatchTimer_Tick", ex);
            }
        }
        EnsureWatchTimer();
    }

    /// <summary>
    /// 每个 tick 把本秒内积压的变更路径按当前磁盘最终状态逐一处理：
    /// 目录 -> 只重扫该目录子树；文件 -> 只更新该文件节点；已不存在 -> 删除对应节点。
    /// </summary>
    private void ProcessWatchEvents(ScanTab tab, bool active)
    {
        var affected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        while (tab.WatchQueue.TryDequeue(out WatchEvent ev))
        {
            string p = ev.Path;
            if (string.IsNullOrEmpty(p)) continue;
            // 目录时间戳变化（子项增删引起）由子项事件处理，避免整目录反复重扫
            if (ev.Kind == 1 && Directory.Exists(p)) continue;
            affected.Add(p);
        }
        if (affected.Count == 0) return;
        ApplyIncrementalChanges(tab, affected, active);
    }

    /// <summary>
    /// 按当前磁盘最终状态增量处理一批变化路径：目录 -> 只重扫该目录子树；
    /// 文件 -> 只更新该文件节点；已不存在 -> 删除对应节点。全程保留当前缩放视图与选中项。
    /// </summary>
    private void ApplyIncrementalChanges(ScanTab tab, IEnumerable<string> changedPaths, bool active)
    {
        if (tab == null || changedPaths == null || tab.Result == null || tab.View == null) return;
        var data = tab.Result;
        ulong cluster = data.Info.ClusterSize > 0 ? data.Info.ClusterSize : 4096;

        string viewRootPath = tab.ViewRoot > 0 && tab.ViewRoot < tab.View.Count ? data.GetPath(tab.ViewRoot) : null;
        string selPath = tab.SelectedNode >= 0 && tab.SelectedNode < tab.View.Count &&
                         (data.GetNode(tab.SelectedNode).Flags & MutableScanData.FlagDeleted) == 0
            ? data.GetPath(tab.SelectedNode) : null;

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

        tab.View.ApplyFilter(tab.Filter);
        RestoreViewAndSelection(tab, data, viewRootPath, selPath);
        tab.LatestStatus = ComputeStatusAfterScan(tab);
        if (active)
        {
            RebuildLayout();
            UpdateBreadcrumb();
            UpdateNavButtons();
            UpdateStatusAfterScan();
        }
    }

    /// <summary>
    /// 监听缓冲溢出后：在当前数据源上重新枚举整棵树（不触发整体重扫、不切换视图），
    /// 并保持当前缩放视图与选中项。
    /// </summary>
    private void FullRescanInPlace(ScanTab tab)
    {
        if (tab == null || tab.Result == null || tab.View == null) return;
        var data = tab.Result;
        ulong cluster = data.Info.ClusterSize > 0 ? data.Info.ClusterSize : 4096;
        string viewRootPath = tab.ViewRoot > 0 && tab.ViewRoot < tab.View.Count ? data.GetPath(tab.ViewRoot) : null;
        string selPath = tab.SelectedNode >= 0 && tab.SelectedNode < tab.View.Count &&
                         (data.GetNode(tab.SelectedNode).Flags & MutableScanData.FlagDeleted) == 0
            ? data.GetPath(tab.SelectedNode) : null;
        data.RescanRoot(cluster);
        tab.View.ApplyFilter(tab.Filter);
        RestoreViewAndSelection(tab, data, viewRootPath, selPath);
        tab.LatestStatus = ComputeStatusAfterScan(tab);
        if (ReferenceEquals(tab, _active))
        {
            RebuildLayout();
            UpdateBreadcrumb();
            UpdateNavButtons();
            UpdateStatusAfterScan();
        }
    }

    /// <summary>按路径重新映射缩放视图根与选中项；路径已不存在时回到根视图。</summary>
    private static void RestoreViewAndSelection(ScanTab tab, MutableScanData data, string viewRootPath, string selPath)
    {
        int newRoot = 0;
        if (!string.IsNullOrEmpty(viewRootPath))
        {
            int mapped = data.FindNodeByPath(viewRootPath);
            if (mapped > 0 && mapped < tab.View.Count && (tab.Filter.IsEmpty || tab.View.Excluded[mapped] == 0))
                newRoot = mapped;
        }
        if (newRoot != tab.ViewRoot)
        {
            tab.ViewRoot = newRoot;
            tab.NavBack.Clear();
        }
        tab.SelectedNode = -1;
        if (!string.IsNullOrEmpty(selPath))
        {
            int mapped = data.FindNodeByPath(selPath);
            if (mapped >= 0 && mapped < tab.View.Count && (tab.Filter.IsEmpty || tab.View.Excluded[mapped] == 0))
                tab.SelectedNode = mapped;
        }
    }
}
