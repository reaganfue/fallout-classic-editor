[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][ValidateSet(1, 2)][int]$Edition,
    [ValidateNotNullOrEmpty()][string]$GameDir,
    [ValidateSet('Locate', 'Discover', 'Install', 'Verify', 'Restore', 'PrepareGalaxy')][string]$Action = 'Install',
    [switch]$SkipSteam,
    [switch]$ConfirmTarget,
    [ValidateSet('Steam', 'GOG')][string]$Platform,
    [switch]$Utf8Output
)

function Find-FalloutSteamInstalls {
    param([int]$Edition)

    $appId = if ($Edition -eq 1) { '38400' } else { '38410' }
    $testGame = if ($Edition -eq 1) { 'Test-FalloutDirectory' } else { 'Test-Fallout2Directory' }
    $steamRoots = @(
        Get-Process -Name steam -ErrorAction SilentlyContinue |
            ForEach-Object { if ($_.Path) { Split-Path -Parent $_.Path } }
        (Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
        (Get-ItemProperty -LiteralPath 'HKLM:\Software\WOW6432Node\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath
        (Get-ItemProperty -LiteralPath 'HKLM:\Software\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath
    ) | Where-Object { $_ } | Sort-Object -Unique

    $libraries = @{}
    foreach ($root in $steamRoots) {
        if (!$root -or !(Test-Path -LiteralPath (Join-Path $root 'steam.exe') -PathType Leaf)) { continue }
        $root = (Get-Item -LiteralPath $root).FullName
        $libraries[$root] = $true
        $vdfPath = Join-Path $root 'steamapps\libraryfolders.vdf'
        if (!(Test-Path -LiteralPath $vdfPath -PathType Leaf)) { continue }
        try { $nodes = Read-FalloutVdf ([IO.File]::ReadAllText($vdfPath)) }
        catch { throw "無法讀取 Steam 遊戲庫清單：$vdfPath" }
        foreach ($node in $nodes) {
            if ($node.IsSection -or !$node.Value) { continue }
            $keys = $node.KeyPath -split [char]31
            if ($keys[0] -ine 'libraryfolders' -or $keys[1] -notmatch '^\d+$') { continue }
            # Older Steam clients use a numbered string. Newer clients store the path in a subsection.
            if ($keys.Count -ne 2 -and !($keys.Count -eq 3 -and $keys[2] -ieq 'path')) { continue }
            if ($node.Value -notmatch '^(?:[A-Za-z]:[\\/]|\\\\[^\\/]+[\\/][^\\/]+)') { continue }
            if (Test-Path -LiteralPath $node.Value -PathType Container) {
                $libraries[(Get-Item -LiteralPath $node.Value).FullName] = $true
            }
        }
    }

    $games = @{}
    foreach ($library in $libraries.Keys) {
        $apps = Join-Path $library 'steamapps'
        $manifest = Join-Path $apps "appmanifest_$appId.acf"
        if (!(Test-Path -LiteralPath $manifest -PathType Leaf)) { continue }
        try {
            $nodes = Read-FalloutVdf ([IO.File]::ReadAllText($manifest))
            $app = Find-FalloutVdfNode $nodes @('AppState', 'appid')
            $version = Find-FalloutVdfNode $nodes @('AppState', 'buildid')
            $folder = (Find-FalloutVdfNode $nodes @('AppState', 'installdir')).Value
        } catch { throw "無法讀取 Steam 遊戲資訊：$manifest" }
        if ($app.Value -ne $appId -or [string]::IsNullOrWhiteSpace($folder)) { continue }
        if ($folder.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -ge 0 -or $folder -match '[. ]$') { continue }
        $candidate = Join-Path (Join-Path $apps 'common') $folder
        if (& $testGame $candidate) {
            $path = (Get-Item -LiteralPath $candidate).FullName
            $games[$path] = $version.Value
        }
    }
    foreach ($path in ($games.Keys | Sort-Object)) {
        [pscustomobject]@{ Path = $path; Build = $games[$path] }
    }
}

function Find-FalloutGogInstalls {
    param([int]$Edition)

    if ($Edition -eq 1) {
        $ids = '1440148836', '1440166342', '1'
        $folders = 'Fallout', 'Fallout Classic'
        $testGame = 'Test-FalloutDirectory'
    } else {
        $ids = '1440151285', '1440166436', '2'
        $folders = 'Fallout 2', 'Fallout2', 'Fallout 2 Classic'
        $testGame = 'Test-Fallout2Directory'
    }

    $registryRoots = 'HKLM:\Software\WOW6432Node', 'HKLM:\Software', 'HKCU:\Software'
    $paths = @(
        foreach ($root in $registryRoots) {
            foreach ($id in $ids) {
                $game = Get-ItemProperty -LiteralPath "$root\GOG.com\Games\$id" -ErrorAction SilentlyContinue
                $game.Path

                # Standalone GOG installers can be registered without a Galaxy client.
                $uninstallPath = "$root\Microsoft\Windows\CurrentVersion\Uninstall\{0}_is1" -f $id
                $uninstall = Get-ItemProperty -LiteralPath $uninstallPath -ErrorAction SilentlyContinue
                if ($uninstall.Publisher -eq 'GOG.com') { $uninstall.InstallLocation }
            }
        }
    )

    $libraries = @(
        foreach ($root in $registryRoots) {
            $settings = Get-ItemProperty -LiteralPath "$root\GOG.com\GalaxyClient\paths" -ErrorAction SilentlyContinue
            $settings.Library
        }
        foreach ($folder in @($env:ProgramFiles, [Environment]::GetEnvironmentVariable('ProgramFiles(x86)')) | Where-Object { $_ }) {
            Join-Path $folder 'GOG Galaxy\Games'
        }
        foreach ($drive in [IO.DriveInfo]::GetDrives()) {
            if ($drive.DriveType -eq [IO.DriveType]::Fixed) { [IO.Path]::Combine($drive.Name, 'GOG Games') }
        }
    )

    foreach ($library in $libraries) {
        if ($library -notmatch '^(?:[A-Za-z]:[\\/]|\\\\[^\\/]+[\\/][^\\/]+)' -or ![IO.Directory]::Exists($library)) { continue }
        foreach ($folder in $folders) {
            $candidate = [IO.Path]::Combine($library, $folder)
            foreach ($id in $ids) {
                if ([IO.File]::Exists((Join-Path $candidate "goggame-$id.info"))) {
                    $paths += $candidate
                    break
                }
            }
        }
    }

    @(
        foreach ($path in $paths) {
            if ($path -notmatch '^(?:[A-Za-z]:[\\/]|\\\\[^\\/]+[\\/][^\\/]+)') { continue }
            if (& $testGame $path) {
                $fullPath = (Get-Item -LiteralPath $path).FullName
                if ($fullPath.Length -gt 3) { $fullPath = $fullPath.TrimEnd('\', '/') }
                $fullPath
            }
        }
    ) | Sort-Object -Unique
}

function Find-FalloutTargets {
    param([int]$Edition, [string]$Build, [string]$Platform)

    try { $steam = @(Find-FalloutSteamInstalls -Edition $Edition) }
    catch {
        if ($Platform -eq 'Steam') { throw }
        Write-Verbose $_.Exception.Message
        $steam = @()
    }

    if ($Platform -ne 'GOG') {
        foreach ($item in $steam) {
            if ($item.Build -eq $Build) { [pscustomobject]@{ Platform = 'Steam'; Path = $item.Path } }
        }
    }
    if ($Platform -ne 'Steam') {
        foreach ($path in @(Find-FalloutGogInstalls -Edition $Edition)) {
            if ($path -notin $steam.Path) { [pscustomobject]@{ Platform = 'GOG'; Path = $path } }
        }
    }
}

$ErrorActionPreference = 'Stop'
$locationQuery = $Action -in 'Locate', 'Discover'
if ($Utf8Output -or $locationQuery) { [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false) }
$staging = $null
$result = 1
$originalModulePath = [Environment]::GetEnvironmentVariable('PSModulePath', 'Process')
try {
    # A GUI built from pwsh can pass its module list to Windows PowerShell 5.1 and its child installers.
    $systemModules = [IO.Path]::Combine([Environment]::SystemDirectory, 'WindowsPowerShell\v1.0\Modules')
    $modulePaths = [Collections.Generic.List[string]]::new()
    $seenPaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($path in @($systemModules) + @($originalModulePath -split ';')) {
        if ($path -and $seenPaths.Add($path.TrimEnd('\', '/'))) { $modulePaths.Add($path) }
    }
    [Environment]::SetEnvironmentVariable('PSModulePath', ($modulePaths -join ';'), 'Process')
    $build = if ($Edition -eq 1) { '300289' } else { '303136' }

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
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read, $true)
        try {
            $tempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName
            $staging = Join-Path $tempRoot ('Fallout-ZH-' + [Guid]::NewGuid().ToString('N'))
            [IO.Directory]::CreateDirectory($staging) | Out-Null
            $package = Join-Path $staging "Fallout_${Edition}_ZH-Hant"
            if ($locationQuery) {
                [IO.Directory]::CreateDirectory($package) | Out-Null
                foreach ($helper in 'resolve_game_dir.ps1', 'steam_launch.ps1') {
                    $file = $archive.GetEntry("Fallout_${Edition}_ZH-Hant/$helper")
                    if (!$file) { throw "中文包缺少定位工具：$helper" }
                    [IO.Compression.ZipFileExtensions]::ExtractToFile($file, (Join-Path $package $helper))
                }
            } else {
                [IO.Compression.ZipFileExtensions]::ExtractToDirectory($archive, $staging)
            }
            . (Join-Path $package 'resolve_game_dir.ps1')
            . (Join-Path $package 'steam_launch.ps1')
        }
        finally { $archive.Dispose() }
    } finally { $stream.Dispose() }

    if ($Action -eq 'Locate') {
        # Keep the original one-path Steam contract for callers of Locate.
        $steamTargets = @(Find-FalloutTargets -Edition $Edition -Build $build -Platform Steam)
        $appId = if ($Edition -eq 1) { '38400' } else { '38410' }
        if ($steamTargets.Count -eq 0) { throw "找不到《異塵餘生 $Edition》的 Steam 版（App $appId，Build $build）。請確認已安裝此版本。" }
        if ($steamTargets.Count -gt 1) { throw "找到多份符合條件的安裝，請指定 -GameDir：$($steamTargets.Path -join '、')" }
        [Console]::WriteLine($steamTargets[0].Path)
        exit 0
    }

    if ($Action -eq 'PrepareGalaxy') {
        if ($Platform -eq 'Steam') { throw '準備 Galaxy 啟動檔時請選擇 GOG。' }
        $Platform = 'GOG'
    }
    if ($Action -eq 'Discover') {
        $targets = @(Find-FalloutTargets -Edition $Edition -Build $build -Platform $Platform)
        [Console]::WriteLine((ConvertTo-Json -InputObject $targets -Compress))
        exit 0
    }

    if ($GameDir) {
        $testGame = if ($Edition -eq 1) { 'Test-FalloutDirectory' } else { 'Test-Fallout2Directory' }
        if (!(& $testGame $GameDir)) { throw "請選第 ${Edition} 代的原版遊戲根目錄。" }
        $gameRoot = (Get-Item -LiteralPath $GameDir).FullName
        if ($gameRoot.Length -gt 3) { $gameRoot = $gameRoot.TrimEnd('\', '/') }
        if ($Platform -eq 'GOG') {
            $knownSteam = @()
            try { $knownSteam = @(Find-FalloutSteamInstalls -Edition $Edition) }
            catch { Write-Verbose $_.Exception.Message }
            if ($gameRoot -in $knownSteam.Path) { throw '指定資料夾屬於 Steam，請選擇 GOG 的遊戲根目錄。' }
        }
    } else {
        # Legacy -SkipSteam without an explicit platform only controls Steam launch settings.
        $findPlatform = $Platform
        if ($SkipSteam -and !$findPlatform) { $findPlatform = 'Steam' }
        $targets = @(Find-FalloutTargets -Edition $Edition -Build $build -Platform $findPlatform)
        $platformFilter = if ($findPlatform) { $findPlatform } else { 'Steam 或 GOG' }
        if ($targets.Count -eq 0) { throw "找不到《異塵餘生 $Edition》的 $platformFilter 遊戲。請確認已安裝，或指定 -GameDir。" }

        $index = 0
        if ($targets.Count -gt 1) {
            if (!$ConfirmTarget -or $Action -ne 'Install') {
                throw "找到多份遊戲，請指定 -GameDir 與 -Platform：$($targets.Path -join '、')"
            }
            for ($i = 0; $i -lt $targets.Count; $i++) {
                $target = $targets[$i]
                Write-Host ("{0}. [{1}] {2}" -f ($i + 1), $target.Platform, $target.Path)
            }
            Write-Host '輸入遊戲編號，或直接按 Enter 取消。'
            $choice = [Console]::ReadLine()
            if ([string]::IsNullOrWhiteSpace($choice)) {
                Write-Host '已取消安裝。'
                exit 0
            }
            if (![int]::TryParse($choice, [ref]$index) -or $index -lt 1 -or $index -gt $targets.Count) {
                throw '遊戲編號無效。'
            }
            $index--
        }
        $gameRoot = $targets[$index].Path
        $Platform = $targets[$index].Platform
    }
    $routeSteam = !$SkipSteam -and $Platform -ne 'GOG'
    if ($Platform -eq 'GOG') {
        $galaxyModule = Join-Path $PSScriptRoot 'Galaxy-Launch.ps1'
        if (!(Test-Path -LiteralPath $galaxyModule -PathType Leaf)) { throw '找不到 Galaxy 啟動檔安裝工具，請重新解壓完整整合包。' }
        $moduleFile = Get-Item -LiteralPath $galaxyModule
        if ($moduleFile.LinkType -or $moduleFile.Directory.LinkType) {
            throw '請使用完整解壓的 Galaxy 啟動檔安裝工具，不能使用連結。'
        }
        Unblock-File -LiteralPath $moduleFile.FullName
        . $galaxyModule
    }
    if ($ConfirmTarget -and $Action -eq 'Install') {
        $destinationLabel = if ($Platform) { "[$Platform] $gameRoot" } else { $gameRoot }
        Write-Host "《異塵餘生 $Edition》繁中補丁將安裝到：$destinationLabel"
        if ($routeSteam) {
            Write-Host '安裝器會設定目前 Steam 帳戶的遊戲啟動選項，必要時會關閉並重新開啟 Steam。請先結束其他 Steam 遊戲。'
        }
        Write-Host '確定安裝嗎？輸入 Y 繼續，或直接按 Enter 取消。'
        if ([Console]::ReadLine() -ine 'Y') {
            Write-Host '已取消安裝。'
            exit 0
        }
    }
    $processNames = if ($Edition -eq 1) { 'falloutw', 'fallout-ce', 'fallout' } else { 'fallout2', 'fallout2hr', 'fallout2-ce' }
    if ($Action -ne 'Verify' -and (Get-Process -Name $processNames -ErrorAction SilentlyContinue)) {
        throw "請先關閉第 ${Edition} 代遊戲。"
    }
    if ($routeSteam) {
        Get-FalloutSteamProfile $gameRoot | Out-Null
        Get-FalloutSteamOption $gameRoot | Out-Null
    }
    $steps = switch ($Action) {
        'Install' { 'install.ps1', 'verify_install.ps1' }
        'Verify'  { 'verify_install.ps1' }
        'PrepareGalaxy' { 'verify_install.ps1' }
        'Restore' { 'restore_backup.ps1' }
    }
    $options = @('-GameDir', $gameRoot)
    if (!$routeSteam) { $options += '-SkipSteam' }
    $engine = Join-Path $env:SystemRoot 'System32\WindowsPowerShell\v1.0\powershell.exe'
    foreach ($step in $steps) {
        & $engine -NoProfile -NonInteractive -File (Join-Path $package $step) @options
        if ($LASTEXITCODE -ne 0) { throw "$step 執行失敗（代碼 $LASTEXITCODE），請查看上方訊息。" }
    }

    if ($Platform -eq 'GOG') {
        Invoke-GogLauncher -Edition $Edition -GameRoot $gameRoot -PackageRoot $package -StagingRoot $staging -Action $Action
    }
    $result = 0
} catch {
    if ($Action -eq 'Locate') { [Console]::Error.WriteLine("無法定位 Steam 遊戲：$($_.Exception.Message)") }
    else { [Console]::Error.WriteLine($_.Exception.Message) }
} finally {
    if ($staging) {
        $entry = Get-Item -LiteralPath $staging -ErrorAction SilentlyContinue
        if ($entry -and $entry.Parent.FullName -eq $tempRoot -and $entry.Name -match '^Fallout-ZH-[0-9a-f]{32}$' -and
            !($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            try { Remove-Item -LiteralPath $entry.FullName -Recurse -Force }
            catch { Write-Warning "暫存資料夾仍在 $staging" }
        }
    }
    [Environment]::SetEnvironmentVariable('PSModulePath', $originalModulePath, 'Process')
}
exit $result
