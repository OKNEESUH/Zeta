[简体中文](README.md) · [繁體中文](docs/i18n/zh-Hant/README.md) · [日本語](docs/i18n/ja/README.md) · [한국어](docs/i18n/ko/README.md) · [English](docs/i18n/en/README.md) · [Español](docs/i18n/es/README.md) · [Русский](docs/i18n/ru/README.md) · [العربية](docs/i18n/ar/README.md)

<p align="center"><img src="docs/images/banner.svg" alt="Zeta · 18+" width="100%"></p>

<h1 align="center">Zeta</h1>

<p align="center"><strong>面向 Windows 的成人内容聚合客户端</strong><br>一个入口，聚合浏览、检索、观看、收藏与离线下载。</p>

<p align="center">本子 · 里番 · JAV · 成人视频 · 写真美图 · 短视频 · AI 短剧<br>小说 · 音声 · 游戏 · 吃瓜</p>

<p align="center">
  <a href="https://github.com/OKNEESUH/Zeta/releases/latest"><img src="https://img.shields.io/github/v/release/OKNEESUH/Zeta?label=release&amp;color=C96442" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/platform-Windows%20x64-0078D4" alt="Windows x64">
  <img src="https://img.shields.io/badge/license-AGPL--3.0-C96442" alt="AGPL-3.0">
  <img src="https://img.shields.io/badge/18%2B-Adults%20only-C96442" alt="18+">
</p>

<p align="center"><a href="#download">下载与安装</a> · <a href="#features">功能</a> · <a href="docs/SITES.md">支持的站点</a> · <a href="#privacy">隐私与声明</a> · <a href="https://github.com/OKNEESUH/Zeta/issues">反馈</a></p>

> **18+ 仅限成年人。** 请遵守当地法律，仅在允许的地区使用。内容来自第三方站点与内容源；Zeta 不托管、不存储原站内容。

Zeta 把分散在多个站点的内容整理到同一个 Windows 客户端里。你可以按分类浏览站点书架，也可以直接搜索；打开作品后，阅读、播放、收藏和下载都在应用内完成。

<a id="download"></a>

## 下载与安装

