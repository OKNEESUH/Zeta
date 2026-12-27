using System.Diagnostics;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Park.Core.Configuration;
using Park.Core.Models;
using Park.Engine.Browser;
using Park.Engine.Network;

namespace Park.Engine.Images;

/// <summary>
/// Image download, AES-CBC decryption, format magic verification, source-partitioned disk cache,
/// and strip-unscrambling helper aligned with SOURCE_API.md.
/// </summary>
public sealed class ImagePipeline
{
    public const int MaxImageBytes = 20 * 1024 * 1024;

    private readonly ParkHttpService _http;
    private readonly SemaphoreSlim _disk = new(1, 1);
    private readonly ConcurrentDictionary<CacheFlightKey, Lazy<Task<byte[]>>> _inflight = new();

    private readonly record struct CacheFlightKey(string Hash, CancellationToken Cancellation, bool Refresh);

    public ImagePipeline(ParkHttpService http)
    {
        _http = http;
    }

    public async Task<byte[]> FetchImageBytesAsync(
        SourceManifest? source,
        string url,
        IReadOnlyDictionary<string, string>? extraHeaders = null,
        CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new SourceError("CONFIG", "无效的图片地址");

        var partition = source?.Key ?? "_public";
        var decryptSpec = source?.ImageDecrypt;
        var cacheIdentity = $"{partition}|{url}|{decryptSpec?.Type}:{decryptSpec?.Key}:{decryptSpec?.Iv}";
        return await FetchCachedAsync(partition, cacheIdentity, () => FetchImageBytesCoreAsync(source, uri, extraHeaders, ct), ct)
            .ConfigureAwait(false);
    }

    /// <summary>Fetches and validates one image without reading or writing the image cache.</summary>
    public async Task<byte[]> ProbeImageBytesAsync(
        SourceManifest? source,
        string url,
        IReadOnlyDictionary<string, string>? extraHeaders = null,
        CancellationToken ct = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
            throw new SourceError("CONFIG", "无效的图片地址");
        return await FetchImageBytesCoreAsync(source, uri, extraHeaders, ct).ConfigureAwait(false);
    }

