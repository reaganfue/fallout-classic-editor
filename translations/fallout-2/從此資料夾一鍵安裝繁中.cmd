@echo off
setlocal DisableDelayedExpansion
if "%~1"=="" if exist "%~dp0..\..\scripts\Install-Translation.ps1" goto integrated
set "PSModulePath=%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules;%PSModulePath%"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -File "%~dp0install_from_backup.ps1" -PackageSha256 "692bdead11f24ad3886a68ad3b6a80a95c9f5d3113e24f27e842fbfa05defc94"
set "FALLOUT2_STATUS=%errorlevel%"
if not "%FALLOUT2_STATUS%"=="0" echo Fallout 2 Traditional Chinese installation did not complete.
if /i not "%~1"=="--no-pause" pause
exit /b %FALLOUT2_STATUS%

:integrated
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -File "%~dp0..\..\scripts\Install-Translation.ps1" -Edition 2 -ConfirmTarget
set "integration_exit=%errorlevel%"
pause
exit /b %integration_exit%
