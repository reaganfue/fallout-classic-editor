@echo off
setlocal DisableDelayedExpansion
set "errorlevel="
if "%~1"=="" if exist "%~dp0..\..\scripts\Install-Translation.ps1" goto integrated
set "FALLOUT_INSTALL_ROOT=%~dp0"
set "FALLOUT_INSTALL_ENTRY=%~f0"
set "FALLOUT_PACKAGE_SHA=5999db76034ce27bb0db73dd2aaf2d3daf1bfa0d95a7c9a53a096539457a0693"
set "FALLOUT_TEST_ARGS="
set "PSModulePath=%SystemRoot%\System32\WindowsPowerShell\v1.0\Modules;%PSModulePath%"
if /i "%~1"=="--skip-steam" set "FALLOUT_TEST_ARGS=--skip-steam"
if /i "%~2"=="--skip-steam" set "FALLOUT_TEST_ARGS=--skip-steam"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -Command ^
    "$ErrorActionPreference='Stop'; $root=[IO.DirectoryInfo]::new($env:FALLOUT_INSTALL_ROOT).FullName.TrimEnd([char]92);" ^
    "foreach($name in @('FALLOUTW.EXE','MASTER.DAT','CRITTER.DAT')) { if(!(Test-Path -LiteralPath (Join-Path $root $name) -PathType Leaf)) { throw 'Place the installer and ZIP in the Fallout game folder.' } };" ^
    "$zip=Join-Path $root 'Fallout_1_ZH-Hant_Steam-300289.zip'; $unpack=$env:FALLOUT_PACKAGE_SHA -ne 'embedded' -and (Test-Path -LiteralPath $zip -PathType Leaf);" ^
    "$child=Join-Path $root 'Fallout_1_ZH-Hant\install.ps1';" ^
    "if($unpack) { $hash=[Security.Cryptography.SHA256]::Create(); $stream=[IO.File]::OpenRead($zip); try { $actual=[BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-','') } finally { $stream.Dispose(); $hash.Dispose() }; if($actual -ine $env:FALLOUT_PACKAGE_SHA) { throw 'Fallout ZIP does not match this installer or was damaged.' } } elseif(!(Test-Path -LiteralPath $child -PathType Leaf)) { throw 'Place the matching Fallout_1_ZH-Hant ZIP next to this installer, or extract the whole package.' };" ^
    "$probe=Join-Path $root ('.fallout-zh-write-'+[guid]::NewGuid().ToString('N')); try { $test=[IO.FileStream]::new($probe,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None,1,[IO.FileOptions]::DeleteOnClose); $test.Dispose() } catch [UnauthorizedAccessException] {" ^
    "if(([Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw };" ^
    "if($env:FALLOUT_INSTALL_ENTRY.Contains([char]37)) { throw 'This protected folder needs administrator permission. Run the installer as administrator.' };" ^
    "$argsLine='/d /v:off /c call '+[char]34+$env:FALLOUT_INSTALL_ENTRY+[char]34+' --elevated '+$env:FALLOUT_TEST_ARGS;" ^
    "$run=Start-Process -FilePath (Join-Path $env:SystemRoot 'System32\cmd.exe') -ArgumentList $argsLine -Verb RunAs -Wait -PassThru; exit $run.ExitCode };" ^
    "if($unpack) { $files=Get-Item -LiteralPath $env:FALLOUT_INSTALL_ENTRY,$zip -Force } else {" ^
    "$installer=Get-Item -LiteralPath $child -Force; if($installer.LinkType -or $installer.Directory.LinkType) { throw 'Expected a regular installer folder.' };" ^
    "$files=@(Get-Item -LiteralPath $env:FALLOUT_INSTALL_ENTRY -Force) + @(Get-ChildItem -LiteralPath $installer.Directory.FullName -Recurse -File -Force) };" ^
    "$files | Where-Object { !$_.LinkType -and !($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } | Unblock-File;" ^
    "$staging=$null; try { if($unpack){ $parent=(Get-Item -LiteralPath ([IO.Path]::GetTempPath())).FullName; $staging=Join-Path $parent ('Fallout1-ZH-Hant-'+[guid]::NewGuid().ToString('N')); [void][IO.Directory]::CreateDirectory($staging);" ^
    "Add-Type -AssemblyName System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::ExtractToDirectory($zip,$staging); $child=Join-Path $staging 'Fallout_1_ZH-Hant\install.ps1' };" ^
    "$runArgs=@('-NoProfile','-ExecutionPolicy','Bypass','-File',$child,'-GameDir',$root); if($env:FALLOUT_TEST_ARGS) { $runArgs+='-SkipSteam' };" ^
    "& (Join-Path $PSHOME 'powershell.exe') @runArgs; exit $LASTEXITCODE } finally { if($staging){ $entry=Get-Item -LiteralPath $staging -Force -ErrorAction SilentlyContinue;" ^
    "if($entry -and $entry.PSIsContainer -and $entry.Parent.FullName -eq $parent -and $entry.Name -match '^Fallout1-ZH-Hant-[0-9a-f]{32}$' -and !($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) { try { [IO.Directory]::Delete($entry.FullName,$true) } catch { Write-Warning ('Temporary installer files remain at '+$entry.FullName) } } } }"
set "FALLOUT_INSTALL_STATUS=%errorlevel%"
if not "%FALLOUT_INSTALL_STATUS%"=="0" echo Fallout Traditional Chinese installation returned an error.
if /i "%~1"=="--elevated" exit /b %FALLOUT_INSTALL_STATUS%
if defined FALLOUT_TEST_ARGS exit /b %FALLOUT_INSTALL_STATUS%
pause
exit /b %FALLOUT_INSTALL_STATUS%

:integrated
set "translation_dir=%~dp0"
set "translation_script=%~dp0..\..\scripts\Install-Translation.ps1"
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -NonInteractive -Command ^
    "$ErrorActionPreference = 'Stop';" ^
    "$file = Get-Item -LiteralPath $env:translation_script;" ^
    "if ($file.PSIsContainer -or $file.LinkType -or $file.Directory.LinkType) { throw ('Expected a regular file: ' + $file.FullName) };" ^
    "$dir = Get-Item -LiteralPath $env:translation_dir -Force;" ^
    "if ($dir.LinkType -or $dir.Parent.LinkType -or $dir.Name -ne 'fallout-1' -or $dir.Parent.Name -ne 'translations') { throw 'Expected the bundled translation folder.' };" ^
    "if (!(Test-Path -LiteralPath (Join-Path $dir.FullName 'master.dat'))) {" ^
    "    Get-ChildItem -LiteralPath $dir.FullName -Recurse -File -Force |" ^
    "        Where-Object { -not $_.LinkType -and -not ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) } | Unblock-File;" ^
    "};" ^
    "Unblock-File -LiteralPath $file.FullName"
if not "%errorlevel%"=="0" goto finish
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -File "%translation_script%" -Edition 1 -ConfirmTarget
:finish
set "integration_exit=%errorlevel%"
pause
exit /b %integration_exit%
