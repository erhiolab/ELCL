using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ErhioLab.Craft.Launcher.Notifications;

/// <summary>在窗口左下角叠放通知条, 每条通知分别计时和退场.</summary>
public partial class ToastHostView
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(4);
    private static readonly Brush InformationBrush = CreateBrush(46, 155, 232);
    private static readonly Brush SuccessBrush = CreateBrush(41, 168, 106);
    private static readonly Brush ErrorBrush = CreateBrush(218, 65, 78);
    private static readonly Brush TextBrush = CreateBrush(255, 255, 255);

    private readonly Queue<(Border View, long Started)> _pending = [];
    private readonly DispatcherTimer _expiration = new(DispatcherPriority.Background);

    public ToastHostView()
    {
        InitializeComponent();
        _expiration.Tick += (_, _) => Expire();
        Unloaded += (_, _) =>
        {
            _expiration.Stop();
            _pending.Clear();
            NotificationStack.Children.Clear();
        };
    }

    internal void Show(ToastNotification notification)
    {
        Border view = CreateView(notification);
        NotificationStack.Children.Add(view);
        _pending.Enqueue((view, Stopwatch.GetTimestamp()));
        AnimateEntrance(view);
        if (!_expiration.IsEnabled) Expire();
    }

    // 所有通知共用一个计时器, 按各自的显示时刻到期.
    private void Expire()
    {
        _expiration.Stop();
        while (_pending.TryPeek(out var head))
        {
            var remaining = Lifetime - Stopwatch.GetElapsedTime(head.Started);
            if (remaining > TimeSpan.Zero)
            {
                _expiration.Interval = remaining;
                _expiration.Start();
                return;
            }
            AnimateExit(_pending.Dequeue().View);
        }
    }

    private static Border CreateView(ToastNotification notification)
    {
        Brush background = notification.Level switch
        {
            ToastLevel.Success => SuccessBrush,
            ToastLevel.Error => ErrorBrush,
            _ => InformationBrush
        };

        return new Border
        {
            MaxWidth = 350,
            Margin = new Thickness(0, 0, 0, 6),
            Padding = new Thickness(12, 7, 12, 7),
            Background = background,
            CornerRadius = new CornerRadius(4),
            HorizontalAlignment = HorizontalAlignment.Left,
            RenderTransform = new TranslateTransform(),
            Child = new TextBlock
            {
                Text = notification.Message,
                MaxWidth = 326,
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                Foreground = TextBrush,
                TextWrapping = TextWrapping.Wrap
            }
        };
    }

    private static void AnimateEntrance(Border view)
    {
        TranslateTransform offset = (TranslateTransform)view.RenderTransform;
        view.Opacity = 1;
        offset.Y = 0;
        Motion.Play(view, OpacityProperty, 0, 1, 190);
        Motion.Play(offset, TranslateTransform.YProperty, 18, 0, 240);
    }

    private void AnimateExit(Border view)
    {
        Motion.Play(view.RenderTransform, TranslateTransform.XProperty, 0, -24, 180);
        Motion.FadeOut(view, 180, () => NotificationStack.Children.Remove(view));
    }

    private static Brush CreateBrush(byte red, byte green, byte blue)
    {
        SolidColorBrush brush = new(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
