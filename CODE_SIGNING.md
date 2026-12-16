# 代码签名政策

Zeta 的 Windows 发布产物使用 [SignPath.io](https://signpath.io) 的开源代码签名服务签名，证书由 [SignPath Foundation](https://signpath.org) 提供。

**Free code signing provided by SignPath.io, certificate by SignPath Foundation.**

## 签名范围

正式发布的 Windows 产物由 GitHub Actions 工作流（`.github/workflows/windows-signpath.yml`）在 GitHub 托管的运行器上构建，并向 SignPath 提交签名请求：

- **安装程序**：`Zeta-<版本>-windows-<架构>-setup.exe`。
- **便携包内的程序文件**：`Zeta.exe`、`Zeta.dll`、`Park.Core.dll`、`Park.Engine.dll`、`Park.Library.dll`。
- **便携包本身**：`Zeta-<版本>-windows-<架构>-portable.zip` 内的上述程序文件已经过签名，提交签名请求时会校验其签名。

文件名为 `*-unsigned.exe` / `*-unsigned.zip` 的产物**未签名**，仅用于本地测试或 CI 排障，请勿作为正式版本分发。

## 构建与审批流程

1. 从 GitHub 仓库的 Actions 页手动触发 `Windows SignPath` 工作流，选择架构（`x64` 或 `arm64`）。
2. 工作流在 GitHub 托管运行器上构建并上传待签产物。
3. SignPath 接收签名请求，由项目维护者人工批准后使用 SignPath Foundation 的证书签名并返回已签产物。
4. 工作流校验签名有效后重新打包、生成校验和，并上传为工作流产物（可选附带发布到对应的 GitHub Release）。

所有提交签名请求的构建都来自本仓库的 GitHub Actions 工作流，源代码公开可查。

## 项目成员与审批

Zeta 是个人开源项目，由以下成员负责编写代码、提交、审核以及批准签名请求：

| 角色 | 成员 |
| --- | --- |
| 作者 / 提交者 | [OKNEESUH](https://github.com/OKNEESUH) |
| 审核者 | [OKNEESUH](https://github.com/OKNEESUH) |
| 签名请求批准者 | [OKNEESUH](https://github.com/OKNEESUH) |

- 只有项目成员可以向仓库提交代码（包括拉取请求）。
- 签名请求的批准账号启用了多因素认证，且每次签名请求都需要人工确认。
- 代码、构建脚本与工作流改动均保留在本仓库的提交历史中，供公开查阅。

## 验证签名

在 Windows 上对下载的文件运行：

```powershell
Get-AuthenticodeSignature .\Zeta-<版本>-windows-x64-setup.exe | Format-List *
```

签名状态应为 `Valid`，签名者（`SignerCertificate`）为 SignPath Foundation。也可以右键文件 → 属性 → 数字签名查看。

## 隐私

详情见[隐私政策](PRIVACY.md)。