    private async Task<byte[]> FetchImageBytesCoreAsync(
        SourceManifest? source,
        Uri uri,
        IReadOnlyDictionary<string, string>? extraHeaders,
        CancellationToken ct)
    {
        var decryptSpec = source?.ImageDecrypt;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (source is not null)
        {
            foreach (var (k, v) in source.ImageHeaders) headers[k] = v;
        }
        if (extraHeaders is not null)
        {
            foreach (var (k, v) in extraHeaders) headers[k] = v;
        }

        byte[] raw;
        try
        {
            raw = await _http.DownloadBytesValidatedAsync(uri, headers, MaxImageBytes, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // 引擎级兜底：任意图片类分区原生下载失败（被拦/403/超时/空响应）时，改用真实浏览器旁路取回。
            if (!await IsPublicHttpsAsync(uri, ct).ConfigureAwait(false)) throw;
            try
            {
                raw = await FetchViaBrowserAsync(uri, headers, ct).ConfigureAwait(false);
            }
            catch (Exception browserError) when (browserError is not OperationCanceledException)
            {
                // 最后一层图片兜底：个别 CDN 会按 TLS 指纹拦截 .NET 与浏览器旁路，但 Windows 自带
                // curl.exe（Schannel）可正常取图。仅在前两种通道都失败且目标为公网 HTTPS 时启用。
                static string Brief(Exception error) => error is SourceError source
                    ? (source.Status is int status ? $"HTTP {status}（{source.Code}）" : $"{source.RawMessage}（{source.Code}）")
                    : error.Message;
                try
                {
                    raw = await FetchViaSystemCurlAsync(uri, headers, ct).ConfigureAwait(false);
                }
                catch (Exception curlError) when (curlError is not OperationCanceledException)
                {
                    // 三种通道都失败时保留可读的失败原因，便于区分证书/网络错误与源站拦截。
                    throw new SourceError("HTTP", $"封面获取失败（原生：{Brief(ex)}；浏览器：{Brief(browserError)}；curl：{Brief(curlError)}）");
                }
            }
        }
        return ProcessImagePayload(raw, decryptSpec);
    }

    /// <summary>浏览器旁路兜底前确认目标为公网 HTTPS 地址，避免把本机/内网地址交给浏览器访问。</summary>
    private static async Task<bool> IsPublicHttpsAsync(Uri uri, CancellationToken ct)
    {
        if (uri.Scheme != Uri.UriSchemeHttps) return false;
        try
        {
            await PublicAddressValidator.ResolveValidatedAddressesAsync(uri.Host, allowFakeIp: false, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// 原生请求被拦（Cloudflare 挑战等）时，退回真实浏览器旁路取回图片字节。
    /// 仅在源声明 <c>imageNetwork.mode == "browser"</c> 时启用，避免无谓的浏览器开销。
    /// </summary>
    private static async Task<byte[]> FetchViaBrowserAsync(
        Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        var relay = BrowserRelay.Shared;
        if (relay is null) throw new SourceError("NETWORK", "浏览器旁路不可用");
        var response = await relay.FetchAsync(new RelayRequest(uri, "GET", headers), null, ct).ConfigureAwait(false);
        if (response is null || response.Status is < 200 or >= 300)
            throw new SourceError("HTTP", $"站点返回 HTTP {(response?.Status ?? 0)}");
        if (response.Body.Length == 0) throw new SourceError("NETWORK", "图片响应为空");
        return response.Body;
    }

    /// <summary>
    /// 最后一层图片兜底：调用 Windows 自带的 System32\curl.exe（Schannel）取图。
    /// 只允许 HTTPS 公网目标，不跟随重定向；只白名单透传 Referer/User-Agent/Accept，
    /// 不传 Cookie/Authorization 等其它头；参数走 ArgumentList 不经过 shell，并限制超时与响应体积。
    /// </summary>
    private async Task<byte[]> FetchViaSystemCurlAsync(
        Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.UserInfo))
            throw new SourceError("BLOCKED", "仅允许公网 HTTPS 图片地址");
        if (!await IsPublicHttpsAsync(uri, ct).ConfigureAwait(false))
            throw new SourceError("BLOCKED", "仅允许公网 HTTPS 图片地址");

        var curl = Path.Combine(Environment.SystemDirectory, "curl.exe");
        if (!File.Exists(curl)) throw new SourceError("NETWORK", "系统未提供 curl.exe");

        var nonce = Guid.NewGuid().ToString("N");
        // 临时文件优先放在应用自己的缓存目录（应用对它有确定写权限），系统 TEMP 不可写时再退回。
        var scratch = Path.Combine(AppPaths.CacheDir, "curl-tmp");
        try
        {
            Directory.CreateDirectory(scratch);
            var probeFile = Path.Combine(scratch, $"zeta-img-probe-{nonce}.tmp");
            File.WriteAllText(probeFile, "");
            File.Delete(probeFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            scratch = Path.GetTempPath();
        }
        // 清掉异常退出残留的旧临时文件（正常路径在 finally 中删除）。
        try
        {
            foreach (var stale in Directory.EnumerateFiles(scratch, "zeta-img-*"))
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(stale) > TimeSpan.FromMinutes(30))
                    File.Delete(stale);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var headerFile = Path.Combine(scratch, $"zeta-img-{nonce}.hdr");
        var bodyFile = Path.Combine(scratch, $"zeta-img-{nonce}.bin");
        try
        {
            var psi = new ProcessStartInfo(curl)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            // -q 必须最先出现（忽略用户 .curlrc）；不传 -L，任何重定向都按非 2xx 失败处理。
            foreach (var arg in new[]
            {
                "-q", "--silent", "--show-error", "--globoff",
                "--proto", "=https", "--proto-redir", "=https", "--max-redirs", "0",
                "--connect-timeout", "5", "--max-time", "15",
                "--max-filesize", MaxImageBytes.ToString(CultureInfo.InvariantCulture),
                "-D", headerFile, "-o", bodyFile, "-w", "%{http_code}",
            })
                psi.ArgumentList.Add(arg);

            // 只透传白名单请求头；丢弃 Cookie/Authorization/Origin/Host/Accept-Encoding 等其余头。
            string? userAgent = null;
            foreach (var name in new[] { "Referer", "User-Agent", "Accept" })
            {
                if (!headers.TryGetValue(name, out var rawValue)) continue;
                var value = rawValue?.Trim();
                if (string.IsNullOrEmpty(value) || value.Length > 2048 || value.IndexOfAny(['\r', '\n', '\0']) >= 0) continue;
                if (name == "User-Agent") userAgent = value;
                psi.ArgumentList.Add("-H");
                psi.ArgumentList.Add($"{name}: {value}");
            }
            if (userAgent is null)
            {
                psi.ArgumentList.Add("-H");
                psi.ArgumentList.Add($"User-Agent: {_http.DefaultUserAgent}");
            }
            psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(uri.AbsoluteUri);

            using var process = new Process { StartInfo = psi };
            if (!process.Start()) throw new SourceError("NETWORK", "无法启动 curl.exe");
            var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
            var stderrTask = process.StandardError.ReadToEndAsync(ct);
            try
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { }
                throw;
            }
            var stdout = await stdoutTask.ConfigureAwait(false);
            var stderr = await stderrTask.ConfigureAwait(false);
            if (!int.TryParse(stdout.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var status))
                status = 0;
            // --max-redirs 0 时 curl 遇到 3xx 会以退出码 47 结束，但 -w 仍会输出状态码；
            // 先按 3xx 归类，才能把“拒绝跟随重定向”作为带状态码的 HTTP 失败而不是笼统的退出码。
            if (status is >= 300 and < 400)
            {
                throw new SourceError("HTTP", $"站点返回 HTTP {status}",
                    new Dictionary<string, string> { ["status"] = status.ToString(CultureInfo.InvariantCulture) },
                    status: status);
            }
            if (process.ExitCode != 0)
            {
                var detail = stderr.Trim();
                if (detail.Length > 120) detail = detail[..120];
                throw new SourceError("HTTP", $"curl 退出码 {process.ExitCode}{(detail.Length > 0 ? "：" + detail : "")}");
            }

            if (status is < 200 or >= 300)
            {
                throw new SourceError("HTTP", $"站点返回 HTTP {status}",
                    new Dictionary<string, string> { ["status"] = status.ToString(CultureInfo.InvariantCulture) },
                    status: status);
            }
            var info = new FileInfo(bodyFile);
            if (!info.Exists || info.Length == 0) throw new SourceError("NETWORK", "图片响应为空");
            if (info.Length > MaxImageBytes) throw new SourceError("BLOCKED", "响应体积超过安全上限");
            return await File.ReadAllBytesAsync(bodyFile, ct).ConfigureAwait(false);
        }
        finally
        {
            try { File.Delete(headerFile); } catch { }
            try { File.Delete(bodyFile); } catch { }
        }
    }

    internal async Task<byte[]> FetchCachedAsync(string partition, string cacheIdentity, Func<Task<byte[]>> load,
        CancellationToken ct, bool refresh = false)
    {
        var cacheHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(cacheIdentity)));
        var cacheFile = Path.Combine(AppPaths.CacheDir, "images", partition, $"{cacheHash}.img");

        // 快路径：缓存读取不占磁盘锁，允许多张封面并发读取（封面/列表刷新时收益最明显）。
        if (!refresh && File.Exists(cacheFile))
        {
            try
            {
                var cached = await File.ReadAllBytesAsync(cacheFile, ct).ConfigureAwait(false);
                if (IsSupportedImageMagic(cached)) return cached;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            try { File.Delete(cacheFile); } catch (IOException) { }
        }

        // A page can render the same cover in several cards at once. Keep one network
        // request per cache key and cancellation scope, then share the validated bytes.
        // Including the token keeps one page's cancellation from affecting another page.
        var flightKey = new CacheFlightKey(cacheHash, ct, refresh);
        var flight = _inflight.GetOrAdd(flightKey, _ => new Lazy<Task<byte[]>>(
            () => LoadAndCacheAsync(cacheFile, load, ct), LazyThreadSafetyMode.ExecutionAndPublication));
        try
        {
            return await flight.Value.ConfigureAwait(false);
        }
        finally
        {
            ((ICollection<KeyValuePair<CacheFlightKey, Lazy<Task<byte[]>>>>)_inflight)
                .Remove(new KeyValuePair<CacheFlightKey, Lazy<Task<byte[]>>>(flightKey, flight));
        }
    }

    private async Task<byte[]> LoadAndCacheAsync(string cacheFile, Func<Task<byte[]>> load, CancellationToken ct)
    {
        var decoded = await load().ConfigureAwait(false);

        await _disk.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await AppPaths.WriteFileAtomicAsync(cacheFile, decoded, ct).ConfigureAwait(false);
        }
        catch
        {
            // Disk cache failure never blocks image rendering
        }
        finally { _disk.Release(); }
        return decoded;
    }

