param(
    [Parameter(Mandatory = $true)]
    [string]$RuntimeDirectory,
    [string]$OutputDirectory = (Join-Path (Split-Path -Parent $PSScriptRoot) 'dist'),
    [string]$EngineModuleDirectory = (Join-Path $PSScriptRoot 'Bots\EngineProbe\out')
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$runtime = (Resolve-Path -LiteralPath $RuntimeDirectory).Path
$license = Join-Path $root 'LICENSE'
$notices = Join-Path $root 'THIRD-PARTY-NOTICES.txt'
$destination = [IO.Path]::GetFullPath($OutputDirectory)
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('hfdsp-build-' + [Guid]::NewGuid().ToString('N'))
New-Item -Path $temporary -ItemType Directory | Out-Null

try {
    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $archive = Join-Path $temporary 'dotnet-x86.zip'
    $zip = [IO.Compression.ZipFile]::Open($archive, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $files = foreach ($name in 'dotnet.exe', 'LICENSE.txt', 'ThirdPartyNotices.txt') {
            Get-Item -LiteralPath (Join-Path $runtime $name)
        }
        $runtimeFiles = foreach ($name in 'host\fxr', 'shared\Microsoft.NETCore.App') {
            $versions = @(Get-ChildItem -LiteralPath (Join-Path $runtime $name) -Directory -Filter '10.*')
            if (!$versions) { throw ('В этой папке отсутствует .NET 10: ' + $runtime) }
            foreach ($version in $versions) { Get-ChildItem -LiteralPath $version.FullName -File -Recurse }
        }
        foreach ($file in @($files) + @($runtimeFiles)) {
            $entry = $file.FullName.Substring($runtime.Length + 1).Replace('\', '/')
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, $entry,
                [IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally { $zip.Dispose() }

    $sources = 'PortableLauncher', 'ServerInstallation', 'Server', 'BotAdminWindow', 'BotRcon', 'BotAdminProfile',
        'LocalServer', 'DedicatedCommand', 'ValveRuntime', 'EngineBotModule', 'EmbeddedDotNetRuntime', 'LauncherText', 'LauncherTheme', 'VersionInfo',
        'Sandbox\NamespaceBox' |
        ForEach-Object { Join-Path $PSScriptRoot ($_ + '.cs') }
    $arguments = '/nologo', '/optimize+', '/codepage:65001', '/r:System.Web.Extensions.dll',
        '/r:System.IO.Compression.dll', '/r:System.IO.Compression.FileSystem.dll',
        "/resource:$archive,HFDSP.DotNetRuntime-x86.zip", "/resource:$license,HFDSP.License.txt",
        "/resource:$notices,HFDSP.ThirdPartyNotices.txt"
    $launcher = Join-Path $temporary 'HFDSP-Launcher.exe'
    $engine = foreach ($name in 'msimg32.dll','Hfdsp.EngineProbe.dll','Hfdsp.EngineProbe.deps.json','Hfdsp.EngineProbe.runtimeconfig.json') {
        $relative = if ($name -eq 'msimg32.dll') { $name } else { Join-Path 'HfdspEngine' $name }
        $file = Get-Item -LiteralPath (Join-Path $EngineModuleDirectory $relative)
        "/resource:$($file.FullName),HFDSP.Engine.$name"
    }
    $assets = Join-Path $PSScriptRoot 'Assets'
    $icon = Join-Path $assets 'launcher.ico'
    $artwork = "/win32icon:$icon", "/resource:$icon,HFDSP.Launcher.ico",
        "/resource:$(Join-Path $assets 'banner.png'),HFDSP.Banner.png",
        "/resource:$(Join-Path $assets 'English.txt'),HFDSP.English.txt"
    & $compiler @arguments @engine @artwork /target:winexe /main:PortableLauncher /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$launcher" @sources
    if ($LASTEXITCODE) { throw 'Не удалось собрать админ-лаунчер.' }
    New-Item -ItemType Directory -Path $destination -Force | Out-Null
    Copy-Item -LiteralPath $launcher -Destination (Join-Path $destination 'HFDSP-Launcher.exe')
} finally {
    foreach ($name in 'dotnet-x86.zip', 'HFDSP-Launcher.exe') {
        $file = Join-Path $temporary $name
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    Remove-Item -LiteralPath $temporary
}
