using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

using ErhioLab.Craft.Launcher.Core.Downloads;
using ErhioLab.Craft.Launcher.Localization;
using ErhioLab.Craft.Launcher.Tasks;

namespace ErhioLab.Craft.Launcher.Bedrock;

internal enum BedrockPackageKind
{
    Uwp,
    Gdk
}

internal sealed record BedrockVersion(
    Version GameVersion,
    BedrockPackageKind Kind,
    bool Preview,
    Guid UpdateId,
    int Revision,
    Version? PackageVersion,
    IReadOnlyList<Uri> Sources);

internal static class BedrockCatalog
{
    private const int MaxCatalogBytes = 8 * 1024 * 1024;
    private const string UwpCatalog = "https://www.raythnetwork.co.uk/versions.php?type=json";
    private const string GdkCatalog = "https://www.raythnetwork.co.uk/gdk.urls.min.json";
    private const string StoreEndpoint = "https://fe3.delivery.mp.microsoft.com/ClientWebService/client.asmx/secured";
    private static readonly XNamespace Soap = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Addressing = "http://www.w3.org/2005/08/addressing";
    private static readonly XNamespace Security = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    private static readonly XNamespace Utility = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    private static readonly XNamespace Authorization = "http://schemas.microsoft.com/msus/2014/10/WindowsUpdateAuthorization";
    private static readonly XNamespace Update = "http://www.microsoft.com/SoftwareDistribution/Server/ClientWebService";
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan };

    internal const string ReleaseName = "Microsoft.MinecraftUWP";
    internal const string PreviewName = "Microsoft.MinecraftWindowsBeta";
    internal const string PublisherId = "8wekyb3d8bbwe";

    internal static string ArchitectureName => RuntimeInformation.OSArchitecture switch
    {
        Architecture.X64 => "x64",
        Architecture.Arm64 => "arm64",
        Architecture.X86 => "x86",
        _ => ""
    };

    internal static async Task<IReadOnlyList<BedrockVersion>> LoadAsync(BedrockPackageKind kind, CancellationToken token)
    {
        string address = kind == BedrockPackageKind.Uwp ? UwpCatalog : GdkCatalog;
        using var json = await DownloadHttpPolicy.ExecuteAsync(request => ReadCatalogAsync(address, request),
            LauncherDownloadPolicy.Capture(), token).ConfigureAwait(false);
        return Parse(json.RootElement, kind, ArchitectureName);
    }

    private static async Task<JsonDocument> ReadCatalogAsync(string address, CancellationToken token)
    {
        using var response = await Http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxCatalogBytes, token).ConfigureAwait(false);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
    }

    internal static IReadOnlyList<BedrockVersion> Parse(JsonElement root, BedrockPackageKind kind, string architecture)
    {
        if (architecture.Length == 0) return [];
        if (kind == BedrockPackageKind.Uwp && root.ValueKind == JsonValueKind.Array)
        {
            var versions = new Dictionary<Version, BedrockVersion>();
            foreach (var entry in root.EnumerateArray())
            {
                if (
                    entry.ValueKind != JsonValueKind.Array ||
                    entry.GetArrayLength() != 4 ||
                    !Version.TryParse(Text(entry[0]), out var version) ||
                    version.Revision < 0 ||
                    !Guid.TryParse(Text(entry[1]), out var id) ||
                    id == Guid.Empty ||
                    !int.TryParse(Text(entry[2]), NumberStyles.None, CultureInfo.InvariantCulture, out int revision) ||
                    !string.Equals(Text(entry[3]), architecture, StringComparison.OrdinalIgnoreCase)
                ) continue;
                // 目录中的 0 代表未记录修订号, FE3 查询需要以 1 起始.
                versions.TryAdd(version, new BedrockVersion(version, kind, false, id, Math.Max(1, revision), null, []));
            }

            return versions.Values.OrderByDescending(row => row.GameVersion).ToArray();
        }

        if (kind == BedrockPackageKind.Gdk && root.ValueKind == JsonValueKind.Object)
        {
            var versions = new List<BedrockVersion>();
            foreach (var channel in root.EnumerateObject())
            {
                if (channel.Name is not ("release" or "preview") || channel.Value.ValueKind != JsonValueKind.Object) continue;
                bool preview = channel.Name == "preview";
                foreach (var entry in channel.Value.EnumerateObject())
                {
                    if (!Version.TryParse(entry.Name, out var version) || entry.Value.ValueKind != JsonValueKind.Array) continue;
                    Version? identityVersion = null;
                    var urls = new List<Uri>();
                    foreach (var value in entry.Value.EnumerateArray())
                    {
                        if (
                            !TryGdkSource(Text(value), preview, architecture, out var uri, out var packageVersion) ||
                            (identityVersion is not null && packageVersion != identityVersion)
                        ) continue;
                        identityVersion = packageVersion;
                        if (!urls.Contains(uri)) urls.Add(uri);
                    }

                    if (identityVersion is not null)
                        versions.Add(new BedrockVersion(version, kind, preview, Guid.Empty, 0, identityVersion, urls));
                }
            }

            return versions.OrderByDescending(row => row.GameVersion).ThenBy(row => row.Preview).ToArray();
        }

        throw new InvalidDataException("基岩版版本列表格式无效.");
    }

    private static string? Text(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool TryGdkSource(string? value, bool preview, string architecture, out Uri uri, out Version version)
    {
        uri = null!;
        version = null!;
        if (
            !Uri.TryCreate(value, UriKind.Absolute, out var parsed) ||
            !IsCdnUri(parsed) ||
            parsed.IdnHost is not ("assets1.xboxlive.com" or "assets2.xboxlive.com" or "d1.xboxlive.com" or "d2.xboxlive.com" or "assets1.xboxlive.cn" or "assets2.xboxlive.cn" or "d1.xboxlive.cn" or "d2.xboxlive.cn")
        ) return false;
        string name = Uri.UnescapeDataString(Path.GetFileName(parsed.AbsolutePath));
        string prefix = (preview ? PreviewName : ReleaseName) + "_";
        string suffix = $"_{architecture}__{PublisherId}.msixvc";
        if (
            name.Length <= prefix.Length + suffix.Length ||
            !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
            !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ||
            !Version.TryParse(name.AsSpan(prefix.Length, name.Length - prefix.Length - suffix.Length), out var parsedVersion) ||
            parsedVersion.Revision < 0
        ) return false;
        uri = parsed;
        version = parsedVersion;
        return true;
    }

    private static bool IsCdnUri(Uri uri) => uri.Scheme is "https" or "http" && uri.IsDefaultPort && uri.UserInfo.Length == 0;

    internal static Task<IReadOnlyList<Uri>> ResolveUwpAsync(BedrockVersion version, DownloadOptions options, CancellationToken token) => DownloadHttpPolicy.ExecuteAsync(request => RequestStoreAsync(version, request), options, token);

    private static async Task<IReadOnlyList<Uri>> RequestStoreAsync(BedrockVersion version, CancellationToken token)
    {
        using var request = CreateStoreRequest(version);
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(MaxCatalogBytes, token).ConfigureAwait(false);
        return ParseStoreResponse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
    }

    internal static HttpRequestMessage CreateStoreRequest(BedrockVersion version)
    {
        // 参考 Bedrock Launcher 的 StoreNetwork: 仅解析公共版本的交付地址, 不传账户令牌.
        var now = DateTimeOffset.UtcNow;
        var envelope = new XElement(Soap + "Envelope",
            new XElement(Soap + "Header",
                new XElement(Addressing + "Action", new XAttribute(Soap + "mustUnderstand", "1"), Update.NamespaceName + "/GetExtendedUpdateInfo2"),
                new XElement(Addressing + "MessageID", "urn:uuid:" + Guid.NewGuid()),
                new XElement(Addressing + "To", new XAttribute(Soap + "mustUnderstand", "1"), StoreEndpoint),
                new XElement(Security + "Security", new XAttribute(Soap + "mustUnderstand", "1"),
                    new XElement(Utility + "Timestamp", new XElement(Utility + "Created", now.ToString("O")),
                        new XElement(Utility + "Expires", now.AddMinutes(5).ToString("O"))),
                    new XElement(Authorization + "WindowsUpdateTicketsToken", new XAttribute(Utility + "id", "ClientMSA"),
                        new XElement("TicketType", new XAttribute("Name", "AAD"), new XAttribute("Version", "1.0"), new XAttribute("Policy", "MBI_SSL"))))),
            new XElement(Soap + "Body", new XElement(Update + "GetExtendedUpdateInfo2",
                new XElement(Update + "updateIDs", new XElement(Update + "UpdateIdentity",
                    new XElement(Update + "UpdateID", version.UpdateId), new XElement(Update + "RevisionNumber", version.Revision))),
                new XElement(Update + "infoTypes", new XElement(Update + "XmlUpdateFragmentType", "FileUrl")),
                new XElement(Update + "deviceAttributes", $"E:BranchReadinessLevel=CBB&CurrentBranch=rs4_release&FlightRing=Retail&AttrDataVer=57&InstallationType=Client&OSSkuId=48&App=WU&AppVer=10.0.17134.471&OSArchitecture={(ArchitectureName == "x64" ? "AMD64" : ArchitectureName.ToUpperInvariant())}&WuClientVer=10.0.17134.471&OSVersion={Environment.OSVersion.Version}&DeviceFamily=Windows.Desktop"))));
        var request = new HttpRequestMessage(HttpMethod.Post, StoreEndpoint)
        {
            Content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/soap+xml")
        };
        request.Headers.UserAgent.ParseAdd("Windows-Update-Agent/10.0.10011.16384 Client-Protocol/1.81");
        return request;
    }

    internal static IReadOnlyList<Uri> ParseStoreResponse(string response)
    {
        var xml = XDocument.Parse(response);
        var urls = xml.Descendants(Update + "FileLocation").Select(item => item.Element(Update + "Url")?.Value)
            .Select(value => Uri.TryCreate(value, UriKind.Absolute, out var uri) && IsCdnUri(uri) && uri.IdnHost is "tlu.dl.delivery.mp.microsoft.com" or "tl.dl.delivery.mp.microsoft.com" or "dl.delivery.mp.microsoft.com"
                ? uri
                : null)
            .OfType<Uri>().Distinct().OrderBy(uri => uri.IdnHost == "tlu.dl.delivery.mp.microsoft.com" ? 0 : 1).ToArray();
        if (urls.Length == 0) throw new InvalidDataException(LocalizationManager.Get("bedrock.sourceUnavailable"));
        return urls;
    }
}
