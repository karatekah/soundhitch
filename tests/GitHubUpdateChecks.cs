using System.Net;
using SoundHitch;

internal static class GitHubUpdateChecks
{
    private const string Asset = "https://github.com/karatekah/soundhitch/releases/download/v1.0.10/SoundHitch-win-x64.exe";
    private const string Digest = "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
    private const string Metadata = $$"""
        {
          "draft": false, "prerelease": false, "tag_name": "v1.0.10", "body": "New release",
          "assets": [{
            "name": "SoundHitch-win-x64.exe", "state": "uploaded", "size": 3,
            "digest": "sha256:{{Digest}}", "browser_download_url": "{{Asset}}"
          }]
        }
        """;

    internal static void Run() => Task.Run(CheckAsync).GetAwaiter().GetResult();

    private static async Task CheckAsync()
    {
        using var client = new HttpClient(new Fixture(request =>
        {
            if (request.RequestUri?.AbsoluteUri != "https://api.github.com/repos/karatekah/soundhitch/releases/latest"
                || request.Headers.UserAgent.Count == 0 || request.Headers.Authorization is not null)
                throw new Exception("Expected an anonymous GitHub request for the latest SoundHitch release.");
            return Json(Metadata);
        }));
        var updates = new GitHubUpdates(client);
        var release = await updates.CheckAsync(new Version(1, 0, 9), default);
        if (release != new UpdateRelease(new Version(1, 0, 10), "New release", 3, Digest))
            throw new Exception("The verified Windows release should be offered after v1.0.9.");
        if (await updates.CheckAsync(new Version(1, 0, 10, 0), default) != null ||
            await updates.CheckAsync(new Version(1, 1, 0), default) != null)
            throw new Exception("Same-version and downgrade offers must be suppressed.");

        foreach (string invalid in new[]
        {
            "{", "{}", Metadata.Replace("v1.0.10", "v1.0.10-beta"), Metadata.Replace("v1.0.10", "v1.0.10.0"),
            Metadata.Replace("\"draft\": false", "\"draft\": true"),
            Metadata.Replace("\"draft\": false", "\"draft\": true, \"draft\": false"),
            Metadata.Replace("\"prerelease\": false", "\"prerelease\": true"), Metadata.Replace("uploaded", "uploading"),
            Metadata.Replace(Asset, "https://example.com/binary.exe"), Metadata.Replace("x64", "arm64"),
            Metadata.Replace(Digest, ""), Metadata.Replace(Digest, new string('z', 64)),
            Metadata.Replace("}]", "}, {\"name\":\"SoundHitch-win-x64.exe\"}]"),
            Metadata.Replace("size\": 3", "size\": 536870913")
        })
        {
            using var invalidClient = new HttpClient(new Fixture(_ => Json(invalid)));
            await ExpectInvalid(() => new GitHubUpdates(invalidClient).CheckAsync(new Version(1, 0, 9), default));
        }
        using var partial = new HttpClient(new Fixture(_ => new(HttpStatusCode.PartialContent) { Content = new StringContent(Metadata) }));
        await ExpectInvalid(() => new GitHubUpdates(partial).CheckAsync(new Version(1, 0, 9), default));

        var folder = Directory.CreateTempSubdirectory("SoundHitch-download-");
        string file = Path.Combine(folder.FullName, "candidate.tmp");
        try
        {
            const string cdn = "https://release-assets.githubusercontent.com/blob?query=abc";
            using var download = new HttpClient(new Fixture(request => request.RequestUri?.AbsoluteUri switch
            {
                Asset => Redirect(cdn),
                cdn => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("abc") },
                _ => throw new Exception("Unexpected download source.")
            }));
            var progress = new ProgressProbe();
            await new GitHubUpdates(download).DownloadAsync(release, file, progress, default);
            if (progress.Percent != 100 || File.ReadAllText(file) != "abc")
                throw new Exception("Expected complete, verified download after following GitHub's redirect.");
            File.Delete(file);

            foreach (var content in new[] { "ab", "abcd", "xyz" })
            {
                using var bad = new HttpClient(new Fixture(_ => new(HttpStatusCode.OK) { Content = new StringContent(content) }));
                await ExpectInvalid(() => new GitHubUpdates(bad).DownloadAsync(release, file, new ProgressProbe(), default));
                if (File.Exists(file)) throw new Exception("An invalid download remained on disk.");
            }
            foreach (string target in new[] { "http://release-assets.githubusercontent.com/file",
                "https://release-assets.githubusercontent.com.example.net/file", "https://example.net/file" })
            {
                using var unsafeClient = new HttpClient(new Fixture(request =>
                    request.RequestUri?.AbsoluteUri == Asset ? Redirect(target) : throw new Exception("Unsafe redirect followed.")));
                await ExpectInvalid(() => new GitHubUpdates(unsafeClient).DownloadAsync(release, file, new ProgressProbe(), default));
            }

            byte[] data = new byte[128 * 1024];
            using var cancel = new CancellationTokenSource();
            using var large = new HttpClient(new Fixture(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) }));
            try
            {
                await new GitHubUpdates(large).DownloadAsync(release with { Size = data.Length }, file,
                    new ProgressProbe(cancel), cancel.Token);
                throw new Exception("Download continued after cancellation.");
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            if (File.Exists(file)) throw new Exception("Canceled download remained on disk.");

            File.WriteAllText(file, "keep");
            try
            {
                await new GitHubUpdates(download).DownloadAsync(release, file, new ProgressProbe(), default);
                throw new Exception("Existing file was overwritten.");
            }
            catch (IOException) when (File.ReadAllText(file) == "keep") { }
        }
        finally
        {
            File.Delete(file);
            folder.Delete();
        }
        Console.WriteLine("GitHub release and verified download checks passed.");
    }

    private static async Task ExpectInvalid(Func<Task> action)
    {
        try { await action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Invalid release or download was accepted.");
    }

    private static HttpResponseMessage Redirect(string target) => new(HttpStatusCode.Found) { Headers = { Location = new Uri(target) } };

    private static HttpResponseMessage Json(string metadata) => new(HttpStatusCode.OK) { Content = new StringContent(metadata) };

    private sealed class ProgressProbe(CancellationTokenSource? cancel = null) : IProgress<int>
    {
        internal int Percent { get; private set; }
        public void Report(int value)
        {
            if (value < Percent || value > 100) throw new Exception("Unexpected download progress.");
            Percent = value;
            if (value is > 0 and < 100) cancel?.Cancel();
        }
    }

    private sealed class Fixture(Func<HttpRequestMessage, HttpResponseMessage> handle) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handle(request));
    }
}
