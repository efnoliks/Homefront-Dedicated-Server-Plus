param(
    [string]$Zig = 'zig',
    [string]$DotNet = 'dotnet',
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'out')
)

$ErrorActionPreference = 'Stop'
$output = [IO.Path]::GetFullPath($OutputDirectory)
$native = Join-Path $PSScriptRoot 'Native'
$gameModule = Join-Path $output 'HfdspEngine'
New-Item -ItemType Directory -Path $gameModule -Force | Out-Null

& $DotNet build (Join-Path $PSScriptRoot 'EngineProbe.csproj') -c Release --nologo `
    --disable-build-servers -p:UseSharedCompilation=false --artifacts-path (Join-Path $output 'build') -o $gameModule
if ($LASTEXITCODE) { throw 'Не удалось собрать модуль бота.' }

$library = Join-Path $output 'msimg32.dll'
& $Zig cc -target x86-windows-gnu -shared -O2 -Wall -Wextra -Werror `
    (Join-Path $native 'Bootstrap.c') (Join-Path $native 'Exports.def') -lbcrypt -o $library
if ($LASTEXITCODE) { throw 'Не удалось собрать загрузчик Windows x86.' }
