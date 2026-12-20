[简体中文](README.md) · [繁體中文](docs/i18n/zh-Hant/README.md) · [日本語](docs/i18n/ja/README.md) · [한국어](docs/i18n/ko/README.md) · [English](docs/i18n/en/README.md) · [Español](docs/i18n/es/README.md) · [Русский](docs/i18n/ru/README.md) · [العربية](docs/i18n/ar/README.md)

<p align="center"><img src="docs/images/banner.svg" alt="Zeta · 18+" width="100%"></p>

<h1 align="center">Zeta</h1>

<p align="center"><strong>发现、阅读、观看与收藏，集中在一个 Windows 桌面客户端。</strong></p>

<p align="center">
  <a href="https://github.com/OKNEESUH/Zeta/releases/latest"><img src="https://img.shields.io/github/v/release/OKNEESUH/Zeta?label=release&amp;color=C96442" alt="最新版本"></a>
  <img src="https://img.shields.io/badge/platform-Windows-0078D4" alt="Windows">
  <img src="https://img.shields.io/badge/license-AGPL--3.0-C96442" alt="AGPL-3.0">
  <img src="https://img.shields.io/badge/18%2B-Adults%20only-C96442" alt="18+">
</p>

<p align="center">
  <a href="#download">下载与安装</a> · <a href="#features">功能</a> · <a href="docs/SITES.md">支持的站点</a> · <a href="#privacy">隐私与使用须知</a> · <a href="https://github.com/OKNEESUH/Zeta/issues">反馈</a>
</p>

> **仅限 18 周岁及以上成年人使用。** 请遵守所在地法律法规。内容来自第三方站点，Zeta 不托管原站作品。

Zeta 将分散在不同站点的内容整理到统一的浏览、搜索和阅读界面。你可以按分类探索站点，或用标题、标签、链接和番号查找作品，在本机保存收藏、阅读进度与下载。

<a id="download"></a>

## 下载与安装

**[前往 GitHub Releases 下载最新版](https://github.com/OKNEESUH/Zeta/releases/latest)**

在发布页的 **Assets** 中下载文件名带 `windows-x64-setup` 的 `.exe`，核对 SHA-256 后按向导安装。文件名带 `unsigned` 表示未签名，Windows 可能提示未知发布者。

从 [0.0.6+14](https://github.com/OKNEESUH/Zeta/releases/tag/v0.0.6%2B14) 的下一版起，Zeta 只提供 Windows x64 安装程序。0.0.6+14 的 ARM64 和便携版仍可下载。使用旧版的用户首次升级到仅提供安装程序的版本时，请手动下载安装。使用便携版的用户请先备份程序目录下的 `data` 文件夹。

在下载目录打开 PowerShell，运行以下命令，按文件名核对输出与发布说明里的 SHA-256。0.0.6+14 的校验值在同名 `.sha256` 文件中。

~~~powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
~~~

校验值用于确认文件完整性，不能代替发布者签名。来源不明或校验失败时请勿运行。安装版数据默认保存在 `%LOCALAPPDATA%\Zeta`。

<a id="features"></a>

## 功能

| 场景 | 能做什么 |
| --- | --- |
| 发现与搜索 | 按分类浏览站点书架，使用筛选、跨站搜索、榜单、图片反搜和链接直达 |
| 阅读与播放 | 漫画滚动与翻页、小说阅读与朗读、视频选集与续播、音声和图文浏览 |
| 收藏与订阅 | 保存作品和进度，检查更新，订阅支持的站点目标 |
| 离线管理 | 下载支持的漫画、视频、音声与游戏资源，管理下载和 CBZ 文件 |
| 个性化 | 翻译标题与正文、按标签屏蔽内容，设置应用锁、无痕浏览和封面模糊 |
| 数据备份 | 备份和恢复收藏、进度、订阅与设置，按需包含站点登录状态 |

站点能力由各自的接口决定。搜索、播放、评论和下载等功能以站点实际支持的项目为准。

## 快速上手

1. 打开「发现」，选择分类或站点，浏览书架并按需筛选。
2. 在搜索框输入作品名、标签、链接或番号，打开结果查看详情。
3. 在详情页阅读、播放、收藏或下载，在「历史」中继续上次的内容。
4. 需要登录或验证时，前往「站点管理」或使用页面上的「去验证」入口，按原站要求操作。
5. 在「设置」中管理网络、备份和软件更新。

部分站点可能受登录、地区、网络或原站验证限制。验证通过与否由原站决定，站点接口变化也可能影响加载。

## 站点与开发

- [支持的站点与服务](docs/SITES.md) 汇总站点分类及使用说明。
- [开发说明](docs/DEVELOPMENT.md) 介绍项目结构、构建和检查流程。
- [站点插件协议](docs/SOURCE_API.md) 说明插件接口与权限。
- [Windows 工程说明](docs/windows/DEVELOPMENT.md) 提供本地构建步骤和工具链要求。

欢迎通过 [GitHub Issues](https://github.com/OKNEESUH/Zeta/issues) 报告问题。请附上版本、站点名称、复现步骤和错误提示，并移除 Cookie、令牌等敏感信息。

<a id="privacy"></a>

## 隐私与使用须知

- 历史、收藏、进度和设置保存在本机。Windows 上的站点 Cookie 与密钥使用 DPAPI 保护。
- 浏览、下载、订阅检查、更新、翻译和图片反搜会按相应功能访问第三方服务。详情见[隐私政策](PRIVACY.md)。
- 备份可能包含登录状态，请妥善保管。第三方内容归其权利人所有，站点可用性由原站决定。

## 许可

源代码采用 [AGPL-3.0](LICENSE) 许可证。更多信息见[第三方声明](docs/licenses/README.md)和[代码签名政策](CODE_SIGNING.md)。
