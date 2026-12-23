// Windows 构建、签名与分发包生成脚本；所有构建与签名临时文件仅写入被忽略的 test/。
import {
  appendFileSync,
  cpSync,
  existsSync,
  mkdirSync,
  readFileSync,
  readdirSync,
  renameSync,
  rmSync,
  writeFileSync,
  createWriteStream,
} from 'node:fs';
import { basename, dirname, join, resolve } from 'node:path';
import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { Readable } from 'node:stream';
import { pipeline } from 'node:stream/promises';

const scriptDir = dirname(fileURLToPath(import.meta.url));
const windowsRoot = resolve(scriptDir, '..');
const repoRoot = resolve(windowsRoot, '../..');

const versionInfo = JSON.parse(readFileSync(join(windowsRoot, 'version.json'), 'utf8'));
const appVersion = versionInfo?.version;
const buildNumber = String(versionInfo?.buildNumber ?? '');
if (typeof appVersion !== 'string' || !/^\d+\.\d+\.\d+$/.test(appVersion) || !/^\d+$/.test(buildNumber)) {
  throw new Error('clients/windows/version.json 必须声明有效的应用版本和构建号');
}

// 随安装包一起分发的 Brave 浏览器独立安装器版本（固定版本，缓存于被忽略的 test/）。
const BRAVE_VERSION = '1.101.63';
// 需要通过 SignPath 签名的应用文件（与 .github/signpath 中的产物配置保持一致）。
const SIGNED_APP_FILES = ['Zeta.exe', 'Zeta.dll', 'Park.Core.dll', 'Park.Engine.dll', 'Park.Library.dll', 'park_ffi.dll'];

async function ensureBraveInstaller() {
  const asset = 'BraveBrowserStandaloneSilentSetup.exe';
  const cacheDir = resolve(repoRoot, 'test/brave-installer');
  mkdirSync(cacheDir, { recursive: true });
  const target = join(cacheDir, asset);
  if (existsSync(target)) return target;
  const base = `https://github.com/brave/brave-browser/releases/download/v${BRAVE_VERSION}/${asset}`;
  console.log(`Downloading Brave installer ${asset} (v${BRAVE_VERSION})...`);
  const res = await fetch(base, { redirect: 'follow' });
  if (!res.ok || !res.body) {
    throw new Error(`下载 Brave 安装器失败: HTTP ${res.status}`);
  }
  const tmp = `${target}.download`;
  await pipeline(Readable.fromWeb(res.body), createWriteStream(tmp));
  const shaRes = await fetch(`${base}.sha256`, { redirect: 'follow' });
  if (shaRes.ok) {
    const expected = (await shaRes.text()).trim().split(/\s+/)[0].toLowerCase();
    const actual = createHash('sha256').update(readFileSync(tmp)).digest('hex');
    if (expected && expected !== actual) {
      rmSync(tmp, { force: true });
      throw new Error(`Brave 安装器校验失败: ${expected} != ${actual}`);
    }
  }
  rmSync(target, { force: true });
  renameSync(tmp, target);
  return target;
}

function output(key, value) {
  console.log(`${key}=${value}`);
  if (process.env.GITHUB_OUTPUT) {
    appendFileSync(process.env.GITHUB_OUTPUT, `${key}=${value}\n`);
  }
}

function run(command, args, options = {}) {
  const res = spawnSync(command, args, { stdio: 'inherit', cwd: repoRoot, ...options });
  if (res.error || res.status !== 0) {
    throw res.error ?? new Error(`${command} failed with exit code ${res.status}`);
  }
}

function findSignTool() {
  const kitsRoot = join(process.env['ProgramFiles(x86)'] ?? 'C:\\Program Files (x86)', 'Windows Kits', '10', 'bin');
  if (!existsSync(kitsRoot)) return null;
  const versions = readdirSync(kitsRoot).filter((d) => /^10\./.test(d)).sort().reverse();
  for (const ver of versions) {
    const candidate = join(kitsRoot, ver, 'x64', 'signtool.exe');
    if (existsSync(candidate)) return candidate;
  }
  return null;
}

