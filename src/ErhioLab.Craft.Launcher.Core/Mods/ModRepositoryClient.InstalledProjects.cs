using System.Globalization;

namespace ErhioLab.Craft.Launcher.Core.Mods;

public sealed partial class ModRepositoryClient
{
    /// <summary>批量识别指定平台已收录的本地 Mods, 返回 SHA-1 与项目 ID 的对应关系.</summary>
    public async Task<IReadOnlyDictionary<string, string>> IdentifyInstalledProjectsAsync(ModPlatform platform,
        IEnumerable<LocalModInfo> mods, CancellationToken cancellationToken = default)
    {
        ValidatePlatform(platform);
        ArgumentNullException.ThrowIfNull(mods);
        cancellationToken.ThrowIfCancellationRequested();
        var matches = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var files = mods.Where(mod => mod.Error is null && mod.Sha1.Length == 40 && mod.Sha1.All(Uri.IsHexDigit))
            .DistinctBy(mod => mod.Sha1, StringComparer.OrdinalIgnoreCase);

        if (platform == ModPlatform.Modrinth)
        {
            foreach (var hashes in files.Select(mod => mod.Sha1.ToLowerInvariant()).Chunk(100))
            {
                using var response = await RequestAsync(platform, "/v2/version_files",
                    new { hashes, algorithm = "sha1" }, cancellationToken).ConfigureAwait(false);
                foreach (string hash in hashes)
                    if (response.RootElement.TryGetProperty(hash, out var version) && Text(version, "project_id") is { Length: > 0 } project)
                        matches[hash] = project;
            }
        }
        else
        {
            foreach (var batch in files.GroupBy(mod => mod.CurseForgeFingerprint).Chunk(100))
            {
                var fingerprints = batch.Select(group => group.Key).ToArray();
                var byFingerprint = batch.ToDictionary(group => group.Key);
                using var response = await RequestAsync(platform, "/v1/fingerprints/432",
                    new { fingerprints }, cancellationToken).ConfigureAwait(false);
                foreach (var match in response.RootElement.GetProperty("data").GetProperty("exactMatches").EnumerateArray())
                {
                    var file = match.GetProperty("file");
                    long projectId = Number(file, "modId");
                    if (projectId <= 0 || !file.TryGetProperty("fileFingerprint", out var fingerprint) ||
                        !fingerprint.TryGetUInt32(out uint value) || !byFingerprint.TryGetValue(value, out var candidates)) continue;
                    var sha1 = file.TryGetProperty("hashes", out var hashes)
                        ? hashes.EnumerateArray().Where(hash => Number(hash, "algo") == 1).Select(hash => Text(hash, "value")).FirstOrDefault()
                        : null;
                    // 局部指纹相同且有 SHA-1 时必须再核对. 无摘要时不采用存在歧义的指纹.
                    string project = projectId.ToString(CultureInfo.InvariantCulture);
                    foreach (var candidate in candidates)
                        if (sha1 is { Length: > 0 } ? sha1.Equals(candidate.Sha1, StringComparison.OrdinalIgnoreCase) : candidates.Count() == 1)
                            matches[candidate.Sha1] = project;
                }
            }
        }

        return matches;
    }
}
