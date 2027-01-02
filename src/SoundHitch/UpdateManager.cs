using System.ComponentModel;
using System.Net.Http;

namespace SoundHitch;

internal sealed class UpdateManager(HttpClient client, UpdateSettings settings) : IDisposable
{
    private readonly CancellationTokenSource shutdown = new();
    internal UpdateSettings Settings { get; } = settings;
    internal GitHubUpdates Releases { get; } = new(client);
    internal bool Checking { get; private set; }
    internal UpdateRelease? Available { get; private set; }
    internal string Status { get; private set; } = "Check GitHub for the latest stable version.";
    internal event Action? Changed;

    internal async Task CheckAsync()
    {
        if (Checking || shutdown.IsCancellationRequested) return;
        Checking = true;
        Available = null;
        Status = "Checking for updates…";
        Changed?.Invoke();
        try
        {
            var release = await Releases.CheckAsync(UpdateRestart.Installed, shutdown.Token);
            if (shutdown.IsCancellationRequested) return;
            Available = release;
            Settings.RecordCheck(DateTimeOffset.UtcNow);
            Status = release == null ? "SoundHitch is up to date." :
                $"Version {release.Version} is available ({release.Size / 1_000_000d:N1} MB).";
        }
        catch (Exception error) when (IsUpdateError(error))
        {
            Status = Explain(error);
        }
        finally
        {
            Checking = false;
            if (!shutdown.IsCancellationRequested) Changed?.Invoke();
        }
    }

    internal static bool IsUpdateError(Exception error) => error is HttpRequestException or IOException
        or InvalidDataException or UnauthorizedAccessException or OperationCanceledException or InvalidOperationException
        or Win32Exception or TimeoutException or System.Security.SecurityException;

    internal static string Explain(Exception error) => error switch
    {
        InvalidDataException => error.Message,
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests }
            => "GitHub limited the request. Try again later.",
        HttpRequestException => "Could not reach GitHub. Check your connection and try again.",
        OperationCanceledException or TimeoutException => "The update request timed out. Please try again.",
        UnauthorizedAccessException or System.Security.SecurityException =>
            "SoundHitch needs write access to its folder. Move the portable to a writable folder and retry.",
        _ => $"Could not complete the update. {error.Message}"
    };

    public void Dispose()
    {
        shutdown.Cancel();
        shutdown.Dispose();
        client.Dispose();
    }
}
