using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;

namespace SoundHitch;

internal sealed record UpdateRelease(Version Version, string Notes, long Size, string Sha256);

internal sealed class GitHubUpdates(HttpClient client)
{
    private const string Latest = "https://api.github.com/repos/karatekah/soundhitch/releases/latest";
    private const string AssetName = "SoundHitch-win-x64.exe";
    private const long MaxSize = 512L * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, AllowDuplicateProperties = false
    };

    private sealed record Release(bool? Draft, bool? Prerelease, string? TagName, string? Body, Asset?[]? Assets);
    private sealed record Asset(string? Name, string? State, long Size, string? Digest, string? BrowserDownloadUrl);

    internal static HttpClient CreateClient() => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    private static string DownloadUrl(Version version) =>
        $"https://github.com/karatekah/soundhitch/releases/download/v{version}/{AssetName}";

    private async Task<HttpResponseMessage> GetAsync(Uri url, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("SoundHitch");
        var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (response.RequestMessage?.RequestUri is { } effective && effective != url)
        {
            response.Dispose();
            throw new InvalidDataException("Unexpected redirect during the GitHub request.");
        }
        return response;
    }

    internal async Task<UpdateRelease?> CheckAsync(Version installed, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await GetAsync(new Uri(Latest), timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidDataException("GitHub returned incomplete release information.");
        await response.Content.LoadIntoBufferAsync(1024 * 1024, timeout.Token).ConfigureAwait(false);
        Release? release;
        try
        {
            release = await response.Content.ReadFromJsonAsync<Release>(Json, timeout.Token).ConfigureAwait(false);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Could not read the GitHub release information.", error);
        }

        if (release is not { Draft: false, Prerelease: false, TagName: ['v', .. var tag] } ||
            !Version.TryParse(tag, out var version) || version.Build < 0 || version.Revision >= 0 || tag != version.ToString())
            throw new InvalidDataException("GitHub did not return a stable SoundHitch version.");
        if (version <= installed) return null;

        var matches = release.Assets?.Where(a => a?.Name == AssetName).ToArray();
        if (matches is not [{ State: "uploaded", Digest: { } digest } asset] ||
            asset.BrowserDownloadUrl != DownloadUrl(version) || asset.Size is <= 0 or > MaxSize ||
            !digest.StartsWith("sha256:", StringComparison.Ordinal) || digest.Length != 71 ||
            !digest[7..].All(char.IsAsciiHexDigit))
            throw new InvalidDataException("The Windows download or its SHA-256 checksum is missing or invalid.");
        return new UpdateRelease(version, release.Body ?? "", asset.Size, digest[7..]);
    }

    private async Task<HttpResponseMessage> GetAssetAsync(Version version, CancellationToken token)
    {
        var response = await GetAsync(new Uri(DownloadUrl(version)), token).ConfigureAwait(false);
        if (response.StatusCode is not (HttpStatusCode.Found or HttpStatusCode.TemporaryRedirect)) return response;
        var target = response.Headers.Location;
        response.Dispose();
        if (target is not { IsAbsoluteUri: true, Scheme: "https", IsDefaultPort: true, UserInfo: "",
            Host: "release-assets.githubusercontent.com" or "objects.githubusercontent.com" })
            throw new InvalidDataException("GitHub returned an unexpected download location.");
        return await GetAsync(target, token).ConfigureAwait(false);
    }

    internal async Task DownloadAsync(UpdateRelease release, string destination, IProgress<int> progress, CancellationToken token)
    {
        if (release.Size is <= 0 or > MaxSize) throw new InvalidDataException("Invalid download size.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(45));
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        stall.CancelAfter(TimeSpan.FromSeconds(60));
        using var response = await GetAssetAsync(release.Version, stall.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (response.StatusCode != HttpStatusCode.OK ||
            response.Content.Headers.ContentLength is long length && length != release.Size)
            throw new InvalidDataException("The download size does not match the GitHub release.");

        using var input = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        bool created = false;
        try
        {
            using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
            created = true;
            byte[] buffer = new byte[64 * 1024];
            long total = 0;
            int last = 0;
            while (true)
            {
                stall.CancelAfter(TimeSpan.FromSeconds(60));
                int count = await input.ReadAsync(buffer, stall.Token).ConfigureAwait(false);
                if (count == 0) break;
                total += count;
                if (total > release.Size) throw new InvalidDataException("Download exceeded the expected size.");
                hash.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), stall.Token).ConfigureAwait(false);
                int percent = (int)(total * 100 / release.Size);
                if (percent > last && percent < 100) progress.Report(last = percent);
            }
            if (total != release.Size || !StringComparer.OrdinalIgnoreCase.Equals(
                Convert.ToHexString(hash.GetHashAndReset()), release.Sha256))
                throw new InvalidDataException("The download failed SHA-256 verification. Please try again.");
            await output.FlushAsync(stall.Token).ConfigureAwait(false);
            stall.Token.ThrowIfCancellationRequested();
        }
        catch
        {
            if (created) File.Delete(destination);
            throw;
        }
        progress.Report(100);
    }
}
