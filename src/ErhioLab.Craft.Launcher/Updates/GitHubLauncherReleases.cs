using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

using ErhioLab.Craft.Launcher.Core.Downloads;

namespace ErhioLab.Craft.Launcher.Updates;

/// <summary>只读取 ELCL 官方 Release, 不使用响应中提供的任意下载地址.</summary>
internal sealed class GitHubLauncherReleases(HttpClient http, DownloadManager downloads, DownloadOptions options)
{
    private const string Repository = "ErhioLab/ELCL";
    internal const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    private const string ChecksumName = "SHA256SUMS.txt";
    private const long MaxPackageSize = 512L * 1024 * 1024;
    private const int MaxChecksumSize = 64 * 1024;

    internal async Task<LauncherRelease?> FindLatestAsync(bool includePreviews, CancellationToken token)
    {
        LauncherRelease? best = null;
        const int pageSize = 100;
        for (int page = 1;; page++)
        {
            var releases = await FetchPageAsync(page, pageSize, token).ConfigureAwait(false);
            foreach (var item in releases)
            {
                if (item.Draft || (!includePreviews && item.Prerelease) || !TryParseTag(item.Tag, out var version)
                    || item.Prerelease != (version.Revision >= 0) || (best is not null && version <= best.Version))
                    continue;
                best = new LauncherRelease(item.Tag!, version, item.Prerelease, item.Assets ?? []);
            }

            if (releases.Length < pageSize) return best;
        }
    }

    private async Task<ReleaseDto[]> FetchPageAsync(int page, int pageSize, CancellationToken token)
    {
        var url = $"https://api.github.com/repos/{Repository}/releases?per_page={pageSize}&page={page}";
        return await DownloadHttpPolicy.ExecuteAsync(requestToken => http.GetFromJsonAsync<ReleaseDto[]>(url, requestToken), options, token)
                   .ConfigureAwait(false) ?? throw new InvalidDataException("GitHub Releases 返回了空响应.");
    }

    private static bool TryParseTag(string? tag, out Version version)
    {
        version = new Version();
        if (tag is null || !tag.StartsWith('v') || !Version.TryParse(tag.AsSpan(1), out var parsed)
            || parsed.Build < 0 || tag != $"v{parsed}") return false;
        version = parsed;
        return true;
    }

    internal async Task<string> DownloadAsync(LauncherRelease release, string distribution, string destination, CancellationToken token)
    {
        string name = $"ELCL-{release.Version}-win-x64-{distribution}.exe";
        var package = release.Assets.FirstOrDefault(asset => asset.Name == name && asset.Size is > 0 and <= MaxPackageSize);
        if (package is null || !release.Assets.Any(asset => asset.Name == ChecksumName && asset.Size is > 0 and <= MaxChecksumSize))
            throw new InvalidDataException($"Release {release.Tag} 缺少对应的更新文件或校验清单: {name}.");

        string expected = await DownloadHttpPolicy.ExecuteAsync(
            requestToken => GetChecksumAsync(release, name, requestToken), options, token).ConfigureAwait(false);
        var file = new DownloadFileRequest(destination, [new Uri(AssetUrl(release, name))], package.Size);
        var request = new DownloadTaskRequest(name, [file]);
        await downloads.Enqueue(request, options with { ForceRedownload = true }, cancellationToken: token).Completion.ConfigureAwait(false);
        await using var stream = File.OpenRead(destination);
        if (stream.Length != package.Size
            || !Convert.ToHexString(await SHA256.HashDataAsync(stream, token).ConfigureAwait(false)).Equals(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新文件的长度或 SHA-256 校验失败.");
        return expected;
    }

    private async Task<string> GetChecksumAsync(LauncherRelease release, string name, CancellationToken token)
    {
        using var response = await http.GetAsync(AssetUrl(release, ChecksumName), HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxChecksumSize, token).ConfigureAwait(false);
        string text = await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 65 && line[64] == ' ' && line[65] is ' ' or '*' && line[66..] == name
                && IsSha256(line[..64])) return line[..64];
        }

        throw new InvalidDataException($"校验清单中找不到 {name} 的 SHA-256.");
    }

    internal static bool IsSha256(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

    private static string AssetUrl(LauncherRelease release, string name) => $"{ReleasesPage}/download/{release.Tag}/{name}";

    private sealed record ReleaseDto(
        [property: JsonPropertyName("tag_name")]
        string? Tag,
        bool Draft,
        bool Prerelease,
        ReleaseAsset[]? Assets);
}

internal sealed record LauncherRelease(string Tag, Version Version, bool IsPreview, ReleaseAsset[] Assets);

internal sealed record ReleaseAsset(string Name, long Size);
