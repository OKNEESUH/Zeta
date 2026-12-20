# 対応プラットフォームとインストール

Zeta は [0.0.6+14](https://github.com/OKNEESUH/Zeta/releases/tag/v0.0.6%2B14) の次のリリースから Windows x64 用インストーラーのみを配布します。ファイル名に `windows-x64-setup` を含む `.exe` をダウンロードしてください。旧版からの初回更新は手動で行います。

実行前にリリースノートの SHA-256 と照合してください。0.0.6+14 では同名の `.sha256` ファイルを使用します。ファイル名に `unsigned` がある場合は未署名です。

```powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
```

既定の保存先は `%LOCALAPPDATA%\Zeta` です。ポータブル版から移行する前に `data` フォルダーをバックアップしてください。

[コード署名ポリシー](../../../CODE_SIGNING.md)
