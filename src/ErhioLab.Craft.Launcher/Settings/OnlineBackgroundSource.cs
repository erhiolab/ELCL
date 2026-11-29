using ErhioLab.Craft.Launcher.Caching;

namespace ErhioLab.Craft.Launcher.Settings;

public enum OnlineBackgroundKind
{
    FixedImage,
    RandomImage
}

public sealed record OnlineBackgroundSource(string Url, OnlineBackgroundKind Kind)
{
    internal string Key => LauncherCache.Key($"{(int)Kind}:{Url}");
    internal string Host => new Uri(Url).IdnHost;

    internal static OnlineBackgroundSource? Create(string? address, OnlineBackgroundKind kind) =>
        Enum.IsDefined(kind) && TryGetHttpUri(address) is { } uri ? new(uri.AbsoluteUri, kind) : null;

    internal static Uri? TryGetHttpUri(string? address)
    {
        if (
            address?.Trim() is not { Length: > 0 and <= 2048 } value ||
            value.Any(char.IsControl) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") ||
            uri.Host.Length == 0 ||
            uri.UserInfo.Length != 0
        ) return null;
        return uri.Fragment.Length == 0 ? uri : new UriBuilder(uri) { Fragment = "" }.Uri;
    }
}
