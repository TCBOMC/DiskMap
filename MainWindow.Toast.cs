using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation;
using Windows.UI;

namespace DiskMap;

public sealed partial class MainWindow
{
    /// <summary>右上角 toast 卡片的两个槽位（新消息与正在退场的旧消息可同时动画）。</summary>
    private sealed class ToastSlot
    {
        public Border Card;
        public Border Scrim;
        public TranslateTransform Transform;
        public FontIcon Icon;
        public TextBlock Title;
        public TextBlock Message;
        public Storyboard Anim;
        public InfoBarSeverity Severity;
        public bool Exiting;
    }

    private ToastSlot _toastA;
    private ToastSlot _toastB;
    private ToastSlot _toastLive;

    private void EnsureToastSlots()
    {
        if (_toastA != null) return;
        _toastA = new ToastSlot
        {
            Card = ToastCardA,
            Scrim = ToastScrimA,
            Transform = ToastTransformA,
            Icon = ToastIconA,
            Title = ToastTitleA,
            Message = ToastMessageA,
        };
        _toastB = new ToastSlot
        {
            Card = ToastCardB,
            Scrim = ToastScrimB,
            Transform = ToastTransformB,
            Icon = ToastIconB,
            Title = ToastTitleB,
            Message = ToastMessageB,
        };
        ApplyToastAppearance();
    }

    /// <summary>让通知卡片使用与右键菜单一致的亚克力/云母半透明背景和描边。</summary>
    private void ApplyToastAppearance()
    {
        if (_toastA == null) return;
        Brush bg = TryThemeBrush("AcrylicInAppFillColorDefaultBrush")
                   ?? TryThemeBrush("AcrylicBackgroundFillColorDefaultBrush")
                   ?? CreateFallbackAcrylic();
        Brush border = TryThemeBrush("SurfaceStrokeColorFlyoutBrush")
                       ?? TryThemeBrush("CardStrokeColorDefaultBrush");
        foreach (var slot in new[] { _toastA, _toastB })
        {
            slot.Card.Background = bg;
            if (border != null) slot.Card.BorderBrush = border;
            // 在亚克力背景之上叠一层对应语义色（成功绿/失败红/警告黄/信息蓝）的半透明着色，
            // 让卡片底色按通知类型呈现不同色调且不替换原笔刷
            ApplyToastScrim(slot, slot.Severity);
        }
    }

    private void ApplyToastScrim(ToastSlot slot, InfoBarSeverity severity)
    {
        Color c = ToastSeverityColor(severity);
        byte alpha = IsDarkTheme() ? (byte)0x24 : (byte)0x1A;
        slot.Scrim.Background = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
    }

    internal static Brush TryThemeBrush(string key)
    {
        try
        {
            if (Application.Current.Resources[key] is Brush b) return b;
        }
        catch
        {
        }
        return null;
    }

    private AcrylicBrush CreateFallbackAcrylic()
    {
        bool dark = IsDarkTheme();
        Color tint = dark ? Color.FromArgb(255, 0x2B, 0x2B, 0x2B) : Color.FromArgb(255, 0xFC, 0xFC, 0xFC);
        return new AcrylicBrush
        {
            TintColor = tint,
            TintOpacity = 0.8,
            TintLuminosityOpacity = 0.85,
            FallbackColor = dark ? Color.FromArgb(255, 0x2B, 0x2B, 0x2B) : Color.FromArgb(255, 0xF9, 0xF9, 0xF9),
        };
    }

    internal void ShowMessage(string title, string message, InfoBarSeverity severity)
    {
        EnsureToastSlots();
        _messageTimer.Stop();

        ToastSlot outgoing = _toastLive;
        ToastSlot incoming = ReferenceEquals(outgoing, _toastA) ? _toastB : _toastA;

        // 若目标槽位仍在做上一轮动画（连续快速消息），先停掉并复位到静止状态
        StopToastAnim(incoming);
        incoming.Exiting = false;
        incoming.Card.Visibility = Visibility.Collapsed;
        incoming.Transform.X = 0;
        incoming.Transform.Y = 0;
        incoming.Card.Opacity = 0;

        incoming.Title.Text = title ?? string.Empty;
        incoming.Message.Text = message ?? string.Empty;
        incoming.Icon.Glyph = severity switch
        {
            InfoBarSeverity.Success => "\uE73E",
            InfoBarSeverity.Warning => "\uE7BA",
            InfoBarSeverity.Error => "\uE783",
            _ => "\uE946",
        };
        incoming.Icon.Foreground = ToastSeverityBrush(severity);
        incoming.Severity = severity;
        ApplyToastScrim(incoming, severity);

        incoming.Card.Visibility = Visibility.Visible;
        incoming.Card.Measure(new Size(440, double.PositiveInfinity));
        double width = Math.Max(300, incoming.Card.DesiredSize.Width);

        // 旧消息向上弹出退场，同时新消息从右侧滑入
        if (outgoing != null && outgoing.Card.Visibility == Visibility.Visible && !outgoing.Exiting)
            AnimateToastOut(outgoing);
        _toastLive = incoming;
        AnimateToastIn(incoming, width);

        _messageTimer.Interval = TimeSpan.FromSeconds(
            severity == InfoBarSeverity.Error || severity == InfoBarSeverity.Warning ? 6 : 4);
        _messageTimer.Start();
    }

