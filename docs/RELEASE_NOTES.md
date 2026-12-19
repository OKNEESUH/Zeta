## 中文

- 这是 Zeta 0.0.6 的新补丁版。

### 改进

- 资源获取恢复为 0.0.6 之前的方式：需要浏览器的站点直接使用浏览器，其余站点优先使用 Zeta 内置抓取，遇到拦截、请求失败或空页面时再回退到浏览器。设置页不再提供单独的“资源获取方式”选项。
- 现在可以随时切换“浏览器启动方式”。选择“正常启动”或“无痕启动”后会自动保存设置并重启 Zeta，让新的启动方式立即生效。

### 修复

- 完善正常启动模式下的退出清理：关闭 Zeta 时清理浏览器缓存、浏览历史、会话记录、网站图标等残留，同时保留登录 Cookie 和站点登录状态。
- 修复浏览器通道启动失败后，本次运行期间不再重试浏览器的问题；切换启动方式时如果自动重启失败，会恢复原来的启动方式并在设置页提示。

## English

- This is a new patch build of Zeta 0.0.6.

### Improvements

- Resource fetching now follows the behavior from before 0.0.6: sites that require a browser use it directly, while other sites try Zeta's built-in fetcher first and fall back to the browser when blocked, when a request fails, or when an empty page is returned. The separate Resource fetching option has been removed from Settings.
- Browser launch mode can now be switched at any time. Choosing Normal launch or Incognito launch saves the setting and automatically restarts Zeta so the new mode takes effect immediately.

### Fixes

- Improved cleanup when exiting Normal launch mode: browser cache, browsing history, session data, site icons, and other leftovers are now removed when Zeta closes, while sign-in cookies and site login state are preserved.
- Fixed the browser channel not being retried for the rest of the session after it failed to start. If an automatic restart fails while switching launch modes, the previous launch mode is restored and a message is shown in Settings.
