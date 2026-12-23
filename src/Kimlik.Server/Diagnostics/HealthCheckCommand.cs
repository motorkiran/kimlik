namespace Kimlik.Server.Diagnostics;

/// <summary>
/// The <c>healthcheck</c> command: asks the instance running in the same container whether it is ready, and answers with
/// the exit code. Docker and Podman run a command to check a container's health, and the image has neither a shell nor an
/// HTTP client to write one with.
/// </summary>
internal static class HealthCheckCommand
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    /// <param name="address">Where the instance listens; by default, the first of the container's HTTP ports.</param>
    /// <returns>0 when the instance is ready, and 1 otherwise.</returns>
    public static async Task<int> RunAsync(string? address)
    {
        if (!Uri.TryCreate(address ?? $"http://127.0.0.1:{DefaultPort()}/", UriKind.Absolute, out var instance)
            || (instance.Scheme != Uri.UriSchemeHttp && instance.Scheme != Uri.UriSchemeHttps))
        {
            await Console.Error.WriteLineAsync($"'{address}' is not an address, such as http://127.0.0.1:8080/.");
            return 1;
        }

        // A proxy set in the environment is for requests to other hosts.
        using var handler = new SocketsHttpHandler { UseProxy = false };
        using var client = new HttpClient(handler) { Timeout = Timeout };
        try
        {
            using var response = await client.GetAsync(new Uri(instance, "/health/ready"));
            if (response.IsSuccessStatusCode)
            {
                return 0;
            }

            await Console.Error.WriteLineAsync($"Not ready: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            await Console.Error.WriteLineAsync($"No answer: {exception.Message}");
        }

        return 1;
    }

    private static string DefaultPort() =>
        Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            is [var first, ..] ? first : "8080";
}