function findIscc() {
  const check = spawnSync('powershell', ['-NoProfile', '-Command', '(Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source'], {
    encoding: 'utf8',
  });
  const fromPath = check.stdout?.trim();
  if (fromPath && existsSync(fromPath)) return fromPath;

  const candidates = [
    join(process.env['ProgramFiles(x86)'] ?? 'C:\\Program Files (x86)', 'Inno Setup 6', 'ISCC.exe'),
    join(process.env.ProgramFiles ?? 'C:\\Program Files', 'Inno Setup 6', 'ISCC.exe'),
    join(process.env.LOCALAPPDATA ?? '', 'Programs', 'Inno Setup 6', 'ISCC.exe'),
  ];
  return candidates.find((p) => p && existsSync(p)) ?? null;
}

function prepareSigning() {
  const pfxBase64 = (process.env.WINDOWS_PFX_BASE64 ?? '').trim();
  const pfxPassword = process.env.WINDOWS_PFX_PASSWORD ?? '';
  if (!pfxBase64 && !pfxPassword) {
    return null;
  }
  if (!pfxBase64 || !pfxPassword) {
    throw new Error('WINDOWS_PFX_BASE64 与 WINDOWS_PFX_PASSWORD 必须同时提供，不允许部分缺失');
  }
  const signingDir = resolve(repoRoot, 'test/signing');
  mkdirSync(signingDir, { recursive: true });
  const pfxPath = join(signingDir, 'windows-release.pfx');
  writeFileSync(pfxPath, Buffer.from(pfxBase64, 'base64'));

  const signtool = findSignTool();
  if (!signtool) {
    throw new Error('未找到 Windows SDK signtool.exe，无法完成请求的代码签名');
  }
  return { pfxPath, pfxPassword, signtool, timestampUrl: (process.env.WINDOWS_TIMESTAMP_URL ?? '').trim() };
}

function signBinary(signing, filePath) {
  if (!signing) return;
  const args = ['sign', '/fd', 'SHA256', '/f', signing.pfxPath, '/p', signing.pfxPassword];
  if (signing.timestampUrl) {
    args.push('/tr', signing.timestampUrl, '/td', 'SHA256');
  }
  args.push(filePath);
  // Avoid printing args containing password; spawn directly with stdio inherit for tool output only
  const res = spawnSync(signing.signtool, args, { stdio: 'pipe', encoding: 'utf8' });
  if (res.status !== 0) {
    throw new Error(`signtool 签名失败 (${basename(filePath)}): ${res.stderr || res.stdout}`);
  }
  run(signing.signtool, ['verify', '/pa', filePath]);
}

function createZipFromDirectory(sourceDir, destinationZip) {
  if (existsSync(destinationZip)) rmSync(destinationZip, { force: true });
  const psScript = `Add-Type -AssemblyName System.IO.Compression.FileSystem; [System.IO.Compression.ZipFile]::CreateFromDirectory($env:ZIP_SRC, $env:ZIP_DST, [System.IO.Compression.CompressionLevel]::Optimal, $false)`;
  run('powershell', ['-NoProfile', '-Command', psScript], {
    env: { ...process.env, ZIP_SRC: sourceDir, ZIP_DST: destinationZip },
  });
}

function publishApp(publishDir, flags) {
  run(process.execPath, ['clients/windows/scripts/sync-assets.mjs']);
  run(process.execPath, ['clients/windows/scripts/check-localizations.mjs']);

  const publishArgs = [
    'publish',
    'clients/windows/src/Park.App/Park.App.csproj',
    '-c',
    'Release',
    '-r',
    `win-${arch}`,
    `-p:ParkNativeArch=${arch}`,
    `-p:Version=${appVersion}`,
    '-p:IncludeSourceRevisionInInformationalVersion=false',
    '--self-contained',
    'true',
    '-o',
    publishDir,
  ];
  if (flags.has('--single-node')) {
    publishArgs.push('-m:1', '-nr:false');
  }
  if (process.env.NUGET_LOCAL_SOURCE) {
    publishArgs.push('--source', process.env.NUGET_LOCAL_SOURCE);
  }
  run('dotnet', publishArgs);

  const exePath = join(publishDir, 'Zeta.exe');
  if (!existsSync(exePath)) {
    throw new Error(`缺少发布可执行文件: ${exePath}`);
  }
  const machine = 0x8664; // IMAGE_FILE_MACHINE_AMD64
  for (const name of ['Zeta.exe', 'park_ffi.dll']) {
    const binary = readFileSync(join(publishDir, name));
    const header = binary.readUInt32LE(0x3c);
    if (binary.toString('ascii', header, header + 4) !== 'PE\0\0' || binary.readUInt16LE(header + 4) !== machine) {
      throw new Error(`${name} 的架构与 ${arch} 工件不一致`);
    }
  }

  // Bundle synced shared assets (runtime, 101+ sources, i18n, tag_translations, worldbook_terms, licenses)
  const syncedAssets = join(windowsRoot, 'assets');
  if (!existsSync(join(syncedAssets, 'runtime/park_runtime.js')) || !existsSync(join(syncedAssets, 'sources/index.json'))) {
    throw new Error('缺少已同步的共享插件或运行时资产');
  }
  cpSync(syncedAssets, join(publishDir, 'assets'), { recursive: true });
}

