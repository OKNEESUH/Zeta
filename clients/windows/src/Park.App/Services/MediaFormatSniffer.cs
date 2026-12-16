// 本地修复：按文件内容嗅探扩展名，避免下载的 WebP/MP4 等以 .img 保存后被 Windows
// 当作光盘镜像（ISO/UDF）打开并提示“光盘镜像文件已损坏”。
using System.Text;
using System.Text.RegularExpressions;

namespace Park.App.Services;

internal static class MediaFormatSniffer
{
    private static readonly Regex HlsPlaylist = new(@"^#EXTM3U", RegexOptions.Multiline | RegexOptions.Compiled);

    public static string PathWithExtension(string path, byte[] data)
    {
        var extension = Sniff(data);
        if (string.IsNullOrEmpty(extension)) return path;
        return System.IO.Path.ChangeExtension(path, extension);
    }

    /// <summary>返回不带点的小写扩展名，无法识别时返回 null。</summary>
    public static string? Sniff(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 12
            && data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F'
            && data[8] == (byte)'W' && data[9] == (byte)'E' && data[10] == (byte)'B' && data[11] == (byte)'P')
            return "webp";

        if (data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47
            && data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
            return "png";

        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
            return "jpg";

        if (data.Length >= 6 && data[0] == 0x47 && data[1] == 0x49 && data[2] == 0x46
            && data[3] == 0x38 && (data[4] == 0x37 || data[4] == 0x39) && data[5] == 0x61)
            return "gif";

        if (data.Length >= 12 && data[4] == (byte)'f' && data[5] == (byte)'t' && data[6] == (byte)'y' && data[7] == (byte)'p'
            && data[8] == (byte)'a' && data[9] == (byte)'v' && data[10] == (byte)'i' && data[11] == (byte)'f')
            return "avif";

        if (data.Length >= 12 && data[4] == (byte)'f' && data[5] == (byte)'t' && data[6] == (byte)'y' && data[7] == (byte)'p'
            && data[8] == (byte)'m' && data[9] == (byte)'p' && data[10] == (byte)'4' && (byte)'2' == data[11])
            return "m4a";

        if (data.Length >= 12 && data[4] == (byte)'f' && data[5] == (byte)'t' && data[6] == (byte)'y' && data[7] == (byte)'p'
            && (data[8] == (byte)'i' || data[8] == (byte)'m' || data[8] == (byte)'M'
                || data[8] == (byte)'q' || data[8] == (byte)'v'))
            return data[8] == (byte)'q' ? "mov" : "mp4";

        if (data.Length >= 4 && data[0] == 0x1A && data[1] == 0x45 && data[2] == 0xDF && data[3] == 0xA3)
            return "webm";

        if (data.Length >= 4 && data[0] == 0x30 && data[1] == 0x26 && data[2] == 0xB2 && data[3] == 0x75)
            return "mkv";

        if (data.Length >= 1 && data[0] == (byte)'#')
        {
            var head = Encoding.UTF8.GetString(data[..Math.Min(data.Length, 256)]);
            if (HlsPlaylist.IsMatch(head)) return "m3u8";
        }

        if (data.Length >= 4 && data[0] == 0x50 && data[1] == 0x4B && data[2] == 0x03 && data[3] == 0x04)
            return "zip";

        return null;
    }
}
