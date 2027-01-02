using System.Windows;
using System.Windows.Controls;

namespace ErhioLab.Craft.Launcher.Controls;

public partial class VersionSearchBox
{
    public VersionSearchBox() => InitializeComponent();

    public string Text
    {
        get => Input.Text;
        set => Input.Text = value;
    }

    public void Clear() => Input.Clear();

    public event TextChangedEventHandler TextChanged
    {
        add => Input.TextChanged += value;
        remove => Input.TextChanged -= value;
    }

    internal void Filter<T>(ListBox list, TextBlock status, Func<T, string, bool> matches) where T : class
    {
        if (list.ItemsSource is not T[] { Length: > 0 }) return;
        string query = Text.Trim();
        list.Items.Filter = query.Length == 0 ? null : item => item is T row && matches(row, query);
        status.Visibility = list.Items.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        if (list.Items.IsEmpty) status.SetResourceReference(TextBlock.TextProperty, "I18n.versionList.noMatches");
    }
}
