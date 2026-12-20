using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DiskMap;

public sealed partial class MainWindow
{
    // 分屏预览布局过渡：面板按真实布局逐帧改变宽高（工具栏实时重排，不拉伸文字与控件），
    // 内部树图内容区由 PaneView 保持旧布局并按新尺寸整块缩放绘制（缩略图式）
    private sealed class SplitAnimEntry
    {
        public FrameworkElement Visual;
        public PaneView Pane;
        public TranslateTransform Translate;
        public RectangleGeometry ClipGeo;
        public RectangleGeometry OrigClip;
        public Rect From;
        public Rect To;
        public double FromOpacity = 1;
        public double ToOpacity = 1;
        public bool Detached;
        public bool Ghost;
        public int GhostMode;
        public Rect CurrentRect;
        public bool TopHosted;
        public Panel TopOrigParent;
        public int TopOrigIndex;
        public int TopGridRow;
        public int TopGridCol;
        public int TopGridRowSpan;
        public int TopGridColSpan;
        public double OrigWidth;
        public double OrigHeight;
        public HorizontalAlignment OrigH;
        public VerticalAlignment OrigV;
        public Action Completed;
    }

    private const double SplitAnimEnterMs = 280;
    private const double SplitAnimMoveMs = 260;
    private const double SplitAnimExitMs = 200;
    private readonly List<SplitAnimEntry> _splitAnimEntries = new();
    private DispatcherTimer _splitAnimTimer;
    private readonly Stopwatch _splitAnimWatch = new();
    private double _splitAnimMs = SplitAnimMoveMs;
    private bool _splitAnimExitEase;
    private readonly List<(FrameworkElement Element, int Z)> _splitZOrderSaved = new();
    private SplitAnimEntry _ghostMorphEntry;
    private Rect? _ghostCurWinRect;
    private const double GhostVisMs = 180;
    private const double GhostScaleMin = 0.84;
    private DispatcherTimer _ghostVisTimer;
    private readonly Stopwatch _ghostVisWatch = new();
    private double _ghostVisFrom = 1;
    private double _ghostVisTo = 1;
    private double _ghostVisT = 1;
    private double _ghostBaseOpacity = 1;
    private bool _ghostAppearPending;

    private Rect CurrentGhostWindowRect(Rect fallbackHost)
    {
        if (_ghostCurWinRect is Rect cur && cur.Width > 1 && cur.Height > 1) return cur;
        if (SplitGhostPopup.IsOpen)
        {
            double w = SplitGhost.Width > 1 ? SplitGhost.Width : SplitGhostWidth;
            double h = SplitGhost.Height > 1 ? SplitGhost.Height : SplitGhostHeight;
            return new Rect(SplitGhostPopup.HorizontalOffset, SplitGhostPopup.VerticalOffset, w, h);
        }
        return SplitHostToWindowRect(fallbackHost);
    }

    private Rect SplitHostToWindowRect(Rect r)
    {
        try
        {
            return SplitHost.TransformToVisual(RootGrid).TransformBounds(r);
        }
        catch
        {
            return r;
        }
    }

    // 跟随鼠标的框出现/消失：渐显放大 / 渐隐缩小（最小保留 GhostScaleMin，不从零缩放）
    private void ApplyGhostLook()
    {
        if (SplitGhost.RenderTransform is not ScaleTransform st)
        {
            st = new ScaleTransform { ScaleX = 1, ScaleY = 1 };
            SplitGhost.RenderTransformOrigin = new Point(0.5, 0.5);
            SplitGhost.RenderTransform = st;
        }
        double s = GhostScaleMin + (1 - GhostScaleMin) * _ghostVisT;
        st.ScaleX = s;
        st.ScaleY = s;
        SplitGhost.Opacity = _ghostBaseOpacity * _ghostVisT;
    }

    private void BeginGhostAppear()
    {
        _ghostAppearPending = true;
        _ghostBaseOpacity = 1;
        _ghostVisT = 0;
        _ghostVisFrom = 0;
        _ghostVisTo = 1;
        _ghostVisTimer?.Stop();
        ApplyGhostLook();
    }

