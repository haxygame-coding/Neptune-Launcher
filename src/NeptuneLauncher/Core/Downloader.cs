using System.Net.Http;

namespace Neptune;

public static class Downloader
{
    public static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NeptuneLauncher/0.1");
        return client;
    }

    public static async Task<T> GetJsonAsync<T>(string url, CancellationToken ct = default)
    {
        using var response = await Http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"HTTP {(int)response.StatusCode} for {url}");
        }

        var text = await response.Content.ReadAsStringAsync(ct);
        return System.Text.Json.JsonSerializer.Deserialize<T>(text, Json.Options)
               ?? throw new InvalidOperationException($"Empty JSON from {url}");
    }

    public static async Task<string> GetStringAsync(string url, CancellationToken ct = default)
    {
        using var response = await Http.GetAsync(url, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"HTTP {(int)response.StatusCode} for {url}");
        }

        return await response.Content.ReadAsStringAsync(ct);
    }

    /// <summary>Skips the download when the file is already there with the expected size.</summary>
    public static async Task DownloadAsync(
        string url,
        string dest,
        long expectedSize = 0,
        CancellationToken ct = default,
        Action<long, long>? progress = null)
    {
        if (File.Exists(dest))
        {
            if (expectedSize <= 0 || new FileInfo(dest).Length == expectedSize)
            {
                progress?.Invoke(new FileInfo(dest).Length, expectedSize);
                return;
            }

            File.Delete(dest);
        }

        var dir = Path.GetDirectoryName(dest);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        // A stable .part name lets an interrupted download continue from where it stopped.
        var part = dest + ".part";
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var offset = File.Exists(part) ? new FileInfo(part).Length : 0;
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (offset > 0)
            {
                request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(offset, null);
            }

            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (offset > 0 && response.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                // The partial file does not fit what the server has; start over once.
                File.Delete(part);
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"HTTP {(int)response.StatusCode} for {url}");
            }

            var append = offset > 0 && response.StatusCode == System.Net.HttpStatusCode.PartialContent;
            var contentLength = response.Content.Headers.ContentLength;
            var total = contentLength is { } length
                ? (append ? offset + length : length)
                : expectedSize;
            await using (var source = await response.Content.ReadAsStreamAsync(ct))
            await using (var target = new FileStream(part, append ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long done = append ? offset : 0;
                long lastReport = done;
                int read;
                while ((read = await source.ReadAsync(buffer, ct)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), ct);
                    done += read;
                    // Report about every 256 KB so the interface is not flooded on fast connections.
                    if (done - lastReport >= 262144)
                    {
                        lastReport = done;
                        progress?.Invoke(done, total > 0 ? total : 0);
                    }
                }

                await target.FlushAsync(ct);
                progress?.Invoke(done, total > 0 ? total : done);
            }

            File.Move(part, dest, overwrite: true);
            return;
        }

        throw new InvalidOperationException($"The download of {url} could not be resumed.");
    }

    public static async Task ForEachLimitAsync<T>(IReadOnlyList<T> items, int limit, Func<T, Task> work)
    {
        var index = -1;
        var runners = Enumerable.Range(0, Math.Min(limit, items.Count)).Select(async _ =>
        {
            while (true)
            {
                var current = Interlocked.Increment(ref index);
                if (current >= items.Count) return;
                await work(items[current]);
            }
        });

        await Task.WhenAll(runners);
    }
}
