# Platforms and installation

[Return to the home page](../../../README.md) · [Latest release](https://github.com/OKNEESUH/Zeta/releases/latest)

## Windows x64 installer

Cangshu Station v0.0.7 ships as a Windows x64 installer. Download the `.exe` containing `windows-x64-setup` and verify its SHA-256 before running it. The app and installer display the Cangshu Station name. The install and data paths keep the existing `Zeta` identity so upgrades preserve local data.

Build 0.0.7+19 can install this update from inside the app. The installer filename keeps its `Zeta-` prefix for update compatibility. Earlier versions that cannot find the installer can download it manually. Release 0.0.6+14 retains its ARM64 and portable packages. Newer releases provide only the Windows x64 installer.

## Checksum and signing

In PowerShell, run this in the download folder and compare the hash with the release notes:

~~~powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
~~~

The checksum can detect file corruption or replacement, but it does not verify the publisher. An `unsigned` filename indicates an unsigned installer. Do not run a file with an unknown source or failed checksum.

[Code signing policy](../../../CODE_SIGNING.md)
