## 中文

### 改进
- 修复多个分区的分页续载：Eporner 分类会继续请求当前分类的下一页；每日大赛、黑料网和五一吃瓜会从分页标记判断是否还有内容，并在浏览器回退时避免重复请求第一页。
- 移除 WNACG 中已失效的两个分类入口，保留的分类均能正常返回列表资源。
- PimpBunny 详情页现在会读取创作者与上传者信息，并默认优先显示标题或作者匹配的搜索结果；原站相关结果仍可手动选择。
- 修复 PimpBunny 视频列表把分页链接显示成作品卡片的问题，并保留“加载更多”入口。
- 发现页调整了标题区、工具入口与筛选布局，小窗口下筛选仍可横向浏览。
- 修复 Windows 安装后桌面和开始菜单快捷方式仍显示旧应用图标的问题。快捷方式现在直接引用本次构建专属的新版图标。
- 改进 PimpBunny 视频下载回退：站点拒绝直接请求时，会尝试通过浏览器播放器获取所选清晰度，并校验完整 MP4 文件。真实站点下载仍需按具体视频与登录状态验证。
- 应用界面、安装向导和发布标题改用“仓鼠站 v0.0.7”，原有安装身份与本地数据保持兼容。
- 发现页将内容范围和媒体类型改为可直接点选的胶囊筛选，首页采用蓝色强调色与更清晰的视频社区式信息层级。
- 视频封面按原站提供的比例显示，缺少比例时采用横版比例，减少卡片中的空白区域。
- 重写项目首页说明，补充下载校验、升级方式、站点能力和隐私提示。
- 修复 SOOP 标签筛选后的分页续载，改进黑料网与每日大赛的详情解析和浏览器回退，并让视频下载错误保留实际 HTTP 状态。
- 更新 SpankBang 年龄确认门识别与卡片解析；从来源目录移除 91 视频。
- 站点设置新增“检查全部站点”和“检查并更新官方源”：检查默认列表页并区分登录、验证、访问受限与空列表；官方更新仅接受固定提交地址、校验 SHA-256 和沙箱清单后切换。
- 修复多个来源的重复详情请求，并继续排查站点返回的单条媒体 403；站点列表检查不等于图片或视频完整下载验证。

### 注意
- Windows 安装包文件名继续沿用 Zeta- 前缀，以便已安装版本通过应用内更新识别新安装器。

## English

### Improvements
- Fixed pagination across several sources: Eporner category feeds now continue within the selected category, while Meiridasai, Heiliao and 51CG detect continuation markers and avoid replaying page one in browser fallback.
- Removed two unavailable WNACG category entries; the remaining categories return listing items.
- PimpBunny details now show creator and uploader information, and search defaults to title or creator matches while keeping site-related results available as an option.
- Fixed PimpBunny video listings showing page navigation links as video cards, while retaining the load-more action.
- Refined the Discover page header, tool shortcuts and filters; filters remain horizontally accessible in narrow windows.
- Fixed Windows desktop and Start menu shortcuts continuing to show the old app icon after installation. Shortcuts now reference an icon file unique to the current build.
- Improved the PimpBunny video download fallback: when the site rejects direct requests, it attempts to use the browser player for the selected quality and validate the complete MP4 file. Real-site downloads still depend on the specific video and login state.
- The app interface, installer and release title now use the Cangshu Station brand while preserving the existing installation identity and local data.
- Replaced the Discover page's content and media dropdowns with directly selectable chips, and refreshed the blue-accented video-community browsing layout.
- Work cards now respect the source cover aspect ratio and use a landscape fallback for videos, reducing blank space.
- Rewrote the project README with clearer download checks, upgrade guidance, source capabilities and privacy notes.
- Fixed pagination after SOOP tag filtering, improved detail parsing and browser fallback for Heiliao and Meiridasai, and preserved the actual HTTP status in video download errors.
- Updated SpankBang age-gate and card detection, and removed the 91 Video source from the catalog.
- Added source maintenance actions to check default listing pages and validate newer official source scripts by immutable commit URL, SHA-256 and sandbox manifest before activation.
- Reduced duplicate detail requests for several sources. Some individual media URLs can still be denied by their host; a listing check does not certify complete image or video downloads.

### Notes
- The Windows installer filename keeps the Zeta- prefix so existing installations can identify updates through the in-app updater.
