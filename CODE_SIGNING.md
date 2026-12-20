# 代码签名政策

Zeta 的 Windows x64 安装程序可以使用 [SignPath.io](https://signpath.io) 的开源签名服务，证书由 [SignPath Foundation](https://signpath.org) 提供。文件名带 `-unsigned.exe` 的安装程序未经签名。SHA-256 可用于核对文件完整性，无法证明签名者身份。

**Free code signing provided by SignPath.io, certificate by SignPath Foundation.**

## 签名范围

- 应用文件包括 `Zeta.exe`、`Zeta.dll`、`Park.Core.dll`、`Park.Engine.dll`、`Park.Library.dll` 和 `park_ffi.dll`。
- 对外分发的文件为 `Zeta-<版本>-<构建号>-windows-x64-setup.exe`。

## 构建与审批流程

1. 在 GitHub Actions 手动运行 `Windows SignPath`。签名配置见 `.github/signpath/`。
2. 工作流在 GitHub 托管运行器上构建 x64 应用并提交签名请求。项目维护者批准后，SignPath 返回签名文件。
3. 工作流验证应用文件的签名，生成安装程序，再提交第二次签名请求。
4. 验证安装程序签名后，工作流输出一个 EXE，并在摘要中显示 SHA-256。可选择将安装程序和校验值加入对应版本的空发布草稿。已有正式发布的附件保持不变。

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
Get-AuthenticodeSignature .\Zeta-*-windows-x64-setup.exe | Format-List *
```

签名状态应为 `Valid`，签名者（`SignerCertificate`）为 SignPath Foundation。也可以右键文件 → 属性 → 数字签名查看。

## 隐私

详情见[隐私政策](PRIVACY.md)。
