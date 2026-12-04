param(
    [string]$OutputPath = (Join-Path $PSScriptRoot 'AutoBlack.exe'),
    [string]$SdkRoot,
    [string]$FrameworkReferenceRoot
)

$ErrorActionPreference = 'Stop'

$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$framework = Split-Path -Parent $compiler
$programFiles = [Environment]::GetFolderPath('ProgramFilesX86')
if (!$SdkRoot) { $SdkRoot = Join-Path $programFiles 'Windows Kits\10' }
if (!$FrameworkReferenceRoot) {
    $FrameworkReferenceRoot = Join-Path $programFiles 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8.1'
}
$metadataRoot = Join-Path $SdkRoot 'UnionMetadata'
$metadata = Get-ChildItem -LiteralPath $metadataRoot -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -as [version] } |
    Sort-Object { [version]$_.Name } -Descending |
    ForEach-Object { Join-Path $_.FullName 'Windows.winmd' } |
    Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } |
    Select-Object -First 1
$runtimeFacade = Join-Path $FrameworkReferenceRoot 'Facades\System.Runtime.dll'
if (-not $metadata -or -not (Test-Path -LiteralPath $runtimeFacade)) {
    throw 'Building AutoBlack requires a Windows SDK and the .NET Framework 4.8.1 Developer Pack.'
}

$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputPath)
$icon = Join-Path $PSScriptRoot 'AutoBlack.ico'
$source = @('AutoBlack.cs', 'AutoBlackSettings.cs', 'UpdateLauncher.cs', 'RunLog.cs', 'BarkNotifications.cs', 'LocalInput.cs', 'GamepadInput.cs',
    'SunshineSessionLog.cs', 'DesktopEntry.cs', 'WatchPresence.cs', 'WatchBluetooth.cs', 'WatchPairing.cs', 'WatchSession.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$options = @(
    '/nologo', '/target:winexe', '/optimize+', '/codepage:65001', '/nowarn:1701', '/define:TRACE'
    '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Net.Http.dll', '/r:System.Web.Extensions.dll'
    "/r:$metadata", "/r:$runtimeFacade", "/r:$framework\System.Runtime.WindowsRuntime.dll"
    "/r:$framework\System.Runtime.InteropServices.WindowsRuntime.dll"
    "/out:$output", "/win32icon:$icon", "/resource:$icon,AutoBlack.ico"
    "/resource:$(Join-Path $PSScriptRoot 'assets\display-on.ico'),DisplayOn.ico"
    "/resource:$(Join-Path $PSScriptRoot 'Update-AutoBlack.ps1'),Update-AutoBlack.ps1"
    "/resource:$(Join-Path $PSScriptRoot 'LICENSE'),LICENSE"
    "/resource:$(Join-Path $PSScriptRoot 'THIRD_PARTY_NOTICES.md'),THIRD_PARTY_NOTICES.md"
    "/resource:$(Join-Path $PSScriptRoot 'notices\watch-unlock-windows-NOTICE.txt'),watch-unlock-windows-NOTICE.txt"
)

& $compiler @options @source
if ($LASTEXITCODE -ne 0) {
    throw "AutoBlack build failed with exit code $LASTEXITCODE."
}
