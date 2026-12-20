# 平台說明與安裝

0.0.6 補丁構建提供 Windows x64 與 ARM64 版本。表中以 x64 檔名為例，請在發布頁面選擇對應架構。套件均未簽署。

| 資產 | 說明 |
| --- | --- |
| `Zeta-0.0.6-10-windows-x64-setup-unsigned.exe` | 安裝程式，依提示安裝，可同時安裝隨包內建的 Brave 瀏覽器 |
| `Zeta-0.0.6-10-windows-x64-setup-unsigned.exe.sha256` | 安裝程式的 SHA-256 校驗檔案 |
| `Zeta-0.0.6-10-windows-x64-portable-unsigned.zip` | 可攜版，解壓縮到任意目錄後執行 `Zeta.exe` |
| `Zeta-0.0.6-10-windows-x64-portable-unsigned.zip.sha256` | 可攜版的 SHA-256 校驗檔案 |

使用前請以對應的 `.sha256` 檔案核對下載檔案的 SHA-256。目前資產未經程式碼簽署，Windows SmartScreen 可能在首次啟動時提示；簽署流程見[程式碼簽章政策](../../../CODE_SIGNING.md)。
