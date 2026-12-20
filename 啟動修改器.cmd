@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "editor_ps=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
set "editor_script=%~dp0scripts\Start-Editor.ps1"
set "editor_builder=%~dp0build.ps1"
set "editor_mode="
set "errorlevel="
if /i "%~1"=="--build-only" set "editor_mode=-BuildOnly"
if not "%~1"=="" if not defined editor_mode goto usage

rem Validate both bundled scripts before removing their download marks.
"%editor_ps%" -NoLogo -NoProfile -NonInteractive -Command ^
    "$ErrorActionPreference = 'Stop';" ^
    "$files = Get-Item -LiteralPath $env:editor_script, $env:editor_builder;" ^
    "foreach ($file in $files) {" ^
    "    if ($file.PSIsContainer -or $file.LinkType -or $file.Directory.LinkType) { throw ('Expected a regular file: ' + $file.FullName) }" ^
    "};" ^
    "Unblock-File -LiteralPath $files.FullName"
if not "%errorlevel%"=="0" goto failed

"%editor_ps%" -NoLogo -NoProfile -File "%editor_script%" %editor_mode%
if "%errorlevel%"=="0" exit /b 0

:failed
if defined editor_mode exit /b %errorlevel%
pause
exit /b 1

:usage
echo Usage: "%~nx0" [--build-only]
exit /b 2
