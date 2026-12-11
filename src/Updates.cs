using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace RecordSummary;

internal sealed record UpdatePackage(Uri Url, byte[] Hash, long Size);
internal sealed record AvailableUpdate(Version Version, Uri ReleasePage, UpdatePackage? Package);

internal static class Updates
{
    const string Repo = "musabiii/recordsummary";
    static readonly Uri Latest = new($"https://api.github.com/repos/{Repo}/releases/latest");
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    public static async Task<AvailableUpdate?> CheckAsync(CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, Latest);
        request.Headers.UserAgent.ParseAdd("RecordSummary");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.SendAsync(request, timeout.Token);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
        var current = typeof(Updates).Assembly.GetName().Version!;
        return ReadRelease(json.RootElement, new Version(current.Major, current.Minor, Math.Max(0, current.Build)),
            File.Exists(Path.Combine(Config.BaseDir, "unins000.exe")));
    }

    internal static AvailableUpdate? ReadRelease(JsonElement release, Version current, bool installed)
    {
        if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) return null;
        var tag = release.GetProperty("tag_name").GetString();
        if (tag == null || !Version.TryParse(tag.TrimStart('v', 'V'), out var version) ||
            version.Build < 0 || version.Revision >= 0 || version <= current) return null;

        var download = $"https://github.com/{Repo}/releases/download/{Uri.EscapeDataString(tag)}/";
        var prefix = $"RecordSummary-{version}-win-x64";
        var package = installed ? FindPackage(release, download, $"{prefix}-from-{current}-update.exe") : null;
        package ??= FindPackage(release, download, $"{prefix}-setup.exe");
        return new(version, new($"https://github.com/{Repo}/releases/tag/{Uri.EscapeDataString(tag)}"), package);
    }

    static UpdatePackage? FindPackage(JsonElement release, string download, string name)
    {
        foreach (var asset in release.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != name ||
                asset.GetProperty("browser_download_url").GetString() != download + name ||
                !asset.TryGetProperty("digest", out var digest) ||
                digest.GetString() is not { Length: 71 } hash || !hash.StartsWith("sha256:", StringComparison.Ordinal) ||
                !asset.GetProperty("size").TryGetInt64(out long size) || size <= 0) continue;

            var value = new byte[32];
            if (Convert.FromHexString(hash.AsSpan(7), value, out _, out _) == System.Buffers.OperationStatus.Done)
                return new(new(download + name), value, size);
        }
        return null;
    }

    public static async Task<string> DownloadAsync(UpdatePackage package, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        timeout.CancelAfter(TimeSpan.FromMinutes(10));
        var path = Path.Combine(Path.GetTempPath(), $"RecordSummary-{Guid.NewGuid():N}.exe");
        try
        {
            using var response = await Http.GetAsync(package.Url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            await using var source = await response.Content.ReadAsStreamAsync(timeout.Token);
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            await source.CopyToAsync(file, timeout.Token);
            if (file.Length != package.Size) throw new InvalidDataException("Размер файла обновления не совпал.");
            file.Position = 0;
            if (!CryptographicOperations.FixedTimeEquals(await SHA256.HashDataAsync(file, timeout.Token), package.Hash))
                throw new InvalidDataException("Контрольная сумма файла обновления не совпала.");
            return path;
        }
        catch
        {
            DeleteDownload(path);
            throw;
        }
    }

    public static void DeleteDownload(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
