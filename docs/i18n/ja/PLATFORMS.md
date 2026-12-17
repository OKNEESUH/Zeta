# 対応プラットフォームとインストール

Zeta は現在 Windows x64 クライアントのみを提供しています。最新リリース（v0.0.5）には、次の 4 つの未署名アセットが含まれています。

| アセット | 説明 |
| --- | --- |
| `Zeta-0.0.5-5-windows-x64-setup-unsigned.exe` | インストーラー。指示に従ってインストールし、同梱の Brave ブラウザも同時にインストールできます |
| `Zeta-0.0.5-5-windows-x64-setup-unsigned.exe.sha256` | インストーラーの SHA-256 チェックサムファイル |
| `Zeta-0.0.5-5-windows-x64-portable-unsigned.zip` | ポータブル版。任意のフォルダに展開し、`Zeta.exe` を実行します |
| `Zeta-0.0.5-5-windows-x64-portable-unsigned.zip.sha256` | ポータブル版の SHA-256 チェックサムファイル |

使用前に、対応する `.sha256` ファイルでダウンロードしたファイルの SHA-256 を確認してください。現在のアセットはコード署名されていないため、初回起動時に Windows SmartScreen の警告が表示される場合があります。署名の流れは[コード署名ポリシー](../../../CODE_SIGNING.md)を参照してください。
