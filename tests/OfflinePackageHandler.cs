using System.Net.Http;
using LarpManager;

// A missing or mismatched fixture must never turn a local package check into a download.
internal sealed class OfflinePackageHandler(string folder) : HttpMessageHandler
{
    static string? TrainerZip => Environment.GetEnvironmentVariable("LARP_MANAGER_TEST_TRAINER_ZIP");

    internal static HttpClient? TrainerClient(string folder) =>
        Releases.Packaged && string.IsNullOrWhiteSpace(TrainerZip) ? null : new HttpClient(new OfflinePackageHandler(folder));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var uri = request.RequestUri!;
        if (request.Method == HttpMethod.Get && uri.AbsoluteUri ==
            $"https://github.com/ACDevkit/Kerosene/releases/download/v{StoryTrainer.Version}/Kerosene-{StoryTrainer.Version}-larp.zip")
        {
            string? file = TrainerZip;
            if (string.IsNullOrWhiteSpace(file)) file = Path.Combine(folder, Path.GetFileName(uri.AbsolutePath));
            return Task.FromResult(new HttpResponseMessage { Content = new StreamContent(File.OpenRead(file)) });
        }
        if (request.Method == HttpMethod.Get && uri.AbsoluteUri is
            "https://github.com/libsdl-org/SDL/releases/download/release-3.4.20/SDL3-3.4.20-win32-x64.zip" or
            "https://github.com/dashdogy/MFG-Unlocker/releases/download/v1.8.1/MFGUnlocker-v1.8.1.zip")
        {
            var file = Path.Combine(folder, Path.GetFileName(uri.AbsolutePath));
            return Task.FromResult(new HttpResponseMessage { Content = new StreamContent(File.OpenRead(file)) });
        }
        throw new InvalidOperationException(
            $"Offline package check blocked {request.Method} {request.RequestUri?.GetLeftPart(UriPartial.Path)}. Check the local package and its dependencies.");
    }
}
