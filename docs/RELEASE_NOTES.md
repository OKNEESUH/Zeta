## 中文

- 这是 Zeta 0.0.6 的新补丁版。

### 改进
- 优化 Windows 资源请求的超时和备用通道切换，翻页时显示加载反馈。
- 支持从浏览分区进入人工验证，完成后可重新读取原内容。

### 修复
- 修复分组列表被误判为空、筛选后空页中断翻页以及备用抓取返回错误分区的问题。
- 修复验证后页面未恢复及部分站点 Cookie 域匹配失败的问题。
- 修复外层首页只显示默认子分区内容，遗漏其他子分区可用资源的问题。
- 新增 SOOP 账号“关注直播”列表，登录后可浏览正在直播且符合本源标签范围的关注频道。

### 插件更新
- SOOP 直播 0.0.11：读取账号关注频道的直播状态和直播信息，并保留原有内容筛选。
- SOOP 录播 0.0.10：跳过有限数量的筛选空页并保留原站分页位置。

### 注意事项
- 此补丁保持版本号 0.0.6，请手动下载并安装最新补丁包。Windows 安装包和便携包均未签名，使用前请核对来源及 SHA-256。

## English

- This is a new patch build of Zeta 0.0.6.

### Improvements
- Improved Windows request timeouts and fallback switching, with loading feedback while fetching more results.
- Added access to interactive verification from browse feeds and rereading of the original content after verification.

### Fixes
- Fixed grouped lists being treated as empty, filtered pages interrupting pagination, and fallback results from the wrong feed.
- Fixed the page failing to return after verification and cookie domain matching for some sites.
- Fixed discovery shelves showing only the default feed and missing resources available in other feeds.
- Added a SOOP followed-live feed that loads live followed channels after sign-in while retaining the source's existing tag scope.

### Plugin updates
- SOOP Live 0.0.11: loads live status and stream details from the signed-in account's followed channels while retaining the existing content filter.
- SOOP Recordings 0.0.10: skips a bounded number of filtered empty pages while preserving the upstream pagination position.

### Notes
- The version remains 0.0.6. Download and install the new patch package manually. Windows packages are unsigned. Verify the source and SHA-256 before use.