**[下载最新版本](https://github.com/OKNEESUH/Zeta/releases/latest)**

最新 Release（v0.0.6）当前仅提供 Windows x64 客户端，包含以下 4 个资产，均为未签名（unsigned）版本：

| 资产 | 说明 |
| --- | --- |
| `Zeta-0.0.6-6-windows-x64-setup-unsigned.exe` | 安装程序：按向导安装，可同时安装随包提供的 Brave 浏览器 |
| `Zeta-0.0.6-6-windows-x64-setup-unsigned.exe.sha256` | 安装程序的 SHA-256 校验文件 |
| `Zeta-0.0.6-6-windows-x64-portable-unsigned.zip` | 便携版：解压到任意目录后运行 `Zeta.exe` |
| `Zeta-0.0.6-6-windows-x64-portable-unsigned.zip.sha256` | 便携版的 SHA-256 校验文件 |

安装版默认将个人数据保存在 `%LOCALAPPDATA%\Zeta`；便携版的数据位于解压目录下的 `data` 文件夹，移动或备份时请一并保留。

下载后请用对应的 `.sha256` 文件核对完整性。以便携版为例：

```powershell
Get-FileHash .\Zeta-0.0.6-6-windows-x64-portable-unsigned.zip -Algorithm SHA256
Get-Content .\Zeta-0.0.6-6-windows-x64-portable-unsigned.zip.sha256
```

两处的哈希值一致（不区分大小写）即通过校验。当前资产未经代码签名，Windows SmartScreen 可能在首次运行时提示未知发布者；如对文件来源或完整性有疑问，请不要运行。[平台说明](docs/PLATFORMS.md) · [代码签名政策](CODE_SIGNING.md)

<a id="features"></a>

## 功能

| 功能 | 你能做什么 |
| --- | --- |
| 发现与搜索 | 按内容分类浏览站点书架，使用站点提供的筛选与联动选项；跨站搜索作品、标签、链接或番号，粘贴链接直达作品。 |
| 作者与角色署名 | 在作品卡片、列表、详情页与播放页查看原站提供的作者、上传者、角色与系列；上传者不会冒充作者，缺失信息会标明「原站未标注」。 |
| 阅读 | 漫画支持滚动、翻页与双页阅读；小说支持阅读与朗读；吃瓜内容支持图文与视频。 |
| 观看 | 视频选集、续播与剧场宽屏；播放页下方提供标签与相关推荐；播放器内可直接按线路下载。 |
| 收藏与追更 | 整理收藏、保留阅读进度、检查新章节，并订阅标签更新。 |
| 离线下载 | 下载漫画、视频、音声与游戏资源，文件按作品标题命名；漫画支持 CBZ 导入导出，已完成章节可导出 PDF。 |
| 榜单与图片反搜 | 浏览本子、里番与 JAV 排行榜；用手头的图片查找作品线索。 |
| 作品资料与原站互动 | 浏览、搜索与筛选作品资料；在支持的站点查看评论、回复与图片。 |
| 翻译与过滤 | 翻译标题、简介、标签、评论、正文与搜索词；可下载标签词库，当前语言词包优先，并可按标签屏蔽不想看的内容。 |
| 隐私与备份 | 应用锁、无痕浏览、封面模糊与安全屏幕（防截屏）；备份并恢复收藏、进度、订阅与设置。 |
| 软件更新 | 在设置页一键检查更新，有新版本时显示红点；校验 `.sha256` 后启动安装，只替换程序文件，不改动已下载的内容与个人数据。 |

## 快速上手

1. 打开「发现」，选择内容分类浏览站点书架，或直接用顶部搜索框查找作品、标签、链接与番号。
2. 点开作品开始阅读或播放；在详情页或播放器右侧加入「收藏」或「下载」。
3. 在「发现 → 历史 → 查看全部」找回最近浏览；在「收藏」页点「检查全部更新」查看新章节。
4. 在「设置 → 软件更新」检查并安装新版本。

需要登录或代理的站点，可在「站点管理」与「设置 → 网络设置」中配置；部分站点提供「去验证」按钮，通过浏览器完成人机验证。

## 支持的站点与服务

[查看完整站点清单、排行榜与图片反搜服务](docs/SITES.md)

站点能力因来源而异：搜索、筛选、评论、订阅、播放与下载等以应用内实际显示为准；原站接口调整后，可能需要更新 Zeta 或对应的站点源。

**第三方插件**由各自作者独立发布与维护。安装或更新前，请自行判断其安全性。

<a id="privacy"></a>

## 隐私与使用须知

- **数据留在本机。** Zeta 不收集、不上传遥测或使用数据，不含广告、统计或崩溃上报 SDK。历史、收藏、进度、订阅、筛选与设置保存在本机；站点 Cookie 与密钥使用 Windows DPAPI 加密，仅当前 Windows 用户可解密。
- **联网范围由你决定。** 只有在你浏览或搜索站点、下载内容、启用翻译后请求 Google 翻译、手动发起图片反搜、检查订阅或更新等场景，应用才会访问相应服务。详见[隐私政策](PRIVACY.md)。
- **第三方内容与可用性。** 作品与内容归原权利人及原站所有；Zeta 不代表第三方站点，也不保证其内容或服务持续可用。
- **合法使用。** 仅限已满 18 周岁的成年人，请确认并遵守所在地法律。备份文件可能包含站点登录信息，请妥善保管。

## 反馈与许可

- 问题与建议：[GitHub Issues](https://github.com/OKNEESUH/Zeta/issues)
- 源代码许可证：[AGPL-3.0](LICENSE)
- 更多文档：[第三方声明](docs/licenses/README.md) · [平台说明](docs/PLATFORMS.md) · [隐私政策](PRIVACY.md) · [代码签名政策](CODE_SIGNING.md)
