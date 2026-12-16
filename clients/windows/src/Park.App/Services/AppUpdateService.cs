using System.Diagnostics;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Park.Core;

namespace Park.App.Services;

/// <summary>从 GitHub Releases 发现的应用更新。</summary>
public sealed record AppUpdateRelease(
    string Tag,
    string Version,
    string Title,
    string Notes,
    string PageUrl,
    string InstallerName,
    string InstallerUrl,
    string? ChecksumUrl);

/// <summary>检查 OKNEESUH/Zeta 的最新发布并下载校验 Windows 安装包。</summary>
public static class AppUpdateService
{
    public const string RepositoryUrl = "https://github.com/OKNEESUH/Zeta";
    public const string ReleasesUrl = RepositoryUrl + "/releases";
    private const string LatestReleaseApi = "https://api.github.com/repos/OKNEESUH/Zeta/releases/latest";
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly SemaphoreSlim CheckGate = new(1, 1);
    private static int _backgroundStarted;

    /// <summary>最近一次检查发现的可用更新；没有更新或尚未检查时为 null。</summary>
    public static AppUpdateRelease? Pending { get; private set; }

    /// <summary>Pending 变化时触发（任意线程）。</summary>
    public static event Action? Changed;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Zeta-Windows/" + PublicContract.AppVersion);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// <summary>启动时静默检查一次更新；失败保持无提示。</summary>
    public static void StartBackgroundCheck()
    {
        if (Interlocked.Exchange(ref _backgroundStarted, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            try { await CheckAsync().ConfigureAwait(false); }
            catch (Exception) { }
        });
    }

    /// <summary>检查最新发布；有比当前版本更新的发布时返回它并更新 Pending。</summary>
    public static async Task<AppUpdateRelease?> CheckAsync(CancellationToken ct = default)
    {
        await CheckGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var release = await FetchLatestAsync(ct).ConfigureAwait(false);
            Pending = release;
            Changed?.Invoke();
            return release;
        }
        finally
        {
            CheckGate.Release();
        }
    }

    private static async Task<AppUpdateRelease?> FetchLatestAsync(CancellationToken ct)
    {
        var json = await Http.GetStringAsync(LatestReleaseApi, ct).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() ?? string.Empty : string.Empty;
        var latest = ParseVersion(tag);
        var current = ParseVersion(PublicContract.AppVersion);
        if (latest is null || current is null) throw new InvalidDataException("invalid release version");
        if (latest <= current) return null;

        var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        string? installerName = null, installerUrl = null, checksumUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            var items = assets.EnumerateArray().ToList();
            foreach (var asset in items)
            {
                var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? string.Empty : string.Empty;
                var url = asset.TryGetProperty("browser_download_url", out var urlElement) ? urlElement.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url)) continue;
                if (name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase)) continue;
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (!name.Contains("-windows-" + arch + "-", StringComparison.OrdinalIgnoreCase)) continue;
                if (!name.Contains("setup", StringComparison.OrdinalIgnoreCase)) continue;
                installerName = name;
                installerUrl = url;
                break;
            }
            if (installerName is not null)
            {
                foreach (var asset in items)
                {
                    var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? string.Empty : string.Empty;
                    var url = asset.TryGetProperty("browser_download_url", out var urlElement) ? urlElement.GetString() ?? string.Empty : string.Empty;
                    if (string.Equals(name, installerName + ".sha256", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(url))
                    {
                        checksumUrl = url;
                        break;
                    }
                }
            }
        }
        if (installerName is null || installerUrl is null) return null;

        var title = root.TryGetProperty("name", out var titleElement) ? titleElement.GetString() ?? tag : tag;
        var notes = root.TryGetProperty("body", out var bodyElement) ? bodyElement.GetString() ?? string.Empty : string.Empty;
        var pageUrl = root.TryGetProperty("html_url", out var pageElement) ? pageElement.GetString() ?? ReleasesUrl : ReleasesUrl;
        return new AppUpdateRelease(tag, $"{latest.Major}.{latest.Minor}.{latest.Build}", title, notes, pageUrl, installerName, installerUrl, checksumUrl);
    }

    private static Version? ParseVersion(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var text = raw.Trim();
        if (text.StartsWith('v') || text.StartsWith('V')) text = text[1..];
        var suffix = text.IndexOfAny(['-', '+']);
        if (suffix >= 0) text = text[..suffix];
        if (!Version.TryParse(text, out var version)) return null;
        return new Version(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));
    }

    /// <summary>下载安装包并用同发布中的 .sha256 文件校验；失败抛出异常。</summary>
    public static async Task<string> DownloadInstallerAsync(AppUpdateRelease release, Action<double>? onProgress, CancellationToken ct = default)
    {
        var directory = Path.Combine(Path.GetTempPath(), "zeta-update");
        Directory.CreateDirectory(directory);
        var fileName = Path.GetFileName(release.InstallerName);
        if (string.IsNullOrEmpty(fileName)) fileName = "Zeta-setup.exe";
        var path = Path.Combine(directory, fileName);

        using (var response = await Http.GetAsync(release.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? -1;
            await using var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var output = File.Create(path);
            var buffer = new byte[81920];
            long copied = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                copied += read;
                if (total > 0) onProgress?.Invoke(Math.Clamp((double)copied / total, 0, 1));
            }
        }

        if (release.ChecksumUrl is not null)
        {
            var text = await Http.GetStringAsync(release.ChecksumUrl, ct).ConfigureAwait(false);
            var expected = text.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant();
            await using var stream = File.OpenRead(path);
            var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false)).ToLowerInvariant();
            if (expected is null || expected.Length != 64 || !string.Equals(expected, actual, StringComparison.Ordinal))
            {
                try { File.Delete(path); } catch { }
                throw new InvalidDataException("checksum mismatch");
            }
        }
        onProgress?.Invoke(1);
        return path;
    }

    /// <summary>启动已下载的安装程序（由用户确认后调用）。</summary>
    public static void LaunchInstaller(string path) =>
        Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });

    /// <summary>用系统默认浏览器打开发布页。</summary>
    public static void OpenReleasePage() =>
        Process.Start(new ProcessStartInfo { FileName = ReleasesUrl, UseShellExecute = true });
}
