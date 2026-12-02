using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

using ErhioLab.Craft.Launcher.Settings;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Notifications;

namespace ErhioLab.Craft.Launcher.Dialogs;

/// <summary>主窗口内复用的自绘弹窗内容和缓动动画.</summary>
public partial class LauncherDialogView
{
    private bool _closing;
    private bool _requiresConfirmation;
    private Func<string, string?>? _inputValidator;
    internal string InputValue => InputBox.Text.Trim();

    /// <summary>用户关闭弹窗后传回是否确认.</summary>
    internal event Action<bool>? Completed;

    /// <summary>初始化弹窗视图.</summary>
    public LauncherDialogView() => InitializeComponent();

    /// <summary>主窗口尚未创建时隐藏周围的遮罩.</summary>
    internal void UseStandalonePresentation() => Backdrop.Visibility = Visibility.Collapsed;

    internal void ConfigureDecision(string declineText, bool requireReading)
    {
        CancelButton.Content = declineText;
        if (!requireReading) return;
        DialogCard.Width = double.NaN;
        DialogCard.MaxHeight = double.PositiveInfinity;
        DialogCard.Margin = new Thickness(10);
        DialogCard.HorizontalAlignment = HorizontalAlignment.Stretch;
        DialogCard.VerticalAlignment = VerticalAlignment.Stretch;
        DialogScroll.MaxHeight = double.PositiveInfinity;
        DialogMessage.SetResourceReference(ForegroundProperty, "TextBrush");
        RequireAgreementReading();
    }

    /// <summary>填充本次提示的文字/按钮和等级颜色.</summary>
    internal void Configure(string title, string message, LauncherDialogLevel level,
        bool requiresConfirmation, string confirmText, string? inputText = null, Func<string, string?>? inputValidator = null,
        IReadOnlyList<LauncherDialogAction>? actions = null)
    {
        _closing = false;
        ResetAgreementReading();
        _requiresConfirmation = requiresConfirmation;
        _inputValidator = inputValidator;
        InputPanel.Visibility = inputText is null ? Visibility.Collapsed : Visibility.Visible;
        InputBox.Text = inputText ?? "";
        ValidateInput();
        DialogTitle.Text = title;
        DialogMessage.Text = message;
        ConfirmButton.Content = confirmText;
        ConfirmButton.IsDefault = inputText is not null || !requiresConfirmation;
        CancelButton.Visibility = requiresConfirmation ? Visibility.Visible : Visibility.Collapsed;
        SetActions(actions);

        bool day = App.Settings.Theme == LauncherTheme.Day;
        SolidColorBrush levelBrush = level switch
        {
            LauncherDialogLevel.Warning => new SolidColorBrush(day ? Color.FromRgb(171, 85, 27) : Color.FromRgb(255, 175, 92)),
            LauncherDialogLevel.Error => new SolidColorBrush(day ? Color.FromRgb(189, 45, 55) : Color.FromRgb(255, 113, 125)),
            LauncherDialogLevel.Danger => new SolidColorBrush(day ? Color.FromRgb(143, 24, 54) : Color.FromRgb(255, 91, 118)),
            _ => (SolidColorBrush)FindResource("AccentTextBrush")
        };
        BaseShade.Background = new SolidColorBrush(Color.FromArgb(level switch
        {
            LauncherDialogLevel.Warning => 137,
            LauncherDialogLevel.Error => 154,
            LauncherDialogLevel.Danger => 164,
            _ => 153
        }, 0, 0, 0));
        LevelTint.Background = new SolidColorBrush(level switch
        {
            LauncherDialogLevel.Warning => Color.FromArgb(67, 218, 109, 86),
            LauncherDialogLevel.Error => Color.FromArgb(101, 222, 67, 83),
            LauncherDialogLevel.Danger => Color.FromArgb(123, 158, 26, 59),
            _ => Color.FromArgb(51, 44, 139, 207)
        });
        DialogTitle.Foreground = levelBrush;
        TitleRule.Background = levelBrush;
        ConfirmButton.BorderBrush = levelBrush;
        ConfirmButton.Foreground = levelBrush;
        if (level == LauncherDialogLevel.Danger)
        {
            ConfirmButton.Background = new SolidColorBrush(levelBrush.Color) { Opacity = 0.18 };
        }
        else
        {
            ConfirmButton.ClearValue(BackgroundProperty);
        }
    }

