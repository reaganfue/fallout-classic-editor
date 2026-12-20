@echo off
setlocal DisableDelayedExpansion
set "integrated="
set "translation_dir=%~dp0"
set "translation_entry=%~f0"
if "%~1"=="" if exist "%~dp0..\..\scripts\Install-Translation.ps1" set "integrated=1"
set "translation_script=%~dp0install_from_backup.ps1"
if defined integrated set "translation_script=%~dp0..\..\scripts\Install-Translation.ps1"
set "errorlevel="
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command ^
    "$ErrorActionPreference = 'Stop';" ^
    "$file = Get-Item -LiteralPath $env:translation_script;" ^
    "if ($file.PSIsContainer -or $file.LinkType -or $file.Directory.LinkType) { throw ('Expected a regular file: ' + $file.FullName) };" ^
    "if ($env:integrated) {" ^
    "$dir = Get-Item -LiteralPath $env:translation_dir -Force;" ^
    "if ($dir.LinkType -or $dir.Parent.LinkType -or $dir.Name -ne 'fallout-2' -or $dir.Parent.Name -ne 'translations') { throw 'Expected the bundled translation folder.' };" ^
    "if (!(Test-Path -LiteralPath (Join-Path $dir.FullName 'master.dat'))) {" ^
    "    Get-ChildItem -LiteralPath $dir.FullName -Recurse -File -Force |" ^
    "        Where-Object { -not $_.LinkType -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } | Unblock-File;" ^
    "};" ^
    "} else {" ^
    "    $zip = Join-Path $env:translation_dir 'Fallout_2_ZH-Hant_Steam-303136.zip';" ^
    "    Get-Item -LiteralPath $env:translation_entry,$zip -Force | Where-Object { -not $_.PSIsContainer -and -not $_.LinkType -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } | Unblock-File;" ^
    "};" ^
    "Unblock-File -LiteralPath $file.FullName"
if not "%errorlevel%"=="0" goto finish
if defined integrated goto integrated
set "PSModulePath=%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules;%PSModulePath%"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File "%translation_script%" -PackageSha256 "692bdead11f24ad3886a68ad3b6a80a95c9f5d3113e24f27e842fbfa05defc94"
goto finish

:integrated
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -File "%translation_script%" -Edition 2 -ConfirmTarget

:finish
set "FALLOUT2_STATUS=%errorlevel%"
if not "%FALLOUT2_STATUS%"=="0" echo Fallout 2 Traditional Chinese installation did not complete.
if /i not "%~1"=="--no-pause" pause
exit /b %FALLOUT2_STATUS%
