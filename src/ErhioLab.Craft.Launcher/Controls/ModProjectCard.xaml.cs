using System.Windows;

namespace ErhioLab.Craft.Launcher.Controls;

public partial class ModProjectCard
{
    public static readonly DependencyProperty IsDetailHeaderProperty = DependencyProperty.Register(
        nameof(IsDetailHeader), typeof(bool), typeof(ModProjectCard),
        new PropertyMetadata(false, (sender, args) => ((ModProjectCard)sender).Identity.SetDetailHeader((bool)args.NewValue)));

    public ModProjectCard() => InitializeComponent();

    public bool IsDetailHeader
    {
        get => (bool)GetValue(IsDetailHeaderProperty);
        set => SetValue(IsDetailHeaderProperty, value);
    }
}
