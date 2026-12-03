param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'))

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    $compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) {
    throw 'The Windows .NET Framework C# compiler was not found.'
}

$sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -File -Filter '*.cs' |
    Sort-Object Name | Select-Object -ExpandProperty FullName)
if ($sources.Count -eq 0) {
    throw 'No editor sources found.'
}

$destination = [IO.Path]::GetFullPath($OutputDirectory)
[IO.Directory]::CreateDirectory($destination) | Out-Null
$executable = Join-Path $destination 'Fallout存檔與物品編輯器-刪除功能版.exe'
$options = @('/nologo', '/utf8output', '/langversion:5', '/target:winexe', '/optimize+',
    '/warn:4', '/warnaserror+', '/reference:System.Windows.Forms.dll',
    '/reference:System.Drawing.dll', '/reference:System.Runtime.Serialization.dll', ('/out:' + $executable))
& $compiler @options @sources
if ($LASTEXITCODE -ne 0) {
    throw "Editor build failed with exit code $LASTEXITCODE."
}
Get-Item -LiteralPath $executable
