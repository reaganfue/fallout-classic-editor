[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][ValidateSet(1, 2)][int]$Edition,
    [Parameter(Mandatory = $true)][ValidateNotNullOrEmpty()][string]$GameDir,
    [ValidateSet('Install', 'Verify', 'Restore')][string]$Action = 'Install',
    [switch]$SkipSteam
)

$ErrorActionPreference = 'Stop'
$staging = $null
$result = 1
try {
    $game = Get-Item -LiteralPath $GameDir
    if (!$game.PSIsContainer) { throw '請選 Steam 遊戲的安裝資料夾。' }
    $gameRoot = $game.FullName
    $build = if ($Edition -eq 1) { '300289' } else { '303136' }
    $gameExe = if ($Edition -eq 1) { 'FALLOUTW.EXE' } else { 'fallout2.exe' }
    if (!(Test-Path -LiteralPath (Join-Path $gameRoot $gameExe) -PathType Leaf)) {
        throw "請選第 ${Edition} 代 Steam 原版遊戲根目錄，裡面應有 $gameExe。"
    }
    $processNames = if ($Edition -eq 1) { 'falloutw', 'fallout-ce', 'fallout' } else { 'fallout2', 'fallout2hr', 'fallout2-ce' }
    if ($Action -ne 'Verify' -and (Get-Process -Name $processNames -ErrorAction SilentlyContinue)) {
        throw "請先關閉第 ${Edition} 代遊戲。"
    }

    $folder = Join-Path (Split-Path -Parent $PSScriptRoot) "translations\fallout-$Edition"
    $zipName = "Fallout_${Edition}_ZH-Hant_Steam-${build}.zip"
    $zipPath = Join-Path $folder $zipName
    $checksum = [IO.File]::ReadAllText("$zipPath.sha256").Trim()
    if ($checksum -notmatch ('^([0-9a-fA-F]{64})\s+\*?' + [regex]::Escape($zipName) + '$')) {
        throw "校驗清單格式錯誤：$zipName.sha256"
    }
    $expected = $Matches[1]
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $stream = [IO.File]::Open($zipPath, 'Open', 'Read', 'Read')
    try {
        if ((Get-FileHash -Algorithm SHA256 -InputStream $stream).Hash -ine $expected) {
            throw "中文包 SHA-256 不符，請重新取得完整的 $zipName。"
        }
        $stream.Position = 0
        $tempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName
        $staging = Join-Path $tempRoot ('Fallout-ZH-' + [Guid]::NewGuid().ToString('N'))
        [IO.Directory]::CreateDirectory($staging) | Out-Null
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read, $true)
        try { [IO.Compression.ZipFileExtensions]::ExtractToDirectory($archive, $staging) }
        finally { $archive.Dispose() }
    } finally { $stream.Dispose() }

    $package = Join-Path $staging "Fallout_${Edition}_ZH-Hant"
    if (!$SkipSteam) {
        . (Join-Path $package 'steam_launch.ps1')
        Get-FalloutSteamProfile $gameRoot | Out-Null
        Get-FalloutSteamOption $gameRoot | Out-Null
    }
    $steps = switch ($Action) {
        'Install' { 'install.ps1', 'verify_install.ps1' }
        'Verify'  { 'verify_install.ps1' }
        'Restore' { 'restore_backup.ps1' }
    }
    $options = @('-GameDir', $gameRoot)
    if ($SkipSteam) { $options += '-SkipSteam' }
    $engine = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    foreach ($step in $steps) {
        & $engine -NoProfile -NonInteractive -File (Join-Path $package $step) @options
        if ($LASTEXITCODE -ne 0) { throw "$step 執行失敗（代碼 $LASTEXITCODE），請查看上方訊息。" }
    }
    $result = 0
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
} finally {
    if ($staging) {
        $entry = Get-Item -LiteralPath $staging -ErrorAction SilentlyContinue
        if ($entry -and $entry.Parent.FullName -eq $tempRoot -and $entry.Name -match '^Fallout-ZH-[0-9a-f]{32}$' -and
            !($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            try { Remove-Item -LiteralPath $entry.FullName -Recurse -Force }
            catch { Write-Warning "暫存資料夾仍在 $staging" }
        }
    }
}
exit $result
