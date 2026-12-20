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
    // 分屏预览布局过渡：布局重排后给叶面板加临时 RenderTransform，从旧矩形逐帧插值到新矩形
    private sealed class SplitAnimEntry
    {
        public FrameworkElement Visual;
        public CompositeTransform Transform;
        public Rect Base;
        public Rect From;
        public Rect To;
        public double FromOpacity = 1;
        public double ToOpacity = 1;
        public bool Detached;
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
        return new Rect(x, y, Math.Max(0, w), Math.Max(0, h));
    }

    private static double SplitRectDiff(Rect a, Rect b)
    {
        return Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) + Math.Abs(a.Width - b.Width) + Math.Abs(a.Height - b.Height);
    }

    private static CompositeTransform EnsureSplitTransform(FrameworkElement fe)
    {
        if (fe.RenderTransform is CompositeTransform ct && fe.RenderTransformOrigin.X == 0 && fe.RenderTransformOrigin.Y == 0) return ct;
        ct = new CompositeTransform();
        fe.RenderTransformOrigin = new Point(0, 0);
        fe.RenderTransform = ct;
        return ct;
    }

    private void ApplySplitAnimFrame(SplitAnimEntry e, double ease)
    {
        if (e.Visual == null || e.Transform == null) return;
        Rect cur = SplitLerpRect(e.From, e.To, ease);
        double sx = e.Base.Width > 0.01 ? cur.Width / e.Base.Width : 1;
        double sy = e.Base.Height > 0.01 ? cur.Height / e.Base.Height : 1;
        e.Transform.ScaleX = sx;
        e.Transform.ScaleY = sy;
        e.Transform.TranslateX = cur.X - e.Base.X;
        e.Transform.TranslateY = cur.Y - e.Base.Y;
        if (e.FromOpacity != e.ToOpacity) e.Visual.Opacity = e.FromOpacity + (e.ToOpacity - e.FromOpacity) * ease;
    }

    private void StartSplitAnim(List<SplitAnimEntry> entries, bool exitEase, double ms)
    {
        CancelSplitAnim();
        if (entries == null || entries.Count == 0) return;
        _splitAnimExitEase = exitEase;
        _splitAnimMs = ms;
        _splitAnimWatch.Restart();
        foreach (var e in entries)
        {
            if (e.Visual == null) continue;
            e.Transform = EnsureSplitTransform(e.Visual);
            if (!e.Detached && e.FromOpacity == 1 && e.ToOpacity == 1) e.Visual.Opacity = 1;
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

    private void CompleteSplitAnim()
    {
        _splitAnimTimer?.Stop();
        if (_splitAnimEntries.Count == 0) return;
        var list = new List<SplitAnimEntry>(_splitAnimEntries);
        _splitAnimEntries.Clear();
        foreach (var e in list)
        {
            if (!e.Detached && e.Visual != null)
            {
                e.Visual.RenderTransform = null;
                e.Visual.Opacity = 1;
            }
            e.Completed?.Invoke();
        }
    }

    private void CancelSplitAnim()
    {
        _splitAnimTimer?.Stop();
        if (_splitAnimEntries.Count == 0) return;
        var list = new List<SplitAnimEntry>(_splitAnimEntries);
        _splitAnimEntries.Clear();
        foreach (var e in list)
        {
            if (e.Detached)
            {
                e.Completed?.Invoke();
                continue;
            }
            if (e.Visual != null)
            {
                e.Visual.RenderTransform = null;
                e.Visual.Opacity = 1;
            }
        }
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

    private IEnumerable<FrameworkElement> EnumerateSplitAnimVisuals()
    {
        if (_active != null)
        {
            foreach (var pane in _active.Panes)
            {
                if (pane?.Root != null) yield return pane.Root;
            }
        }
        if (_previewActive && _previewPane?.Root != null) yield return _previewPane.Root;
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
        foreach (var fe in EnumerateSplitAnimVisuals())
        {
            if (!IsInSplitHostTree(fe)) continue;
            Rect to = SplitLayoutRect(fe);
            if (to.Width < 1 || to.Height < 1) continue;
            Rect from;
            if (snap != null && snap.TryGetValue(fe, out Rect old)) from = old;
            else if (ghostForNewPreview is Rect g && ReferenceEquals(fe, _previewPane?.Root)) from = g;
            else continue;
            if (from.Width < 1 || from.Height < 1) continue;
            if (SplitRectDiff(from, to) < 0.75) continue;
            list.Add(new SplitAnimEntry { Visual = fe, Base = to, From = from, To = to });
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
        double aw = fe.ActualWidth;
        double ah = fe.ActualHeight;
        if (aw < 1 || ah < 1)
        {
            aw = from.Width;
            ah = from.Height;
        }
        if (fe.Parent is Panel p) p.Children.Remove(fe);
        fe.RenderTransform = null;
        fe.Opacity = 1;
        fe.Width = aw;
        fe.Height = ah;
        fe.HorizontalAlignment = HorizontalAlignment.Left;
        fe.VerticalAlignment = VerticalAlignment.Top;
        Canvas.SetLeft(fe, from.X);
        Canvas.SetTop(fe, from.Y);
        SplitFloatLayer.Children.Add(fe);
        Rect to = target ?? new Rect(from.X + from.Width * 0.08, from.Y + from.Height * 0.08,
            Math.Max(1, from.Width * 0.84), Math.Max(1, from.Height * 0.84));
        list.Add(new SplitAnimEntry
        {
            Visual = fe,
            Base = new Rect(from.X, from.Y, aw, ah),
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
