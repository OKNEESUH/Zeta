using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Park.Core.Models;

/// <summary>
/// 把作品/章节标题清理成可读且安全的落盘名字（单层目录名或文件名主干）：
/// 替换 Windows 非法字符与控制字符，合并空白，去掉结尾的点与空格，避开保留设备名，并按长度上限截断。
/// 清理后为空时返回空串，由调用方回退为哈希或序号名。
/// </summary>
public static class DownloadNaming
{
    private const string Invalid = "<>:\"/\\|?*";

    private static readonly string[] Reserved =
    [
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    ];

    private static readonly Regex Whitespace = new(@"\s+", RegexOptions.Compiled);

    /// <summary>清理一段文本，得到可用的单层目录名或文件名主干。</summary>
    public static string Clean(string? title, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(title) || maxLength <= 0) return string.Empty;
        var builder = new StringBuilder(title.Length);
        foreach (var ch in title.Trim())
        {
            if (ch < 0x20 || ch == 0x7F || Invalid.Contains(ch))
            {
                builder.Append(' ');
                continue;
            }
            builder.Append(ch);
        }
        var text = Whitespace.Replace(builder.ToString(), " ").Trim().TrimEnd('.', ' ');
        if (text.Length > maxLength)
        {
            var cut = char.IsHighSurrogate(text[maxLength - 1]) ? maxLength - 1 : maxLength;
            text = text[..cut].TrimEnd('.', ' ');
        }
        if (text.Length == 0) return string.Empty;
        if (Reserved.Contains(text.Replace(" ", string.Empty), StringComparer.OrdinalIgnoreCase)) text = "_" + text;
        return text;
    }

    /// <summary>
    /// 作品/章节组合名：作品标题为主；章节标题与作品标题不同（多集/多话）时追加「 - 章节标题」。
    /// 两者清理后都为空时返回空串，由调用方回退。
    /// </summary>
    public static string Compose(string? workTitle, string? chapterTitle, int maxLength)
    {
        var work = Clean(workTitle, maxLength);
        var chapter = Clean(chapterTitle, Math.Max(8, maxLength - 3));
        if (chapter.Length == 0 || string.Equals(chapter, work, StringComparison.OrdinalIgnoreCase)) return work;
        if (work.Length == 0) return chapter;
        return Clean($"{work} - {chapter}", maxLength);
    }

    /// <summary>URL 路径安全的名字（仅 ASCII 字母数字与 . _ -），用于必须被本地 URL 解析的 m3u8 本地清单名。</summary>
    public static string UrlSafe(string? name, string fallback)
    {
        if (string.IsNullOrEmpty(name)) return fallback;
        var builder = new StringBuilder(name.Length);
        foreach (var ch in name)
            builder.Append(ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '.' or '_' or '-' ? ch : '_');
        var result = builder.ToString();
        return result.Any(ch => ch is not '.' and not '_' and not '-') ? result : fallback;
    }
}
