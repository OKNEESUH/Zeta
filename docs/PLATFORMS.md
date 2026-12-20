# 平台说明与安装

[返回首页](../README.md) · [下载最新版](https://github.com/OKNEESUH/Zeta/releases/latest)

## Windows x64 安装程序

下载文件名包含 `windows-x64-setup` 的 `.exe`。核对 SHA-256 后运行安装向导。安装版数据默认位于 `%LOCALAPPDATA%\Zeta`。

[0.0.6+14](https://github.com/OKNEESUH/Zeta/releases/tag/v0.0.6%2B14) 保留原有安装包、便携包和校验文件。后续版本仅提供 Windows x64 安装程序。旧版更新器依赖便携包，因此首次升级需手动下载安装。便携版用户请先导出备份并保留程序目录中的 `data` 文件夹，安装版使用独立的数据目录。

## 校验与签名

在下载目录用 PowerShell 运行 `Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash`，按文件名与发布说明中的 SHA-256 核对。0.0.6+14 使用同名 `.sha256` 文件。校验值用于检查完整性，无法证明发布者身份。文件名带 `unsigned` 的安装包未签名，Windows 可能提示未知发布者。无法确认来源时请勿运行。

签名流程见[代码签名政策](../CODE_SIGNING.md)。