    private void StartGhostVis(bool appear)
    {
        double target = appear ? 1 : 0;
        double from = _ghostVisT;
        _ghostVisFrom = from;
        _ghostVisTo = target;
        if (Math.Abs(from - target) < 0.001)
        {
            _ghostVisT = target;
            ApplyGhostLook();
            return;
        }
        _ghostVisWatch.Restart();
        if (_ghostVisTimer == null)
        {
            _ghostVisTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            _ghostVisTimer.Tick += (_, _) => GhostVisTick();
        }
        _ghostVisTimer.Start();
    }

    private void GhostVisTick()
    {
        double p = Math.Clamp(_ghostVisWatch.Elapsed.TotalMilliseconds / GhostVisMs, 0, 1);
        bool appearing = _ghostVisTo > 0.5;
        double k = appearing ? SplitEaseIn(p) : SplitEaseOut(p);
        _ghostVisT = Math.Clamp(_ghostVisFrom + (_ghostVisTo - _ghostVisFrom) * k, 0, 1);
        ApplyGhostLook();
        if (p < 1) return;
        _ghostVisTimer?.Stop();
        _ghostVisT = _ghostVisTo;
        ApplyGhostLook();
        if (appearing) return;
        SplitGhostPopup.IsOpen = false;
        _ghostVisT = 1;
        _ghostVisFrom = 1;
        _ghostVisTo = 1;
        _ghostBaseOpacity = 1;
        ApplyGhostLook();
    }

    private void ResetGhostVisual()
    {
        _ghostVisTimer?.Stop();
        SplitGhost.Width = SplitGhostWidth;
        SplitGhost.Height = SplitGhostHeight;
        SplitGhost.CornerRadius = new CornerRadius(10);
        _ghostBaseOpacity = 1;
        _ghostVisFrom = 1;
        _ghostVisTo = 1;
        _ghostVisT = 1;
        ApplyGhostLook();
        SplitGhostPopup.IsOpen = false;
    }

    private void SplitSyncGhostFollow(double wx, double wy, double winW, double winH)
    {
        if (_ghostMorphEntry != null)
        {
            if (_ghostMorphEntry.GhostMode == 1) _ghostMorphEntry.To = ComputeGhostRect(wx, wy, winW, winH);
            return;
        }
        ShowGhostNearCursor(wx, wy, winW, winH);
    }

    private SplitAnimEntry CreateGhostMorphEntry(Rect fromWin, Rect toWin, bool entering)
    {
        if (_ghostAppearPending)
        {
            _ghostAppearPending = false;
            StartGhostVis(true);
        }
        var e = new SplitAnimEntry { Ghost = true, GhostMode = entering ? 0 : 1, From = fromWin, To = toWin };
        _ghostMorphEntry = e;
        return e;
    }

    private void SplitElevatePreviewPane()
    {
        SplitRestoreZOrder();
        DependencyObject node = _previewPane?.Root;
        int z = 100000;
        while (node is FrameworkElement fe)
        {
            if (ReferenceEquals(fe, _active?.Root) || ReferenceEquals(fe, SplitRoot) || ReferenceEquals(fe, SplitHost)) break;
            if (fe.Parent is not Panel parent) break;
            _splitZOrderSaved.Add((fe, Canvas.GetZIndex(fe)));
            Canvas.SetZIndex(fe, z++);
            node = parent;
        }
    }

    private void SplitRestoreZOrder()
    {
        if (_splitZOrderSaved.Count == 0) return;
        for (int i = _splitZOrderSaved.Count - 1; i >= 0; i--)
        {
            var (element, z) = _splitZOrderSaved[i];
            try
            {
                Canvas.SetZIndex(element, z);
            }
            catch
            {
            }
        }
        _splitZOrderSaved.Clear();
    }

    private static double SplitEaseIn(double p)
    {
        return SplitBezierEase(p, 0.05, 0.7, 0.1, 1.0);
    }

    private static double SplitEaseOut(double p)
    {
        return SplitBezierEase(p, 0.3, 0.0, 0.8, 0.15);
    }

    private static double SplitBezierEase(double x, double x1, double y1, double x2, double y2)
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

