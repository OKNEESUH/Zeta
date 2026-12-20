# Platforms and installation

Starting with the release after [0.0.6+14](https://github.com/OKNEESUH/Zeta/releases/tag/v0.0.6%2B14), Zeta ships only a Windows x64 installer. Download the `.exe` containing `windows-x64-setup`. If you use an older build, install this update manually.

Check the SHA-256 against the release notes before running the installer. For 0.0.6+14, use the matching `.sha256` file. An `unsigned` filename indicates an unsigned installer.

```powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
```

The default data folder is `%LOCALAPPDATA%\Zeta`. Back up the `data` folder before switching from a portable build.

[Code signing policy](../../../CODE_SIGNING.md)
