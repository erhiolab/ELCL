using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

using ErhioLab.Craft.Launcher.Controls;
using ErhioLab.Craft.Launcher.Core.Minecraft;
using ErhioLab.Craft.Launcher.Icons;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Navigation;
using ErhioLab.Craft.Launcher.Notifications;

namespace ErhioLab.Craft.Launcher.Views.Settings;

/// <summary>从应用资源读取正式样式, 仅为当前类别创建示例, 不连接业务服务.</summary>
public partial class ComponentPreviewPage : IBackNavigation
{
    private static readonly string[] Groups = ["forms", "buttons", "navigation", "lists", "layout", "components", "palette", "icons"];
    internal event Action? BackRequested;
    private static string Text(string key) => LocalizationManager.Get("debug." + key);

    public ComponentPreviewPage()
    {
        InitializeComponent();
        Category.ItemsSource = Groups.Select(Text).ToArray();
        Category.SelectedIndex = 0;
    }

    public bool TryGoBack() => BackNavigation.TryInvoke(BackRequested);
    private void Back_Click(object sender, RoutedEventArgs e) => TryGoBack();
    private void PreviewAction_Click(object sender, RoutedEventArgs e) => LauncherToasts.Information(Text("previewActionFeedback"));
    private void Category_Changed(object sender, SelectionChangedEventArgs e) => RefreshSamples();

    private void ResetPreview_Click(object sender, RoutedEventArgs e)
    {
        PreviewEnabled.IsChecked = true;
        PreviewText.Clear();
        PreviewSelector.SelectedIndex = 0;
        foreach (CheckBox option in PreviewMulti.Options) option.IsChecked = option == PreviewMulti.Options[0];
        PreviewMulti.RefreshSummary();
        PreviewProgressSlider.Value = 40;
        PreviewIndeterminate.IsChecked = false;
        RefreshSamples();
    }

