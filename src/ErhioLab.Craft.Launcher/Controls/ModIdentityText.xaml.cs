using System.Windows;
using System.Windows.Controls;

namespace ErhioLab.Craft.Launcher.Controls;

/// <summary>Mods 列表共用的名称/原名/版本和标签信息.</summary>
public partial class ModIdentityText
{
    public ModIdentityText() => InitializeComponent();

    public static readonly DependencyProperty UpdateVisibilityProperty = DependencyProperty.Register(
        nameof(UpdateVisibility), typeof(Visibility), typeof(ModIdentityText), new PropertyMetadata(Visibility.Collapsed));

    public Visibility UpdateVisibility
    {
        get => (Visibility)GetValue(UpdateVisibilityProperty);
        set => SetValue(UpdateVisibilityProperty, value);
    }

    public static readonly DependencyProperty UpdateHintProperty = DependencyProperty.Register(
        nameof(UpdateHint), typeof(string), typeof(ModIdentityText));

    public string? UpdateHint
    {
        get => (string?)GetValue(UpdateHintProperty);
        set => SetValue(UpdateHintProperty, value);
    }

    internal void SetDetailHeader(bool enabled)
    {
        SummaryLine.Visibility = enabled ? Visibility.Collapsed : Visibility.Visible;
        if (enabled) Heading.FontSize = 18;
        else Heading.SetResourceReference(TextBlock.FontSizeProperty, "LabelFontSize");
    }
}
