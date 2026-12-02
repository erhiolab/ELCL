using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

using ErhioLab.Craft.Launcher.Controls;
using ErhioLab.Craft.Launcher.Localization;

namespace ErhioLab.Craft.Launcher.Dialogs;

public partial class LauncherDialogView
{
    private const int ScarletStart = 7;
    private const int AttentionClick = 14;

    private bool _requiresAgreementReading;
    private bool _reachedAgreementEnd;
    private int _earlyAgreementClick;
    private object? _agreementConfirmText;
    private Brush? _agreementOriginalAccent;
    private LinearGradientBrush? _agreementScarletBackground;
    private AgreementWarningSequence? _agreementWarnings;

    private void RequireAgreementReading()
    {
        _requiresAgreementReading = true;
        _agreementConfirmText = ConfirmButton.Content;
        _agreementOriginalAccent = ConfirmButton.Foreground;
        ConfirmButton.MinWidth = 188;
        AgreementReadingPanel.Visibility = Visibility.Visible;
        SetAgreementHint("legal.agreementReadToEnd");
        DialogScroll.ScrollToTop();
    }

    private void ResetAgreementReading()
    {
        _requiresAgreementReading = false;
        _reachedAgreementEnd = false;
        _earlyAgreementClick = 0;
        _agreementConfirmText = null;
        StopAgreementWarnings();
        RestoreAgreementAccent();
        _agreementOriginalAccent = null;
        ConfirmButton.ClearValue(MinWidthProperty);
        AgreementReadingPanel.Visibility = Visibility.Collapsed;
        AgreementProgress.Value = 0;
        StopAgreementButtonMotion();
    }