    private void HideMessage()
    {
        _messageTimer.Stop();
        var live = _toastLive;
        if (live == null || live.Exiting || live.Card.Visibility != Visibility.Visible) return;
        AnimateToastOut(live);
    }

    private void ToastClose_Click(object sender, RoutedEventArgs e)
    {
        HideMessage();
    }

    private void AnimateToastIn(ToastSlot slot, double width)
    {
        StopToastAnim(slot);
        slot.Exiting = false;

        var sb = new Storyboard();
        var slide = new DoubleAnimation
        {
            From = width + 24,
            To = 0,
            Duration = new Duration(TimeSpan.FromMilliseconds(280)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(slide, slot.Transform);
        Storyboard.SetTargetProperty(slide, "X");

        var fade = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = new Duration(TimeSpan.FromMilliseconds(200)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        Storyboard.SetTarget(fade, slot.Card);
        Storyboard.SetTargetProperty(fade, "Opacity");

        sb.Children.Add(slide);
        sb.Children.Add(fade);
        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(slot.Anim, sb)) return;
            slot.Anim = null;
            // 关键：HoldEnd 动画会一直压住本地值，必须显式 Stop 释放动画时钟，
            // 否则该槽位下次被复用时会停留在动画结束值上（表现为卡片先出现在偏上的位置再瞬移下来）。
            try { sb.Stop(); } catch { /* already stopped */ }
            slot.Transform.X = 0;
            slot.Transform.Y = 0;
            slot.Card.Opacity = 1;
        };
        slot.Anim = sb;
        sb.Begin();
    }

    private void AnimateToastOut(ToastSlot slot)
    {
        StopToastAnim(slot);
        slot.Exiting = true;
        slot.Transform.X = 0;
        slot.Transform.Y = 0;
        slot.Card.Opacity = 1;
        double height = slot.Card.ActualHeight > 0 ? slot.Card.ActualHeight : slot.Card.DesiredSize.Height;
        if (height <= 0) height = 64;

        var sb = new Storyboard();
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var dur = new Duration(TimeSpan.FromMilliseconds(200));

        var slide = new DoubleAnimation
        {
            From = 0,
            To = -(height + 18),
            Duration = dur,
            EasingFunction = ease,
        };
        Storyboard.SetTarget(slide, slot.Transform);
        Storyboard.SetTargetProperty(slide, "Y");

        var fade = new DoubleAnimation
        {
            From = 1,
            To = 0,
            Duration = dur,
            EasingFunction = ease,
        };
        Storyboard.SetTarget(fade, slot.Card);
        Storyboard.SetTargetProperty(fade, "Opacity");

        sb.Children.Add(slide);
        sb.Children.Add(fade);
        sb.Completed += (_, _) =>
        {
            if (!ReferenceEquals(slot.Anim, sb)) return;
            slot.Anim = null;
            // 同上：Stop 释放 HoldEnd 动画，避免 Y 停在负值上
            try { sb.Stop(); } catch { /* already stopped */ }
            slot.Exiting = false;
            slot.Card.Visibility = Visibility.Collapsed;
            slot.Transform.X = 0;
            slot.Transform.Y = 0;
            slot.Card.Opacity = 0;
            if (ReferenceEquals(_toastLive, slot)) _toastLive = null;
        };
        slot.Anim = sb;
        sb.Begin();
    }

    private static void StopToastAnim(ToastSlot slot)
    {
        if (slot?.Anim == null) return;
        var anim = slot.Anim;
        slot.Anim = null;
        try { anim.Stop(); } catch { /* already stopped */ }
    }

    private static Color ToastSeverityColor(InfoBarSeverity severity) => severity switch
    {
        InfoBarSeverity.Success => Color.FromArgb(255, 0x6C, 0xCB, 0x5F),
        InfoBarSeverity.Warning => Color.FromArgb(255, 0xF7, 0xB5, 0x00),
        InfoBarSeverity.Error => Color.FromArgb(255, 0xFF, 0x6B, 0x6B),
        _ => Color.FromArgb(255, 0x60, 0xCD, 0xFF),
    };

    private static Brush ToastSeverityBrush(InfoBarSeverity severity) =>
        new SolidColorBrush(ToastSeverityColor(severity));
}
