@echo off
setlocal EnableExtensions DisableDelayedExpansion
set "editor_ps=%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe"
set "editor_root=%~dp0"
set "editor_script=%~dp0scripts\Start-Editor.ps1"
set "editor_builder=%~dp0build.ps1"
set "editor_mode="
set "errorlevel="
if /i "%~1"=="--build-only" set "editor_mode=-BuildOnly"
if not "%~1"=="" if not defined editor_mode goto usage

rem Check both entry scripts before unblocking regular files under this launcher.
"%editor_ps%" -NoLogo -NoProfile -NonInteractive -Command ^
    "$ErrorActionPreference = 'Stop';" ^
    "$root = Get-Item -LiteralPath $env:editor_root -Force;" ^
    "if ($root.LinkType -or -not $root.Parent) { throw 'Expected a regular editor folder.' }" ^
    "$scripts = Get-Item -LiteralPath $env:editor_script, $env:editor_builder -Force;" ^
    "foreach ($file in $scripts) {" ^
    "    if ($file.PSIsContainer -or $file.LinkType -or $file.Directory.LinkType) { throw ('Expected a regular file: ' + $file.FullName) }" ^
    "};" ^
    "Get-ChildItem -LiteralPath $root.FullName -Recurse -File -Force |" ^
    "    Where-Object { -not $_.LinkType -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } |" ^
    "    Unblock-File"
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
