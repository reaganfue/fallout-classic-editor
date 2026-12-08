param(
    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-fA-F]{64}$')]
    [string]$PackageSha256
)

$ErrorActionPreference = 'Stop'

function Find-Fallout2SteamDirectory {
    $paths = @(
        Get-Process -Name steam -ErrorAction SilentlyContinue | ForEach-Object {
            if ($_.Path) { Split-Path -Parent $_.Path }
        }
        (Get-ItemProperty -LiteralPath 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath
        (Get-ItemProperty -LiteralPath 'HKLM:\Software\WOW6432Node\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath
        (Get-ItemProperty -LiteralPath 'HKLM:\Software\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath
    )
    $steamRoot = $paths | Where-Object {
        $_ -and (Test-Path -LiteralPath (Join-Path $_ 'steam.exe') -PathType Leaf)
    } | Select-Object -First 1
    if (!$steamRoot) {
        throw 'Steam was not found. Install and sign in to Steam first.'
    }

    $libraries = @{}
    $libraries[(Resolve-Path -LiteralPath $steamRoot).ProviderPath] = $false
    $libraryList = Join-Path $steamRoot 'steamapps\libraryfolders.vdf'
    if (Test-Path -LiteralPath $libraryList -PathType Leaf) {
        $nodes = Read-FalloutVdf ([IO.File]::ReadAllText($libraryList))
        foreach ($node in $nodes) {
            if ($node.IsSection -or !$node.Value) { continue }
            $keys = $node.KeyPath -split [char]31
            if ($keys[0] -ine 'libraryfolders' -or $keys[1] -notmatch '^\d+$') { continue }
            if ($keys.Count -ne 2 -and !($keys.Count -eq 3 -and $keys[2] -ieq 'path')) { continue }
            if (![IO.Path]::IsPathRooted($node.Value) -or !(Test-Path -LiteralPath $node.Value -PathType Container)) { continue }
            $root = (Resolve-Path -LiteralPath $node.Value).ProviderPath
            $registration = Find-FalloutVdfNode $nodes @('libraryfolders', $keys[1], 'apps', '38410')
            $libraries[$root] = $libraries[$root] -or ($null -ne $registration)
        }
    }

    $candidates = @(
        foreach ($library in $libraries.Keys) {
            $apps = Join-Path $library 'steamapps'
            $appFile = Join-Path $apps 'appmanifest_38410.acf'
            if (!(Test-Path -LiteralPath $appFile -PathType Leaf)) { continue }
            $nodes = Read-FalloutVdf ([IO.File]::ReadAllText($appFile))
            $id = Find-FalloutVdfNode $nodes @('AppState', 'appid')
            $build = Find-FalloutVdfNode $nodes @('AppState', 'buildid')
            $folder = Find-FalloutVdfNode $nodes @('AppState', 'installdir')
            if ($id.Value -ne '38410' -or $build.Value -ne '303136' -or !$folder.Value) { continue }
            if ($folder.Value -match '[\\/:]' -or $folder.Value -in @('.', '..')) { continue }
            $candidate = Join-Path (Join-Path $apps 'common') $folder.Value
            if (Test-Fallout2Directory $candidate) {
                [pscustomobject]@{ Path = (Resolve-Path -LiteralPath $candidate).ProviderPath; Registered = $libraries[$library] }
            }
        }
    )
    if ($candidates.Count -gt 1) {
        $registered = @($candidates | Where-Object Registered)
        if ($registered.Count -eq 1) { $candidates = $registered }
    }
    if ($candidates.Count -ne 1) {
        throw 'Exactly one Steam Fallout 2 installation for App 38410, Build 303136 is required.'
    }
    return $candidates[0].Path
}

$staging = $null
$status = 1
try {
    $zip = Join-Path $PSScriptRoot 'Fallout_2_ZH-Hant_Steam-303136.zip'
    if (!(Test-Path -LiteralPath $zip -PathType Leaf)) {
        throw 'Keep the matching Fallout 2 ZIP next to this one-click installer.'
    }
    $stream = [IO.File]::Open($zip, [IO.FileMode]::Open, [IO.FileAccess]::Read, [IO.FileShare]::Read)
    try {
        $digest = (Get-FileHash -InputStream $stream -Algorithm SHA256).Hash
        if ($digest -ine $PackageSha256) {
            throw 'The Fallout 2 ZIP does not match this installer or was damaged.'
        }
        $stream.Position = 0
        $tempRoot = (Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName
        $staging = Join-Path $tempRoot ('Fallout2-ZH-Backup-' + [guid]::NewGuid().ToString('N'))
        New-Item -Path $staging -ItemType Directory | Out-Null
        Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Read, $true)
        try {
            [IO.Compression.ZipFileExtensions]::ExtractToDirectory($archive, $staging)
        } finally {
            $archive.Dispose()
        }
    } finally {
        $stream.Dispose()
    }

    $package = Join-Path $staging 'Fallout_2_ZH-Hant'
    . (Join-Path $package 'resolve_game_dir.ps1')
    . (Join-Path $package 'steam_launch.ps1')
    $game = Find-Fallout2SteamDirectory
    if (Get-Process -Name fallout2, fallout2hr, fallout2-ce -ErrorAction SilentlyContinue) {
        throw 'Close Fallout 2 before installing the Traditional Chinese patch.'
    }
    Get-FalloutSteamProfile $game | Out-Null
    Write-Output "Steam Fallout 2 installation detected: $game"
    $windowsPowerShell = Join-Path $PSHOME 'powershell.exe'
    & $windowsPowerShell -NoProfile -File (Join-Path $package 'install.ps1') -GameDir $game
    if ($LASTEXITCODE) { throw "Fallout 2 installation failed with code $LASTEXITCODE." }
    & $windowsPowerShell -NoProfile -File (Join-Path $package 'verify_install.ps1') -GameDir $game
    if ($LASTEXITCODE) { throw "Fallout 2 verification failed with code $LASTEXITCODE." }
    $status = 0
} catch {
    [Console]::Error.WriteLine($_.Exception.Message)
} finally {
    if ($staging) {
        $entry = Get-Item -LiteralPath $staging -Force -ErrorAction SilentlyContinue
        if ($entry -and $entry.PSIsContainer -and $entry.Parent.FullName -eq $tempRoot -and
            $entry.Name -match '^Fallout2-ZH-Backup-[0-9a-f]{32}$' -and
            !($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            try { Remove-Item -LiteralPath $entry.FullName -Recurse -Force }
            catch { Write-Warning "Temporary files remain at $($entry.FullName)." }
        }
    }
}
exit $status
