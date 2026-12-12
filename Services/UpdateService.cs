using System.Net.Http.Headers;
using System.Text.Json;

namespace BTChargeIndicator.Services;

internal sealed class UpdateService : IDisposable
{
    private const string LatestReleaseApiUrl =
        "https://api.github.com/repos/L1GHTSHAPER/BT-Charge-Indicator/releases/latest";

    private readonly HttpClient _httpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    public UpdateService()
    {
        _httpClient.DefaultRequestHeaders.UserAgent.Add(
            new ProductInfoHeaderValue("BTChargeIndicator", Application.ProductVersion));
        _httpClient.DefaultRequestHeaders.Accept.Add(
            new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public async Task<ReleaseInfo?> GetLatestReleaseAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync(LatestReleaseApiUrl, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return Parse(document.RootElement);
    }

    internal const string Releases = "https://github.com/L1GHTSHAPER/BT-Charge-Indicator/releases";
    internal const string FileName = "BTChargeIndicator.exe";

    internal static ReleaseInfo Parse(JsonElement root)
    {
        var tag = root.GetProperty("tag_name").GetString();
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean() ||
            string.IsNullOrEmpty(tag) || !Version.TryParse(tag.AsSpan(1), out var version) ||
            version.Build < 0 || version.Revision >= 0 || tag != $"v{version}")
            throw new InvalidDataException("Invalid stable release.");

        var download = $"{Releases}/download/{tag}/{FileName}";
        ReleaseAsset? asset = null;
        foreach (var item in root.GetProperty("assets").EnumerateArray())
        {
            if (item.GetProperty("name").GetString() != FileName ||
                item.GetProperty("browser_download_url").GetString() != download ||
                !item.TryGetProperty("digest", out var digest) || digest.GetString() is not { } hash ||
                !System.Text.RegularExpressions.Regex.IsMatch(hash, @"\Asha256:[a-fA-F0-9]{64}\z")) continue;
            var size = item.GetProperty("size").GetInt64();
            if (size is > 0 and <= 157286400) asset = new ReleaseAsset(download, size, hash[7..]);
        }
        return new ReleaseInfo(tag, version, $"{Releases}/tag/{tag}", asset);
    }

    internal async Task<PendingUpdate> DownloadAsync(ReleaseInfo release, CancellationToken cancellation)
    {
        if (release.Asset is not { } asset || !IsNewerThanCurrent(release) || !PendingUpdate.CanInstall)
            throw new InvalidOperationException();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        using var response = await _httpClient.GetAsync(asset.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
            throw new InvalidDataException("Invalid download URL.");
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        return await PendingUpdate.StageAsync(release, input, Environment.ProcessPath!, timeout.Token);
    }

    public static bool IsNewerThanCurrent(ReleaseInfo release)
    {
        return TryParseVersion(Application.ProductVersion, out var current) &&
               release.Version > current;
    }

    private static bool TryParseVersion(string value, out Version version)
    {
        var normalized = value.Trim().TrimStart('v', 'V');
        var suffixIndex = normalized.IndexOfAny(['-', '+']);
        if (suffixIndex >= 0)
        {
            normalized = normalized[..suffixIndex];
        }

        return Version.TryParse(normalized, out version!);
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}

internal sealed record ReleaseInfo(
    string Tag,
    Version Version,
    string Url, ReleaseAsset? Asset);

internal sealed record ReleaseAsset(string Url, long Size, string Sha256);
