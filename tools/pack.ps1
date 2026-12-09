﻿﻿<#
═══════════════════════════════════════════════════════════════════════
 pack.ps1 — 把 RimWalkers 工程打包给「网页端 GPT」看
───────────────────────────────────────────────────────────────────────
 网页端 GPT 读不到你的磁盘，只能靠你手动上传。这个脚本就是负责
 把「该给它看的东西」打成一个 zip，避免你每次都手工拖整个文件夹。

 用法（在任意目录的 PowerShell 里跑，路径写全）：

   .\pack.ps1 full
       打完整包。第一次交接、或项目结构大改之后用。
       会排除 *.bak_* / obj / bin 等（git 已跟踪的文件为准）。

   .\pack.ps1 diff
       打增量包（相对上一次提交 HEAD）。日常改完代码用这个。
       里面有两样东西：
         changes.patch  —— 标准 git diff，能看出改了哪几行
         files\...      —— 改动文件的完整副本（保留原相对路径）
         CHANGES.txt    —— 人话版清单：新增/修改/删除了哪些文件

   .\pack.ps1 diff -Base <commit>
       相对指定提交打增量包。比如 -Base HEAD~3。

 输出位置：E:\DSH\_out\
═══════════════════════════════════════════════════════════════════════
#>
param(
    [Parameter(Position=0, Mandatory=$true)]
    [ValidateSet('full','diff')]
    [string]$Mode,

    [string]$Base = 'HEAD',

    [string]$ModPath = 'D:\Steam\steamapps\common\RimWorld\Mods\RimWalkers',

    [string]$OutDir = 'E:\DSH\_out'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

if (-not (Test-Path "$ModPath\.git")) {
    throw "找不到 git 仓库：$ModPath\.git  —— 先跑 git init 并提交一次。"
}
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Force -Path $OutDir | Out-Null }

$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$projectName = (Split-Path $ModPath -Leaf)

# 把相对路径规范成 Windows 形式，并按父目录创建
# 注意：ZipArchive 在 Create 模式下不能 GetEntry / DeleteEntry，
# 所以这里只做「没写过这个条目名才写」，靠 $script:_zipNames 去重。
$script:_zipNames = @{}

function Add-FileToZip {
    param($Zip, $RootPath, $RelPath, [string]$EntryPrefix = '')
    $src = Join-Path $RootPath ($RelPath -replace '/', '\')
    if (-not (Test-Path -LiteralPath $src)) { return $false }
    if (Test-Path -LiteralPath $src -PathType Container) { return $false }
    $entryName = ($RelPath -replace '\\', '/')
    if ($EntryPrefix -ne '') { $entryName = ($EntryPrefix.TrimEnd('/') + '/' + $entryName) }
    if ($script:_zipNames.ContainsKey($entryName)) { return $false }
    $script:_zipNames[$entryName] = $true
    [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $Zip, $src, $entryName, [System.IO.Compression.CompressionLevel]::Optimal)
    return $true
}

function Get-TrackedPaths {
    param($Repo)
    $raw = & git -C $Repo ls-files --cached
    if ($LASTEXITCODE -ne 0) { throw "git ls-files 失败" }
    return @($raw | Where-Object { $_ -ne '' })
}

# ══════════════════════════════════════ full ═════════════════════════════
if ($Mode -eq 'full') {
    $zipPath = Join-Path $OutDir ("{0}_FULL_{1}.zip" -f $projectName, $stamp)
    $paths = Get-TrackedPaths $ModPath
    $zip = [System.IO.Compression.ZipFile]::Open($zipPath, 'Create')
    try {
        $added = 0
        foreach ($rel in $paths) {
            if (Add-FileToZip -Zip $zip -RootPath $ModPath -RelPath $rel) { $added++ }
        }
        # 附带一份说明，让对面的 AI 知道这是什么
        $readme = @"
RimWalkers — RimWorld 1.7 剧情框架 mod（完整工程快照）
生成时间：$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')
文件数：$added

目录说明：
  Source\Story\       C# 主逻辑（StoryProgress / CharacterSpawner / StoryLoader 等）
  Source\UI\          galgame 演出界面（Window_Galgame.cs）
  Story\Story_Milira.json   剧情正文（60 节点，改剧情只改这个）
  Defs\ Patches\      游戏 Def 定义与 Harmony 补丁
  docs\ locales\      代码勘察 / 文案规范 / 美术规范 / 术语表
  Textures\           美术资源（目前基本是空的）

关键约束：
  - 目标框架 net10.0（RimWorld 1.7 / Waylith 引擎）
  - 引用 Assembly-CSharp.dll、UnityStubs、Waylith.* 以及 0Harmony.dll
  - 不能用 dotnet build，需直接调用 csc.exe
"@
        $tmpReadme = Join-Path ([System.IO.Path]::GetTempPath()) 'pack_readme.txt'
        [System.IO.File]::WriteAllText($tmpReadme, $readme, [System.Text.UTF8Encoding]::new($false))
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
            $zip, $tmpReadme, 'README_PACK.txt', [System.IO.Compression.CompressionLevel]::Optimal)
        Remove-Item $tmpReadme -Force
    } finally { $zip.Dispose() }

    $mb = [math]::Round((Get-Item $zipPath).Length / 1MB, 2)
    Write-Host ""
    Write-Host "完整包已生成： $zipPath  ($mb MB, $added 个文件)" -ForegroundColor Green
    Write-Host "把这个 zip 直接拖进网页端 GPT 的对话框即可。"
    exit 0
}

