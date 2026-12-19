using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Park.App.Services;

/// <summary>
/// 一次待执行的应用内重启。退出清理失败时必须调用 <see cref="Cancel"/>，
/// 取消独立助手脚本，避免旧进程仍在运行时又拉起新实例。
/// </summary>
public sealed class AppRestartTicket : IDisposable
{
    private readonly Process? _helper;
    private readonly string _scriptPath;
    private readonly string _cancelPath;
    private int _cancelled;

    internal AppRestartTicket(string scriptPath, string cancelPath, Process? helper)
    {
        _scriptPath = scriptPath;
        _cancelPath = cancelPath;
        _helper = helper;
    }

    internal string ScriptPath => _scriptPath;
    internal string CancelPath => _cancelPath;

    public void Cancel()
    {
        if (Interlocked.Exchange(ref _cancelled, 1) != 0) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cancelPath)!);
            File.WriteAllText(_cancelPath, "cancel");
        }
        catch { }
        try
        {
            if (_helper is { HasExited: false })
            {
                _helper.Kill(entireProcessTree: true);
                _helper.WaitForExit(2000);
            }
        }
        catch { }
        try { if (File.Exists(_scriptPath)) File.Delete(_scriptPath); } catch { }
        try { if (File.Exists(_cancelPath)) File.Delete(_cancelPath); } catch { }
    }

    public void Dispose()
    {
        _helper?.Dispose();
    }
}

/// <summary>
/// 启动一个独立于 Zeta 主进程的隐藏 PowerShell 助手。助手等到旧进程完全退出后再启动同一目录的
/// Zeta.exe；主进程正常退出时由它接手重启，退出清理失败时由应用取消，不会遗留仍会拉起新实例的脚本。
/// </summary>
public static class AppRestartService
{
    private const int OldProcessWaitSeconds = 120;

    internal static AppRestartTicket Schedule(
        int? processId = null,
        string? executablePath = null,
        string? workingDirectory = null,
        string? helperRoot = null)
    {
        var pid = processId ?? Environment.ProcessId;
        var exe = Path.GetFullPath(executablePath ?? Environment.ProcessPath
            ?? throw new InvalidOperationException("无法确定当前 Zeta 程序路径"));
        if (!File.Exists(exe)) throw new FileNotFoundException("无法找到当前 Zeta 程序", exe);
        var work = workingDirectory ?? AppContext.BaseDirectory;
        var root = helperRoot ?? Path.Combine(Path.GetTempPath(), "zeta-restart");
        Directory.CreateDirectory(root);

        var id = Guid.NewGuid().ToString("N");
        var scriptPath = Path.Combine(root, $"restart-{id}.ps1");
        var cancelPath = Path.Combine(root, $"cancel-{id}.flag");
        var logPath = Path.Combine(root, "restart.log");
        var script = BuildRestartScript(pid, exe, work, scriptPath, cancelPath, logPath);
        File.WriteAllText(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

        Process? helper = null;
        try
        {
            helper = Process.Start(new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{scriptPath}\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = root,
            });
            if (helper is null) throw new InvalidOperationException("无法启动 Zeta 重启助手");
        }
        catch
        {
            try { helper?.Dispose(); } catch { }
            try { if (File.Exists(scriptPath)) File.Delete(scriptPath); } catch { }
            throw;
        }
        return new AppRestartTicket(scriptPath, cancelPath, helper);
    }

    private static string BuildRestartScript(
        int processId, string executablePath, string workingDirectory,
        string scriptPath, string cancelPath, string logPath)
    {
        static string Quote(string value) => "'" + value.Replace("'", "''") + "'";
        var builder = new StringBuilder();
        builder.AppendLine("$ErrorActionPreference = 'Stop'");
        builder.AppendLine("$oldPid = " + processId.ToString(CultureInfo.InvariantCulture));
        builder.AppendLine("$exe = " + Quote(executablePath));
        builder.AppendLine("$workingDirectory = " + Quote(workingDirectory));
        builder.AppendLine("$script = " + Quote(scriptPath));
        builder.AppendLine("$cancel = " + Quote(cancelPath));
        builder.AppendLine("$log = " + Quote(logPath));
        builder.AppendLine("function Write-Log([string]$message) { try { [System.IO.File]::AppendAllText($log, ((Get-Date).ToString('o') + ' restart-helper: ' + $message + [Environment]::NewLine)) } catch { } }");
        builder.AppendLine("try {");
        builder.AppendLine("  Write-Log ('waiting for Zeta pid=' + $oldPid)");
        builder.AppendLine("  $deadline = [DateTime]::UtcNow.AddSeconds(" + OldProcessWaitSeconds.ToString(CultureInfo.InvariantCulture) + ")");
        builder.AppendLine("  $shouldRestart = $false");
        builder.AppendLine("  while ([DateTime]::UtcNow -lt $deadline) {");
        builder.AppendLine("    if (Test-Path -LiteralPath $cancel) { Write-Log 'cancelled before restart'; break }");
        builder.AppendLine("    $oldProcess = Get-Process -Id $oldPid -ErrorAction SilentlyContinue");
        builder.AppendLine("    if ($null -eq $oldProcess -or $oldProcess.HasExited) { $shouldRestart = $true; break }");
        builder.AppendLine("    Start-Sleep -Milliseconds 120");
        builder.AppendLine("  }");
        builder.AppendLine("  if ($shouldRestart -and (Test-Path -LiteralPath $cancel)) { $shouldRestart = $false }");
        builder.AppendLine("  if ($shouldRestart) {");
        builder.AppendLine("    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { Write-Log ('executable missing: ' + $exe) }");
        builder.AppendLine("    else {");
        builder.AppendLine("      Start-Sleep -Milliseconds 180");
        builder.AppendLine("      $newProcess = Start-Process -FilePath $exe -WorkingDirectory $workingDirectory -PassThru");
        builder.AppendLine("      Write-Log ('restart requested pid=' + $newProcess.Id)");
        builder.AppendLine("    }");
        builder.AppendLine("  }");
        builder.AppendLine("  elseif (-not (Test-Path -LiteralPath $cancel)) { Write-Log ('old process did not exit within timeout pid=' + $oldPid) }");
        builder.AppendLine("} catch { Write-Log ('restart helper failed: ' + $_.Exception.Message) }");
        builder.AppendLine("finally {");
        builder.AppendLine("  Remove-Item -LiteralPath $script -Force -ErrorAction SilentlyContinue");
        builder.AppendLine("  if (Test-Path -LiteralPath $cancel) { Remove-Item -LiteralPath $cancel -Force -ErrorAction SilentlyContinue }");
        builder.AppendLine("}");
        return builder.ToString();
    }
}
