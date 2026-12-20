[简体中文](../../../README.md) · [繁體中文](../zh-Hant/README.md) · [日本語](../ja/README.md) · [한국어](../ko/README.md) · [English](../en/README.md) · [Español](README.md) · [Русский](../ru/README.md) · [العربية](../ar/README.md)

<p align="center"><img src="../../images/banner.svg" alt="Zeta · 18+" width="100%"></p>

<h1 align="center">Zeta</h1>

<p align="center"><strong>El cliente integral de contenido para adultos para Windows</strong><br>Un solo lugar para descubrir, buscar, leer, ver, guardar y descargar, también sin conexión.</p>

<p align="center">Doujinshi · Anime · JAV · Videos para adultos · Galerías de fotos · Videos cortos · Miniseries de IA<br>Novelas · Audio · Juegos · Actualidad y curiosidades</p>

<p align="center">
  <a href="https://github.com/OKNEESUH/Zeta/releases/latest"><img src="https://img.shields.io/github/v/release/OKNEESUH/Zeta?label=release&amp;color=C96442" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/platform-Windows%20x64-0078D4" alt="Windows x64">
  <img src="https://img.shields.io/badge/license-AGPL--3.0-C96442" alt="AGPL-3.0">
  <img src="https://img.shields.io/badge/18%2B-Adults%20only-C96442" alt="18+">
</p>

<p align="center"><a href="#download">Descarga e instalación</a> · <a href="#features">Funciones</a> · <a href="SITES.md">Sitios compatibles</a> · <a href="#privacy">Privacidad y avisos</a> · <a href="https://github.com/OKNEESUH/Zeta/issues">Comentarios</a></p>

> **Solo mayores de 18 años.** Úsalo únicamente donde la legislación local lo permita. El contenido procede de sitios y fuentes de terceros; Zeta no aloja ni almacena el contenido original.

Zeta reúne en un solo cliente de Windows el contenido disperso en multitud de sitios. Explora los estantes por categoría o busca directamente; al abrir una obra, puedes leerla, verla, guardarla y descargarla sin salir de la aplicación.

<a id="download"></a>

## Descarga e instalación

