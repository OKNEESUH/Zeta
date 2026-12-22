# 平台说明与安装

[返回首页](../README.md) · [下载最新版](https://github.com/OKNEESUH/Zeta/releases/latest)

## Windows x64 安装程序

仓鼠站 v0.0.7 提供 Windows x64 安装包。下载包含 `windows-x64-setup` 的 `.exe`，核对 SHA-256 后运行安装向导。应用、快捷方式和安装向导显示“仓鼠站”，本机安装目录仍使用 `%LOCALAPPDATA%\Zeta` 以兼容已有数据。

已安装 v0.0.7+19 的用户可使用应用内更新。为保证该版本的更新器识别新包，当前安装程序文件名仍沿用 `Zeta-` 前缀。更早版本若无法在应用内检查到安装包，可从 Releases 手动下载安装。0.0.6+14 仍保留 ARM64 和便携包，之后的新版本仅提供 Windows x64 安装程序。

## 校验与签名

在下载目录用 PowerShell 运行以下命令，按文件名将输出与发布说明中的 SHA-256 对照：

~~~powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
~~~

校验值用于发现文件损坏或被替换，不能证明发布者身份。文件名带 `unsigned` 的安装包未签名，Windows 可能提示未知发布者。无法确认来源或校验失败时请勿运行。

签名流程见[代码签名政策](../CODE_SIGNING.md)。
