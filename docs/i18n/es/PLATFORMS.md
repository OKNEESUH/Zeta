# Plataformas e instalación

[Volver al inicio](../../../README.md) · [Última versión](https://github.com/OKNEESUH/Zeta/releases/latest)

## Instalador para Windows x64

Cangshu Station v0.0.7 se distribuye mediante un instalador para Windows x64. Descarga el `.exe` cuyo nombre contiene `windows-x64-setup` y comprueba su SHA-256 antes de ejecutarlo. La aplicación y el instalador muestran el nombre Cangshu Station. Las rutas de instalación y datos conservan el nombre `Zeta` para que las actualizaciones mantengan la compatibilidad.

La versión 0.0.7+19 puede instalar esta actualización desde la aplicación. El archivo conserva el prefijo `Zeta-` para que el actualizador lo reconozca. Si una versión anterior no encuentra el instalador, descárgalo manualmente. La versión 0.0.6+14 conserva sus paquetes ARM64 y portátil. Las versiones posteriores solo ofrecen el instalador Windows x64.

## Verificación y firma

Abre PowerShell en la carpeta de descargas y compara el resultado con el SHA-256 de las notas de la versión.

~~~powershell
Get-FileHash .\Zeta-*-windows-x64-setup*.exe -Algorithm SHA256 | Format-List Path, Hash
~~~

El SHA-256 ayuda a detectar daños o cambios, pero no autentica al editor. Un nombre que incluye `unsigned` indica que el instalador no está firmado. No ejecutes archivos de origen desconocido o con un hash distinto.

[Política de firma de código](../../../CODE_SIGNING.md)
