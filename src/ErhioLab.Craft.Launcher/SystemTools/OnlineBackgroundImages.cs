using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Media.Imaging;

using ErhioLab.Craft.Launcher.Caching;
using ErhioLab.Craft.Launcher.Controls;
using ErhioLab.Craft.Launcher.Settings;

using PhotoSauce.MagicScaler;
using PhotoSauce.NativeCodecs.Libwebp;

namespace ErhioLab.Craft.Launcher.SystemTools;

internal sealed class OnlineBackgroundImages(HttpClient client, LauncherCache cache)
{
    private const int ImageLimit = 20 * 1024 * 1024;
    private const int JsonLimit = 32 * 1024;

    internal static OnlineBackgroundImages Shared { get; } = new(new HttpClient(new HttpClientHandler
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 5,
        UseCookies = false
    }) { Timeout = Timeout.InfiniteTimeSpan }, LauncherCache.Shared);

    internal string CachedPath(OnlineBackgroundSource source) => cache.OnlineBackground(source.Key);

    internal Task<BitmapSource?> ReadCachedAsync(OnlineBackgroundSource source, int decodeEdge, CancellationToken token) => Task.Run(() =>
    {
        var path = CachedPath(source);
        try
        {
            if (CacheFileTree.IsLinked(path) || !File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length is <= 0 or > ImageLimit) return null;
            var bitmap = DecodeImage(stream, decodeEdge);
            token.ThrowIfCancellationRequested();
            LauncherCache.Touch(path);
            return bitmap;
        }
        catch (Exception error) when (IsLoadError(error))
        {
            App.Logger.Warning("Background", $"无法复用联网背景缓存: 主机={source.Host}, 类型={error.GetType().Name}.");
            return null;
        }
    }, token);

    internal async Task<BitmapSource> DownloadAsync(OnlineBackgroundSource source, int decodeEdge, int timeoutSeconds, CancellationToken token)
    {
        byte[] bytes;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
            try
            {
                bytes = await FetchAsync(new Uri(source.Url), source.Kind == OnlineBackgroundKind.RandomImage, timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException error) when (!token.IsCancellationRequested && timeout.IsCancellationRequested)
            {
                throw new TimeoutException("联网背景请求超时.", error);
            }
        }

        var image = await Task.Run(() =>
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return DecodeImage(stream, decodeEdge);
        }, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        try
        {
            await LauncherCache.WriteAsync(CachedPath(source), bytes, token).ConfigureAwait(false);
        }
        catch (Exception error) when (CacheFileTree.IsFileSystemError(error))
        {
            App.Logger.Error("Background", $"联网背景已读取, 但无法写入缓存: 主机={source.Host}.", error);
        }

        return image;
    }

    private async Task<byte[]> FetchAsync(Uri uri, bool allowJson, CancellationToken token)
    {
        using var response = await SendAsync(uri, token).ConfigureAwait(false);
        string? contentType = response.Content.Headers.ContentType?.MediaType;
        if (allowJson && contentType is not null && (contentType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
                                                     || contentType.EndsWith("+json", StringComparison.OrdinalIgnoreCase)))
        {
            byte[] data = await ReadBodyAsync(response.Content, JsonLimit, token).ConfigureAwait(false);
            using var json = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 16 });
            var baseUri = response.RequestMessage?.RequestUri ?? uri;
            if (
                json.RootElement.ValueKind != JsonValueKind.Object ||
                !json.RootElement.TryGetProperty("url", out var value) ||
                value.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(value.GetString()) ||
                !Uri.TryCreate(baseUri, value.GetString(), out var resolved) ||
                OnlineBackgroundSource.TryGetHttpUri(resolved.AbsoluteUri) is not { } imageUri
            )
                throw new InvalidDataException("随机 API 未返回有效的图片地址.");
            using var imageResponse = await SendAsync(imageUri, token).ConfigureAwait(false);
            return await ReadImageBodyAsync(imageResponse.Content, token).ConfigureAwait(false);
        }

        return await ReadImageBodyAsync(response.Content, token).ConfigureAwait(false);
    }

    private async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.UserAgent.ParseAdd(LauncherHttpUserAgent.Value);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.IsSuccessStatusCode) return response;
        var status = response.StatusCode;
        response.Dispose();
        throw new HttpRequestException($"联网背景服务器返回 HTTP {(int)status}.", null, status);
    }

    private static async Task<byte[]> ReadImageBodyAsync(HttpContent content, CancellationToken token)
    {
        var data = await ReadBodyAsync(content, ImageLimit, token).ConfigureAwait(false);
        if (!IsImage(data)) throw new InvalidDataException("链接未返回可用的 PNG、JPEG、GIF、BMP 或 WebP 图片.");
        return data;
    }

    private static bool IsImage(ReadOnlySpan<byte> data) => data.StartsWith(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }) || data.StartsWith(new byte[] { 255, 216, 255 }) || data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8) || data.StartsWith("BM"u8) || IsWebp(data);

    private static bool IsWebp(ReadOnlySpan<byte> data) => data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8);

    private static BitmapSource DecodeImage(Stream stream, int decodeEdge)
    {
        Span<byte> header = stackalloc byte[30];
        int count = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        stream.Position = 0;
        if (!IsWebp(header[..count])) return LauncherBackgroundPresenter.ReadImage(stream, decodeEdge, limitPixels: true);

        // 扩展 WebP 的动画画布可能比第一帧大, 两者都要在解码前校验.
        if (count == header.Length && header[12..16].SequenceEqual("VP8X"u8))
            ValidateDimensions(ReadCanvasDimension(header[24..27]), ReadCanvasDimension(header[27..30]));

        LauncherImageCodecs.EnsureConfigured();
        var frames = ImageFileInfo.Load(stream).Frames;
        if (frames.Count == 0) throw new InvalidDataException("WebP 图片没有可读取的画面.");
        ValidateDimensions(frames[0].Width, frames[0].Height);
        stream.Position = 0;

        var settings = new ProcessImageSettings
        {
            Width = decodeEdge,
            Height = decodeEdge,
            ResizeMode = CropScaleMode.Max,
            DecoderOptions = new WebpDecoderOptions(0..1, AllowPlanar: true, UseBackgroundColor: false),
            Sharpen = false
        };
        using var pipeline = MagicImageProcessor.BuildPipeline(stream, settings);
        var pixels = pipeline.PixelSource;
        var format = pixels.Format switch
        {
            var value when value == PixelFormats.Bgr24bpp => System.Windows.Media.PixelFormats.Bgr24,
            var value when value == PixelFormats.Bgra32bpp => System.Windows.Media.PixelFormats.Bgra32,
            _ => throw new InvalidDataException("WebP 图片的像素格式无法显示.")
        };
        var stride = checked(pixels.Width * (format.BitsPerPixel / 8));
        var imageBytes = new byte[checked(stride * pixels.Height)];
        pixels.CopyPixels(new System.Drawing.Rectangle(0, 0, pixels.Width, pixels.Height), stride, imageBytes);
        var bitmap = BitmapSource.Create(pixels.Width, pixels.Height, 96, 96, format, null, imageBytes, stride);
        bitmap.Freeze();
        return bitmap;
    }

    private static int ReadCanvasDimension(ReadOnlySpan<byte> value) => 1 + (value[0] | (value[1] << 8) | (value[2] << 16));

    internal static void ValidateDimensions(int width, int height)
    {
        if (width is <= 0 or > 16384 || height is <= 0 or > 16384 || (long)width * height > 40_000_000)
            throw new InvalidDataException("联网背景图片的像素数量超过限制.");
    }

    private static async Task<byte[]> ReadBodyAsync(HttpContent content, int limit, CancellationToken token)
    {
        if (content.Headers.ContentLength > limit) throw new InvalidDataException("联网背景响应超过大小限制.");
        await using var input = await content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var output = new MemoryStream();
        byte[] buffer = new byte[32768];
        while (await input.ReadAsync(buffer, token).ConfigureAwait(false) is > 0 and var count)
        {
            if (output.Length + count > limit) throw new InvalidDataException("联网背景响应超过大小限制.");
            output.Write(buffer, 0, count);
        }

        return output.ToArray();
    }

    internal static bool IsLoadError(Exception error) => error is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or TimeoutException or JsonException or NotSupportedException or ArgumentException or FormatException or InvalidOperationException or COMException;
}