**[Descargar la última versión](https://github.com/OKNEESUH/Zeta/releases/latest)**

La compilación de parche 0.0.6 está disponible para Windows x64 y ARM64. La tabla muestra ejemplos de nombres x64. Elige la arquitectura correspondiente en la página de versiones. Los paquetes no están firmados.

| Recurso | Descripción |
| --- | --- |
| `Zeta-0.0.6-10-windows-x64-setup-unsigned.exe` | Instalador: sigue el asistente; opcionalmente también puedes instalar el navegador Brave incluido |
| `Zeta-0.0.6-10-windows-x64-setup-unsigned.exe.sha256` | Archivo de suma de comprobación SHA-256 del instalador |
| `Zeta-0.0.6-10-windows-x64-portable-unsigned.zip` | Versión portátil: descomprime en cualquier carpeta y ejecuta `Zeta.exe` |
| `Zeta-0.0.6-10-windows-x64-portable-unsigned.zip.sha256` | Archivo de suma de comprobación SHA-256 de la versión portátil |

El instalador guarda los datos personales en `%LOCALAPPDATA%\Zeta` de forma predeterminada. La versión portátil los guarda en la carpeta `data` dentro del directorio de extracción; conserva esa carpeta al moverla o hacer copias de seguridad.

Tras la descarga, comprueba la integridad con el archivo `.sha256` correspondiente. Por ejemplo, para la versión portátil:

```powershell
Get-FileHash .\Zeta-0.0.6-10-windows-x64-portable-unsigned.zip -Algorithm SHA256
Get-Content .\Zeta-0.0.6-10-windows-x64-portable-unsigned.zip.sha256
```

Si los dos valores hash coinciden (sin distinguir mayúsculas y minúsculas), la comprobación es correcta. Estos recursos no están firmados digitalmente, por lo que Windows SmartScreen puede advertir de un editor desconocido en el primer inicio. Si dudas del origen o de la integridad del archivo, no lo ejecutes. [Notas de plataforma](PLATFORMS.md) · [Política de firma de código](../../../CODE_SIGNING.md)

<a id="features"></a>

## Funciones

| Función | Qué puedes hacer |
| --- | --- |
| Descubrir y buscar | Explora los estantes de cada sitio por categoría, con filtros y opciones dependientes que ofrece el propio sitio; busca en varios sitios por título, etiqueta, enlace o código y abre una obra pegando su enlace. |
| Autoría y personajes | Consulta en las tarjetas, las filas de lista, las fichas y las páginas de reproducción los autores, responsables de la subida, personajes y sagas que indica el sitio original. Quien sube contenido nunca se presenta como autor, y los datos ausentes se marcan como «No indicado por el sitio original». |
| Lectura | Lee cómics con desplazamiento, paginado o doble página; lee y escucha novelas; disfruta de artículos y videos de actualidad. |
| Visualización | Elige episodios, reanuda la reproducción y usa el modo cine. La página de reproducción incluye etiquetas y recomendaciones relacionadas, y el reproductor permite descargar directamente de cada fuente. |
| Favoritos y novedades | Organiza favoritos, conserva el progreso de lectura y reproducción, revisa capítulos nuevos y sigue las actualizaciones de etiquetas. |
| Descarga sin conexión | Descarga cómics, videos, audio y recursos de juegos, con archivos nombrados según el título de la obra. Importa y exporta CBZ para cómics y exporta los capítulos completados a PDF. |
| Rankings y búsqueda por imagen | Consulta los rankings de doujinshi, anime y JAV, o busca pistas sobre una obra a partir de una imagen que ya tengas. |
| Fichas y comunidad | Examina, busca y filtra la información de las obras, y lee comentarios, respuestas e imágenes en los sitios compatibles. |
| Traducción y filtros | Traduce títulos, descripciones, etiquetas, comentarios, texto y términos de búsqueda. Descarga diccionarios de etiquetas, prioriza el del idioma actual y oculta por etiqueta el contenido que prefieras no ver. |
| Privacidad y copias | Bloqueo de la aplicación, navegación privada, portadas difuminadas y una pantalla segura que impide capturas. Haz copias de seguridad y restaura favoritos, progreso, suscripciones y ajustes. |
| Actualizaciones | Comprueba si hay versiones nuevas con un clic desde Ajustes y verás un punto rojo cuando estén listas. Zeta verifica el archivo `.sha256` antes de iniciar el instalador y solo reemplaza archivos del programa, sin tocar tus descargas ni tus datos personales. |

## Primeros pasos

1. Abre Descubrir y elige una categoría para explorar los estantes, o usa el buscador superior para encontrar directamente obras, etiquetas, enlaces o códigos.
2. Abre una obra para leerla o reproducirla y usa Favoritos o Descargar en su ficha o en el panel lateral del reproductor.
3. Retoma lo visto en Descubrir → Historial → Ver todo y consulta capítulos nuevos con Revisar todas las actualizaciones en Favoritos.
4. Busca e instala versiones nuevas en Ajustes → Actualizaciones de software.

Configura el inicio de sesión en Sitios y el proxy en Ajustes → Red. Algunos sitios ofrecen un botón Verificar para completar la comprobación en el navegador.

## Sitios y servicios compatibles

[Ver la lista completa de sitios, rankings y servicios de búsqueda por imagen](SITES.md)

Las funciones varían según la fuente: la búsqueda, los filtros, los comentarios, las suscripciones, la reproducción y las descargas dependen de lo que ofrezca cada sitio y de lo que muestre la aplicación. Si un sitio cambia su interfaz, puede que tengas que actualizar Zeta o la fuente correspondiente.

Los **complementos de terceros** los publican y mantienen sus autores de forma independiente. Antes de instalar un complemento o una actualización, valora personalmente si es seguro.

<a id="privacy"></a>

## Privacidad y avisos de uso

- **Tus datos se quedan en el equipo.** Zeta no recoge ni sube telemetría ni datos de uso, y no incluye publicidad, análisis ni SDK de informes de fallos. El historial, los favoritos, el progreso, las suscripciones, los filtros y los ajustes se guardan localmente; las cookies y claves de los sitios se cifran con Windows DPAPI y solo las puede descifrar el usuario actual de Windows.
- **Tú decides cuándo se conecta.** Solo accede al servicio correspondiente cuando navegas o buscas en un sitio, descargas contenido, activas la traducción que envía texto a Google Traductor, inicias una búsqueda por imagen o compruebas suscripciones o actualizaciones. Consulta la [Política de privacidad](../../../PRIVACY.md).
- **Contenido y disponibilidad de terceros.** Las obras y sus contenidos pertenecen a sus respectivos titulares y sitios originales. Zeta no representa a sitios de terceros ni garantiza que su contenido o servicio sigan disponibles.
- **Uso legal.** Solo para adultos de 18 años o más; asegúrate de cumplir la legislación local. Las copias de seguridad pueden incluir datos de inicio de sesión de los sitios; guárdalas de forma segura.

## Comentarios y licencia

- Dudas y sugerencias: [GitHub Issues](https://github.com/OKNEESUH/Zeta/issues)
- Licencia del código fuente: [AGPL-3.0](../../../LICENSE)
- Más documentos: [Avisos de terceros](../../licenses/README.md) · [Notas de plataforma](PLATFORMS.md) · [Política de privacidad](../../../PRIVACY.md) · [Política de firma de código](../../../CODE_SIGNING.md)
