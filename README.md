[简体中文](README.md) · [繁體中文](docs/i18n/zh-Hant/README.md) · [日本語](docs/i18n/ja/README.md) · [한국어](docs/i18n/ko/README.md) · [English](docs/i18n/en/README.md) · [Español](docs/i18n/es/README.md) · [Русский](docs/i18n/ru/README.md) · [العربية](docs/i18n/ar/README.md)

<p align="center"><img src="docs/images/banner.svg" alt="Zeta · 18+" width="100%"></p>

<h1 align="center">Zeta</h1>

<p align="center"><strong>把分散的内容，收进一个桌面。</strong><br>面向 Windows 的成人内容聚合客户端。</p>

<p align="center">本子 · 里番 · JAV · 成人视频 · 写真美图 · 短视频 · AI 短剧<br>小说 · 音声 · 游戏 · 吃瓜</p>

<p align="center">
  <a href="https://github.com/OKNEESUH/Zeta/releases/latest"><img src="https://img.shields.io/github/v/release/OKNEESUH/Zeta?label=release&amp;color=C96442" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/platform-Windows%20x64-0078D4" alt="Windows x64">
  <img src="https://img.shields.io/badge/license-AGPL--3.0-C96442" alt="AGPL-3.0">
  <img src="https://img.shields.io/badge/18%2B-Adults%20only-C96442" alt="18+">
</p>

<p align="center"><a href="#download">下载与安装</a> · <a href="#features">功能</a> · <a href="docs/SITES.md">支持的站点</a> · <a href="#privacy">隐私与声明</a> · <a href="https://github.com/OKNEESUH/Zeta/issues">反馈</a></p>

> **仅限 18 周岁及以上的成年人使用。** 请遵守所在地法律法规，仅在允许的地区使用。Zeta 不托管、不存储任何原站内容，所有作品与内容均来自第三方站点和内容源。

Zeta 是一款运行在 Windows 上的本地桌面客户端，用来聚合散落在不同站点的成人内容。它把分类书架、搜索、作品详情、阅读器、播放器和下载管理放进同一套界面：想随便逛逛时，可以按分类浏览各个站点；目标明确时，可以跨站搜索、粘贴链接或输入番号直达作品。收藏、进度和下载都在应用内完成，个人数据留在自己的电脑里。

<a id="download"></a>

## 下载与安装

