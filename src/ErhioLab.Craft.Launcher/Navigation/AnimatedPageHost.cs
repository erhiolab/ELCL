using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace ErhioLab.Craft.Launcher.Navigation;

/// <summary>在两个页面之间同时播放淡入和水平位移, 保留页面实例的状态.</summary>
internal sealed class AnimatedPageHost : Grid
{
    private readonly ContentControl[] _layers = [CreateLayer(), CreateLayer()];
    private int _activeIndex;
    private int _transitionVersion;
    private DispatcherOperation? _pending;
    private bool _transitioning;
    private Func<AnimatedPageHost, UIElement>? _createInitial;

    internal UIElement? CurrentPage => _layers[_activeIndex].Content as UIElement;

    /// <summary>首次挂载时才实例化默认页. 隐藏功能提前切换选择时不创建被跳过的页面.</summary>
    internal AnimatedPageHost(Func<AnimatedPageHost, UIElement> create) : this(new Grid())
    {
        _createInitial = create;
        Loaded += HandleFirstLoad;
    }

    private void HandleFirstLoad(object sender, RoutedEventArgs args)
    {
        if (_createInitial is not { } create) return;
        Loaded -= HandleFirstLoad;
        _createInitial = null;
        _layers[_activeIndex].Content = create(this);
    }

    /// <summary>以指定页面作为初始内容.</summary>
    internal AnimatedPageHost(UIElement initialPage, bool resetOnUnload = false)
    {
        ClipToBounds = true;
        _layers[0].Content = initialPage;
        _layers[1].Opacity = 0;
        Children.Add(_layers[0]);
        Children.Add(_layers[1]);
        Unloaded += (_, _) =>
        {
            CompleteTransition(_transitionVersion);
            if (resetOnUnload) _layers[_activeIndex].Content = initialPage;
        };
    }

    /// <summary>切换到目标页面; 返回时位移方向相反.</summary>
    internal void Navigate(UIElement page, bool back = false, Action? onShown = null)
    {
        if (ReferenceEquals(CurrentPage, page)) return;
        bool initializing = _createInitial is not null;
        if (initializing)
        {
            Loaded -= HandleFirstLoad;
            _createInitial = null;
        }
        _pending?.Abort();
        _pending = null;
        // 连点第三页时保留更清晰的一层, 不让刚入场的透明页面独自承担退场.
        if (_transitioning && !ReferenceEquals(_layers[1 - _activeIndex].Content, page)
            && _layers[_activeIndex].Opacity < _layers[1 - _activeIndex].Opacity)
            _activeIndex = 1 - _activeIndex;

        ContentControl outgoing = _layers[_activeIndex];
        ContentControl incoming = _layers[1 - _activeIndex];
        var outgoingOffset = (TranslateTransform)outgoing.RenderTransform;
        var incomingOffset = (TranslateTransform)incoming.RenderTransform;
        bool reverse = _transitioning && ReferenceEquals(incoming.Content, page);
        int version = ++_transitionVersion;
        double direction = back ? -1 : 1;
        double exit = direction * -16;
        double incomingX = reverse ? incomingOffset.X : direction * 22;
        double incomingAlpha = reverse ? incoming.Opacity : 0;
        double outgoingX = outgoingOffset.X;
        double outgoingAlpha = outgoing.Opacity;

        outgoing.IsHitTestVisible = incoming.IsHitTestVisible = false;
        if (!reverse) incoming.Content = page;
        SetZIndex(incoming, 1);
        SetZIndex(outgoing, 0);
        _activeIndex = 1 - _activeIndex;
        _transitioning = true;

        if (!Motion.Enabled || !IsVisible || initializing)
        {
            CompleteTransition(version);
            onShown?.Invoke();
            return;
        }

        // 新页面先以起始状态完成模板和布局, 旧页面保持在打断时的实际位置.
        Motion.Snap(outgoingOffset, TranslateTransform.XProperty, outgoingX);
        Motion.Snap(outgoing, OpacityProperty, outgoingAlpha);
        Motion.Snap(incomingOffset, TranslateTransform.XProperty, incomingX);
        Motion.Snap(incoming, OpacityProperty, incomingAlpha);
        if (reverse) Start();
        else _pending = Dispatcher.InvokeAsync(Start, DispatcherPriority.Loaded);

        void Start()
        {
            _pending = null;
            if (!_transitioning || version != _transitionVersion) return;
            if (!Motion.Enabled || !IsVisible)
            {
                Finish();
                return;
            }
            Motion.SlidePage(outgoingOffset, exit);
            Motion.SlidePage(incomingOffset, 0);
            Motion.Move(incoming, OpacityProperty, incomingAlpha, 1, 170);
            Motion.FadeOut(outgoing, 260, Finish);
        }

        void Finish()
        {
            if (!_transitioning || version != _transitionVersion) return;
            CompleteTransition(version);
            onShown?.Invoke();
        }
    }

    private void CompleteTransition(int version)
    {
        if (!_transitioning || version != _transitionVersion)
        {
            return;
        }

        _pending?.Abort();
        _pending = null;
        ContentControl outgoing = _layers[1 - _activeIndex];
        ContentControl incoming = _layers[_activeIndex];
        outgoing.BeginAnimation(OpacityProperty, null);
        incoming.BeginAnimation(OpacityProperty, null);
        ((TranslateTransform)outgoing.RenderTransform).BeginAnimation(TranslateTransform.XProperty, null);
        ((TranslateTransform)incoming.RenderTransform).BeginAnimation(TranslateTransform.XProperty, null);
        outgoing.Content = null;
        outgoing.Opacity = 0;
        ((TranslateTransform)outgoing.RenderTransform).X = 0;
        incoming.Opacity = 1;
        ((TranslateTransform)incoming.RenderTransform).X = 0;
        incoming.IsHitTestVisible = true;
        _transitioning = false;
    }

    private static ContentControl CreateLayer() => new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
        RenderTransform = new TranslateTransform()
    };
}