    public async Task ClearCacheAsync()
    {
        await _disk.WaitAsync().ConfigureAwait(false);
        try
        {
            await Task.Run(() =>
            {
                var root = new DirectoryInfo(Path.Combine(AppPaths.CacheDir, "images"));
                if (!root.Exists) return;
                if (root.Attributes.HasFlag(FileAttributes.ReparsePoint) || root.Parent!.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException();
                foreach (var partition in root.EnumerateDirectories())
                {
                    if (partition.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    foreach (var file in partition.EnumerateFiles("*.img"))
                    {
                        var key = Path.GetFileNameWithoutExtension(file.Name);
                        if (key.Length == 64 && key.All(char.IsAsciiHexDigit) && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                            file.Delete();
                    }
                }
            }).ConfigureAwait(false);
        }
        finally { _disk.Release(); }
    }

    public static byte[] ProcessImagePayload(byte[] raw, ImageDecryptSpec? decryptSpec)
    {
        if (IsSupportedImageMagic(raw))
            return raw;

        if (decryptSpec is not null && string.Equals(decryptSpec.Type, "aes-cbc", StringComparison.OrdinalIgnoreCase))
        {
            var keyBytes = Encoding.UTF8.GetBytes(decryptSpec.Key);
            var ivBytes = Encoding.UTF8.GetBytes(decryptSpec.Iv);
            if (keyBytes.Length is not (16 or 24 or 32) || ivBytes.Length != 16)
                throw new SourceError("CONFIG", "图片解密配置无效");

            byte[] plain;
            try
            {
                using var aes = Aes.Create();
                aes.Key = keyBytes;
                aes.IV = ivBytes;
                aes.Mode = CipherMode.CBC;
                aes.Padding = PaddingMode.PKCS7;
                using var dec = aes.CreateDecryptor();
                plain = dec.TransformFinalBlock(raw, 0, raw.Length);
            }
            catch (CryptographicException)
            {
                throw new SourceError("PARSE", "图片解密失败");
            }

            if (IsSupportedImageMagic(plain))
                return plain;
        }

        throw new SourceError("PARSE", "响应不是有效的图片格式");
    }

    public static bool IsSupportedImageMagic(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 12) return false;
        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47) return true;
        // JPEG: FF D8 FF
        if (bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return true;
        // GIF: GIF87a / GIF89a
        if (bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'8') return true;
        // WebP: RIFF....WEBP
        if (bytes[0] == (byte)'R' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F' && bytes[3] == (byte)'F' &&
            bytes[8] == (byte)'W' && bytes[9] == (byte)'E' && bytes[10] == (byte)'B' && bytes[11] == (byte)'P') return true;
        // BMP: BM
        if (bytes[0] == (byte)'B' && bytes[1] == (byte)'M') return true;
        // AVIF / HEIF: ....ftyp
        if (bytes[4] == (byte)'f' && bytes[5] == (byte)'t' && bytes[6] == (byte)'y' && bytes[7] == (byte)'p') return true;
        return false;
    }

    /// <summary>
    /// Unscrambles BGRA8 pixel buffer vertically sliced into N reversed horizontal strips (e.g. JMComic unscramble-strips).
    /// </summary>
    public static byte[] UnscrambleBgraStrips(ReadOnlySpan<byte> sourcePixels, int width, int height, int segments)
    {
        if (segments <= 1 || height < segments) return sourcePixels.ToArray();
        var stride = width * 4;
        var output = new byte[sourcePixels.Length];
        var remainder = height % segments;
        var baseStripHeight = height / segments;
        var dstY = 0;

        for (var i = 0; i < segments; i++)
        {
            var srcIndex = segments - 1 - i;
            var stripRows = baseStripHeight + (srcIndex == segments - 1 ? remainder : 0);
            var srcY = height - ((i + 1) * baseStripHeight) - (srcIndex == segments - 1 ? remainder : (i > 0 ? remainder : 0));
            // Exact reverse strip slice calculation
            var computedSrcY = 0;
            for (var k = 0; k < srcIndex; k++)
                computedSrcY += baseStripHeight;

            srcY = computedSrcY;
            var byteCount = stripRows * stride;
            sourcePixels.Slice(srcY * stride, byteCount).CopyTo(output.AsSpan(dstY * stride, byteCount));
            dstY += stripRows;
        }
        return output;
    }
}