**[前往 GitHub Releases 下载最新版](https://github.com/OKNEESUH/Zeta/releases/latest)**

当前 Release 为 **v0.0.6**，仅提供 Windows x64 客户端，包含以下 4 个未签名（unsigned）资产：

| 资产 | 用途 |
| --- | --- |
| `Zeta-0.0.6-6-windows-x64-setup-unsigned.exe` | 安装程序：按向导安装，可选择同时安装随包提供的 Brave 浏览器 |
| `Zeta-0.0.6-6-windows-x64-setup-unsigned.exe.sha256` | 安装程序的 SHA-256 校验文件 |
| `Zeta-0.0.6-6-windows-x64-portable-unsigned.zip` | 便携版：解压到任意目录后直接运行 `Zeta.exe`，无需安装 |
| `Zeta-0.0.6-6-windows-x64-portable-unsigned.zip.sha256` | 便携版的 SHA-256 校验文件 |

安装版默认把个人数据保存在 `%LOCALAPPDATA%\Zeta`；便携版的数据保存在解压目录下的 `data` 文件夹。移动、备份或清理便携版时，请一并保留或处理这个文件夹。

下载完成后，建议先用对应的 `.sha256` 文件核对完整性。以便携版为例：

```powershell
Get-FileHash .\Zeta-0.0.6-6-windows-x64-portable-unsigned.zip -Algorithm SHA256
Get-Content .\Zeta-0.0.6-6-windows-x64-portable-unsigned.zip.sha256
```

两处哈希值一致（不区分大小写）即表示文件完整。当前构建没有代码签名，首次运行时 Windows SmartScreen 可能提示“未知发布者”；如果你无法确认文件来源或完整性，请不要运行。更多信息见[平台说明](docs/PLATFORMS.md)与[代码签名政策](CODE_SIGNING.md)。

<a id="features"></a>

## 功能

### 发现与检索

- **分类书架**：在「发现」中按内容类型逛逛不同站点，使用站点提供的筛选与联动选项。
- **搜索与直达**：跨站搜索作品、标签、链接或番号，也可以直接粘贴链接跳转到作品。
- **榜单与图片反搜**：查看本子、里番与 JAV 排行榜；也可以用手头的图片寻找作品线索。
- **作品资料与原站互动**：浏览、搜索和筛选作品资料，在支持的站点查看评论、回复与图片。

### 阅读与观看

- **漫画**：支持滚动、翻页与双页阅读。
- **小说与图文**：支持小说阅读与朗读，也支持图文、视频形式的吃瓜内容。
- **视频**：支持选集、续播与剧场宽屏；播放页下方提供标签与相关推荐，播放器内可按线路直接下载。
- **作者与角色署名**：在作品卡片、列表、详情页和播放页查看原站提供的作者、上传者、角色与系列信息。上传者不会被当作作者，缺失信息会标注为「原站未标注」。

### 收藏与离线

- **收藏与追更**：整理收藏、保留阅读进度、检查新章节，并订阅标签更新。
- **离线下载**：下载漫画、视频、音声与游戏资源，文件按作品标题命名；漫画支持 CBZ 导入导出，已完成章节可导出为 PDF。

### 翻译、隐私与更新

- **翻译与过滤**：翻译标题、简介、标签、评论、正文与搜索词；可下载标签词库并优先使用当前语言词包，也支持按标签屏蔽不想看的内容。
- **隐私保护与备份**：提供应用锁、无痕浏览、封面模糊与安全屏幕（防截屏）；可备份并恢复收藏、进度、订阅与设置。
- **软件更新**：在设置页一键检查更新，有新版本时显示红点；校验 `.sha256` 后启动安装，只替换程序文件，不改动已下载的内容与个人数据。

## 快速上手

1. **开始浏览**：打开「发现」，选择感兴趣的内容分类浏览站点书架；也可以直接在顶部搜索框输入作品名、标签、链接或番号。
2. **阅读或观看**：点开作品即可开始阅读或播放；在详情页或播放器右侧可以加入「收藏」或「下载」。
3. **继续上次的内容**：在「发现 → 历史 → 查看全部」找回最近浏览；在「收藏」页点「检查全部更新」查看新章节。
4. **保持最新版本**：在「设置 → 软件更新」检查并安装新版本。

部分站点需要登录、代理或人机验证：登录与站点配置在「站点管理」中完成，代理在「设置 → 网络设置」中配置；提供「去验证」按钮的站点可通过浏览器完成验证。

## 支持的站点与服务

完整清单见[支持的站点与服务](docs/SITES.md)，其中包括各分类站点、排行榜来源与图片反搜服务。

不同站点提供的能力并不相同，搜索、筛选、评论、订阅、播放与下载等以应用内实际显示为准；原站接口调整后，可能需要更新 Zeta 或对应的站点源。

**第三方插件**由各自作者独立发布与维护。安装或更新前，请自行判断其安全性。

<a id="privacy"></a>

## 隐私与使用须知

- **数据留在本机。** Zeta 不收集、不上传遥测或使用数据，不含广告、统计或崩溃上报 SDK。历史、收藏、进度、订阅、筛选与设置保存在本机；站点 Cookie 与密钥使用 Windows DPAPI 加密，仅当前 Windows 用户可解密。
- **联网范围由你决定。** 只有当你浏览或搜索站点、下载内容、启用内容翻译后请求 Google 翻译、手动发起图片反搜、检查订阅或更新等场景，应用才会访问相应服务。详见[隐私政策](PRIVACY.md)。
- **第三方内容与可用性。** 作品与内容归原权利人及原站所有；Zeta 不代表第三方站点，也不保证其内容或服务持续可用。
- **合法使用。** 仅限已满 18 周岁的成年人使用，请确认并遵守所在地法律。备份文件可能包含站点登录信息，请妥善保管。

## 反馈与许可

- 问题与建议：[GitHub Issues](https://github.com/OKNEESUH/Zeta/issues)
- 源代码许可证：[AGPL-3.0](LICENSE)
- 更多文档：[第三方声明](docs/licenses/README.md) · [平台说明](docs/PLATFORMS.md) · [隐私政策](PRIVACY.md) · [代码签名政策](CODE_SIGNING.md)
