[简体中文](../../../README.md) · [繁體中文](../zh-Hant/README.md) · [日本語](../ja/README.md) · [한국어](../ko/README.md) · [English](README.md) · [Español](../es/README.md) · [Русский](../ru/README.md) · [العربية](../ar/README.md)

<p align="center"><img src="../../images/banner.svg" alt="Zeta · 18+" width="100%"></p>

<h1 align="center">Zeta</h1>

<p align="center"><strong>An adult content hub for Windows</strong><br>One place to discover, search, read, watch, collect and download — offline included.</p>

<p align="center">Doujinshi · Anime · JAV · Adult videos · Photo sets · Short videos · AI dramas<br>Novels · Audio · Games · Gossip & news</p>

<p align="center">
  <a href="https://github.com/OKNEESUH/Zeta/releases/latest"><img src="https://img.shields.io/github/v/release/OKNEESUH/Zeta?label=release&amp;color=C96442" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/platform-Windows%20x64-0078D4" alt="Windows x64">
  <img src="https://img.shields.io/badge/license-AGPL--3.0-C96442" alt="AGPL-3.0">
  <img src="https://img.shields.io/badge/18%2B-Adults%20only-C96442" alt="18+">
</p>

<p align="center"><a href="#download">Download &amp; install</a> · <a href="#features">Features</a> · <a href="SITES.md">Supported sites</a> · <a href="#privacy">Privacy &amp; notices</a> · <a href="https://github.com/OKNEESUH/Zeta/issues">Feedback</a></p>

> **18+ only.** Use Zeta only where permitted by local law. Content comes from third-party sites and sources; Zeta does not host or store any original site content.

Zeta brings content scattered across many sites into one Windows client. Browse site shelves by category or search directly, then read, watch, save and download without leaving the app.

<a id="download"></a>

## Download & installation

**[Download the latest release](https://github.com/OKNEESUH/Zeta/releases/latest)**

The 0.0.6 patch build is available for Windows x64 and ARM64. The table shows x64 filenames as examples. Choose the matching architecture on the release page. All packages are unsigned.

| Asset | Description |
| --- | --- |
| `Zeta-0.0.6-10-windows-x64-setup-unsigned.exe` | Installer: follow the setup wizard; you can also install the bundled Brave browser at the same time |
| `Zeta-0.0.6-10-windows-x64-setup-unsigned.exe.sha256` | SHA-256 checksum file for the installer |
| `Zeta-0.0.6-10-windows-x64-portable-unsigned.zip` | Portable: extract to any folder and run `Zeta.exe` |
| `Zeta-0.0.6-10-windows-x64-portable-unsigned.zip.sha256` | SHA-256 checksum file for the portable build |

The installer keeps personal data in `%LOCALAPPDATA%\Zeta` by default. The portable build stores it in the `data` folder inside its extraction directory — keep that folder when moving or backing up the app.

After downloading, check the file against its `.sha256` checksum. For example, for the portable build:

```powershell
Get-FileHash .\Zeta-0.0.6-10-windows-x64-portable-unsigned.zip -Algorithm SHA256
Get-Content .\Zeta-0.0.6-10-windows-x64-portable-unsigned.zip.sha256
```

If both hashes match (case-insensitive), the file is intact. These assets are not code-signed, so Windows SmartScreen may warn about an unknown publisher on first launch; if you are unsure about a file's source or integrity, do not run it. [Platform notes](PLATFORMS.md) · [Code signing policy](../../../CODE_SIGNING.md)

<a id="features"></a>

## Features

| Feature | What you can do |
| --- | --- |
| Discover & search | Browse site shelves by category with site-provided filters and dependent options; search across sites by title, tag, link or code, or paste a link to jump straight to a work. |
| Authors & characters | See the authors, uploaders, characters and franchises supplied by the original site on cards, list rows, detail pages and playback pages. Uploaders are never passed off as authors, and missing fields are clearly marked as “Not provided by source”. |
| Reading | Read comics in scroll, paged or two-page mode; read and listen to novels; enjoy gossip posts as illustrated articles or videos. |
| Watching | Pick episodes, resume where you left off and switch to theater widescreen. Playback pages also show tags and related recommendations, and you can download any available stream right from the player. |
| Favorites & updates | Organize favorites, keep your reading and playback progress, check for new chapters and follow tag updates. |
| Offline downloads | Download comics, videos, audio and game resources, with files named after the work's title. Import and export CBZ for comics, and export finished chapters as PDF. |
| Rankings & reverse image search | Browse doujinshi, anime and JAV rankings, or trace a work from an image you already have. |
| Work details & community | Browse, search and filter work information, and read comments, replies and images on supported sites. |
| Translation & filters | Translate titles, descriptions, tags, comments, body text and search terms. Download tag dictionaries, prefer the dictionary for the current language, and hide content you would rather not see by tag. |
| Privacy & backups | App lock, private browsing, blurred covers and a secure screen that blocks screenshots. Back up and restore favorites, progress, subscriptions and settings. |
| Software updates | Check for updates with one click in Settings and look for the red dot when a new version is ready. Zeta verifies the `.sha256` before launching the installer and only replaces program files, leaving downloads and personal data untouched. |

## Get started

1. Open Discover and pick a category to browse site shelves, or use the top search bar to find works, tags, links or codes directly.
2. Open a work to start reading or watching, then use Favorite or Download on its detail page or in the player sidebar.
3. Pick up recent works in Discover → History → View all, and check for new chapters with Check all for updates on Favorites.
4. Check for and install new versions in Settings → Software update.

Configure sign-in under Sites and proxies under Settings → Network. Some sites offer a Verify button to complete a browser check.

## Supported sites & services

[See the full list of sites, rankings and reverse image search services](SITES.md)

Capabilities vary by source: search, filters, comments, subscriptions, playback and downloads depend on what each site offers and what appears in the app. If a site changes its interface, you may need to update Zeta or the corresponding site source.

**Third-party plugins** are published and maintained independently by their authors. Decide for yourself whether a plugin or update is safe before installing it.

<a id="privacy"></a>

## Privacy & important notices

- **Your data stays on your PC.** Zeta collects no telemetry or usage data and contains no advertising, analytics or crash-reporting SDKs. History, favorites, progress, subscriptions, filters and settings stay local; site cookies and keys are encrypted with Windows DPAPI and can only be decrypted by your current Windows user.
- **You decide when Zeta goes online.** It contacts the relevant service only when you browse or search a site, download content, enable translation that sends text to Google Translate, run an image search yourself, or check subscriptions or updates. See the [Privacy Policy](../../../PRIVACY.md).
- **Third-party content and availability.** Works and content belong to their respective rights holders and original sites. Zeta does not represent any third-party site or guarantee that its content or services will remain available.
- **Use it lawfully.** For adults aged 18 or over only; make sure you comply with local law. Backup files may contain site sign-in information, so store them securely.

## Feedback & license

- Questions and feedback: [GitHub Issues](https://github.com/OKNEESUH/Zeta/issues)
- Source code license: [AGPL-3.0](../../../LICENSE)
- More documents: [Third-party notices](../../licenses/README.md) · [Platform notes](PLATFORMS.md) · [Privacy Policy](../../../PRIVACY.md) · [Code signing policy](../../../CODE_SIGNING.md)
