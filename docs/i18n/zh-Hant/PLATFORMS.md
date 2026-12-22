# 平台說明與安裝

[返回首頁](../../../README.md) · [下載最新版](https://github.com/OKNEESUH/Zeta/releases/latest)

## Windows x64 安裝程式

Cangshu Station v0.0.7 提供 Windows x64 安裝程式。請下載檔名包含 `windows-x64-setup` 的 `.exe`，執行前核對 SHA-256。應用程式與安裝程式顯示 Cangshu Station，安裝與資料路徑仍保留 `Zeta` 名稱，以維持升級相容性。

已安裝 0.0.7+19 的使用者可以從應用程式內更新。為讓更新器辨識，安裝程式檔名保留 `Zeta-` 前綴。更早版本若找不到安裝程式，請手動下載。0.0.6+14 仍保留 ARM64 與可攜版；之後的新版本僅提供 Windows x64 安裝程式。

## 校驗與簽章

在下載資料夾開啟 PowerShell，將以下結果與發行說明中的 SHA-256 核對：

~~~powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
~~~

校驗值有助於發現檔案損壞或遭替換，但無法證明發行者身分。檔名含 `unsigned` 表示安裝程式未簽章。來源不明或校驗失敗時請勿執行。

[程式碼簽章政策](../../../CODE_SIGNING.md)
