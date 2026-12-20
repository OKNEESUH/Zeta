[简体中文](../../../README.md) · [繁體中文](README.md) · [日本語](../ja/README.md) · [한국어](../ko/README.md) · [English](../en/README.md) · [Español](../es/README.md) · [Русский](../ru/README.md) · [العربية](../ar/README.md)

<p align="center"><img src="../../images/banner.svg" alt="Zeta · 18+" width="100%"></p>

<h1 align="center">Zeta</h1>

<p align="center"><strong>面向 Windows 的成人內容聚合用戶端</strong><br>一個入口，聚合瀏覽、檢索、觀看、收藏與離線下載。</p>

<p align="center">本子 · 裏番 · JAV · 成人影片 · 寫真美圖 · 短影片 · AI 短劇<br>小說 · 音聲 · 遊戲 · 吃瓜</p>

<p align="center">
  <a href="https://github.com/OKNEESUH/Zeta/releases/latest"><img src="https://img.shields.io/github/v/release/OKNEESUH/Zeta?label=release&amp;color=C96442" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/platform-Windows%20x64-0078D4" alt="Windows x64">
  <img src="https://img.shields.io/badge/license-AGPL--3.0-C96442" alt="AGPL-3.0">
  <img src="https://img.shields.io/badge/18%2B-Adults%20only-C96442" alt="18+">
</p>

<p align="center"><a href="#download">下載與安裝</a> · <a href="#features">功能</a> · <a href="SITES.md">支援的站點</a> · <a href="#privacy">隱私與聲明</a> · <a href="https://github.com/OKNEESUH/Zeta/issues">回報問題</a></p>

> **18+ 僅限成年人。** 請遵守當地法律，僅在允許的地區使用。內容來自第三方站點與內容源；Zeta 不託管、不儲存原站內容。

Zeta 把分散在多個站點的內容整理到同一個 Windows 用戶端裡。你可以依分類瀏覽站點書架，也可以直接搜尋；開啟作品後，閱讀、播放、收藏與下載都能在應用程式內完成。

<a id="download"></a>

## 下載與安裝