# ══════════════════════════════════════ diff ═════════════════════════════
# 1. 取「相对 BASE 的改动清单」：已提交的 + 工作区未提交的都算
$nameStatus = & git -C $ModPath diff --name-status $Base
if ($LASTEXITCODE -ne 0) { throw "git diff 失败，检查 -Base 参数：$Base" }
$nameStatus = @($nameStatus | Where-Object { $_ -ne '' })

# 未跟踪的新文件（git diff 看不见它们）
$untracked = @(& git -C $ModPath ls-files --others --exclude-standard | Where-Object { $_ -ne '' })

if ($nameStatus.Count -eq 0 -and $untracked.Count -eq 0) {
    Write-Host ""
    Write-Host "相对 $Base 没有任何改动，不用打包。" -ForegroundColor Yellow
    exit 0
}

$zipPath = Join-Path $OutDir ("{0}_DIFF_{1}.zip" -f $projectName, $stamp)
$changes = New-Object System.Collections.ArrayList
$addList  = New-Object System.Collections.ArrayList
$modList  = New-Object System.Collections.ArrayList
$delList  = New-Object System.Collections.ArrayList
$copyList = New-Object System.Collections.ArrayList

foreach ($line in $nameStatus) {
    $parts = $line -split "`t"
    if ($parts.Count -lt 2) { continue }
    $status = $parts[0]
    $path   = $parts[$parts.Count - 1]
    switch -Regex ($status) {
        '^A' { [void]$addList.Add($path);  [void]$copyList.Add($path) }
        '^M|^T' { [void]$modList.Add($path); [void]$copyList.Add($path) }
        '^D' { [void]$delList.Add($path) }
        '^R|^C' { [void]$modList.Add($parts[1] + ' -> ' + $path); [void]$copyList.Add($path) }
    }
}
foreach ($p in $untracked) { [void]$addList.Add($p); [void]$copyList.Add($p) }

[void]$changes.Add("相对 $Base 的改动  ($(Get-Date -Format 'yyyy-MM-dd HH:mm'))")
[void]$changes.Add("")
if ($addList.Count) { [void]$changes.Add("【新增】"); foreach ($p in $addList) { [void]$changes.Add("  + $p") }; [void]$changes.Add("") }
if ($modList.Count) { [void]$changes.Add("【修改】"); foreach ($p in $modList) { [void]$changes.Add("  M $p") }; [void]$changes.Add("") }
if ($delList.Count) { [void]$changes.Add("【删除】"); foreach ($p in $delList) { [void]$changes.Add("  - $p") }; [void]$changes.Add("") }

$zip = [System.IO.Compression.ZipFile]::Open($zipPath, 'Create')
try {
    # 2. patch 文件：能看出具体哪几行变了
    $patch = & git -C $ModPath diff $Base -- . 2>$null
    if ($untracked.Count -gt 0) {
        # 未跟踪新文件也补进 patch，让对面看到全文
        foreach ($p in $untracked) {
            $full = Join-Path $ModPath ($p -replace '/','\')
            if (Test-Path -LiteralPath $full) {
                $patch += "`ndiff --git a/$p b/$p`nnew file mode 100644`n--- /dev/null`n+++ b/$p`n"
                $text = [System.IO.File]::ReadAllText($full)
                foreach ($tl in ($text -split "`r?`n")) { $patch += "+$tl`n" }
            }
        }
    }
    $tmpPatch = Join-Path ([System.IO.Path]::GetTempPath()) 'pack_changes.patch'
    [System.IO.File]::WriteAllText($tmpPatch, ($patch -join "`n"), [System.Text.UTF8Encoding]::new($false))
    [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $zip, $tmpPatch, 'changes.patch', [System.IO.Compression.CompressionLevel]::Optimal)
    Remove-Item $tmpPatch -Force

    # 3. 改动文件的完整副本，保留原相对路径
    $copied = 0
    $seen = @{}
    foreach ($rel in $copyList) {
        if ($seen.ContainsKey($rel)) { continue }
        $seen[$rel] = $true
        if (Add-FileToZip -Zip $zip -RootPath $ModPath -RelPath $rel -EntryPrefix 'files') { $copied++ }
    }

    # 4. 人话版清单
    $tmpChanges = Join-Path ([System.IO.Path]::GetTempPath()) 'pack_changes.txt'
    [System.IO.File]::WriteAllText($tmpChanges, ($changes -join "`r`n"), [System.Text.UTF8Encoding]::new($false))
    [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
        $zip, $tmpChanges, 'CHANGES.txt', [System.IO.Compression.CompressionLevel]::Optimal)
    Remove-Item $tmpChanges -Force
} finally { $zip.Dispose() }

$kb = [math]::Round((Get-Item $zipPath).Length / 1KB, 1)
Write-Host ""
Write-Host "增量包已生成： $zipPath  ($kb KB)" -ForegroundColor Green
Write-Host ("  新增 {0} / 修改 {1} / 删除 {2}  个文件" -f $addList.Count, $modList.Count, $delList.Count)
Write-Host ""
if ($addList.Count) { Write-Host "新增：" -ForegroundColor Cyan; $addList | ForEach-Object { Write-Host "  + $_" } }
if ($modList.Count) { Write-Host "修改：" -ForegroundColor Cyan; $modList | ForEach-Object { Write-Host "  M $_" } }
if ($delList.Count) { Write-Host "删除：" -ForegroundColor Cyan; $delList | ForEach-Object { Write-Host "  - $_" } }
Write-Host ""
Write-Host "传给网页端 GPT 时这样说："
Write-Host "  「这是相对上一版的增量。changes.patch 是逐行差异，files/ 下是改动文件的完整内容。原项目你已经有了。」"
