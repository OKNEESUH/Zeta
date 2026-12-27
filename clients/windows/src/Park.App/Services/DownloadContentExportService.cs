using System.Globalization;
using System.Runtime.InteropServices;

namespace Park.App.Services;

public sealed record DownloadContentExportResult(string DestinationPath, int FileCount);

/// <summary>Copies the app's download directory into a user-visible snapshot under Windows Downloads.</summary>
public static class DownloadContentExportService
{
    private static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, nint hToken, out nint ppszPath);

    public static Task<DownloadContentExportResult> ExportAsync(string downloadsDirectory, CancellationToken cancellationToken = default) =>
        Task.Run(() => Export(downloadsDirectory, cancellationToken), cancellationToken);

    private static DownloadContentExportResult Export(string downloadsDirectory, CancellationToken cancellationToken)
    {
        var sourceRoot = Path.GetFullPath(downloadsDirectory);
        if (!Directory.Exists(sourceRoot)) return new(string.Empty, 0);
        if ((File.GetAttributes(sourceRoot) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The configured download directory is a reparse point.");

        var exportRoot = Path.GetFullPath(Path.Combine(GetUserDownloadsPath(), "仓鼠站下载"));
        if (IsSameOrChild(sourceRoot, exportRoot))
            throw new IOException("The export folder cannot be inside the download directory.");

        if (Directory.Exists(exportRoot) && (File.GetAttributes(exportRoot) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("The export folder is a reparse point.");

        Directory.CreateDirectory(exportRoot);
        var stagedPath = Path.Combine(exportRoot, $".exporting-{Guid.NewGuid():N}");
        var timeStamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var destinationPath = Path.Combine(exportRoot, timeStamp);

        try
        {
            Directory.CreateDirectory(stagedPath);
            var count = CopyTree(sourceRoot, stagedPath, cancellationToken);
            if (count == 0)
            {
                Directory.Delete(stagedPath, recursive: true);
                return new(string.Empty, 0);
            }

            var suffix = 1;
            while (Directory.Exists(destinationPath) || File.Exists(destinationPath))
                destinationPath = Path.Combine(exportRoot, $"{timeStamp}-{suffix++}");

            Directory.Move(stagedPath, destinationPath);
            return new(destinationPath, count);
        }
        catch
        {
            try
            {
                if (Directory.Exists(stagedPath)) Directory.Delete(stagedPath, recursive: true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static int CopyTree(string sourceRoot, string targetRoot, CancellationToken cancellationToken)
    {
        var filesCopied = 0;
        var pending = new Stack<string>();
        pending.Push(sourceRoot);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var sourceDirectory = pending.Pop();
            foreach (var entry in Directory.EnumerateFileSystemEntries(sourceDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReparsePoint) != 0) continue;

                var relativePath = Path.GetRelativePath(sourceRoot, entry);
                var destination = Path.GetFullPath(Path.Combine(targetRoot, relativePath));
                if (!IsSameOrChild(targetRoot, destination)) throw new IOException("A download path escaped the export folder.");

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    Directory.CreateDirectory(destination);
                    pending.Push(entry);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(entry, destination, overwrite: false);
                filesCopied++;
            }
        }

        return filesCopied;
    }

    private static bool IsSameOrChild(string root, string candidate)
    {
        var relative = Path.GetRelativePath(Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)), Path.GetFullPath(candidate));
        return relative == "." || (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) &&
            !relative.StartsWith(".." + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    private static string GetUserDownloadsPath()
    {
        var folderId = DownloadsFolderId;
        if (SHGetKnownFolderPath(ref folderId, 0, 0, out var pathPointer) >= 0 && pathPointer != 0)
        {
            try
            {
                var path = Marshal.PtrToStringUni(pathPointer);
                if (!string.IsNullOrWhiteSpace(path)) return path;
            }
            finally
            {
                Marshal.FreeCoTaskMem(pathPointer);
            }
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(profile, "Downloads");
    }
}
