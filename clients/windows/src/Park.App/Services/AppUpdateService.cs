using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Park.Core;

namespace Park.App.Services;

/// <summary>从 GitHub Releases 发现的应用更新（Windows 便携包）。</summary>
public sealed record AppUpdateRelease(
    string Tag,
    string Version,
    string Title,
    string Notes,
    string PageUrl,
    string PackageName,
    string PackageUrl,
    string ChecksumUrl);

/// <summary>已解压并交给独立更新脚本的更新任务。</summary>
public sealed record AppUpdateStage(string ScriptPath, string TargetDirectory, string Version);

/// <summary>
/// 检查 OKNEESUH/Zeta 的最新发布，下载并校验 Windows 便携包；应用退出后由独立脚本覆盖安装目录并重启 Zeta。
/// 不下载或运行安装包，也不改动用户数据目录。
/// </summary>
public static class AppUpdateService
{
    public const string RepositoryUrl = "https://github.com/OKNEESUH/Zeta";
    public const string ReleasesUrl = RepositoryUrl + "/releases";
    private const string LatestReleaseApi = "https://api.github.com/repos/OKNEESUH/Zeta/releases/latest";
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly HttpClient DownloadHttp = CreateDownloadClient();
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

    /// <summary>检查最新发布；有比当前版本更新且带便携包与校验文件的发布时返回它并更新 Pending。</summary>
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
        string? packageName = null, packageUrl = null, checksumUrl = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            var items = assets.EnumerateArray().ToList();
            foreach (var asset in items)
            {
                var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? string.Empty : string.Empty;
                var url = asset.TryGetProperty("browser_download_url", out var urlElement) ? urlElement.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(url)) continue;
                if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                if (!name.Contains("-windows-" + arch + "-", StringComparison.OrdinalIgnoreCase)) continue;
                if (!name.Contains("portable", StringComparison.OrdinalIgnoreCase)) continue;
                packageName = name;
                packageUrl = url;
                break;
            }
            if (packageName is not null)
            {
                foreach (var asset in items)
                {
                    var name = asset.TryGetProperty("name", out var nameElement) ? nameElement.GetString() ?? string.Empty : string.Empty;
                    var url = asset.TryGetProperty("browser_download_url", out var urlElement) ? urlElement.GetString() ?? string.Empty : string.Empty;
                    if (string.Equals(name, packageName + ".sha256", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(url))
                    {
                        checksumUrl = url;
                        break;
                    }
                }
            }
        }
        if (packageName is null || packageUrl is null || checksumUrl is null) return null;

        var title = root.TryGetProperty("name", out var titleElement) ? titleElement.GetString() ?? tag : tag;
        var notes = root.TryGetProperty("body", out var bodyElement) ? bodyElement.GetString() ?? string.Empty : string.Empty;
        var pageUrl = root.TryGetProperty("html_url", out var pageElement) ? pageElement.GetString() ?? ReleasesUrl : ReleasesUrl;
        return new AppUpdateRelease(tag, $"{latest.Major}.{latest.Minor}.{latest.Build}", title, notes, pageUrl, packageName, packageUrl, checksumUrl);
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

    /// <summary>当前 Zeta.exe 所在的安装目录（安装版或便携版均为其所在目录）。</summary>
    public static string ResolveInstallDirectory()
    {
        var directory = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!File.Exists(Path.Combine(directory, "Zeta.exe"))) throw new InvalidOperationException("install directory not found");
        return directory;
    }

    /// <summary>下载便携包并用同发布中的 .sha256 文件校验；失败抛出异常。</summary>
    public static async Task<string> DownloadPackageAsync(AppUpdateRelease release, Action<double>? onProgress, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(release.ChecksumUrl)) throw new InvalidDataException("checksum missing");
        var directory = Path.Combine(Path.GetTempPath(), "zeta-update");
        Directory.CreateDirectory(directory);
        var fileName = Path.GetFileName(release.PackageName);
        if (string.IsNullOrWhiteSpace(fileName)) fileName = "Zeta-portable.zip";
        var path = Path.Combine(directory, fileName);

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

            var text = await DownloadHttp.GetStringAsync(release.ChecksumUrl, ct).ConfigureAwait(false);
            var expected = text.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant();
            string actual;
            await using (var stream = File.OpenRead(path))
            {
                actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false)).ToLowerInvariant();
            }
            if (expected is null || expected.Length != 64 || !string.Equals(expected, actual, StringComparison.Ordinal))
            {
                throw new InvalidDataException("checksum mismatch");
            }
        }
        catch
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
            throw;
        }
        onProgress?.Invoke(1);
        return path;
    }

    /// <summary>
    /// 解压已校验的便携包，写出覆盖更新脚本并启动它。脚本等待当前进程退出后，
    /// 把程序文件覆盖到安装目录（跳过 portable.flag 与卸载程序，不触碰用户数据），然后重新启动 Zeta。
    /// </summary>
    public static async Task<AppUpdateStage> PrepareUpdateAsync(AppUpdateRelease release, Action<double>? onProgress, CancellationToken ct = default)
    {
        var targetDirectory = ResolveInstallDirectory();
        var probe = Path.Combine(targetDirectory, ".zeta-update-probe-" + Guid.NewGuid().ToString("N"));
        await File.WriteAllBytesAsync(probe, [], ct).ConfigureAwait(false);
        try { File.Delete(probe); } catch { }

        var zipPath = await DownloadPackageAsync(release, onProgress, ct).ConfigureAwait(false);
        var root = Path.Combine(Path.GetTempPath(), "zeta-update");
        var stageDirectory = Path.Combine(root, "staged");
        if (Directory.Exists(stageDirectory)) Directory.Delete(stageDirectory, recursive: true);
        ZipFile.ExtractToDirectory(zipPath, stageDirectory, overwriteFiles: true);
        if (!File.Exists(Path.Combine(stageDirectory, "Zeta.exe")))
        {
            throw new InvalidDataException("package does not contain Zeta.exe");
        }

        var scriptPath = Path.Combine(root, "apply-update.ps1");
        var logPath = Path.Combine(root, "update.log");
        var script = BuildUpdateScript(stageDirectory, targetDirectory, Environment.ProcessId, logPath);
        await File.WriteAllTextAsync(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct).ConfigureAwait(false);

        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = root,
        });
        return new AppUpdateStage(scriptPath, targetDirectory, release.Version);
    }

    private static string BuildUpdateScript(string sourceDirectory, string targetDirectory, int processId, string logPath)
    {
        static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'SilentlyContinue'");
        builder.AppendLine("$target = " + Quote(targetDirectory));
        builder.AppendLine("$source = " + Quote(sourceDirectory));
        builder.AppendLine("$log = " + Quote(logPath));
        builder.AppendLine("function Write-Log([string]$message) { try { [System.IO.File]::AppendAllText($log, ((Get-Date).ToString('o') + ' ' + $message + [Environment]::NewLine)) } catch { } }");
        builder.AppendLine("Wait-Process -Id " + processId.ToString(CultureInfo.InvariantCulture) + " -ErrorAction SilentlyContinue");
        builder.AppendLine("Start-Sleep -Milliseconds 800");
        builder.AppendLine("Write-Log 'update helper started'");
        builder.AppendLine("$arguments = @($source, $target, '/E', '/XF', 'portable.flag', 'unins000.exe', 'unins000.dat', '/R:15', '/W:1', '/NP', '/NFL', '/NDL', '/NJH', '/NJS', ('/LOG+:' + $log))");
        builder.AppendLine("& robocopy.exe $arguments | Out-Null");
        builder.AppendLine("Write-Log ('robocopy exit ' + $LASTEXITCODE)");
        builder.AppendLine("Start-Process -FilePath (Join-Path $target 'Zeta.exe') -WorkingDirectory $target");
        builder.AppendLine("Write-Log 'restart requested'");
        return builder.ToString();
    }

    /// <summary>用系统默认浏览器打开发布页。</summary>
    public static void OpenReleasePage() =>
        Process.Start(new ProcessStartInfo { FileName = ReleasesUrl, UseShellExecute = true });
}
