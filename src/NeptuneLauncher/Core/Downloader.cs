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
    public static async Task DownloadAsync(string url, string dest, long expectedSize = 0, CancellationToken ct = default)
    {
        if (File.Exists(dest))
        {
            if (expectedSize <= 0 || new FileInfo(dest).Length == expectedSize) return;
            File.Delete(dest);
        }

        var dir = Path.GetDirectoryName(dest);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        // A unique temporary name keeps two downloads of the same file from sharing a handle.
        var temp = $"{dest}.{Guid.NewGuid():N}.part";
        try
        {
            using (var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                response.EnsureSuccessStatusCode();
                await using var source = await response.Content.ReadAsStreamAsync(ct);
                await using var target = File.Create(temp);
                await source.CopyToAsync(target, ct);
            }

            File.Move(temp, dest, overwrite: true);
        }
        catch
        {
            if (File.Exists(temp)) File.Delete(temp);
            throw;
        }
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
