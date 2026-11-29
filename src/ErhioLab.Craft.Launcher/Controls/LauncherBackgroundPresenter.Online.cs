using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

using ErhioLab.Craft.Launcher.Settings;
using ErhioLab.Craft.Launcher.SystemTools;

namespace ErhioLab.Craft.Launcher.Controls;

internal enum OnlineBackgroundStatus
{
    Idle,
    Loading,
    Ready,
    Failed
}

public sealed partial class LauncherBackgroundPresenter
{
    private CancellationTokenSource? _onlineRequest;
    internal OnlineBackgroundStatus OnlineStatus { get; private set; }
    private bool CanRefreshOnline => _options.Enabled && _options.ActiveCategory == BackgroundCategory.Online && _options.SelectedOnlineSource is not null;

    internal Task<bool> RefreshOnlineAsync() => LoadOnlineAsync(forceRefresh: true);

    private async Task<bool> LoadOnlineAsync(bool forceRefresh)
    {
        if (!CanRefreshOnline || _onlineRequest is not null || _options.SelectedOnlineSource is not { } source) return false;
        using var request = new CancellationTokenSource();
        _onlineRequest = request;
        OnlineStatus = OnlineBackgroundStatus.Loading;
        BackgroundChanged?.Invoke();
        var service = OnlineBackgroundImages.Shared;
        var dpi = VisualTreeHelper.GetDpi(this);
        int decodeEdge = GetImageDecodeEdge(ActualWidth * dpi.DpiScaleX, ActualHeight * dpi.DpiScaleY);
        try
        {
            BitmapSource? bitmap = null;
            if (!forceRefresh && source.Kind == OnlineBackgroundKind.FixedImage)
                bitmap = await service.ReadCachedAsync(source, decodeEdge, request.Token);
            if (bitmap is null)
            {
                App.Logger.Information("Background", $"开始获取联网背景: 主机={source.Host}, 类型={source.Kind}.");
                bitmap = await service.DownloadAsync(source, decodeEdge, App.Settings.DownloadHttpTimeoutSeconds, request.Token);
            }

            if (request.IsCancellationRequested) return false;
            OnlineStatus = OnlineBackgroundStatus.Ready;
            ShowOnlineImage(source, bitmap, service.CachedPath(source));
            return true;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception error) when (OnlineBackgroundImages.IsLoadError(error))
        {
            if (request.IsCancellationRequested) return false;
            OnlineStatus = OnlineBackgroundStatus.Failed;
            App.Logger.Error("Background", $"无法获取联网背景: 主机={source.Host}, 类型={source.Kind}.", error);
            if (DisplayedFile is null)
            {
                var cached = await service.ReadCachedAsync(source, decodeEdge, CancellationToken.None);
                if (!request.IsCancellationRequested && cached is not null) ShowOnlineImage(source, cached, service.CachedPath(source));
            }

            return false;
        }
        finally
        {
            if (ReferenceEquals(_onlineRequest, request))
            {
                _onlineRequest = null;
                BackgroundChanged?.Invoke();
            }
        }
    }

    private void ShowOnlineImage(OnlineBackgroundSource source, BitmapSource bitmap, string cachedPath)
    {
        if (_image is null)
        {
            _image = new Image { Stretch = MediaStretch };
            _surface.Children.Add(_image);
        }

        _image.Source = bitmap;
        ShowMedia(new LauncherBackgroundFile(cachedPath, source.Host, IsVideo: false) { Title = source.Host });
    }
}
