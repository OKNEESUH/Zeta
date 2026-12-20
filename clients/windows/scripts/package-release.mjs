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

async function ensureBraveInstaller(arch) {
  const asset = arch === 'arm64' ? 'BraveBrowserStandaloneSilentSetupArm64.exe' : 'BraveBrowserStandaloneSilentSetup.exe';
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

function writeSha256Files(distDir, files) {
  for (const file of files) {
    const fullPath = join(distDir, file);
    const digest = createHash('sha256').update(readFileSync(fullPath)).digest('hex');
    writeFileSync(`${fullPath}.sha256`, `${digest}  ${basename(file)}\n`, 'utf8');
  }
}

function publishApp(arch, publishDir, flags) {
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
  const machine = arch === 'arm64' ? 0xaa64 : 0x8664;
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

async function createPackages(arch, publishDir, distDir, stageRoot, suffix, signing, flags) {
  const basePrefix = `Zeta-${appVersion}-${buildNumber}-windows-${arch}`;
  const generatedFiles = [];

  // 1. Portable ZIP (includes portable.flag so data stays self-contained in ./data)
  const portableDir = join(stageRoot, 'portable');
  cpSync(publishDir, portableDir, { recursive: true });
  writeFileSync(join(portableDir, 'portable.flag'), '', 'utf8');
  const portableZipName = `${basePrefix}-portable${suffix}.zip`;
  createZipFromDirectory(portableDir, join(distDir, portableZipName));
  generatedFiles.push(portableZipName);

  // 2. Standard User-Mode Installer EXE (Inno Setup 6)
  if (!flags.has('--skip-installer')) {
    const iscc = findIscc();
    if (!iscc) {
      throw new Error('未找到 Inno Setup 6 (ISCC.exe)；本地仅验证便携包时可传入 --skip-installer');
    }
    let braveInstaller = null;
    try {
      braveInstaller = await ensureBraveInstaller(arch);
    } catch (error) {
      console.warn(`警告: 未能获取 Brave 安装器，安装包将不包含 Brave: ${error.message}`);
    }
    const setupBaseName = `${basePrefix}-setup${suffix}`;
    const issPath = join(windowsRoot, 'installer/Zeta.iss');
    const isccArgs = [
      `/DAppVersion=${appVersion}`,
      `/DAppArch=${arch}`,
      `/DSourceDir=${publishDir}`,
      `/DOutputDir=${distDir}`,
      `/DOutputBaseFilename=${setupBaseName}`,
    ];
    if (braveInstaller) {
      isccArgs.push(`/DBraveInstaller=${braveInstaller}`);
    }
    isccArgs.push(issPath);
    run(iscc, isccArgs);
    const setupExeName = `${setupBaseName}.exe`;
    signBinary(signing, join(distDir, setupExeName));
    generatedFiles.push(setupExeName);
  }

  writeSha256Files(distDir, generatedFiles);
  return generatedFiles;
}

const command = process.argv[2];

if (command === 'metadata') {
  const refTag = process.env.GITHUB_REF_TYPE === 'tag' ? process.env.GITHUB_REF_NAME : '';
  const releaseTag = `v${appVersion}+${buildNumber}`;
  if (refTag && refTag !== releaseTag) {
    throw new Error(`标签 (${refTag}) 必须与 Windows 版本配置 (${releaseTag}) 一致`);
  }
  const archChoice = (process.env.WINDOWS_ARCH ?? 'all').trim();
  const archList = archChoice === 'x64' ? ['x64'] : archChoice === 'arm64' ? ['arm64'] : ['x64', 'arm64'];
  output('version', appVersion);
  output('build_number', buildNumber);
  output('tag', releaseTag);
  output('matrix', JSON.stringify({ include: archList.map((arch) => ({ arch })) }));
} else if (command === 'package') {
  const arch = process.argv[3];
  const flags = new Set(process.argv.slice(4));
  if (arch !== 'x64' && arch !== 'arm64') {
    throw new Error('用法: package <x64|arm64> [--skip-installer] [--single-node]');
  }

  const distDir = resolve(repoRoot, 'test/distribution');
  const stageRoot = resolve(repoRoot, `test/windows-stage-${arch}`);
  const publishDir = join(stageRoot, 'app');

  rmSync(stageRoot, { recursive: true, force: true });
  rmSync(distDir, { recursive: true, force: true });
  mkdirSync(distDir, { recursive: true });
  mkdirSync(publishDir, { recursive: true });

  const signing = prepareSigning();
  try {
    publishApp(arch, publishDir, flags);
    if (signing) signBinary(signing, join(publishDir, 'Zeta.exe'));
    const generatedFiles = await createPackages(arch, publishDir, distDir, stageRoot, signing ? '' : '-unsigned', signing, flags);
    console.log(`Packaged Windows (${arch}): ${generatedFiles.join(', ')}`);
  } finally {
    rmSync(resolve(repoRoot, 'test/signing'), { recursive: true, force: true });
    rmSync(stageRoot, { recursive: true, force: true });
  }
} else if (command === 'stage') {
  const arch = process.argv[3];
  if (arch !== 'x64' && arch !== 'arm64') {
    throw new Error('用法: stage <x64|arm64>');
  }
  const stageRoot = resolve(repoRoot, `test/windows-stage-${arch}`);
  const publishDir = join(stageRoot, 'app');
  rmSync(stageRoot, { recursive: true, force: true });
  mkdirSync(publishDir, { recursive: true });

  publishApp(arch, publishDir, new Set());
  const zipPath = join(stageRoot, 'app-signing.zip');
  createZipFromDirectory(publishDir, zipPath);
  console.log(`Staged Windows app for signing (${arch}): ${zipPath}`);
} else if (command === 'package-signed') {
  const arch = process.argv[3];
  if (arch !== 'x64' && arch !== 'arm64') {
    throw new Error('用法: package-signed <x64|arm64>');
  }
  const stageRoot = resolve(repoRoot, `test/windows-stage-${arch}`);
  const publishDir = join(stageRoot, 'app');
  for (const name of SIGNED_APP_FILES) {
    if (!existsSync(join(publishDir, name))) {
      throw new Error(`缺少已签名的应用文件: ${join(publishDir, name)}`);
    }
  }
  const distDir = resolve(repoRoot, 'test/distribution-signed');
  rmSync(distDir, { recursive: true, force: true });
  mkdirSync(distDir, { recursive: true });

  try {
    const generatedFiles = await createPackages(arch, publishDir, distDir, stageRoot, '', null, new Set());
    console.log(`Packaged signed Windows (${arch}): ${generatedFiles.join(', ')}`);
  } finally {
    rmSync(stageRoot, { recursive: true, force: true });
  }
} else {
  throw new Error('用法: metadata | package <x64|arm64> [--skip-installer] | stage <x64|arm64> | package-signed <x64|arm64>');
}