**[下載最新版本](https://github.com/OKNEESUH/Zeta/releases/latest)**

0.0.6 補丁構建提供 Windows x64 與 ARM64 版本。表中以 x64 檔名為例，請在發布頁面選擇對應架構。套件均未簽署。

| 資產 | 說明 |
| --- | --- |
| `Zeta-0.0.6-10-windows-x64-setup-unsigned.exe` | 安裝程式：依精靈指示安裝，可同時安裝隨包提供的 Brave 瀏覽器 |
| `Zeta-0.0.6-10-windows-x64-setup-unsigned.exe.sha256` | 安裝程式的 SHA-256 校驗檔案 |
| `Zeta-0.0.6-10-windows-x64-portable-unsigned.zip` | 可攜版：解壓縮到任意目錄後執行 `Zeta.exe` |
| `Zeta-0.0.6-10-windows-x64-portable-unsigned.zip.sha256` | 可攜版的 SHA-256 校驗檔案 |

安裝版預設將個人資料儲存在 `%LOCALAPPDATA%\Zeta`；可攜版的資料位於解壓縮目錄下的 `data` 資料夾，移動或備份時請一併保留。

下載後請用對應的 `.sha256` 檔案核對完整性。以可攜版為例：

```powershell
Get-FileHash .\Zeta-0.0.6-10-windows-x64-portable-unsigned.zip -Algorithm SHA256
Get-Content .\Zeta-0.0.6-10-windows-x64-portable-unsigned.zip.sha256
```

兩處的雜湊值一致（不區分大小寫）即通過校驗。目前資產未經程式碼簽章，Windows SmartScreen 可能在首次執行時提示未知發佈者；如對檔案來源或完整性有疑問，請勿執行。[平台說明](PLATFORMS.md) · [程式碼簽章政策](../../../CODE_SIGNING.md)

<a id="features"></a>

## 功能

| 功能 | 你能做什麼 |
| --- | --- |
| 探索與搜尋 | 依內容分類瀏覽站點書架，使用站點提供的篩選與聯動選項；跨站搜尋作品、標籤、連結或番號，貼上連結直達作品。 |
| 作者與角色署名 | 在作品卡片、清單、詳情頁與播放頁查看原站提供的作者、上傳者、角色與系列；上傳者不會冒充作者，缺失資訊會標明「原站未標註」。 |
| 閱讀 | 漫畫支援捲動、翻頁與雙頁閱讀；小說支援閱讀與朗讀；吃瓜內容支援圖文與影片。 |
| 觀看 | 影片選集、續播與劇場寬螢幕；播放頁下方提供標籤與相關推薦；播放器內可直接依線路下載。 |
| 收藏與追更 | 整理收藏、保留閱讀進度、檢查新章節，並訂閱標籤更新。 |
| 離線下載 | 下載漫畫、影片、音聲與遊戲資源，檔案以作品標題命名；漫畫支援 CBZ 匯入匯出，已完成章節可匯出 PDF。 |
| 排行榜與以圖搜作品 | 瀏覽本子、裏番與 JAV 排行榜；用手邊的圖片尋找作品線索。 |
| 作品資料與原站互動 | 瀏覽、搜尋與篩選作品資料；在支援的站點查看評論、回覆與圖片。 |
| 翻譯與過濾 | 翻譯標題、簡介、標籤、評論、正文與搜尋詞；可下載標籤詞庫，目前語言詞包優先，並可依標籤封鎖不想看的內容。 |
| 隱私與備份 | 應用程式鎖、無痕瀏覽、封面模糊與安全畫面（防截圖）；備份並還原收藏、進度、訂閱與設定。 |
| 軟體更新 | 在設定頁一鍵檢查更新，有新版本時顯示紅點；校驗 `.sha256` 後啟動安裝，只替換程式檔案，不改動已下載的內容與個人資料。 |

## 快速上手

1. 開啟「探索」，選擇內容分類瀏覽站點書架，或直接用頂部搜尋框尋找作品、標籤、連結與番號。
2. 點開作品開始閱讀或播放；在詳情頁或播放器右側加入「收藏」或「下載」。
3. 在「探索 → 歷史 → 查看全部」找回最近瀏覽；在「收藏」頁點「檢查全部更新」查看新章節。
4. 在「設定 → 軟體更新」檢查並安裝新版本。

需要登入或代理的站點，可在「站點管理」與「設定 → 網路設定」中設定；部分站點提供「前往驗證」按鈕，透過瀏覽器完成人機驗證。

## 支援的站點與服務

[查看完整站點清單、排行榜與以圖反搜服務](SITES.md)

站點能力因來源而異：搜尋、篩選、評論、訂閱、播放與下載等以應用程式內實際顯示為準；原站介面調整後，可能需要更新 Zeta 或對應的站點源。

**第三方外掛**由各自的作者獨立發布與維護。安裝或更新前，請自行判斷其安全性。

<a id="privacy"></a>

## 隱私與使用須知

- **資料留在本機。** Zeta 不收集、不上傳遙測或使用資料，不含廣告、統計或當機回報 SDK。歷史、收藏、進度、訂閱、篩選與設定保存在本機；站點 Cookie 與金鑰使用 Windows DPAPI 加密，僅目前 Windows 使用者可解密。
- **聯網範圍由你決定。** 只有在你瀏覽或搜尋站點、下載內容、啟用翻譯後請求 Google 翻譯、手動發起圖片反搜、檢查訂閱或更新等情境，應用程式才會存取相應服務。詳見[隱私權政策](../../../PRIVACY.md)。
- **第三方內容與可用性。** 作品與內容歸原權利人及原站所有；Zeta 不代表第三方站點，也不保證其內容或服務持續可用。
- **合法使用。** 僅限已滿 18 週歲的成年人，請確認並遵守所在地法律。備份檔案可能包含站點登入資訊，請妥善保管。

## 回饋與授權

- 問題與建議：[GitHub Issues](https://github.com/OKNEESUH/Zeta/issues)
- 原始碼授權：[AGPL-3.0](../../../LICENSE)
- 更多文件：[第三方聲明](../../licenses/README.md) · [平台說明](PLATFORMS.md) · [隱私權政策](../../../PRIVACY.md) · [程式碼簽章政策](../../../CODE_SIGNING.md)
