[简体中文](README.md) · [繁體中文](docs/i18n/zh-Hant/README.md) · [日本語](docs/i18n/ja/README.md) · [한국어](docs/i18n/ko/README.md) · [English](docs/i18n/en/README.md) · [Español](docs/i18n/es/README.md) · [Русский](docs/i18n/ru/README.md) · [العربية](docs/i18n/ar/README.md)

<p align="center"><img src="docs/images/banner.svg" alt="仓鼠站 · Windows · 18+" width="100%"></p>

<h1 align="center">仓鼠站 v0.0.8</h1>

<p align="center"><strong>找站点、搜作品、看视频，把常用内容放在一个 Windows 桌面里。</strong></p>

<p align="center">
  <a href="https://github.com/OKNEESUH/Zeta/releases/latest"><img src="https://img.shields.io/github/v/release/OKNEESUH/Zeta?label=release&amp;color=00A1D6" alt="最新版本"></a>
  <img src="https://img.shields.io/badge/platform-Windows%20x64-0078D4" alt="Windows x64">
  <img src="https://img.shields.io/badge/license-AGPL--3.0-00A1D6" alt="AGPL-3.0">
  <img src="https://img.shields.io/badge/18%2B-成年人使用-00A1D6" alt="18+">
</p>

<p align="center">
  <a href="#下载与升级">下载与升级</a> · <a href="#主要功能">主要功能</a> · <a href="docs/SITES.md">站点能力</a> · <a href="#隐私与安全">隐私与安全</a> · <a href="https://github.com/OKNEESUH/Zeta/issues">反馈问题</a>
</p>

> **仅限年满 18 周岁的成年人使用。** 请确认内容符合所在地法律和站点规则。内容由第三方站点提供，仓鼠站不托管原站作品。

仓鼠站是面向 Windows 的成人图片、视频与公开直播资源聚合客户端。每个站点由独立插件接入，应用把各站的分区、搜索、标签、作品详情和分页浏览放在同一套桌面界面中。作品仍由原站托管，仓鼠站不维护自有作品库。

你可以从内容分区进入站点，按站点提供的分类、标签或排序筛选，也可以跨站搜索标题、标签和番号。列表使用手动分页；打开作品后，应用会展示原站能提供的作者、简介等资料，并提供可用的播放、阅读、收藏和下载入口。图片与视频能否下载、视频能否播放，取决于该站点的资源格式、登录状态和访问规则。

「站点管理」支持登录配置、逐站检查和官方插件更新。检查会抽样访问默认列表中的作品，查看详情并尝试获取图片或视频片段；遇到登录、年龄确认、验证码、访问拒绝或空列表时会分别报告。抽样结果用于定位问题，不代表该站的每个作品都能播放或下载。仓鼠站不会代替用户通过身份验证，也不会绕过站点的登录、付费或访问限制。

## 下载与升级

**[打开 GitHub Releases 下载最新版](https://github.com/OKNEESUH/Zeta/releases/latest)**

新版本提供 Windows x64 安装包。下载 Assets 中以 `Zeta-` 开头、包含 `windows-x64-setup` 的 `.exe`，并按发布页给出的 SHA-256 检查文件完整性。文件名带 `unsigned` 表示安装程序未签名，Windows 可能显示未知发布者提示。

在下载目录打开 PowerShell 后运行：

~~~powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
~~~

这一版先沿用 `Zeta-` 安装包文件名，使已安装的 Zeta 可以继续使用内置更新功能。安装器与应用界面显示“仓鼠站”，程序文件、更新资产识别名和本地数据目录仍保留 `Zeta` 名称以维持升级兼容。新版本只发布 Windows x64 安装包，早期 ARM64 与便携版仍留在对应历史 Release 中。

SHA-256 可帮助发现下载损坏或文件被替换，不能证明发布者身份。校验失败或来源不明时不要运行安装包。

## 主要功能

| 用途 | 能力 |
| --- | --- |
| 浏览 | 按内容分区进入站点，切换内容范围与媒体类型，继续浏览最近看过的作品 |
| 搜索 | 跨站搜索标题、标签或番号，支持粘贴原站链接直达；站点提供的标签、分类和排序选项仍在站点页面中使用 |
| 详情 | 查看原站提供的标题、作者、上传者、角色、标签和简介；原站没有提供的字段会如实留空或标明 |
| 阅读与播放 | 阅读漫画与小说，播放支持的视频和直播，浏览图集与音声内容 |
| 收藏与历史 | 保存作品、阅读进度和播放位置，并在本机继续查看 |
| 下载 | 管理站点支持下载的作品和媒体；可将下载目录内容一键复制到 Windows“下载”目录下的“仓鼠站下载”文件夹，也可按界面操作删除下载 |
| 个性化与维护 | 调整主题、语言、搜索和内容筛选，管理备份、站点登录与应用更新 |

下载、播放、搜索、筛选和登录能力因站点而异。具体范围和已知限制见[站点说明](docs/SITES.md)。

下载页的“导出下载内容”会把当前下载目录复制到 Windows“下载”文件夹中的“仓鼠站下载”子文件夹，并按时间建立独立快照；账号、设置、Cookie 和缓存不会导出。卸载默认保留下载内容，卸载时可勾选删除应用默认下载目录。

## 快速开始

1. 安装并启动仓鼠站，按屏幕提示完成年龄确认。
2. 在「发现」中选择分区，浏览站点书架，或使用顶部搜索框查找作品。
3. 打开作品查看详情，再使用可用的阅读、播放、收藏或下载操作。
4. 在「收藏」和「下载」中管理本地内容。在「设置」中查看更新、网络与备份选项。
5. 需要账号或原站验证时，进入「站点管理」或使用页面上的验证入口。登录与验证结果由原站决定。

## 站点与项目资料

- [支持的站点与服务](docs/SITES.md) 列出目前集成的站点、服务和主要能力。
- [隐私政策](PRIVACY.md) 说明本机数据、站点会话和联网功能。
- [开发说明](docs/DEVELOPMENT.md) 介绍结构、构建与检查流程。
- [Windows 开发说明](docs/windows/DEVELOPMENT.md) 提供 Windows 本地构建方法。
- [站点插件协议](docs/SOURCE_API.md) 说明插件接口和运行权限。
- [代码签名政策](CODE_SIGNING.md) 说明当前发布包的签名状态与校验方式。

## 隐私与安全

- 收藏、历史、进度和设置保存在本机。Windows 上的站点 Cookie 与密钥由系统 DPAPI 加密。
- 使用站点浏览、搜索、播放、下载、翻译、图片反搜、订阅或更新功能时，会访问相应的第三方服务。联网范围由你使用的功能和启用的设置决定。
- 备份文件可能包含站点登录状态，请妥善保存。删除备份或下载文件前请确认目标。
- 仓鼠站不会绕过站点的登录、付费、地区或验证限制。作品权利属于原站及相关权利人。

报告问题时请提供软件版本、站点、操作步骤和错误提示。发送截图或日志前请删去 Cookie、令牌、账号信息及其他敏感内容。

## 许可

源代码采用 [AGPL-3.0](LICENSE)。第三方组件见[第三方声明](docs/licenses/README.md)。GitHub 仓库地址暂时保留原项目名 Zeta，以确保现有链接和更新通道继续有效。
