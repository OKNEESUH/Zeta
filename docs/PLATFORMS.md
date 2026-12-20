# 平台说明与安装

[返回首页](../README.md) · [下载最新版](https://github.com/OKNEESUH/Zeta/releases/latest)

Zeta 提供 Windows 桌面客户端。请在发布页面选择与电脑架构匹配的安装版或便携版。可用架构以该次发布的 Assets 为准。

## 安装与便携版

| 文件 | 用途 |
| --- | --- |
| `*-setup-unsigned.exe` | Windows 安装程序，按向导完成安装 |
| `*-portable-unsigned.zip` | 解压到固定目录后运行 Zeta.exe |
| `*.sha256` | 对应文件的 SHA-256 校验值 |

安装版默认将数据保存在 `%LOCALAPPDATA%\Zeta`。便携版使用程序目录下的 `data` 文件夹，移动程序时请保留该文件夹。

## 校验与签名

用 PowerShell 对下载文件运行 `Get-FileHash <文件路径> -Algorithm SHA256`，与对应校验文件中的值比较。校验值用于检查完整性，无法证明发布者身份。未签名文件可能触发 Windows 的未知发布者提示。无法确认来源时请勿运行。

签名流程见[代码签名政策](../CODE_SIGNING.md)。
