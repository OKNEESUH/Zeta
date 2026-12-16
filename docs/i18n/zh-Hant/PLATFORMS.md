# 平台與安裝

Zeta 提供 Windows、Android、iOS 與 Web 用戶端，各端功能與體驗以實際版本為準，macOS 原生用戶端仍在開發中。

<a id="android"></a>

## Android 手機

Android 7.0 以上可安裝 APK，多數手機選 `arm64-v8a`。

## Android 平板

與手機共用 APK，依裝置架構選擇即可。平板的大螢幕配置和操作方式仍在驗證中。

<a id="ios"></a>

## iPhone

需要 iOS 15 或以上版本。安裝前必須簽署 IPA；標示 `unsigned` 的檔案需要重新簽署。能否安裝取決於描述檔。覆蓋更新時請沿用原有的 Bundle ID 與簽署身分，以保留資料與鑰匙圈存取權。無法在 App 內直接安裝更新。

iOS 可能暫停背景下載、錄製及翻譯，長時間任務請保持前景。訂閱檢查由系統排程，強制結束 App 後可能停止。離線 HLS 保留播放清單與分段。HTML 遊戲需 iOS 17 以上才能隔離存檔，不支援 Flash；跨來源框架可能收不到虛擬按鍵。App 鎖會遮蔽切換器預覽；無法全面阻擋截圖、用音量鍵翻頁或手動選擇更新率。部分站點驗證無法在 iOS 完成，播放與下載取決於系統支援的格式。

## iPad

iPadOS 15 以上可試用，與 iPhone 共用 IPA。簽署方式、背景工作與媒體格式限制見 [iPhone 一節](#ios)。

## macOS

macOS 12 及以上可試用通用 ZIP，支援 Apple 晶片與 Intel。體驗套件採用臨時簽署，尚未通過 Apple 公證。

## Windows

Windows 提供 x64 與 ARM64 安裝程式及可攜式 ZIP。 可攜版 ZIP 解壓縮後即可執行。正式發布產物使用 SignPath.io 的開源簽章（憑證由 SignPath Foundation 提供），可用 Authenticode 驗證；標示 `unsigned` 的檔案未經簽署，僅供測試。簽章說明見[程式碼簽章政策](../../../CODE_SIGNING.md)。Windows 備份包含閱讀標註、酒館資源及對話。站點登入狀態可選，還原後請核對原文位置與對話，保留原始檔案。

## Web

可[自行架設](../../../clients/web/DEPLOYMENT.md)，每個執行個體供一人使用，遠端存取需要 HTTPS 與存取憑證。各平台不會自動同步。 Web 支援 JSON 和 `.parkbak`。與 Android 交換 .parkbak 時可移轉收藏、進度、歷史、標註、訂閱目標、酒館資源和會話、共用設定及選取的站點憑證。請核對報告中的平台專用項目。匯入後請核對收藏與進度，並另外保存已下載的媒體。
