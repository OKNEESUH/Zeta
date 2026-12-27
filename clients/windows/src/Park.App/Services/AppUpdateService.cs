using System.Diagnostics;
using System.Globalization;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Park.Core;

namespace Park.App.Services;

/// <summary>GitHub Release 中的 Windows x64 安装程序及 GitHub 提供的文件摘要。</summary>
public sealed record AppUpdateRelease(string Version, string Notes, string PackageName, string Sha256)
{
    public string PackageUrl => $"{AppUpdateService.ReleasesUrl}/download/v{Uri.EscapeDataString(Version)}/{PackageName}";
}

public static class AppUpdateService
{
    public const string RepositoryUrl = "https://github.com/OKNEESUH/Zeta";
    public const string ReleasesUrl = RepositoryUrl + "/releases";
    private const string LatestReleaseApi = "https://api.github.com/repos/OKNEESUH/Zeta/releases/latest";
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly HttpClient DownloadHttp = CreateDownloadClient();
    private static readonly SemaphoreSlim CheckGate = new(1, 1);
    private static int _backgroundStarted;

    public static bool CanInstall => RuntimeInformation.ProcessArchitecture == Architecture.X64
        && !Park.Core.Configuration.AppPaths.IsPortable;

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

    private static HttpClient CreateDownloadClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Zeta-Windows/" + PublicContract.AppVersion);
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

    /// <summary>检查最新发布，按产品版本号和构建号确定是否有更新。</summary>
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
        return ParseRelease(json, Version.Parse(PublicContract.AppVersion), PublicContract.BuildNumber);
    }

    internal static AppUpdateRelease? ParseRelease(string json, Version current, int currentBuild)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? string.Empty;
        var parts = tag.Split('+');
        var body = root.TryGetProperty("body", out var bodyElement) ? bodyElement.GetString() ?? string.Empty : string.Empty;
        var buildMarker = Regex.Match(body, @"<!--\s*zeta-build-number:\s*(?<build>\d+)\s*-->", RegexOptions.CultureInvariant);
        int? bodyBuild = buildMarker.Success && int.TryParse(buildMarker.Groups["build"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedBodyBuild)
            ? parsedBodyBuild
            : null;
        int? tagBuild = null;
        if (parts.Length == 2 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var parsedTagBuild))
            tagBuild = parsedTagBuild;
        if ((parts.Length is not (1 or 2)) || !parts[0].StartsWith('v') ||
            !Version.TryParse(parts[0][1..], out var latest) || latest.Build < 0 || latest.Revision >= 0 ||
            (parts.Length == 2 && tagBuild is null) ||
            (tagBuild.HasValue && bodyBuild.HasValue && tagBuild.Value != bodyBuild.Value) ||
            (parts.Length == 1 && tag != $"v{latest}") ||
            (parts.Length == 2 && tag != $"v{latest}+{tagBuild}"))
            throw new InvalidDataException("invalid release tag");
        var build = tagBuild ?? bodyBuild ?? 0;
        if (latest < current || (latest == current && build <= currentBuild)) return null;

        var expectedNames = tagBuild.HasValue
            ? new[]
            {
                $"HamsterStation-{latest}-{build}-windows-x64-setup.exe",
                $"HamsterStation-{latest}-{build}-windows-x64-setup-unsigned.exe",
                // Keep the new updater compatible with installers published before the rebrand.
                $"Zeta-{latest}-{build}-windows-x64-setup.exe",
                $"Zeta-{latest}-{build}-windows-x64-setup-unsigned.exe",
            }
            : new[]
        {
                $"HamsterStation-{latest}-windows-x64-setup.exe",
                $"HamsterStation-{latest}-windows-x64-setup-unsigned.exe",
                $"Zeta-{latest}-windows-x64-setup.exe",
                $"Zeta-{latest}-windows-x64-setup-unsigned.exe",
        };
        var assets = root.GetProperty("assets");
        foreach (var asset in assets.EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString();
            if (name is null || !expectedNames.Contains(name, StringComparer.Ordinal)) continue;
            var digest = asset.TryGetProperty("digest", out var field) ? field.GetString() : null;
            if (digest is null || !digest.StartsWith("sha256:", StringComparison.Ordinal) ||
                digest.Length != 71 || !digest[7..].All(char.IsAsciiHexDigit))
                throw new InvalidDataException("installer checksum missing");
            var notes = Regex.Replace(body, @"(?m)^\s*<!--\s*zeta-build-number:\s*\d+\s*-->\s*$", string.Empty,
                RegexOptions.CultureInvariant).Trim();
            return new AppUpdateRelease(parts[0][1..], notes, name, digest[7..]);
        }
        throw new InvalidDataException("Windows x64 installer missing");
    }

    /// <summary>下载更新包并校验摘要。调用方负责在关闭应用后安装。</summary>
    public static async Task<string> DownloadInstallerAsync(AppUpdateRelease release, Action<double>? onProgress, CancellationToken ct = default)
    {
        if (!CanInstall)
            throw new PlatformNotSupportedException();

        var directory = Directory.CreateTempSubdirectory("Zeta-update-");
        var path = Path.Combine(directory.FullName, release.PackageName);
        try
        {
            using (var response = await DownloadHttp.GetAsync(release.PackageUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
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

            // 保留 Windows 对来自互联网的安装程序的安全提示。
            await File.WriteAllTextAsync(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n", ct).ConfigureAwait(false);
            byte[] hash;
            await using (var file = File.OpenRead(path))
                hash = await SHA256.HashDataAsync(file, ct).ConfigureAwait(false);
            if (!string.Equals(Convert.ToHexString(hash), release.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("checksum mismatch");

            onProgress?.Invoke(1);
            ct.ThrowIfCancellationRequested();
            return path;
        }
        catch
        {
            try { File.Delete(path); directory.Delete(); } catch { }
            throw;
        }
    }

    /// <summary>用系统默认浏览器打开发布页。</summary>
    public static void OpenReleasePage() =>
        Process.Start(new ProcessStartInfo { FileName = ReleasesUrl, UseShellExecute = true });
}
