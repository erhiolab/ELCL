using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

using ErhioLab.Craft.Launcher.Core.Downloads;

namespace ErhioLab.Craft.Launcher.Updates;

/// <summary>只读取 ELCL 官方 Release, 不使用响应中提供的任意下载地址.</summary>
internal sealed class GitHubLauncherReleases(HttpClient http, DownloadManager downloads, DownloadOptions options)
{
    private const string Repository = "ErhioLab/ELCL";
    private const string RepositoryApi = "https://api.github.com/repos/" + Repository;
    internal const string ReleasesPage = "https://github.com/" + Repository + "/releases";
    private const string ChecksumName = "SHA256SUMS.txt";
    private const string LauncherPrefix = "ELCL-v";
    private const long MaxPackageSize = 512L * 1024 * 1024;
    private const int MaxChecksumSize = 64 * 1024;
    private const int MaxFallbackCandidates = 5;
    private static readonly string[] Distributions = ["framework-dependent", "self-contained"];

    internal async Task<LauncherRelease?> FindLatestAsync(Version current, string? distribution,
        Action<Exception> reportFallbackFailure, CancellationToken token)
    {
        var listed = await FindListedAsync(distribution, token).ConfigureAwait(false);
        if (listed is not null && listed.Version > current) return listed;

        using var fallback = CancellationTokenSource.CreateLinkedTokenSource(token);
        fallback.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            return await FindNewerByTagsAsync(current, distribution, fallback.Token).ConfigureAwait(false) is { } discovered
                ? discovered with { FoundViaTag = true } : listed;
        }
        catch (Exception error) when (!token.IsCancellationRequested
            && (error is HttpRequestException or IOException or InvalidDataException or JsonException or OperationCanceledException))
        {
            reportFallbackFailure(error);
            return listed;
        }
    }

    private async Task<LauncherRelease?> FindListedAsync(string? distribution, CancellationToken token)
    {
        LauncherRelease? best = null;
        const int pageSize = 100;
        for (int page = 1;; page++)
        {
            var releases = await FetchPageAsync(page, pageSize, token).ConfigureAwait(false);
            foreach (var item in releases)
            {
                if (CreateRelease(item) is not { } release
                    || best is not null && (release.Version < best.Version ||
                        release.Version == best.Version && best.Tag.StartsWith(LauncherPrefix, StringComparison.Ordinal))
                    || !HasChecksumManifest(release) || !PackageNames(release, distribution).Any())
                    continue;
                best = release;
            }

            if (releases.Length < pageSize) return best;
        }
    }

    private async Task<LauncherRelease?> FindNewerByTagsAsync(Version current, string? distribution, CancellationToken token)
    {
        // 只查一页标签和少量候选, 标签本身不代表 Release 已发布.
        var tags = await FetchArrayAsync<TagDto>($"{RepositoryApi}/tags?per_page=100", token).ConfigureAwait(false);
        var candidates = new Dictionary<string, Version>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            if (TryParseTag(tag.Name, out var version) && version > current)
                candidates.TryAdd(tag.Name!, version);
        }

        foreach (var candidate in candidates.OrderByDescending(item => item.Value)
                     .ThenByDescending(item => item.Key.StartsWith(LauncherPrefix, StringComparison.Ordinal)).Take(MaxFallbackCandidates))
        {
            var item = await DownloadHttpPolicy.ExecuteAsync(requestToken => FetchTagReleaseAsync(candidate.Key, requestToken), options, token)
                .ConfigureAwait(false);
            if (item is not { PublishedAt: not null } || item.Tag != candidate.Key || CreateRelease(item) is not { } release
                || !HasChecksumManifest(release)) continue;

            var packages = PackageNames(release, distribution).ToArray();
            if (packages.Length == 0) continue;
            try
            {
                string manifest = await DownloadHttpPolicy.ExecuteAsync(requestToken => ReadChecksumManifestAsync(release, requestToken), options, token)
                    .ConfigureAwait(false);
                if (packages.Any(name => FindChecksum(manifest, name) is not null)) return release;
            }
            catch (HttpRequestException error) when (error.StatusCode is HttpStatusCode.NotFound)
            {
                // 附件可能仍未完成发布, 继续检查下一个候选.
            }
        }
        return null;
    }

    private async Task<ReleaseDto?> FetchTagReleaseAsync(string tag, CancellationToken token)
    {
        using var response = await http.GetAsync($"{RepositoryApi}/releases/tags/{tag}", token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ReleaseDto>(token).ConfigureAwait(false);
    }

    private Task<ReleaseDto[]> FetchPageAsync(int page, int pageSize, CancellationToken token) =>
        FetchArrayAsync<ReleaseDto>($"{RepositoryApi}/releases?per_page={pageSize}&page={page}", token);

    private async Task<T[]> FetchArrayAsync<T>(string url, CancellationToken token) =>
        await DownloadHttpPolicy.ExecuteAsync(requestToken => http.GetFromJsonAsync<T[]>(url, requestToken), options, token)
            .ConfigureAwait(false) ?? throw new InvalidDataException("GitHub 返回了空列表.");

    private static LauncherRelease? CreateRelease(ReleaseDto item) =>
        !item.Draft && !item.Prerelease && TryParseTag(item.Tag, out var version)
            ? new LauncherRelease(item.Tag!, version, item.Assets ?? []) : null;

    private static bool TryParseTag(string? tag, out Version version)
    {
        version = new Version();
        if (tag is null) return false;
        string prefix = tag.StartsWith(LauncherPrefix, StringComparison.Ordinal) ? LauncherPrefix : "v";
        if (!tag.StartsWith(prefix, StringComparison.Ordinal) || !Version.TryParse(tag.AsSpan(prefix.Length), out var parsed)
            || parsed.Build < 0 || parsed.Revision >= 0 || tag != prefix + parsed) return false;
        version = parsed;
        return true;
    }

    internal async Task<string> DownloadAsync(LauncherRelease release, string distribution, string destination, CancellationToken token)
    {
        string name = PackageName(release, distribution);
        var package = FindPackage(release, name);
        if (package is null || !HasChecksumManifest(release))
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
        => FindChecksum(await ReadChecksumManifestAsync(release, token).ConfigureAwait(false), name)
           ?? throw new InvalidDataException($"校验清单中找不到 {name} 的 SHA-256.");

    private async Task<string> ReadChecksumManifestAsync(LauncherRelease release, CancellationToken token)
    {
        using var response = await http.GetAsync(AssetUrl(release, ChecksumName), HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxChecksumSize, token).ConfigureAwait(false);
        return await response.Content.ReadAsStringAsync(token).ConfigureAwait(false);
    }

    private static string? FindChecksum(string text, string name)
    {
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 65 && line[64] == ' ' && line[65] is ' ' or '*' && line[66..] == name
                && IsSha256(line[..64])) return line[..64];
        }

        return null;
    }

    private static bool HasChecksumManifest(LauncherRelease release) =>
        release.Assets.Any(asset => asset is { Name: ChecksumName, State: "uploaded", Size: > 0 and <= MaxChecksumSize });

    private static ReleaseAsset? FindPackage(LauncherRelease release, string name) =>
        release.Assets.FirstOrDefault(asset => asset is { State: "uploaded", Size: > 0 and <= MaxPackageSize } && asset.Name == name);

    private static string PackageName(LauncherRelease release, string distribution) => $"ELCL-{release.Version}-win-x64-{distribution}.exe";

    private static IEnumerable<string> PackageNames(LauncherRelease release, string? distribution) =>
        Distributions.Where(value => distribution is null || value == distribution).Select(value => PackageName(release, value))
            .Where(name => FindPackage(release, name) is not null);

    internal static bool IsSha256(string value) => value.Length == 64 && value.All(Uri.IsHexDigit);

    private static string AssetUrl(LauncherRelease release, string name) => $"{ReleasesPage}/download/{release.Tag}/{name}";

    private sealed record ReleaseDto(
        [property: JsonPropertyName("tag_name")]
        string? Tag,
        bool Draft,
        bool Prerelease,
        [property: JsonPropertyName("published_at")]
        DateTimeOffset? PublishedAt,
        ReleaseAsset[]? Assets);

    private sealed record TagDto(string? Name);
}

internal sealed record LauncherRelease(string Tag, Version Version, ReleaseAsset[] Assets)
{
    internal bool FoundViaTag { get; init; }
}

internal sealed record ReleaseAsset(string Name, long Size, string? State);
