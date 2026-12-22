param(
    [Parameter(Mandatory = $true)][int]$OldProcessId,
    [Parameter(Mandatory = $true)][string]$InstallerPath,
    [Parameter(Mandatory = $true)][string]$ExpectedSha256,
    [Parameter(Mandatory = $true)][string]$InstallDirectory,
    [Parameter(Mandatory = $true)][string]$FailureMessage
)

$ErrorActionPreference = 'Stop'
# Windows PowerShell can inherit PowerShell 7's module path from the parent process.
$env:PSModulePath = [System.IO.Path]::Combine($PSHOME, 'Modules')
$ready = Join-Path $PSScriptRoot 'ready.flag'
$exe = Join-Path $InstallDirectory 'Zeta.exe'
$oldExited = $false

try {
    # Hold the process handle before acknowledging readiness to Zeta.
    $oldProcess = [System.Diagnostics.Process]::GetProcessById($OldProcessId)
    $null = $oldProcess.Handle
    [System.IO.File]::WriteAllText($ready, 'ready')
    try {
        $oldExited = $oldProcess.WaitForExit(600000)
    } finally {
        $oldProcess.Dispose()
    }
    if (-not $oldExited) { throw 'Zeta did not close in time.' }

    $actual = (Get-FileHash -LiteralPath $InstallerPath -Algorithm SHA256).Hash
    if ($actual -ne $ExpectedSha256) { throw 'Update checksum mismatch.' }

    # Preserve the original Inno Setup install scope, including machine-wide installs.
    $scope = '/CURRENTUSER'
    $machine = [Microsoft.Win32.RegistryKey]::OpenBaseKey(
        [Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)
    try {
        $key = $machine.OpenSubKey('Software\Microsoft\Windows\CurrentVersion\Uninstall\{8E74A2B1-5C19-4F3A-9D82-6B01E4C92710}_is1')
        if ($null -ne $key) {
            try {
                $previous = [string]$key.GetValue('Inno Setup: App Path', '')
                if ($previous.TrimEnd('\') -eq $InstallDirectory.TrimEnd('\')) { $scope = '/ALLUSERS' }
            } finally { $key.Dispose() }
        }
    } finally { $machine.Dispose() }
    $arguments = '/SILENT /SUPPRESSMSGBOXES /NORESTART /NOCLOSEAPPLICATIONS /NORESTARTAPPLICATIONS /MERGETASKS="!brave" /DIR="' + $InstallDirectory + '" ' + $scope
    $setup = Start-Process -FilePath $InstallerPath -ArgumentList $arguments -Wait -PassThru
    if ($setup.ExitCode -ne 0) { throw ('Installer exited with code ' + $setup.ExitCode) }
    if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) { throw 'Updated executable missing.' }
    Start-Process -FilePath $exe -WorkingDirectory $InstallDirectory
} catch {
    try {
        [System.IO.File]::AppendAllText(
            (Join-Path ([System.IO.Path]::GetTempPath()) 'Zeta-update.log'),
            ((Get-Date).ToString('o') + ' ' + $_.Exception.Message + [Environment]::NewLine))
    } catch {}
    # If installation failed after shutdown, make the existing installation available again.
    if ($oldExited -and (Test-Path -LiteralPath $exe -PathType Leaf)) {
        try { Start-Process -FilePath $exe -WorkingDirectory $InstallDirectory } catch {}
    }
    try {
        Add-Type -AssemblyName System.Windows.Forms
        [void][System.Windows.Forms.MessageBox]::Show($FailureMessage, 'Zeta')
    } catch {}
} finally {
    foreach ($file in @($InstallerPath, $ready, $PSCommandPath)) {
        try { Remove-Item -LiteralPath $file -Force -ErrorAction SilentlyContinue } catch {}
    }
    try { [System.IO.Directory]::Delete($PSScriptRoot) } catch {}
}