    private static Rect SplitLerpRect(Rect a, Rect b, double t)
    {
        double x = a.X + (b.X - a.X) * t;
        double y = a.Y + (b.Y - a.Y) * t;
        double w = a.Width + (b.Width - a.Width) * t;
        double h = a.Height + (b.Height - a.Height) * t;
        return new Rect(x, y, Math.Max(1, w), Math.Max(1, h));
    }

    private static double SplitRectDiff(Rect a, Rect b)
    {
        return Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Width - b.Width) + Math.Abs(a.Height - b.Height);
    }

    private void ApplySplitAnimFrame(SplitAnimEntry e, double ease)
    {
        if (e.Ghost)
        {
            Rect g = SplitLerpRect(e.From, e.To, ease);
            e.CurrentRect = g;
            _ghostCurWinRect = g;
            SplitGhost.Width = g.Width;
            SplitGhost.Height = g.Height;
            SplitGhostPopup.HorizontalOffset = g.X;
            SplitGhostPopup.VerticalOffset = g.Y;
            SplitGhostPopup.IsOpen = true;
            if (e.GhostMode == 0)
            {
                SplitGhost.CornerRadius = new CornerRadius(10 - 2 * ease);
                _ghostBaseOpacity = ease < 0.72 ? 1 : Math.Max(0, (1 - ease) / 0.28);
            }
            else
            {
                SplitGhost.CornerRadius = new CornerRadius(8 + 2 * ease);
                _ghostBaseOpacity = ease < 0.28 ? ease / 0.28 : 1;
            }
            ApplyGhostLook();
            return;
        }
        if (e.Visual == null) return;
        Rect cur = SplitLerpRect(e.From, e.To, ease);
        if (e.ClipGeo != null) e.ClipGeo.Rect = new Rect(0, 0, cur.Width, cur.Height);
        if (e.Detached || e.TopHosted)
        {
            e.Visual.Width = cur.Width;
            e.Visual.Height = cur.Height;
            Canvas.SetLeft(e.Visual, cur.X);
            Canvas.SetTop(e.Visual, cur.Y);
        }
        else
        {
            e.Visual.Width = cur.Width;
            e.Visual.Height = cur.Height;
            if (e.Translate != null)
            {
                e.Translate.X = cur.X - e.To.X;
                e.Translate.Y = cur.Y - e.To.Y;
            }
        }
        if (e.FromOpacity != e.ToOpacity) e.Visual.Opacity = e.FromOpacity + (e.ToOpacity - e.FromOpacity) * ease;
    }

    private void StartSplitAnim(List<SplitAnimEntry> entries, bool exitEase, double ms)
    {
        CancelSplitAnim();
        if (entries == null || entries.Count == 0) return;
        // 占位面板的过渡动画置顶，避免从鼠标位置飞入或换位时被相邻容器遮挡
        if (_previewActive && _previewPane != null) SplitElevatePreviewPane();
        _splitAnimExitEase = exitEase;
        _splitAnimMs = ms;
        _splitAnimWatch.Restart();
        foreach (var e in entries)
        {
            if (e.Ghost)
            {
                _splitAnimEntries.Add(e);
                continue;
            }
            if (e.Visual == null) continue;
            e.Pane?.BeginSplitScaleHold();
            e.OrigClip = e.Visual.Clip;
            e.ClipGeo = new RectangleGeometry { Rect = new Rect(0, 0, e.From.Width, e.From.Height) };
            e.Visual.Clip = e.ClipGeo;
            bool top = !e.Detached && _previewPane != null && ReferenceEquals(e.Pane, _previewPane);
            if (top)
            {
                // 占位面板过渡期间挂到最上层浮动 Canvas 逐帧定位，保证不被任何已有容器遮挡
                e.TopHosted = true;
                e.OrigWidth = e.Visual.Width;
                e.OrigHeight = e.Visual.Height;
                e.OrigH = e.Visual.HorizontalAlignment;
                e.OrigV = e.Visual.VerticalAlignment;
                if (e.Visual.Parent is Panel oldParent)
                {
                    e.TopOrigParent = oldParent;
                    e.TopOrigIndex = oldParent.Children.IndexOf(e.Visual);
                    e.TopGridRow = Grid.GetRow(e.Visual);
                    e.TopGridCol = Grid.GetColumn(e.Visual);
                    e.TopGridRowSpan = Grid.GetRowSpan(e.Visual);
                    e.TopGridColSpan = Grid.GetColumnSpan(e.Visual);
                    oldParent.Children.Remove(e.Visual);
                }
                e.Visual.HorizontalAlignment = HorizontalAlignment.Left;
                e.Visual.VerticalAlignment = VerticalAlignment.Top;
                e.Visual.RenderTransform = null;
                e.Visual.Opacity = 1;
                SplitFloatLayer.Children.Add(e.Visual);
                Canvas.SetLeft(e.Visual, e.From.X);
                Canvas.SetTop(e.Visual, e.From.Y);
                e.Visual.Width = e.From.Width;
                e.Visual.Height = e.From.Height;
            }
            else if (!e.Detached)
            {
                e.OrigWidth = e.Visual.Width;
                e.OrigHeight = e.Visual.Height;
                e.OrigH = e.Visual.HorizontalAlignment;
                e.OrigV = e.Visual.VerticalAlignment;
                e.Visual.HorizontalAlignment = HorizontalAlignment.Left;
                e.Visual.VerticalAlignment = VerticalAlignment.Top;
                e.Translate = new TranslateTransform();
                e.Visual.RenderTransformOrigin = new Point(0, 0);
                e.Visual.RenderTransform = e.Translate;
                e.Visual.Opacity = 1;
            }
            _splitAnimEntries.Add(e);
        }
        if (_splitAnimEntries.Count == 0) return;
        if (_splitAnimTimer == null)
        {
            _splitAnimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
            _splitAnimTimer.Tick += (_, _) => SplitAnimTick();
        }
        double first = exitEase ? SplitEaseOut(0) : SplitEaseIn(0);
        foreach (var e in _splitAnimEntries) ApplySplitAnimFrame(e, first);
        _splitAnimTimer.Start();
    }

    private void SplitAnimTick()
    {
        if (_splitAnimEntries.Count == 0)
        {
            _splitAnimTimer?.Stop();
            return;
        }
        double p = Math.Clamp(_splitAnimWatch.Elapsed.TotalMilliseconds / _splitAnimMs, 0, 1);
        double ease = _splitAnimExitEase ? SplitEaseOut(p) : SplitEaseIn(p);
        foreach (var e in _splitAnimEntries) ApplySplitAnimFrame(e, ease);
        if (p >= 1) CompleteSplitAnim();
    }

    private void RestoreSplitEntry(SplitAnimEntry e, bool completed)
    {
        if (e.Ghost)
        {
            if (completed)
            {
                ResetGhostVisual();
                if (e.GhostMode == 1)
                {
                    _ghostCurWinRect = e.To;
                    SplitGhostPopup.HorizontalOffset = e.To.X;
                    SplitGhostPopup.VerticalOffset = e.To.Y;
                    SplitGhostPopup.IsOpen = true;
                }
                else
                {
                    _ghostCurWinRect = null;
                }
            }
            else
            {
                _ghostCurWinRect = e.CurrentRect.Width > 1 && e.CurrentRect.Height > 1 ? e.CurrentRect : null;
                ResetGhostVisual();
            }
            if (ReferenceEquals(_ghostMorphEntry, e)) _ghostMorphEntry = null;
            return;
        }
        if (e.Detached)
        {
            e.Completed?.Invoke();
            return;
        }
        if (e.TopHosted && e.Visual != null)
        {
            SplitFloatLayer.Children.Remove(e.Visual);
            Grid.SetRow(e.Visual, e.TopGridRow);
            Grid.SetColumn(e.Visual, e.TopGridCol);
            Grid.SetRowSpan(e.Visual, e.TopGridRowSpan);
            Grid.SetColumnSpan(e.Visual, e.TopGridColSpan);
            if (e.TopOrigParent != null)
            {
                int idx = Math.Clamp(e.TopOrigIndex, 0, e.TopOrigParent.Children.Count);
                e.TopOrigParent.Children.Insert(idx, e.Visual);
            }
        }
        if (e.Visual != null)
        {
            e.Visual.RenderTransform = null;
            e.Visual.Clip = e.OrigClip;
            e.Visual.Width = e.OrigWidth;
            e.Visual.Height = e.OrigHeight;
            e.Visual.HorizontalAlignment = e.OrigH;
            e.Visual.VerticalAlignment = e.OrigV;
            e.Visual.Opacity = 1;
        }
        e.Pane?.EndSplitScaleHold();
    }

    private void CompleteSplitAnim()
    {
        _splitAnimTimer?.Stop();
        SplitRestoreZOrder();
        if (_splitAnimEntries.Count == 0) return;
        var list = new List<SplitAnimEntry>(_splitAnimEntries);
        _splitAnimEntries.Clear();
        foreach (var e in list) RestoreSplitEntry(e, true);
    }

    private void CancelSplitAnim()
    {
        _splitAnimTimer?.Stop();
        SplitRestoreZOrder();
        if (_splitAnimEntries.Count == 0) return;
        var list = new List<SplitAnimEntry>(_splitAnimEntries);
        _splitAnimEntries.Clear();
        foreach (var e in list) RestoreSplitEntry(e, false);
    }

    private Rect SplitLayoutRect(FrameworkElement fe)
    {
        try
        {
            if (fe == null || fe.ActualWidth <= 0 || fe.ActualHeight <= 0) return default;
            return fe.TransformToVisual(SplitHost).TransformBounds(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight));
        }
        catch
        {
            return default;
        }
    }

    private Rect SplitAnimatedOrLayoutRect(FrameworkElement fe)
    {
        if (_splitAnimEntries.Count > 0)
        {
            double p = Math.Clamp(_splitAnimWatch.Elapsed.TotalMilliseconds / _splitAnimMs, 0, 1);
            double ease = _splitAnimExitEase ? SplitEaseOut(p) : SplitEaseIn(p);
            foreach (var e in _splitAnimEntries)
            {
                if (!e.Detached && ReferenceEquals(e.Visual, fe)) return SplitLerpRect(e.From, e.To, ease);
            }
        }
        return SplitLayoutRect(fe);
    }

    private Dictionary<FrameworkElement, Rect> SnapshotSplitVisuals()
    {
        var snap = new Dictionary<FrameworkElement, Rect>();
        if (_active != null)
        {
            foreach (var pane in _active.Panes)
            {
                if (pane?.Root == null) continue;
                Rect r = SplitAnimatedOrLayoutRect(pane.Root);
                if (r.Width > 0 && r.Height > 0) snap[pane.Root] = r;
            }
        }
        if (_previewActive && _previewPane?.Root != null)
        {
            var fe = _previewPane.Root;
            if (!snap.ContainsKey(fe))
            {
                Rect r = SplitAnimatedOrLayoutRect(fe);
                if (r.Width > 0 && r.Height > 0) snap[fe] = r;
            }
        }
        return snap;
    }

    private IEnumerable<(PaneView Pane, FrameworkElement Visual)> EnumerateSplitAnimPanes()
    {
        if (_active != null)
        {
            foreach (var pane in _active.Panes)
            {
                if (pane?.Root != null) yield return (pane, pane.Root);
            }
        }
        if (_previewActive && _previewPane?.Root != null) yield return (_previewPane, _previewPane.Root);
    }

    private bool IsInSplitHostTree(DependencyObject fe)
    {
        DependencyObject cur = fe;
        for (int i = 0; i < 96 && cur != null; i++)
        {
            if (ReferenceEquals(cur, SplitHost)) return true;
            cur = VisualTreeHelper.GetParent(cur);
        }
        return false;
    }

    private List<SplitAnimEntry> BuildSplitLayoutEntries(Dictionary<FrameworkElement, Rect> snap, Rect? ghostForNewPreview)
    {
        var list = new List<SplitAnimEntry>();
        foreach (var (pane, fe) in EnumerateSplitAnimPanes())
        {
            if (!IsInSplitHostTree(fe)) continue;
            Rect to = SplitLayoutRect(fe);
            if (to.Width < 1 || to.Height < 1) continue;
            Rect from;
            if (snap != null && snap.TryGetValue(fe, out Rect old)) from = old;
            else if (ghostForNewPreview is Rect g && ReferenceEquals(fe, _previewPane?.Root))
            {
                // 新占位面板直接出现在目标位置并渐显，移动与变形由跟随鼠标的框承担
                list.Add(new SplitAnimEntry { Visual = fe, Pane = pane, From = to, To = to, FromOpacity = 0, ToOpacity = 1 });
                continue;
            }
            else continue;
            if (from.Width < 1 || from.Height < 1) continue;
            if (SplitRectDiff(from, to) < 0.75) continue;
            list.Add(new SplitAnimEntry { Visual = fe, Pane = pane, From = from, To = to });
        }
        return list;
    }

    private void AddSplitRetireEntry(List<SplitAnimEntry> list, PaneView pane, Dictionary<FrameworkElement, Rect> snap, Rect? target)
    {
        var fe = pane?.Root;
        if (fe == null)
        {
            pane?.Dispose();
            return;
        }
        Rect from = snap != null && snap.TryGetValue(fe, out Rect old) ? old : SplitLayoutRect(fe);
        if (from.Width < 1 || from.Height < 1)
        {
            pane.Dispose();
            return;
        }
        Rect morphFromHost = from;
        if (pane?.ContentCard != null)
        {
            Rect card = SplitLayoutRect(pane.ContentCard);
            if (card.Width > 1 && card.Height > 1) morphFromHost = card;
        }
        if (fe.Parent is Panel p) p.Children.Remove(fe);
        fe.RenderTransform = null;
        fe.Opacity = 1;
        fe.Width = from.Width;
        fe.Height = from.Height;
        fe.HorizontalAlignment = HorizontalAlignment.Left;
        fe.VerticalAlignment = VerticalAlignment.Top;
        Canvas.SetLeft(fe, from.X);
        Canvas.SetTop(fe, from.Y);
        SplitFloatLayer.Children.Add(fe);
        bool morphGhost = target is Rect ghostHost && ghostHost.Width > 1 && ghostHost.Height > 1;
        Rect to = morphGhost ? from : target ?? new Rect(from.X + from.Width * 0.08, from.Y + from.Height * 0.08,
            Math.Max(1, from.Width * 0.84), Math.Max(1, from.Height * 0.84));
        list.Add(new SplitAnimEntry
        {
            Visual = fe,
            Pane = pane,
            From = from,
            To = to,
            FromOpacity = 1,
            ToOpacity = 0,
            Detached = true,
            Completed = () =>
            {
                SplitFloatLayer.Children.Remove(fe);
                pane.Dispose();
            },
        });
        if (morphGhost)
        {
            // 加号与工具栏原地渐隐，跟随鼠标的框从加号按钮容器（蓝框区域）变形飞回鼠标旁
            Rect ghostWin = SplitHostToWindowRect(target.Value);
            list.Add(CreateGhostMorphEntry(SplitHostToWindowRect(morphFromHost), ghostWin, false));
        }
    }

    private Rect ComputeGhostRect(double wx, double wy, double winW, double winH)
    {
        double gx = wx < winW / 2 ? wx + SplitGhostGap : wx - SplitGhostGap - SplitGhostWidth;
        double gy = wy > winH / 2 ? wy - SplitGhostGap - SplitGhostHeight : wy + SplitGhostGap;
        return new Rect(gx, gy, SplitGhostWidth, SplitGhostHeight);
    }

    private Rect GhostRectInSplitHost(double wx, double wy, double winW, double winH)
    {
        double gx;
        double gy;
        if (SplitGhostPopup.IsOpen)
        {
            gx = SplitGhostPopup.HorizontalOffset;
            gy = SplitGhostPopup.VerticalOffset;
        }
        else
        {
            Rect r = ComputeGhostRect(wx, wy, winW, winH);
            gx = r.X;
            gy = r.Y;
        }
        try
        {
            return RootGrid.TransformToVisual(SplitHost).TransformBounds(new Rect(gx, gy, SplitGhostWidth, SplitGhostHeight));
        }
        catch
        {
            return new Rect(gx, gy, SplitGhostWidth, SplitGhostHeight);
        }
    }
}
