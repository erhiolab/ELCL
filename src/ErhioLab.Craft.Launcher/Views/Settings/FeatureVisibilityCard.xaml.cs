using System.Windows;
using System.Windows.Controls;

using ErhioLab.Craft.Launcher.Controls;
using ErhioLab.Craft.Launcher.Settings;

namespace ErhioLab.Craft.Launcher.Views.Settings;

public partial class FeatureVisibilityCard
{
    private readonly MultiSelectBox[] _groups;

    public FeatureVisibilityCard()
    {
        InitializeComponent();
        _groups = OptionGroups.Children.OfType<Grid>()
            .SelectMany(row => row.Children.OfType<MultiSelectBox>()).ToArray();
    }

    private void Card_Loaded(object sender, RoutedEventArgs e)
    {
        App.FeatureVisibility.Changed += Refresh;
        Refresh();
    }

    private void Card_Unloaded(object sender, RoutedEventArgs e) => App.FeatureVisibility.Changed -= Refresh;

    private void Refresh()
    {
        var features = App.FeatureVisibility;
        foreach (var group in _groups)
        {
            foreach (CheckBox box in group.Options)
            {
                if (box.Tag is not LauncherHiddenFeatures feature) continue;
                box.IsChecked = features.IsConfiguredHidden(feature);
                box.IsEnabled = !features.IsParentConfiguredHidden(feature);
            }
            group.RefreshSummary();
        }

        Card.SetResourceReference(HeaderedContentControl.HeaderProperty, features.IsTemporarilyRevealed
            ? "I18n.featureVisibility.temporarilyDisabled"
            : "I18n.featureVisibility.title");
        Visibility = features.IsHidden(LauncherHiddenFeatures.FeatureVisibility) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MultiSelectBox group) return;
        var current = App.Settings.HiddenFeatures;
        var updated = current;
        foreach (CheckBox box in group.Options)
        {
            if (!box.IsEnabled || box.Tag is not LauncherHiddenFeatures feature) continue;
            updated = box.IsChecked == true ? updated | feature : updated & ~feature;
        }
        if (updated != current && !App.UpdateSettings(App.Settings with { HiddenFeatures = updated })) Refresh();
    }
}