    private void DialogScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, DialogScroll)) UpdateAgreementReading();
    }

    private void UpdateAgreementReading()
    {
        if (!_requiresAgreementReading || _reachedAgreementEnd || DialogScroll.ViewportHeight <= 0
            || DialogScroll.ExtentHeight <= 0) return;

        var remaining = DialogScroll.ScrollableHeight - DialogScroll.VerticalOffset;
        if (remaining > 0.5)
        {
            AgreementProgress.Value = 100 * Math.Clamp(DialogScroll.VerticalOffset / DialogScroll.ScrollableHeight, 0, 1);
            return;
        }

        // 到达末尾后保留资格, 方便回看. 短文完整可见时不要求无意义的滚动.
        _reachedAgreementEnd = true;
        AgreementProgress.Value = 100;
        ConfirmButton.Content = _agreementConfirmText;
        StopAgreementButtonMotion();
        StopAgreementWarnings();
        RestoreAgreementAccent();
        SetAgreementHint("legal.agreementReadComplete");
    }

    private bool CanConfirmAgreement()
    {
        if (!_requiresAgreementReading) return true;
        UpdateAgreementReading();
        if (_reachedAgreementEnd) return true;

        _earlyAgreementClick = _earlyAgreementClick == AttentionClick + 2 ? AttentionClick + 1 : _earlyAgreementClick + 1;
        string buttonKey = _earlyAgreementClick switch
        {
            1 => "legal.agreementRemindFirst",
            2 => "legal.agreementRemindSecond",
            3 => "legal.agreementButtonWiggle",
            4 => "legal.agreementButtonHop",
            5 => "legal.agreementButtonShrink",
            6 => "legal.agreementButtonNap",
            7 or 8 => "legal.agreementScarletNoticed",
            9 or 10 => "legal.agreementScarletBlink",
            11 or 12 => "legal.agreementScarletWaiting",
            13 or AttentionClick => "legal.agreementScarletLook",
            15 => "legal.agreementScarletReturned",
            _ => "legal.agreementScarletStillHere"
        };
        ConfirmButton.Content = LocalizationManager.Get(buttonKey);
        SetAgreementHint(_earlyAgreementClick == 1 ? "legal.agreementReadToEnd" : "legal.agreementScrollHint");

        if (SystemParameters.ClientAreaAnimation)
        {
            StopAgreementButtonMotion();
            switch (_earlyAgreementClick)
            {
                case 3:
                    AnimateAgreementButton(AgreementButtonOffset, TranslateTransform.XProperty, 0, -6, 6, -3, 0);
                    break;
                case 4:
                    AnimateAgreementButton(AgreementButtonOffset, TranslateTransform.YProperty, 0, -8, 0, -3, 0);
                    break;
                case 5:
                    AnimateAgreementButton(AgreementButtonScale, ScaleTransform.ScaleXProperty, 1, 0.9, 1.04, 1);
                    AnimateAgreementButton(AgreementButtonScale, ScaleTransform.ScaleYProperty, 1, 0.84, 1.06, 1);
                    break;
                case 6:
                    Animate(ConfirmButton, OpacityProperty, 0.62, 1, 420);
                    break;
            }
        }

        if (_earlyAgreementClick >= ScarletStart) UpdateAgreementAccent();
        if (_earlyAgreementClick == AttentionClick) StartAgreementWarnings();

        return false;
    }

    private void UpdateAgreementAccent()
    {
        if (SystemParameters.HighContrast) return;
        double intensity = Math.Clamp((_earlyAgreementClick - ScarletStart + 1.0) / (AttentionClick - ScarletStart), 0, 1);
        Color red = MixColor(Rgb(0x280910), Rgb(0x510611), intensity);
        Color black = MixColor(Rgb(0x120710), Rgb(0x060204), intensity);
        if (_agreementScarletBackground is { } background)
        {
            AnimateAgreementColor(background.GradientStops[0], red);
            AnimateAgreementColor(background.GradientStops[1], black);
            return;
        }

        // 一次装入完整配色. 深浅主题共用同一套红黑配色, 后续点击只加深渐变.
        var accent = new SolidColorBrush(Rgb(0xD3324A));
        var text = new SolidColorBrush(Rgb(0xFF576A));
        _agreementScarletBackground = new LinearGradientBrush(red, black, 55);
        DialogCard.Background = _agreementScarletBackground;
        DialogCard.BorderBrush = accent;
        DialogTitle.Foreground = new SolidColorBrush(Rgb(0xFF4359));
        DialogMessage.Foreground = AgreementReadingHint.Foreground = text;
        TitleRule.Background = accent;
        AgreementProgress.Foreground = accent;
        AgreementProgress.Background = new SolidColorBrush(Rgb(0x55101F));
        ConfirmButton.Foreground = CancelButton.Foreground = text;
        ConfirmButton.BorderBrush = accent;
        CancelButton.BorderBrush = new SolidColorBrush(Rgb(0x722233));
        ConfirmButton.Background = new SolidColorBrush(Rgb(0x380813));
        ButtonChrome.SetHoverBorderBrush(ConfirmButton, accent);
        ButtonChrome.SetHoverBackground(ConfirmButton, new SolidColorBrush(Rgb(0x500D1D)));
    }

    private static Color Rgb(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private void RestoreAgreementAccent()
    {
        if (_agreementScarletBackground is null) return;
        _agreementScarletBackground = null;
        DialogCard.SetResourceReference(BackgroundProperty, "PanelBrush");
        DialogCard.SetResourceReference(Border.BorderBrushProperty, "LineBrush");
        DialogTitle.Foreground = _agreementOriginalAccent;
        DialogMessage.SetResourceReference(ForegroundProperty, "TextBrush");
        AgreementReadingHint.SetResourceReference(ForegroundProperty, "TextMutedBrush");
        TitleRule.Background = _agreementOriginalAccent;
        AgreementProgress.ClearValue(ForegroundProperty);
        AgreementProgress.ClearValue(BackgroundProperty);
        ConfirmButton.Foreground = _agreementOriginalAccent;
        ConfirmButton.BorderBrush = _agreementOriginalAccent;
        ConfirmButton.ClearValue(BackgroundProperty);
        ConfirmButton.ClearValue(ButtonChrome.HoverBorderBrushProperty);
        ConfirmButton.ClearValue(ButtonChrome.HoverBackgroundProperty);
        CancelButton.ClearValue(ForegroundProperty);
        CancelButton.ClearValue(Border.BorderBrushProperty);
    }

    private static Color MixColor(Color start, Color end, double amount)
    {
        static byte Blend(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);
        return Color.FromRgb(Blend(start.R, end.R, amount), Blend(start.G, end.G, amount), Blend(start.B, end.B, amount));
    }

    private static void AnimateAgreementColor(GradientStop stop, Color target)
    {
        var current = stop.Color;
        stop.BeginAnimation(GradientStop.ColorProperty, null);
        stop.Color = target;
        if (!SystemParameters.ClientAreaAnimation || current == target) return;
        stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(current, target, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    private void StartAgreementWarnings()
    {
        if (SystemParameters.HighContrast || !SystemParameters.ClientAreaAnimation
                                          || Window.GetWindow(this) is not { IsVisible: true } owner) return;
        _agreementWarnings = AgreementWarningSequence.Start(owner);
    }

    private void StopAgreementWarnings()
    {
        _agreementWarnings?.Stop();
        _agreementWarnings = null;
    }

    private void SetAgreementHint(string key)
    {
        var text = LocalizationManager.Get(key);
        if (AgreementReadingHint.Text == text) return;
        AgreementReadingHint.Text = text;
        UIElementAutomationPeer.FromElement(AgreementReadingHint)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void StopAgreementButtonMotion()
    {
        AgreementButtonOffset.BeginAnimation(TranslateTransform.XProperty, null);
        AgreementButtonOffset.BeginAnimation(TranslateTransform.YProperty, null);
        AgreementButtonScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        AgreementButtonScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        ConfirmButton.BeginAnimation(OpacityProperty, null);
    }

    private static void AnimateAgreementButton(Animatable target, DependencyProperty property, params double[] values)
    {
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        for (int i = 0; i < values.Length; i++)
            animation.KeyFrames.Add(new EasingDoubleKeyFrame(values[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 62)),
                new CubicEase { EasingMode = EasingMode.EaseOut }));
        target.BeginAnimation(property, animation);
    }
}
