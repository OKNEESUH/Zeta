# Windows 工程与开发说明

[开发说明入口](../DEVELOPMENT.md) · [Windows 设计准则](../design/WINDOWS.md) · [公共设计准则](../DESIGN.md) · [插件协议](../SOURCE_API.md)

## 环境与目录

Windows 原生客户端位于 `clients/windows`，采用 **.NET 10（C#）+ Windows App SDK（WinUI 3）** 单解决方案模块化架构。

- 工具链：.NET SDK 10.0+、Windows 10 SDK（10.0.19041.0+）、Node.js 22+（用于契约生成与资产同步）、Rust、Python、目标架构的 MSVC C++ 工具、Microsoft Edge WebView2 Evergreen Runtime。生成安装程序还需要 Inno Setup 6。
- 唯一共享事实源：`assets/public-contract.json`、`assets/runtime/park_runtime.js`、`assets/sources/*.js`、`assets/i18n/*.json`、`assets/tag_translations/`、`assets/worldbook_terms/`。桌面版本、构建号和插件兼容版本来自 `clients/windows/version.json`。`clients/windows/assets/` 为构建期同步副本，已在 `.gitignore` 中忽略，不纳入版本控制。

| 目录 | 职责 |
| --- | --- |
| `clients/windows/scripts/` | 契约代码生成、共享资产同步（`sync-assets.mjs`）与八语言文案静态校验（`check-localizations.mjs`） |
| `clients/windows/locales/` | Windows 桌面补充界面文案（八语言同步，与根 `assets/i18n/` 叠加生效） |
| `clients/windows/src/Park.Core/` | 公共契约、领域模型、八语言国际化、12 领域 `AppSettings`、内容屏蔽匹配器、白名单 `Diagnostics` 与 `DesktopShutdown` |
| `clients/windows/src/Park.Library/` | SQLite WAL 书库、串行写入队列、进度合并、换源迁移、三级并发下载协调器与 `.parkbak` 流式备份互通 |
| `clients/windows/src/Park.Engine/` | 公网 IP/TLS SNI 校验网络栈、按源分区 Cookie、密码学与图片 AES-CBC 解密、WebView2 多 Profile 隔离宿主及站点交互 |
| `clients/windows/src/Park.Native/` | 为 Windows 生成并封装 Rust 绑定，管理窗口进度请求与播放会话的寿命 |
| `clients/windows/src/Park.App/` | WinUI 3 现代桌面界面（Mica Alt / Acrylic 暖调主题、沉浸标题栏、多标签与画中画、全品类浏览/阅读/播放/酒馆视图、Windows Hello 与防截屏桥接） |

## 构建与检查

在仓库根目录执行以下命令（PowerShell）：

```powershell
node 'clients/windows/scripts/sync-assets.mjs'
node 'clients/windows/scripts/check-localizations.mjs'
dotnet build 'clients/windows/src/Park.App/Park.App.csproj' -c Release
```

本地调试可生成自包含目录，正式分发只使用安装程序。

```powershell
dotnet publish 'clients/windows/src/Park.App/Park.App.csproj' -c Release -r win-x64 -o 'clients/windows/publish/win-x64'
```

在装有 Inno Setup 6 的 Windows 环境中运行以下命令。脚本检查 `Zeta.exe` 和 `park_ffi.dll` 的 x64 架构，在 `test/distribution/` 生成一个安装程序并输出 SHA-256。

```powershell
node 'clients/windows/scripts/package-release.mjs' package x64
```

## 发布流水线

