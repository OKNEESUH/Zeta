# 平台说明与安装

Zeta 目前仅提供 Windows x64 客户端。最新 Release（v0.0.5）包含以下 4 个资产，均为未签名（unsigned）版本：

| 资产 | 说明 |
| --- | --- |
| `Zeta-0.0.5-5-windows-x64-setup-unsigned.exe` | 安装程序，按提示安装，可同时安装随包内置的 Brave 浏览器 |
| `Zeta-0.0.5-5-windows-x64-setup-unsigned.exe.sha256` | 安装程序的 SHA-256 校验文件 |
| `Zeta-0.0.5-5-windows-x64-portable-unsigned.zip` | 便携版，解压到任意目录后运行 `Zeta.exe` |
| `Zeta-0.0.5-5-windows-x64-portable-unsigned.zip.sha256` | 便携版的 SHA-256 校验文件 |

使用前请用对应的 `.sha256` 文件核对下载文件的 SHA-256。当前资产未经代码签名，Windows SmartScreen 可能在首次运行时给出提示；签名流程见[代码签名政策](../CODE_SIGNING.md)。