const arch = 'x64';
const stageRoot = resolve(repoRoot, 'test/windows-stage-x64');
const publishDir = join(stageRoot, 'app');
const setupName = `Zeta-${appVersion}-${buildNumber}-windows-x64-setup`;
const releaseTag = `v${appVersion}+${buildNumber}`;
const releaseTitle = `仓鼠站 ${releaseTag}`;

async function createInstaller(distDir, suffix, signing) {
  const iscc = findIscc();
  if (!iscc) throw new Error('未找到 Inno Setup 6 (ISCC.exe)');
  let braveInstaller;
  try {
    braveInstaller = await ensureBraveInstaller();
  } catch (error) {
    console.warn(`警告: 未能获取 Brave 安装器，安装包将不包含 Brave: ${error.message}`);
  }
  const baseName = setupName + suffix;
  const args = [
    `/DAppVersion=${appVersion}`,
    `/DBuildNumber=${buildNumber}`,
    `/DSourceDir=${publishDir}`,
    `/DOutputDir=${distDir}`,
    `/DOutputBaseFilename=${baseName}`,
  ];
  if (braveInstaller) args.push(`/DBraveInstaller=${braveInstaller}`);
  run(iscc, [...args, join(windowsRoot, 'installer/Zeta.iss')]);
  const installer = join(distDir, `${baseName}.exe`);
  signBinary(signing, installer);
  if (readdirSync(distDir).length !== 1) throw new Error('分发目录应仅包含一个 x64 安装程序');
  const hash = createHash('sha256').update(readFileSync(installer)).digest('hex');
  output('sha256', hash);
  console.log(`Packaged Windows (x64): ${basename(installer)}`);
}

const [command, target, ...options] = process.argv.slice(2);
const usage = '用法: metadata | package x64 [--single-node] | stage x64 | package-signed x64';
if (process.env.GITHUB_REF_TYPE === 'tag' && process.env.GITHUB_REF_NAME !== releaseTag) {
  throw new Error(`标签 (${process.env.GITHUB_REF_NAME}) 必须与 Windows 版本配置 (${releaseTag}) 一致`);
}
if (command === 'metadata') {
  output('version', appVersion);
  output('build_number', buildNumber);
  output('tag', releaseTag);
  output('setup_name', setupName);
  output('release_title', releaseTitle);
} else if (target !== arch || options.some(option => option !== '--single-node' || command !== 'package')) {
  throw new Error(usage);
} else if (command === 'stage') {
  // Only the signing service needs a ZIP of the application files.
  rmSync(stageRoot, { recursive: true, force: true });
  mkdirSync(publishDir, { recursive: true });
  publishApp(publishDir, new Set());
  createZipFromDirectory(publishDir, join(stageRoot, 'app-signing.zip'));
} else if (command === 'package' || command === 'package-signed') {
  const staged = command === 'package-signed';
  const distDir = resolve(repoRoot, staged ? 'test/distribution-signed' : 'test/distribution');
  if (staged) {
    for (const name of SIGNED_APP_FILES) {
      if (!existsSync(join(publishDir, name))) throw new Error(`缺少已签名的应用文件: ${name}`);
    }
  } else {
    rmSync(stageRoot, { recursive: true, force: true });
    mkdirSync(publishDir, { recursive: true });
  }
  rmSync(distDir, { recursive: true, force: true });
  mkdirSync(distDir, { recursive: true });
  try {
    const signing = staged ? null : prepareSigning();
    if (!staged) {
      publishApp(publishDir, new Set(options));
      signBinary(signing, join(publishDir, 'Zeta.exe'));
    }
    await createInstaller(distDir, staged || signing ? '' : '-unsigned', signing);
  } finally {
    if (!staged) rmSync(resolve(repoRoot, 'test/signing'), { recursive: true, force: true });
    rmSync(stageRoot, { recursive: true, force: true });
  }
} else {
  throw new Error(usage);
}
