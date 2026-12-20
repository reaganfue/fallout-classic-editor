@echo off
setlocal DisableDelayedExpansion
set "integrated="
if "%~1"=="" if exist "%~dp0..\..\scripts\Install-Translation.ps1" set "integrated=1"
set "translation_script=%~dp0install_from_backup.ps1"
if defined integrated set "translation_script=%~dp0..\..\scripts\Install-Translation.ps1"
set "errorlevel="
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command ^
    "$ErrorActionPreference = 'Stop';" ^
    "$file = Get-Item -LiteralPath $env:translation_script;" ^
    "if ($file.PSIsContainer -or $file.LinkType -or $file.Directory.LinkType) { throw ('Expected a regular file: ' + $file.FullName) };" ^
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
