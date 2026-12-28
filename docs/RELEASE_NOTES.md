## 中文

### 改进
- CamWhoresBay 播放线路改用作品详情页 Referer；原生媒体请求错误保留 HTTP 状态码，便于定位仍失败的线路。
- 站点、子分区、站内搜索和标签结果改为手动分页；滚动时不会自动请求下一页。
- “加载更多/重试”按钮固定在顶部标签栏旁，并在结果列表末尾保留按钮。
- 可分页站点在首屏后保留手动加载入口，即使首屏误报末页也能继续探测；确认空页后才隐藏按钮。
- PixiBB 精选推荐耗尽后会续接站点分页列表，“加载更多”会继续带回新的图集。
- CosplayTele 首页精选耗尽后会续接最新图集，“加载更多”会继续返回新内容。
- 修复每日大赛官网更换线路域名后列表和详情资源无法加载的问题。
- 官方线路返回 403 时，改为逐条验证备用线路的目标页面；所有线路都拒绝时仍显示访问受限。
- 翻页遇到临时网络故障会自动重试，遇到限流会延长等待时间。重试失败后可在原列表继续操作。
- 修复每日大赛、黑料网和五一吃瓜部分卡片从浏览器加载后无法打开视频的问题。XloveCam 遇到没有可显示房间的页面时停止续载。
- 站点管理已移除 MyFans 和七个小说站点，保留已下载的文件。
- 修复多个分区的分页续载：Eporner 分类会继续请求当前分类的下一页；每日大赛、黑料网和五一吃瓜会从分页标记判断是否还有内容，并在浏览器回退时避免重复请求第一页。
- 移除 WNACG 中已失效的两个分类入口，保留的分类均能正常返回列表资源。
- PimpBunny 详情页现在会读取创作者与上传者信息，并默认优先显示标题或作者匹配的搜索结果；原站相关结果仍可手动选择。
- 修复 PimpBunny 视频列表把分页链接显示成作品卡片的问题，并保留“加载更多”入口。
- 发现页调整了标题区、工具入口与筛选布局，小窗口下筛选仍可横向浏览。
- 修复 Windows 安装后桌面和开始菜单快捷方式仍显示旧应用图标的问题。快捷方式现在直接引用本次构建专属的新版图标。
- 改进 PimpBunny 视频下载回退：站点拒绝直接请求时，会尝试通过浏览器播放器获取所选清晰度，并校验完整 MP4 文件。真实站点下载仍需按具体视频与登录状态验证。
- 应用界面、安装向导和发布标题改用“仓鼠站 v0.0.8”，原有安装身份与本地数据保持兼容。
- 发现页将内容范围和媒体类型改为可直接点选的胶囊筛选，首页采用蓝色强调色与更清晰的视频社区式信息层级。
- 视频封面按原站提供的比例显示，缺少比例时采用横版比例，减少卡片中的空白区域。
- 重写项目首页说明，补充下载校验、升级方式、站点能力和隐私提示。
- 修复 SOOP 标签筛选后的分页续载，改进黑料网与每日大赛的详情解析和浏览器回退，并让视频下载错误保留实际 HTTP 状态。
- 更新 SpankBang 年龄确认门识别与卡片解析；从来源目录移除 91 视频。
- 浏览器现在会识别明确的年龄确认门，并在应用已确认用户年满 18 周岁后自动勾选并进入；未确认时仍可在可见浏览器中手动处理。验证后的 Cookie 会带入播放请求，播放诊断也会区分网络、HTTP 拒绝和 Range 响应问题。
- 站点设置新增“检查全部站点”和“检查并更新官方源”：一键检查会从每个站点的默认列表抽取一项，验证详情并实际获取一张图片或读取视频首段；首项失败时会依次用完整标题和短关键词搜索匹配内容再试。登录、验证、空列表、资源受限和仅封面可用会分别显示。它是抽样检查，不代表该站全部内容都可下载。官方源更新仅接受固定提交地址、校验 SHA-256 和沙箱清单后切换。
- 修复多个来源的重复详情请求，并继续排查站点返回的单条媒体 403。

### 注意
- 本次为 Windows x64 更新，安装包未签名。已安装旧版本的用户请下载并覆盖安装。
- 安装包文件名和发布标签采用 v0.0.8；内部构建号只用于应用内更新排序。

## English

### Improvements
- CamWhoresBay playback now sends the work detail page as its Referer. Native media errors retain the HTTP status code for diagnosing any remaining failure.
- Site feeds, subcategories, site search and tag results now use manual pagination; scrolling does not request another page.
- The load-more/retry action stays beside the feed tabs and also appears at the end of the results.
- Paginated sources keep a manual next-page probe after the first page even when it incorrectly reports the end; the action is hidden after an empty-page probe.
- After PixiBB's finite curated recommendations end, the feed continues with paginated gallery posts so load more returns new galleries.
- After CosplayTele's finite homepage picks end, the feed continues with paginated latest galleries.
- Fixed Meiridasai listing and detail resource requests after the site rotated its official mirror domains.
- When an official mirror returns 403, the app now checks the requested page on other official mirrors; if all refuse, it reports the restriction.
- Pagination retries temporary network errors and waits longer when rate limited. If retries fail, you can retry from the current list.
- Fixed video links on some MRDS, Heiliao and 51CG cards loaded through the browser fallback. XloveCam stops pagination when a page has no public rooms to show.
- Removed MyFans and seven novel sources from site management. Existing downloads are preserved.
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
- The browser now detects explicit age-confirmation gates and automatically checks and enters after the user confirms they are an adult in the app; otherwise, the visible browser remains available for manual handling. Verified cookies carry into playback requests, and playback diagnostics distinguish network, HTTP denial and Range response failures.
- Added source maintenance actions: the one-click check samples one item from each default feed, opens its detail page and fetches an image or reads the first video segment. If that item fails, it searches by the full title and then shorter keywords before retrying matching results. Login, verification, empty feeds, restricted media and cover-only access are reported separately. This sample check does not guarantee every item on a site can be downloaded. Official source updates require a fixed commit URL, SHA-256 validation and a sandboxed manifest before activation.
- Reduced duplicate detail requests for several sources. Some individual media URLs can still be denied by their host.

### Notes
- This is an unsigned Windows x64 update. If you have an older version installed, download and run the installer.
- The release tag and installer filename use v0.0.8; the internal build number is used only for in-app update ordering.
