function Invoke-GogLauncher {
    param(
        [ValidateSet(1, 2)][int]$Edition,
        [string]$GameRoot,
        [string]$PackageRoot,
        [string]$StagingRoot,
        [ValidateSet('Install', 'PrepareGalaxy', 'Verify', 'Restore')][string]$Action
    )

    # Reuse the package's checked paths, write lock, digests and rollback. The caller authenticates the ZIP.
    $source = Join-Path $PSScriptRoot 'GalaxyLauncher.cs'
    . (Join-Path $PackageRoot 'patch_common.ps1')
    . (Join-Path $PackageRoot 'patch_upgrade.ps1')

    $editionFolder = if ($Edition -eq 1) { 'Fallout_ZH_Hant' } else { 'Fallout2_ZH_Hant' }
    $launcher = "Launch_$editionFolder.exe"
    $receipt = ".$editionFolder-galaxy.sha256"
    $exePath = Get-CheckedPath $GameRoot $launcher
    $receiptPath = Get-CheckedPath $GameRoot $receipt

    $lock = New-PatchLock $GameRoot
    try {
        $installedHash = if ([IO.File]::Exists($exePath)) { Get-PatchFileDigest $exePath } else { '' }
        $receiptHash = ''
        $record = @()
        $hasReceipt = [IO.File]::Exists($receiptPath)
        if ($hasReceipt -and [IO.FileInfo]::new($receiptPath).Length -eq 129) {
            [byte[]]$bytes = [IO.File]::ReadAllBytes($receiptPath)
            $receiptHash = Get-PatchBytesDigest $bytes
            $text = [Text.Encoding]::ASCII.GetString($bytes)
            if ($text -cmatch '\A[A-F0-9]{64} [A-F0-9]{64}\z') {
                $record = $text.Split(' ')
            }
        }
        if (($hasReceipt -and !$record.Count) -or
            ($installedHash -and (!$record.Count -or $installedHash -cne $record[1]))) {
            $message = "Galaxy 啟動檔與登記不符：$exePath"
            if ($Action -eq 'Restore') {
                Write-Warning "$message。已保留原檔。"
                return
            }
            throw $message
        }

        if ($Action -eq 'Restore') {
            if (!$receiptHash) { return }
            $operations = @(
                if ($installedHash) { New-PatchFileOperation -RelativePath $launcher -Before $installedHash }
                New-PatchFileOperation -RelativePath $receipt -Before $receiptHash
            )
            Invoke-PatchTransaction -Root $GameRoot -Operations $operations -Verify {
                if ([IO.File]::Exists($exePath) -or [IO.File]::Exists($receiptPath)) {
                    throw 'Galaxy 啟動檔還原後仍存在。'
                }
            }
            return
        }
        if ($Action -eq 'Verify') {
            if ($receiptHash -and !$installedHash) { throw "缺少已登記的 Galaxy 啟動檔：$exePath" }
            if ($installedHash) { Write-Host "已驗證 Galaxy 啟動檔：$exePath" }
            return
        }

        # Check the installed engine and templates again while the package lock is held.
        $manifest = Read-PatchMetadata -Path (Get-CheckedPath $GameRoot $StateFileName) -InstallState
        $engine = if ($Edition -eq 1) { 'fallout-ce.exe' } else { 'fallout2-ce.exe' }
        $config = if ($Edition -eq 1) { 'fallout.default.cfg' } else { 'fallout2.default.cfg' }
        $resolution = if ($Edition -eq 1) { 'f1_res.default.ini' } else { 'f2_res.default.ini' }
        $required = @("$editionFolder/$engine", "$editionFolder/$config")
        $resolutionPath = "$editionFolder/$resolution"
        if ($manifest.Managed[$resolutionPath]) { $required += $resolutionPath }
        foreach ($relative in $required) {
            if (!$manifest.Managed[$relative] -or !(Test-FileDigest (Get-CheckedPath $GameRoot $relative) $manifest.Managed[$relative])) {
                throw "請先完成繁中安裝驗證：$relative"
            }
        }

        [byte[]]$sourceBytes = [IO.File]::ReadAllBytes($source)
        $sourceHash = Get-PatchBytesDigest $sourceBytes
        if (!$installedHash -or $record[0] -cne $sourceHash) {
            $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
            if (![IO.File]::Exists($compiler)) {
                $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
            }
            if (![IO.File]::Exists($compiler)) { throw '找不到 Windows .NET Framework C# 編譯器。' }

            $compileSource = Join-Path $StagingRoot 'GalaxyLauncher.cs'
            $compiled = Join-Path $StagingRoot $launcher
            [IO.File]::WriteAllBytes($compileSource, $sourceBytes)
            $options = @('/nologo', '/langversion:5', '/codepage:65001', '/target:winexe', '/optimize+',
                '/warnaserror+', '/reference:System.Windows.Forms.dll', ('/out:' + $compiled))
            if ($Edition -eq 2) { $options += '/define:FALLOUT2' }
            & $compiler @options $compileSource | Out-Host
            if ($LASTEXITCODE -ne 0 -or ![IO.File]::Exists($compiled)) { throw 'Galaxy 啟動檔建置失敗。' }
            $newHash = Get-PatchFileDigest $compiled
            [byte[]]$newReceipt = [Text.Encoding]::ASCII.GetBytes("$sourceHash $newHash")
            $newReceiptHash = Get-PatchBytesDigest $newReceipt
            $operations = @(
                New-PatchFileOperation -RelativePath $launcher -Before $installedHash -After $newHash -Source $compiled
                New-PatchFileOperation -RelativePath $receipt -Before $receiptHash -After $newReceiptHash -Bytes $newReceipt
            )
            Invoke-PatchTransaction -Root $GameRoot -Operations $operations -Verify {
                if (!(Test-FileDigest $exePath $newHash) -or !(Test-FileDigest $receiptPath $newReceiptHash)) {
                    throw 'Galaxy 啟動檔寫入後的驗證失敗。'
                }
            }
        }
        Write-Host "GOG Galaxy 預設執行檔：$exePath"
    } finally {
        $lock.Dispose()
    }
}
