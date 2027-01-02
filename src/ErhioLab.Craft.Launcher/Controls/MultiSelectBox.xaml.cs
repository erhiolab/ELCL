using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ErhioLab.Craft.Launcher.Controls;

public partial class MultiSelectBox
{
    public MultiSelectBox() => InitializeComponent();

    public UIElementCollection Options => Items.Children;
    public string? Placeholder { get; set; }
    public bool AllowCustomValue { get; set; }
    public bool SelectAllWhenEmpty { get; set; }
    internal IEnumerable<CheckBox> Choices => Options.OfType<CheckBox>();
    internal IEnumerable<CheckBox> Selected => Choices.Where(box => box.IsChecked == true);

    internal void SetOptions(IEnumerable<(object Value, string Label)> options)
    {
        Options.Clear();
        foreach (var (value, label) in options)
            Options.Add(new CheckBox { Content = label, Tag = value });
        RefreshSummary();
    }

    internal void Select(object? value)
    {
        if (AllowCustomValue && value is string text && !Choices.Any(box => Equals(box.Tag, text)))
            Options.Insert(0, new CheckBox { Content = text, Tag = text });
        foreach (var box in Choices) box.IsChecked = Equals(box.Tag, value);
        RefreshSummary();
    }

    public event RoutedEventHandler? SelectionChanged;

    private void Box_Loaded(object sender, RoutedEventArgs e) => RefreshSummary();

    private void Box_VisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible) Menu.IsOpen = false;
    }

    public void RefreshSummary()
    {
        if (SelectAllWhenEmpty && !Selected.Any())
            foreach (var box in Choices) box.IsChecked = true;
        var selected = Selected.ToArray();
        bool all = SelectAllWhenEmpty && selected.Length == Options.Count;
        bool empty = selected.Length == 0 || all;
        string labels = string.Join(" / ", selected.Select(box => box.Content));
        if (Placeholder is not null)
        {
            Summary.Text = empty ? Placeholder : selected.Length > 2 ? $"{selected[0].Content} +{selected.Length - 1}" : labels;
            Summary.TextWrapping = TextWrapping.NoWrap;
            Summary.TextTrimming = TextTrimming.CharacterEllipsis;
            Summary.Margin = new Thickness(10, 4, empty ? 32 : 55, 4);
            Summary.SetResourceReference(TextBlock.ForegroundProperty, empty ? "TextMutedBrush" : "AccentTextBrush");
            OpenButton.ToolTip = empty ? Placeholder : labels;
        }
        else if (empty) Summary.SetResourceReference(TextBlock.TextProperty, "I18n.multi.none");
        else Summary.Text = labels;
        ClearButton.Visibility = !empty && selected.Any(box => box.IsEnabled) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Open_Click(object sender, RoutedEventArgs e) => Menu.IsOpen = true;

    private void Menu_Opened(object sender, EventArgs e)
    {
        OpenButton.IsHitTestVisible = false;
        Motion.Play(Panel, OpacityProperty, 0.65, 1, 110);
        if (AllowCustomValue) Hint.SetResourceReference(TextBlock.TextProperty, "I18n.community.versionInput");
        Search.Focus();
    }

    private void Menu_Closed(object sender, EventArgs e)
    {
        OpenButton.IsHitTestVisible = true;
        Search.Clear();
    }

    private void Panel_KeyDown(object sender, KeyEventArgs e)
    {
        if (AllowCustomValue && e.OriginalSource == Search && e.Key == Key.Enter && Search.Text.Trim() is { Length: > 0 } text)
        {
            var box = Choices.FirstOrDefault(item => text.Equals(item.Content?.ToString(), StringComparison.OrdinalIgnoreCase));
            if (box is null)
            {
                box = new CheckBox { Content = text, Tag = text };
                Options.Insert(0, box);
            }
            box.IsChecked = true;
            Search.Clear();
            Option_Click(box, e);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Menu.IsOpen = false;
            OpenButton.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && Search.IsKeyboardFocused)
        {
            e.Handled = Options.OfType<CheckBox>().FirstOrDefault(box => box.IsVisible && box.IsEnabled)?.Focus() == true;
        }
    }

    private void Search_Changed(object sender, TextChangedEventArgs e)
    {
        string query = Search.Text.Trim();
        Hint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        bool found = false;
        foreach (CheckBox box in Options.OfType<CheckBox>())
        {
            bool match = box.Content?.ToString()?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true;
            box.Visibility = match ? Visibility.Visible : Visibility.Collapsed;
            found |= match;
        }
        Empty.Visibility = found ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        foreach (CheckBox box in Options.OfType<CheckBox>().Where(box => box.IsEnabled)) box.IsChecked = false;
        Option_Click(sender, e);
    }

    private void Option_Click(object sender, RoutedEventArgs e)
    {
        RefreshSummary();
        SelectionChanged?.Invoke(this, new RoutedEventArgs());
    }
}
