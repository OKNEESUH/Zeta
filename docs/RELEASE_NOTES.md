## 中文

- 这是 Zeta 0.0.6 的新补丁版。

### 改进
- 优化 Windows 资源请求的超时和备用通道切换，翻页时显示加载反馈。
- 支持从浏览分区进入人工验证，完成后可重新读取原内容。

### 修复
- 修复分组列表被误判为空、筛选后空页中断翻页以及备用抓取返回错误分区的问题。
- 修复验证后页面未恢复及部分站点 Cookie 域匹配失败的问题。
- 修复外层首页只显示默认子分区内容，遗漏其他子分区可用资源的问题。
- 修复 SOOP 关注直播状态字段类型变化时，在线关注频道被错误过滤为空的问题。
- 新增 SOOP 账号“关注直播”列表，登录后可浏览全部正在直播的关注频道。

### 插件更新
- SOOP 直播 0.0.14：识别不同类型的开播状态字段，显示并打开正在直播的关注频道。
- SOOP 录播 0.0.10：跳过有限数量的筛选空页并保留原站分页位置。
- 绅士漫画 0.0.12：同步插件脚本与官方清单版本。

### 注意事项
- 从 0.0.6+14 或更早版本升级时，请手动下载 Windows x64 安装程序。便携版用户请先备份数据。运行前请核对 SHA-256，文件名含 unsigned 表示未签名。

## English

- This is a new patch build of Zeta 0.0.6.

### Improvements
- Improved Windows request timeouts and fallback switching, with loading feedback while fetching more results.
- Added access to interactive verification from browse feeds and rereading of the original content after verification.

### Fixes
- Fixed grouped lists being treated as empty, filtered pages interrupting pagination, and fallback results from the wrong feed.
- Fixed the page failing to return after verification and cookie domain matching for some sites.
- Fixed discovery shelves showing only the default feed and missing resources available in other feeds.
- Fixed followed SOOP live channels being filtered out when the upstream live-status field uses a numeric or string value.
- Added a SOOP followed-live feed that loads and opens currently live followed channels across categories.

### Plugin updates
- SOOP Live 0.0.14: recognizes multiple live-status value types and loads currently live followed channels across categories.
- SOOP Recordings 0.0.10: skips a bounded number of filtered empty pages while preserving the upstream pagination position.
- WNACG 0.0.12: aligns the plugin script version with the official index.

### Notes
- To upgrade from 0.0.6+14 or earlier, download the Windows x64 installer manually. Back up portable data first. Verify SHA-256 before running the installer. A filename containing unsigned indicates an unsigned build.
