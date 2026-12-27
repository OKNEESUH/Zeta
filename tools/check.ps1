$ErrorActionPreference = 'Stop'
$checkRoot = Split-Path -Parent $PSScriptRoot
$nodeTool = Get-Command node -ErrorAction Stop
$gitTool = Get-Command git -ErrorAction Stop

Push-Location -LiteralPath $checkRoot
try {
    & $nodeTool.Source 'tools/check_localizations.mjs'
    if ($LASTEXITCODE -ne 0) { throw '八语言文案检查失败' }
    $sourceCommit = & $gitTool.Source -C $checkRoot rev-parse HEAD
    if ($LASTEXITCODE -ne 0) { throw '无法读取源码提交' }
    $sourceCommit = $sourceCommit.Trim()

    & $nodeTool.Source 'tools/build_feed_sources.mjs' --check
    if ($LASTEXITCODE -ne 0) { throw '吃瓜图文源与模板不一致' }
    & $nodeTool.Source 'tools/build_gallery_sources.mjs' --check
    if ($LASTEXITCODE -ne 0) { throw '图集来源与模板不一致' }
    & $nodeTool.Source 'test/check-domain-resolver.mjs'
    if ($LASTEXITCODE -ne 0) { throw '官方镜像按实际请求路径回退检查失败' }
    & $nodeTool.Source 'test/check-dynamic-feed-options.mjs'
    if ($LASTEXITCODE -ne 0) { throw '动态图文分类筛选回归检查失败' }
    & $nodeTool.Source 'test/check-pimpbunny-search-download.mjs'
    if ($LASTEXITCODE -ne 0) { throw 'PimpBunny 搜索与下载地址回归检查失败' }

    $checkOutput = Join-Path $checkRoot 'test/checks'
    New-Item -ItemType Directory -Path $checkOutput -Force | Out-Null
    $indexOutput = Join-Path $checkOutput 'official-source-index.json'
    & $nodeTool.Source 'tools/publish_sources.mjs' --commit $sourceCommit --output $indexOutput
    if ($LASTEXITCODE -ne 0) { throw '官方源离线校验失败' }

    Write-Host '检查通过。生成的索引仅用于本地预览；未提交改动不会发布。'
} finally {
    Pop-Location
}
