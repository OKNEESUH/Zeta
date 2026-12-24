## 中文

### 改进
- PimpBunny 详情页现在会读取创作者与上传者信息，并默认优先显示标题或作者匹配的搜索结果；原站相关结果仍可手动选择。
- 修复 PimpBunny 视频列表把分页链接显示成作品卡片的问题，并保留“加载更多”入口。
- 发现页调整了标题区、工具入口与筛选布局，小窗口下筛选仍可横向浏览。
- 修复 Windows 安装后桌面和开始菜单快捷方式仍显示旧应用图标的问题。快捷方式现在直接引用本次构建专属的新版图标。
- 改进 PimpBunny 视频下载回退：站点拒绝直接请求时，会尝试通过浏览器播放器获取所选清晰度，并校验完整 MP4 文件。真实站点下载仍需按具体视频与登录状态验证。
- 应用界面、安装向导和发布标题改用“仓鼠站 v0.0.7”，原有安装身份与本地数据保持兼容。
- 发现页将内容范围和媒体类型改为可直接点选的胶囊筛选，首页采用蓝色强调色与更清晰的视频社区式信息层级。
- 视频封面按原站提供的比例显示，缺少比例时采用横版比例，减少卡片中的空白区域。
- 重写项目首页说明，补充下载校验、升级方式、站点能力和隐私提示。

### 注意
- Windows 安装包文件名继续沿用 Zeta- 前缀，以便已安装版本通过应用内更新识别新安装器。

## English

### Improvements
- PimpBunny details now show creator and uploader information, and search defaults to title or creator matches while keeping site-related results available as an option.
- Fixed PimpBunny video listings showing page navigation links as video cards, while retaining the load-more action.
- Refined the Discover page header, tool shortcuts and filters; filters remain horizontally accessible in narrow windows.
- Fixed Windows desktop and Start menu shortcuts continuing to show the old app icon after installation. Shortcuts now reference an icon file unique to the current build.
- Improved the PimpBunny video download fallback: when the site rejects direct requests, it attempts to use the browser player for the selected quality and validate the complete MP4 file. Real-site downloads still depend on the specific video and login state.
- The app interface, installer and release title now use the Cangshu Station brand while preserving the existing installation identity and local data.
- Replaced the Discover page's content and media dropdowns with directly selectable chips, and refreshed the blue-accented video-community browsing layout.
- Work cards now respect the source cover aspect ratio and use a landscape fallback for videos, reducing blank space.
- Rewrote the project README with clearer download checks, upgrade guidance, source capabilities and privacy notes.

### Notes
- The Windows installer filename keeps the Zeta- prefix so existing installations can identify updates through the in-app updater.