    /// <summary>立即显示遮罩并将卡片缓动到最终位置.</summary>
    internal void Open()
    {
        Backdrop.BeginAnimation(OpacityProperty, null);
        DialogCard.BeginAnimation(OpacityProperty, null);
        CardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        CardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        CardOffset.BeginAnimation(TranslateTransform.YProperty, null);

        Backdrop.Opacity = 1;
        DialogCard.Opacity = 1;
        CardScale.ScaleX = 1;
        CardScale.ScaleY = 1;
        CardOffset.Y = 0;
        Animate(Backdrop, OpacityProperty, 0, 1, 160);
        Animate(DialogCard, OpacityProperty, 0, 1, 180);
        Animate(CardScale, ScaleTransform.ScaleXProperty, 0.96, 1, 230);
        Animate(CardScale, ScaleTransform.ScaleYProperty, 0.96, 1, 230);
        Animate(CardOffset, TranslateTransform.YProperty, 12, 0, 230);

        Dispatcher.BeginInvoke(() =>
        {
            if (InputPanel.Visibility == Visibility.Visible)
            {
                InputBox.Focus();
                InputBox.SelectAll();
            }
            else if (_requiresAgreementReading)
            {
                DialogScroll.Focus();
                UpdateAgreementReading();
            }
            else if (_requiresConfirmation)
            {
                CancelButton.Focus();
            }
            else
            {
                ConfirmButton.Focus();
            }
        });
    }

    private void Close(bool confirmed)
    {
        if (_closing || confirmed && !ConfirmButton.IsEnabled)
        {
            return;
        }

        if (confirmed && !CanConfirmAgreement()) return;

        _closing = true;
        StopAgreementWarnings();
        double backdropOpacity = Backdrop.Opacity;
        double cardOpacity = DialogCard.Opacity;
        Backdrop.BeginAnimation(OpacityProperty, null);
        DialogCard.BeginAnimation(OpacityProperty, null);
        Backdrop.Opacity = 0;
        DialogCard.Opacity = 0;
        Animate(Backdrop, OpacityProperty, backdropOpacity, 0, 140);

        DoubleAnimation closeAnimation = CreateAnimation(cardOpacity, 0, 140);
        closeAnimation.Completed += (_, _) => Completed?.Invoke(confirmed);
        DialogCard.BeginAnimation(OpacityProperty, closeAnimation);
    }

    private static void Animate(Animatable target, DependencyProperty property,
        double from, double to, int milliseconds) =>
        target.BeginAnimation(property, CreateAnimation(from, to, milliseconds));

    private static void Animate(UIElement target, DependencyProperty property,
        double from, double to, int milliseconds) =>
        target.BeginAnimation(property, CreateAnimation(from, to, milliseconds));

    private static DoubleAnimation CreateAnimation(double from, double to, int milliseconds) => new()
    {
        From = from,
        To = to,
        Duration = TimeSpan.FromMilliseconds(milliseconds),
        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        FillBehavior = FillBehavior.Stop
    };

    private void ConfirmButton_Click(object sender, RoutedEventArgs e) => Close(true);

    internal void SetActions(IReadOnlyList<LauncherDialogAction>? actions)
    {
        ExtraActions.ItemsSource = actions;
        ExtraActions.Visibility = actions is { Count: > 0 } ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void ExtraAction_Click(object sender, RoutedEventArgs e)
    {
        if (_closing || sender is not Button { DataContext: LauncherDialogAction action } button) return;
        button.IsEnabled = false;
        try
        {
            await action.ExecuteAsync();
            if (action.CloseAfterExecution) Close(false);
        }
        catch (Exception error)
        {
            App.Logger.Error("Dialog", $"弹窗操作失败: {action.Label}.", error);
            LauncherToasts.Error(LocalizationManager.Get("dialog.actionFailed"));
        }
        finally { button.IsEnabled = true; }
    }

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (InputError is not null) ValidateInput();
    }

    private void ValidateInput()
    {
        string? error = InputPanel.Visibility == Visibility.Visible ? _inputValidator?.Invoke(InputValue) : null;
        InputError.Text = error ?? "";
        InputError.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible;
        ConfirmButton.IsEnabled = error is null;
    }

    internal void Dismiss() => Close(false);

    private void CancelButton_Click(object sender, RoutedEventArgs e) => Dismiss();

    private void DialogView_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
        {
            return;
        }

        e.Handled = true;
        if (!e.IsRepeat) Dismiss();
    }
}
