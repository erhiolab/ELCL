using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

using ErhioLab.Craft.Launcher.Core.Mods;
using ErhioLab.Craft.Launcher.Icons;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Mods;
using ErhioLab.Craft.Launcher.Tasks;

using static ErhioLab.Craft.Launcher.Mods.CommunityResourceCatalog;

namespace ErhioLab.Craft.Launcher.Dialogs;

internal static class CommunityInstallDialog
{
    private sealed record VersionRow(ModFile File, string Badge, string Details)
    {
        public Geometry Icon => File.ReleaseType == "release" ? LauncherIcons.VersionRelease : LauncherIcons.VersionPreview;
    }

    private static string Date(ModFile file) => file.Published?.ToLocalTime().ToString("yyyy-MM-dd") ?? "";

    internal static async Task<ModFile?> ChangeAsync(ModProject project, ModBrowserContext target, LocalModInfo installed, CancellationToken token)
    {
        if (Application.Current.MainWindow is not MainWindow owner) return null;
        var result = await PickAsync(owner, project, target, null, installed, token);
        return result.File;
    }

    internal static async Task<ModInstallTasks.Request[]?> ConfirmAsync(ModDownloadItem main, ModBrowserContext target,
        LocalModInfo? original, CancellationToken token)
    {
        if (Application.Current.MainWindow is not MainWindow owner) return null;
        bool auto = App.Settings.AutoDownloadModDependencies;
        var selection = new ModInstallSelection(target, auto);
        while (true)
        {
            var entries = await selection.ResolveAsync(main, token);
            ModInstallSelection.Entry? edit = null;
            var body = CreateBody(entries, auto, original?.FileName);
            bool confirmed = await owner.ShowDialogAsync(L("quickConfirm"), "", LauncherDialogLevel.Information,
                true, LocalizationManager.Get("dialog.confirm"), cancellationToken: token, body: body,
                configureBody: dialog =>
                {
                    foreach (var button in body.Children.OfType<Button>())
                        button.Click += (_, _) =>
                        {
                            edit = (ModInstallSelection.Entry)button.Tag;
                            dialog.Dismiss();
                        };
                });
            if (confirmed)
                return entries.Where(entry => !entry.Skipped)
                    .Select(entry => new ModInstallTasks.Request(entry.Item, entry.Primary ? original : null)).ToArray();
            if (edit is null) return null;

            bool primary = edit.Primary;
            var choice = await PickAsync(owner, edit.Item.Project, target, edit, primary ? original : null, token);
            if (choice.Skip) selection.Select(edit.Item.Project, null);
            else if (choice.File is { } file)
            {
                if (primary) main = new(main.Project, file);
                else selection.Select(edit.Item.Project, file);
            }
        }
    }

    private static async Task<(ModFile? File, bool Skip)> PickAsync(MainWindow owner, ModProject project,
        ModBrowserContext target, ModInstallSelection.Entry? entry, LocalModInfo? original, CancellationToken token)
    {
        bool skip = false;
        bool dependency = entry is not null && !entry.Primary;
        var files = entry is { Pinned: true } ? [entry.Item.File] :
            await CommunityInstallState.CompatibleAsync(project, target, token);
        var list = CreateList(files, entry?.Skipped == false ? entry.Item.File.Id : null, original?.Sha1, entry?.Pinned == true);
        if (list.Items.Count == 0 && !dependency) throw new InvalidOperationException(L("noCompatible"));
        string title = string.Format(L(entry is null ? "changeFile" : "chooseFile"), project.Name);
        bool confirmed = await owner.ShowDialogAsync(title, "",
            LauncherDialogLevel.Information, true, LocalizationManager.Get("dialog.confirm"),
            actions: dependency ? [new(L("skipFile"), () => { skip = true; return Task.CompletedTask; }, true)] : null,
            cancellationToken: token, body: list, configureBody: dialog =>
            {
                if (entry is not null) dialog.CancelButton.Content = LocalizationManager.Get("common.back");
                void Validate() => dialog.ConfirmButton.IsEnabled = list.SelectedItem is VersionRow selected &&
                    (original is null || !original.Sha1.Equals(selected.File.Sha1, StringComparison.OrdinalIgnoreCase));
                list.SelectionChanged += (_, _) => Validate();
                Validate();
            });
        return (confirmed ? (list.SelectedItem as VersionRow)?.File : null, skip);
    }