- `windows-ci.yml` 同步共享资产，检查八语言文案并编译 WinUI 3 Release。
- `windows-release.yml` 只构建 Windows x64 安装程序。可单独手动运行以测试打包。只有 `release.yml` 的版本标签流程会核对下载后的安装包与构建时输出的摘要，创建 GitHub Release 并将 SHA-256 加入发布说明。已发布版本保留原附件。
- 可选的 `windows-signpath.yml` 使用 `stage x64` 生成供签名服务处理的内部压缩包。验证签名后，`package-signed x64` 将应用文件打包成安装程序，交由 SignPath 签署。工作流只分发校验通过的 EXE。配置见[代码签名政策](../../CODE_SIGNING.md)和[发布说明](../DEVELOPMENT.md#Windows-构建与发布)。

- 本地/旧版证书签名：`release` 环境同时配置 `WINDOWS_PFX_BASE64` 与 `WINDOWS_PFX_PASSWORD` 时仍会自动对主程序与安装包执行 SHA-256 Authenticode 签名及校验，结束后在 `always()` 步骤销毁 `test/signing/` 临时证书材料；部分缺失直接失败，完全未配置时输出带 `-unsigned` 标识的分发包。

## 运行机制与安全边界

- 应用内更新使用官方发布的 Windows x64 安装程序。用户确认后，客户端校验下载摘要并启动独立助手。助手等待应用完成正常退出，再次校验安装包，按原安装范围覆盖安装并启动新版。退出失败时取消助手；安装失败时提示用户并尝试启动现有版本。Windows 可能要求管理员权限确认。
- 安装助手脚本作为程序集资源嵌入，运行时写入本次下载的临时目录。助手只清理本次更新的临时文件，保留本地失败记录。

- **插件沙箱与多 Profile 隔离：** 每个插件运行于独立的离屏 InPrivate WebView2 实例与虚拟来源 `https://<source>.source.park.invalid/`，启用 `default-src 'none'` CSP 并拦截全部浏览器网络请求，仅通过受控 `postMessage` 访问归属锁定的 `Park.__native` 桥。站点验证/网页登录使用 `park_site_<key>`，网页视频使用一次性无痕 Profile，在线游戏使用加载前强校验名称的 `park_game_<sha256>` 持久 Profile。
- **无感验证：** 共享 `AccessChallengeEngine` 在成年确认前提下处理声明式年龄门（含固定日期 `1999-12-31` 与精确问答），并通过离屏 `CoreWebView2CompositionController` 分发视图内指针点击处理可信验证框，不抢占系统鼠标焦点，不开放远程调试端口。
- **网络、媒体代理与隐私：** 原生请求与 `127.0.0.1` 随机令牌媒体代理均强制校验公网 DNS 地址（含代理 fake-ip 段 `198.18.0.0/15`、`2001:2::/48`）与原域名 TLS 证书，跨源重定向自动剥离认证头且停止注入源 Cookie。酒馆 API 密钥经 Windows DPAPI 加密保存；防截屏使用 `SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`；自动诊断严格执行字段与文案键白名单。
- **数据与备份互通：** 默认数据位于 `%LOCALAPPDATA%\Zeta`（可执行文件同级存在 `portable.flag` 时使用 `./data`）。`park.db` 与 `.parkbak`（`version: 1`）使用共享备份格式；跨端未知设置键原样保留，本机导出目录登记 `export_directories.json` 不进入备份。

## 测试与验证约束

- 所有单元测试、集成测试工程、冒烟脚本、截图及测试产物统一置于根目录 `test/windows/` 下，受根 `.gitignore` 的 `/test/` 规则保护，严禁跟踪或提交。
- 静态编译与单元测试通过不代替真实站点请求验证及 [Windows 设计准则](../design/WINDOWS.md#windows-界面验收边界) 规定的双组合场景（`1440×900` 标准桌面与 `800×720` 大字号分屏）真机运行验收。

## 图片反搜与请求取消

作品详情收到插件的原站确认请求后，用户可在独立无痕 WebView2 中打开声明域的 HTTPS 页面。首次详情只发出一个同源、无正文的 GET 或 HEAD 时，页面加载成功后可选择重新读取原内容。宿主只允许同一方法、同一地址再次请求一次。取消、注销或离开确认页会结束此次交互。

从发现页选择图片和服务后，WinUI 在内存中解码并重编码为不超过 1,800,000 字节的 PNG。点击开始反搜才调用所选插件。共享核心校验候选格式，展开时读取缓存候选或调用同一插件的续载方法。返回浏览器上传声明的服务需要单独的浏览器交互入口，当前 Windows 界面会提示该项限制。

每次插件调用为 HTTP 桥传入独立的调用标识。换图、换服务、取消或离开页面会撤销该次查询并丢弃晚到结果。清除某个源的会话会撤销该源在途的旧请求，其他源可以继续读取；Cookie 文件按变更顺序写入。

插件的 WebView2 控制器在创建时指定本站运行时专用的 InPrivate Profile，并在载入脚本前核对 Profile 身份。安装预览使用独立的 Profile。

## 视频播放

打开原生视频时，WebView2 从同一插件实例取出运行时清单和一次 `videos` 调用的返回值。Park.Native 把两者、站点标识、代理和系统信任根交给核心。核心校验授权域和请求头，选择线路，为系统播放器提供只在回环生效的会话地址。长 TS 点播按窗转封装为 fMP4。退出播放页会撤销回环地址并取消在途传输，画中画转交沿用原播放会话。

下载页可将当前下载目录复制为时间戳快照，保存到 Windows“下载”目录下的“仓鼠站下载”文件夹。复制会跳过重解析点，不导出账号、设置、Cookie、数据库或缓存。安装器卸载默认保留下载；用户勾选删除后才移除应用默认下载目录。

## 既有数据目录

WinUI 将既有数据目录的数据库路径交给 Park.Native。park-storage 在一个事务中把 Windows Schema 7 补齐到 Schema 10；原有下载目录、原始文件与设置沿用。离线漫画从下载任务的目录读取原页清单。左右方向键按本次阅读方向翻页。Page Up、Page Down 在分页模式切换前后页，在条漫中移动当前视口高度的 80%。恢复日志在载入设置和下载前处理，退出写盘失败保留运行时供重试。

桌面小说阅读器以原文 UTF-16 偏移恢复当前段落和行。单栏和双栏使用相同的章节进度，两个段落之间的空行计入偏移，界面缩进不计入。窗口恢复排版时保留原有进度，实际滚动结束后以首个仍可辨读的行中点选取锚点，避免把视口边缘只剩一线的上一段写回。无痕沿用书库的禁写约束。

站点作品卡片和单行列表共用标准 WinUI 按钮，以作品名作为辅助功能名称。键盘焦点和 Enter 走同一条详情导航路径，鼠标中键和快捷修饰键沿用标签页操作。

收藏的“最近阅读”按同一站点与作品的历史时间排序。收藏筛选从本地队列识别已完成的章节，卡片与筛选使用相同的下载状态。媒体类型、站点选择、列数和标记在应用筛选时保存。

收藏的列表和网格布局独立于历史布局。检查当前分类时，WinUI 只向有资格参与检查的分类成员请求详情。单部作品失败后可以重试，其他作品已发现的新章保留。共享书库事务同时登记新章和启用自动下载时的桌面章节任务，多窗口沿用同一把检查锁。手动检查全部收藏后才更新时间戳。

发现页“继续看”和从该页打开的完整历史共用当前分区、维度、媒体与兴趣范围。书库的历史入口可查看全部分类。站点列表只列出范围内有历史的站点。完整历史先按范围、站点及标题或作品编号关键词筛选，再按时间、站点和作品标识分页。应用筛选时从第一页开始，取消时保留原筛选与页码。读取失败时收起旧结果，重试沿用当前范围。

完整历史可切换列表与网格，沿用用户设置的列数并保留当前分页和顺序。历史支持跨页选择，确认删除时列出选中的作品。“清空历史”的确认框列出内容范围与站点，关键词只筛选显示的记录。两个删除入口均按来源、作品与确认前读到的历史时间删除。其他窗口在确认期间更新的记录，以及关联的收藏、章节进度与下载文件均保留。

发现页的“作品资料”列出已启用的 `metadataOnly` 插件。站内列表和搜索按源声明取数，只有资料搜索的站点使用 `metadataSearch`。选择结果后按源内 ID 调用 `metadataDetail`，展示原站返回的标题、编号、封面和资料字段。离开资料页会取消在途的详情读取。

漫画阅读设置可更改背景、页码、调暗和暖色。滤镜位于图像与阅读工具之间，原下载文件不受影响。阅读器在打开时读取已保存的设置，并在显示期间跟随同进程的设置变更。

首次设置的隐私页即时保存防截屏和封面模糊选项。开启防截屏后，当前窗口立即应用系统捕获保护，重新打开隐私页时继续使用已保存的值。
