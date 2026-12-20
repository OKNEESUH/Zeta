# Plataformas e instalación

A partir de la versión posterior a [0.0.6+14](https://github.com/OKNEESUH/Zeta/releases/tag/v0.0.6%2B14), Zeta solo distribuirá el instalador para Windows x64. Descarga el `.exe` cuyo nombre contiene `windows-x64-setup`. La primera actualización desde una versión anterior debe instalarse manualmente.

Antes de ejecutarlo, compara el SHA-256 con el de las notas de la versión. Para 0.0.6+14 usa el archivo `.sha256` correspondiente. Si el nombre contiene `unsigned`, el instalador no está firmado.

```powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
```

Los datos se guardan en `%LOCALAPPDATA%\Zeta` de forma predeterminada. Antes de cambiar desde la versión portátil, haz una copia de la carpeta `data`.

[Política de firma de código](../../../CODE_SIGNING.md)
