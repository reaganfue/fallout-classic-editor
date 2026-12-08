@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "editor_ps=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
set "editor_script=%~dp0scripts\Start-Editor.ps1"
if /i "%~1"=="--build-only" goto build
if not "%~1"=="" goto usage
"%editor_ps%" -NoLogo -NoProfile -File "%editor_script%"
if not errorlevel 1 exit /b 0
pause
exit /b 1

:build
"%editor_ps%" -NoLogo -NoProfile -File "%editor_script%" -BuildOnly
exit /b %errorlevel%

:usage
echo Usage: "%~nx0" [--build-only]
exit /b 2
