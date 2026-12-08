param([switch]$BuildOnly)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$editorName = 'Fallout存檔與物品編輯器-刪除功能版.exe'
$editor = Join-Path $dist $editorName
$builder = Join-Path $root 'build.ps1'
$manifest = Join-Path $dist '.editor-build'

try {
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $root 'src') -File -Filter '*.cs' | Sort-Object Name)
    if (!$sources.Count -or !(Test-Path -LiteralPath $builder -PathType Leaf)) {
        throw '找不到編輯器原始碼或建置腳本。請先完整解壓縮下載的 ZIP。'
    }
    $inputs = @(Get-Item -LiteralPath $builder) + $sources
    $hasher = [Security.Cryptography.SHA256]::Create()
    try {
        $fingerprint = ($inputs | ForEach-Object {
            $_.Name + ' ' + [BitConverter]::ToString($hasher.ComputeHash([IO.File]::ReadAllBytes($_.FullName)))
        }) -join "`n"
        # Two double-clicks from the same folder must not publish competing builds.
        $folderId = [BitConverter]::ToString($hasher.ComputeHash([Text.Encoding]::UTF8.GetBytes($dist.ToUpperInvariant())))
    } finally { $hasher.Dispose() }
    $lock = New-Object Threading.Mutex($false, ('Local\FalloutClassicEditor-' + $folderId))
    try {
        try { $null = $lock.WaitOne() } catch [Threading.AbandonedMutexException] { }
        try {
            if ($BuildOnly -or !(Test-Path -LiteralPath $editor -PathType Leaf) -or
                !(Test-Path -LiteralPath $manifest -PathType Leaf) -or [IO.File]::ReadAllText($manifest) -cne $fingerprint) {
                Write-Host '正在建置異塵餘生存檔與物品編輯器…'
                $staging = Join-Path $dist ([Guid]::NewGuid().ToString('N'))
                $stagedEditor = Join-Path $staging $editorName
                try {
                    & $builder -OutputDirectory $staging | Out-Host
                    if ([IO.File]::Exists($editor)) {
                        [IO.File]::Replace($stagedEditor, $editor, [Management.Automation.Language.NullString]::Value)
                    } else {
                        [IO.File]::Move($stagedEditor, $editor)
                    }
                    [IO.File]::WriteAllText($manifest, $fingerprint)
                } finally {
                    if ([IO.File]::Exists($stagedEditor)) { [IO.File]::Delete($stagedEditor) }
                    if ([IO.Directory]::Exists($staging)) { [IO.Directory]::Delete($staging) }
                }
            }
        } finally { $lock.ReleaseMutex() }
    } finally { $lock.Dispose() }

    if ($BuildOnly) { Write-Host "編輯器已建置：$editor" }
    else { Start-Process -FilePath $editor -WorkingDirectory $dist }
} catch {
    [Console]::Error.WriteLine('無法啟動或建置編輯器。若編輯器仍在執行，請先關閉再試。')
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}
