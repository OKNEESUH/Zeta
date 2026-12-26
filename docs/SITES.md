[简体中文](SITES.md) · [繁體中文](i18n/zh-Hant/SITES.md) · [English](i18n/en/SITES.md) · [日本語](i18n/ja/SITES.md) · [한국어](i18n/ko/SITES.md) · [Español](i18n/es/SITES.md) · [Русский](i18n/ru/SITES.md) · [العربية](i18n/ar/SITES.md)

# 支持的站点与服务

[返回项目首页](../README.md)

> **18+** 仅限成年人在当地法律允许的范围内使用。内容来自第三方站点；Zeta 不托管原站内容。

不同站点提供的阅读、播放、评论、订阅和下载能力各不相同，以应用内实际显示为准。站点更新可能要求先升级应用。

站点设置提供「检查全部站点」，它检查每个启用站点的默认列表第一页，并标记登录/验证、访问限制、空列表和错误；它不会验证每个子分区或媒体文件。另可手动运行「检查并更新官方源」，应用只会启用通过固定提交地址、SHA-256 与沙箱清单校验的较新官方插件。

官方撤回的插件会在检查更新时提示确认删除，清理其设置、登录状态和持久化文件，保留已下载内容；个人插件不受影响。

站内搜索和目录筛选可以分别记住。打开「记住筛选项」并应用后，再次进入同一站点搜索或栏目会恢复这些条件。日期范围包含首尾两天，仅显示有可识别日期的作品。鲲 Galgame 支持按资源平台、语言筛选搜索结果。E-Hentai 支持按最低评分筛选（0–5 星）。

在 E-Hentai、nhentai、禁漫天堂和绅士漫画的作品详情中，点「多选标签」，选中至少两个标签再搜索，即可查找同时带有这些标签的作品。禁漫天堂仅支持组合普通标签。

在站点设置中，可以为插件发往该站点的 HTTPS 请求指定 User-Agent 和请求头。请求头使用 JSON 对象，例如 `{"Accept-Language":"zh-CN"}`。手动导入 Cookie 时输入 `name=value; theme=dark`，保存后会合并到本站首页主机（若首页是外部导航页，则使用插件声明的原站主机）的 Cookie 中，同名且路径为 `/` 的条目会更新。含有请求凭据或 Cookie 的未加密备份请妥善保管。

## 支持的站点

| 分类 | 站点 / 服务 |
| --- | --- |
| 音声 | Hentai ASMR · ASMRHoney · Literotica Audio · ASMR Gay · ASMR Moon · EroASMR · JASMR |
| 吃瓜 | 每日大赛 · 黑料网 · 51吃瓜网 |
| 三次元美图 | PixiBB · 秀人网 · PornPics · CosplayTele · NudeCosplay |
| 二次元美图 | Danbooru · yande.re · Gelbooru |
| 本子 / 漫画 | E-Hentai · 禁漫天堂 · nhentai · 绅士漫画 · 哔咔漫画 |
| 里番 | Hanime1 · Hanime.tv · Rule34Video · Iwara · HentaiHaven |
| JAV | MissAV · JableTV · 123AV · SupJav |
| 成人视频 | Pornhub · XVideos · xHamster · PimpBunny · SpankBang · Eporner · Thumbzilla · iXXX · TubeSafari · 肉视频 |
| 短视频 | Tik.porn · Fyptt · SOOP 短视频 · Pornhub Shorties · SWAG 短视频 · PopkonTV 短视频 · RedGifs |
| AI 短剧 | 黄豆短剧 · 91短剧 · 黄果短剧 · 肉视频短剧 |
| 录播 | KoreanBJ.club 录播 · SOOP 录播 · PopkonTV 录播 · CamwhoresBay 亚洲录播 |
| 直播 | Stripchat 亚洲直播 · CAM4 · SOOP · XloveCam · Chaturbate · SinParty |
| 创作社区 | Pixiv · 红迪 · 推特（X） · myfans.jp · 电报 |
| 小说 | 禁忌书屋 · 色文网 · CA情色小说 · 69成人小说网 · Literotica · Lush Stories · StoriesOnline |
| 游戏资源 | 鲲 Galgame · GalgameX · 次元茶馆 |

Chaturbate 支持按直播分类浏览、搜索房间和标签，并播放原站开放的公开直播。


目录式音声在列表和搜索中使用作品卡片，无封面时显示耳机图标；打开目录后按层级浏览。多曲作品可选择拼接播放，跳转到曲目时才加载音频与字幕；各曲时长都已知后显示总时间轴，曲目之间可能短暂缓冲。

ASMRHoney 支持视频合集、嵌套合集及图片附件。

移动端获取游戏资源后，会弹窗显示链接、提取码和解压密码（如有），支持分别复制或复制全部，方便转到电脑下载；直链资源也可另行选择在本机下载。

音声支持整部作品、单个文件夹或文件下载，并保存相关字幕；短视频、订阅帖子和吃瓜文章可保存正文及来源允许访问的图片、音视频。下载内容从「下载」离线打开，文件缺失会提示，不会自动联网补取。只有公开预览的内容仍只保存预览。音画分离的 HLS 会完整保存两路媒体，导出时打包为 ZIP，需一并保留包内文件。 未完成的视频任务可在下载页重新选择线路，已完成分集会保留。

PimpBunny 支持站内搜索、播放及下载原站播放器提供的可用视频。原站未提供媒体地址时无法下载。

PimpBunny 支持按分类和标签浏览，按最新、观看量或评分排序。搜索默认匹配标题和作者中的全部词语，也可切换为原站相关结果。

## 排行榜

| 分类 | 站点 / 服务 |
| --- | --- |
| 市场榜 | FANZA、MGStage、FC2、天然むすめ、パコパコママ、Caribbeancom、一本道、DLsite、Toranoana |
| 站点榜 | E-Hentai、JM、nhentai、WNACG、Hanime1、MissAV、JableTV、SupJav、JavMenu |

## 图片反搜

| 分类 | 站点 / 服务 |
| --- | --- |
| 图片反搜 | 谷歌智能镜头 · Yandex · 百度 · trace.moe · AnimeTrace · IQDB · E-Hentai · AVScan |

点击搜索后，所选图片才会上传到对应反搜服务。识别结果为候选，需要自行核对。

## 作品资料与磁链

| 服务 | 能力 |
| --- | --- |
| JavBus · JavDB | 作品资料、预览图、磁链 |

打开相应分类页，选择「搜索作品资料」，即可搜索该分类的榜单来源及 JavBus、JavDB 等资料站点。市场资料站点提供站内搜索、筛选与详情。无码厂商按站点区分作品，公开目录搜索可能较慢。排行榜详情默认「源站优先」，也可单选其他资料站点；搜索站点可选全部、域首选项或单个站点。JAV 详情提供复制番号、复制磁链与打开磁链。 详情站点和搜索站点在排行榜右上角的配置中选择，与榜单内容筛选分开。 FC2 原站搜索与详情可能要求登录。

仅展示来源提供的信息，不保证每部作品都有预览图或磁链。磁链需要支持磁链的外部应用处理；本应用不直接下载种子内容。JavBus 可能需要 VPN 或代理，并可能要求在应用内完成地区年龄验证。

可在详情页切换 JavBus / JavDB；来源提供评分时一并显示。
