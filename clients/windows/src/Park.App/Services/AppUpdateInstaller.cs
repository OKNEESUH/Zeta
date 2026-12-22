using System.Diagnostics;
using Park.Core.Localization;

namespace Park.App.Services;

/// <summary>Owns the update helper until the application has finished shutting down.</summary>
internal sealed class UpdateInstallTicket : IDisposable
{
    private readonly Process _helper;
    private readonly string _installer;

    internal UpdateInstallTicket(Process helper, string installer)
    {
        _helper = helper;
        _installer = installer;
    }

    internal void Cancel()
    {
        try
        {
            if (!_helper.HasExited)
            {
                _helper.Kill();
                if (!_helper.WaitForExit(3000)) return;
            }
            AppUpdateInstaller.Cleanup(_installer);
        }
        catch { }
    }

    public void Dispose() => _helper.Dispose();
}

internal static class AppUpdateInstaller
{
    internal static async Task<UpdateInstallTicket> ScheduleAsync(string installer, string sha256)
    {
        var directory = Path.GetDirectoryName(installer) ?? throw new InvalidOperationException();
        var script = Path.Combine(directory, "apply-update.ps1");
        var ready = Path.Combine(directory, "ready.flag");
        Process? helper = null;
        try
        {
            using (var resource = typeof(AppUpdateInstaller).Assembly.GetManifestResourceStream("Park.App.ApplyUpdate.ps1")
                ?? throw new InvalidOperationException("Update helper missing"))
            await using (var output = File.Create(script))
                await resource.CopyToAsync(output);

            var start = new ProcessStartInfo
            {
                FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                    "WindowsPowerShell", "v1.0", "powershell.exe"),
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Path.GetTempPath(),
            };
            foreach (var argument in new[]
            {
                "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden",
                "-File", script, "-OldProcessId", Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-InstallerPath", installer, "-ExpectedSha256", sha256,
                "-InstallDirectory", Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
                "-FailureMessage", L.Tr("无法下载或应用更新，请重试或前往官方发布页"),
            }) start.ArgumentList.Add(argument);
            helper = Process.Start(start) ?? throw new InvalidOperationException("Update helper did not start");

            // Do not close the app until the helper has acquired the old process handle.
            for (var attempt = 0; attempt < 100; attempt++)
            {
                if (File.Exists(ready)) return new UpdateInstallTicket(helper, installer);
                if (helper.HasExited) break;
                await Task.Delay(100);
            }
            throw new InvalidOperationException("Update helper did not become ready");
        }
        catch
        {
            if (helper is not null)
            {
                var ticket = new UpdateInstallTicket(helper, installer);
                ticket.Cancel();
                ticket.Dispose();
            }
            else Cleanup(installer);
            throw;
        }
    }

    internal static void Cleanup(string installer)
    {
        var directory = Path.GetDirectoryName(installer);
        if (directory is null) return;
        foreach (var file in new[] { installer, Path.Combine(directory, "apply-update.ps1"), Path.Combine(directory, "ready.flag") })
        {
            try { File.Delete(file); } catch { }
        }
        try { Directory.Delete(directory); } catch { }
    }
}