    private void RefreshSamples()
    {
        if (Category.SelectedIndex < 0) return;
        Samples.Children.Clear();
        Scroll.ScrollToTop();
        string group = Groups[Category.SelectedIndex];
        FormSamples.Visibility = group == "forms" ? Visibility.Visible : Visibility.Collapsed;
        if (group != "forms") PreviewIndeterminate.IsChecked = false;
        if (group == "forms")
        {
            var menu = new ContextMenu();
            var action = new MenuItem { Header = Text("previewOptionShort") };
            action.Click += PreviewAction_Click;
            menu.Items.Add(action);
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = Text("previewOptionDisabled"), IsEnabled = false });
            var button = new Button { Content = Text("menuPreview"), ToolTip = Text("previewOptionLong"), ContextMenu = menu };
            button.Click += (_, _) => { menu.PlacementTarget = button; menu.IsOpen = true; };
            Add(nameof(ContextMenu), button);
        }
        if (group == "components") { AddComponents(); return; }
        if (group == "icons")
        {
            var icons = new WrapPanel();
            foreach (var field in typeof(LauncherIcons).GetFields(BindingFlags.Public | BindingFlags.Static))
            {
                if (field.GetValue(null) is not Geometry geometry) continue;
                var button = new IconButton { Icon = geometry, ToolTip = field.Name, Margin = new Thickness(3) };
                System.Windows.Automation.AutomationProperties.SetName(button, field.Name);
                icons.Children.Add(button);
            }
            Add(nameof(LauncherIcons), icons);
            return;
        }

        foreach (var dictionary in Application.Current.Resources.MergedDictionaries)
        {
            if (dictionary.Source is null) continue;
            foreach (var key in dictionary.Keys.OfType<string>().Order(StringComparer.Ordinal))
            {
                if (group == "palette" && dictionary[key] is Brush)
                {
                    var swatch = new Border { Height = 26, CornerRadius = new CornerRadius(4) };
                    swatch.SetResourceReference(BackgroundProperty, key);
                    Add(key, swatch);
                }
                else if (dictionary[key] is Style style && Group(style.TargetType) == group)
                {
                    Add(key, Example(key, style));
                }
            }
        }
    }

    private static string Group(Type type)
    {
        if (typeof(Button).IsAssignableFrom(type)) return "buttons";
        if (typeof(ToggleButton).IsAssignableFrom(type)) return "navigation";
        if (typeof(ListBoxItem).IsAssignableFrom(type) || type == typeof(TreeViewItem) || type == typeof(ListBox)) return "lists";
        if (type == typeof(TextBox) || type == typeof(ComboBox) || type == typeof(Slider) || type == typeof(HeaderedContentControl)) return "forms";
        return "layout";
    }

    private FrameworkElement Example(string key, Style style)
    {
        string label = Text("sample");
        string[] options = [Text("previewOptionShort"), Text("previewOptionLong")];
        Type type = style.TargetType;
        // 部件需放在真实宿主中, 以便悬浮和键盘触发器找到正确的祖先.
        if (key == "HoverLayerStyle")
            return new Button { Content = label, Style = (Style)FindResource("SecondaryActionStyle") };
        if (key is "LauncherSliderThumbStyle" or "LauncherSliderDecreaseStyle") return new Slider { Value = 4 };
        if (key is "LauncherScrollThumbStyle" or "LauncherTrackButtonStyle")
            return new ScrollBar { Orientation = Orientation.Horizontal, Maximum = 100, Value = 30, ViewportSize = 30 };
        if (key is "VersionListHoverStyle" or "VersionListActionsStyle")
        {
            var hover = new Border();
            hover.SetResourceReference(StyleProperty, "VersionListHoverStyle");
            hover.SetResourceReference(Border.BackgroundProperty, "AccentHoverBrush");
            var actions = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
            actions.SetResourceReference(StyleProperty, "VersionListActionsStyle");
            actions.Children.Add(new IconButton { Icon = LauncherIcons.Settings });
            return new Border
            {
                Background = Brushes.Transparent,
                Child = new Grid { Children = { hover, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center }, actions } }
            };
        }
        if (type == typeof(ListBoxItem))
            return new ListBox { ItemsSource = options, ItemContainerStyle = style, SelectedIndex = 0, MaxHeight = 104 };
        if (type == typeof(TreeViewItem))
            return new TreeView { Background = Brushes.Transparent, Foreground = Foreground, BorderThickness = new Thickness(0), ItemContainerStyle = style, Items = { new TreeViewItem { Header = label, Items = { options[0] }, IsExpanded = true } } };
        if (type == typeof(Control)) return new Button { Content = label, FocusVisualStyle = style };
        var item = (FrameworkElement)Activator.CreateInstance(type)!;
        item.DataContext = new { Icon = LauncherIcons.Settings, CanShowAction = false, Level = "Info", IsShaderPack = true, HasError = false, IsSelected = true };
        item.Style = style;
        if (key == "ColorSwatchStyle") item.SetResourceReference(BackgroundProperty, "AccentBrush");
        switch (item)
        {
            case IconButton icon: icon.Icon = LauncherIcons.Settings; break;
            case HeaderedContentControl header: header.Header = label; header.Content = new Slider { Value = 5 }; break;
            case ButtonBase button:
                button.Content = label;
                if (button is Button) button.Click += PreviewAction_Click;
                if (button is RadioButton radio) radio.GroupName = key;
                break;
            case ComboBox combo: combo.ItemsSource = options; combo.SelectedIndex = 0; break;
            case ListBox list: list.ItemsSource = options; break;
            case ItemsControl items: items.Items.Add(label); break;
            case TextBox input: input.Text = label; break;
            case TextBlock text: text.Text = label; break;
            case Border border: border.Child = new TextBlock { Text = label }; break;
            case Panel panel: panel.Children.Add(new TextBlock { Text = label }); break;
            case Slider slider: slider.Value = slider.Maximum / 2; break;
        }
        return item;
    }

    private void Add(string name, FrameworkElement sample)
    {
        var caption = new TextBlock
        {
            Text = name, ToolTip = name, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0)
        };
        caption.SetResourceReference(TextBlock.FontSizeProperty, "CaptionFontSize");
        caption.SetResourceReference(ForegroundProperty, "TextMutedBrush");
        var row = new Grid();
        row.SetResourceReference(StyleProperty, "FormFollowingSettingRowStyle");
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(155) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(sample, 1);
        row.Children.Add(caption);
        row.Children.Add(sample);
        Samples.Children.Add(row);
    }

    private void AddComponents()
    {
        string label = Text("sample");
        var versions = new GameVersionComboBox();
        versions.SetVersions(["1.21.1", "1.20.1"], "1.21.1");
        Add(nameof(GameVersionComboBox), versions);
        var toggle = new CheckBox { Content = Text("expand"), IsChecked = true };
        toggle.SetResourceReference(StyleProperty, "FormCheckBoxStyle");
        var reveal = new AnimatedReveal { IsExpanded = true, Child = new LauncherCard { Header = label, Icon = LauncherIcons.Java, Content = new TextBlock { Text = "Java 21" } } };
        var filters = new AnimatedFilterPair { IsExpanded = true, Children = { new TextBox { Text = "Fabric" }, new TextBox { Text = "1.21.1" } } };
        toggle.Click += (_, _) => filters.IsExpanded = reveal.IsExpanded = toggle.IsChecked == true;
        Add(nameof(AnimatedReveal), toggle);
        Add(nameof(LauncherCard), reveal);
        Add(nameof(AnimatedFilterPair), filters);
        var bar = new AnimatedSegmentBar { Height = 10 };
        bar.SetResourceReference(AnimatedSegmentBar.FirstBrushProperty, "MemoryUsedBrush");
        bar.SetResourceReference(AnimatedSegmentBar.SecondBrushProperty, "MemoryAllocatedBrush");
        bar.SetResourceReference(AnimatedSegmentBar.ThirdBrushProperty, "MemoryFreeBrush");
        var slider = new Slider { Maximum = 75, Value = 30 };
        slider.ValueChanged += (_, _) => bar.SetValues(slider.Value, 25, 75 - slider.Value, TimeSpan.FromMilliseconds(160));
        bar.SetValues(30, 25, 45, TimeSpan.Zero);
        Add(nameof(AnimatedSegmentBar), new StackPanel { Children = { slider, bar } });
        Add(nameof(MetricReadout), new MetricReadout { Caption = label, Value = "4 GiB" });
        Add(nameof(LocalVersionInfo), new LocalVersionInfo { Info = new(new("Fabric", "", "", "release", null, "1.21.1", "Fabric", "0.16.9")) });
        Add(nameof(MinecraftDescriptionTextBlock), new MinecraftDescriptionTextBlock { Spans = [new(label, Bold: true), new(" Minecraft", Italic: true)] });
        var project = new
        {
            Name = label, OriginalNameLabel = "", VersionLabel = "1.21.1", Summary = Text("previewOptionShort"),
            CategoryLabels = new[] { "Fabric" }, HeadingToolTip = label, PlatformText = "Modrinth",
            LoadersText = "Fabric", Metadata = label, UpdatedToolTip = label, UpdatedText = "2026-01-01",
            DownloadCountText = "123", KindIcon = LauncherIcons.Modpacks, Icon = (ImageSource?)null
        };
        Add(nameof(ModIdentityText), new ModIdentityText { DataContext = project });
        Add(nameof(ModProjectCard), new ModProjectCard { DataContext = project });
        Add(nameof(LocalItemInfoCard), new LocalItemInfoCard { Heading = label, Body = new TextBlock { Text = label } });
        var selection = new LocalItemSelectionBar();
        selection.UpdateSelection(2, Text("previewSelected"));
        Add(nameof(LocalItemSelectionBar), selection);
        Add(nameof(AccentColorPicker), new AccentColorPicker());
        var trimmed = new TrimmingRowPanel();
        trimmed.Children.Add(new TextBlock { Text = Text("previewOptionLong"), TextTrimming = TextTrimming.CharacterEllipsis });
        trimmed.Children.Add(new TextBlock { Text = "Fabric" });
        Add(nameof(TrimmingRowPanel), trimmed);
        var background = new LauncherBackgroundPresenter { Height = 60 };
        background.SetResourceReference(Panel.BackgroundProperty, "AccentMutedBrush");
        background.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center });
        Add(nameof(LauncherBackgroundPresenter), background);
        Add(nameof(ChunkMapCanvas), new ChunkMapCanvas { Height = 180 });
    }
}