    private static ListBox CreateList(ModFile[] files, string? selectedId, string? currentHash, bool pinned)
    {
        var rows = files.Where(file => currentHash is null || file.Sha1 is { Length: 40 })
            .OrderByDescending(file => file.Published).Select((file, index) =>
            {
                bool current = currentHash is not null && currentHash.Equals(file.Sha1, StringComparison.OrdinalIgnoreCase);
                string badge = pinned ? L("pinned") : current ? L("currentFile") : index == 0 ? L("latestFile") : "";
                string channel = CommunityMods.L("release." + file.ReleaseType);
                return new VersionRow(file, badge, $"{channel} · {Date(file)} · {file.FileName}");
            }).ToArray();
        var list = new ListBox { MaxHeight = 248, ItemsSource = rows };
        list.SetResourceReference(FrameworkElement.StyleProperty, "PixelScrollingListStyle");
        list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "SelectableListRowStyle");
        list.SetResourceReference(ItemsControl.ItemTemplateProperty, "InstallVersionTemplate");
        list.SelectedItem = rows.FirstOrDefault(row => selectedId is not null ? row.File.Id == selectedId :
            currentHash is not null && currentHash.Equals(row.File.Sha1, StringComparison.OrdinalIgnoreCase));
        if (list.SelectedItem is not null) list.Loaded += (_, _) => list.ScrollIntoView(list.SelectedItem);
        return list;
    }

    private static StackPanel CreateBody(ModInstallSelection.Entry[] entries, bool auto, string? originalName)
    {
        var body = new StackPanel();
        void Hint(string text)
        {
            var label = new TextBlock { Text = text, Margin = new Thickness(8, 10, 8, 4), TextWrapping = TextWrapping.Wrap };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            body.Children.Add(label);
        }
        foreach (var entry in entries)
        {
            if (entries.Length > 1 && ReferenceEquals(entry, entries[1])) Hint(L("dependencies"));
            var item = entry.Item;
            var row = new DockPanel();
            var arrow = new System.Windows.Shapes.Path
            {
                Data = LauncherIcons.ChevronDown, Width = 14, Height = 14, StrokeThickness = 1.5,
                LayoutTransform = new RotateTransform(-90), Margin = new Thickness(8, 0, 0, 0)
            };
            arrow.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextMutedBrush");
            DockPanel.SetDock(arrow, Dock.Right);
            row.Children.Add(arrow);
            var icon = new ContentControl
            {
                Width = 32, Height = 32, Margin = new Thickness(0, 0, 10, 0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            var placeholder = new System.Windows.Shapes.Path
            {
                Data = LauncherIcons.ModsAndResources, Width = 24, Height = 24, Stretch = Stretch.Uniform, StrokeThickness = 1.5
            };
            placeholder.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "TextMutedBrush");
            icon.Content = placeholder;
            row.Children.Add(icon);
            var labels = new StackPanel();
            var name = new TextBlock { Text = item.Project.Name, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
            name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            labels.Children.Add(name);
            var version = new TextBlock
            {
                Text = entry.Skipped ? L("skipFile") : $"{item.File.Name}  {Date(item.File)}",
                TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12
            };
            version.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            labels.Children.Add(version);
            row.Children.Add(labels);
            var button = new Button { Content = row, Tag = entry, ToolTip = item.File.FileName };
            button.SetResourceReference(FrameworkElement.StyleProperty, "InstallFileButtonStyle");
            body.Children.Add(button);
            _ = ShowIconAsync(icon, item.Project.Icon);
        }
        if (!auto && entries[0].Item.File.RequiredDependencies.Count > 0) Hint(L("missingDependency"));
        if (entries.Any(entry => entry.Skipped)) Hint(L("skippedHint"));
        if (originalName is not null) Hint(string.Format(L("replaceArchive"), originalName));
        return body;
    }

    private static async Task ShowIconAsync(ContentControl icon, Uri? uri)
    {
        if (await CommunityMods.ImageAsync(uri) is { } source)
            icon.Content = new Image { Source = source, Width = 32, Height = 32 };
    }
}
