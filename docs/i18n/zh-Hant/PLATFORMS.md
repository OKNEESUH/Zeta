# 平台說明與安裝

從 [0.0.6+14](https://github.com/OKNEESUH/Zeta/releases/tag/v0.0.6%2B14) 的下一版起，Zeta 僅提供 Windows x64 安裝程式。請下載檔名含 `windows-x64-setup` 的 `.exe`。舊版使用者首次升級需手動安裝。

請在執行前核對發行說明中的 SHA-256。0.0.6+14 請使用同名的 `.sha256` 檔案。檔名含 `unsigned` 表示尚未簽署。

```powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
```

安裝版預設將資料儲存在 `%LOCALAPPDATA%\Zeta`。從可攜版轉換前請先備份 `data` 資料夾。

[程式碼簽章政策](../../../CODE_SIGNING.md)
