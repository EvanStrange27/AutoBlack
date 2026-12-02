param(
    [ValidateRange(0, 86400)]
    [int]$IdleSeconds = 180,

    [string]$ImagePath,

    [string]$SunshineLogPath,

    [ValidateRange(0, 60)]
    [int]$PreviewSeconds = 0,

    [switch]$WatchPresence,
    [switch]$WatchProbe
)

$ErrorActionPreference = 'Stop'

if ($ImagePath) {
    $ImagePath = (Get-Item -LiteralPath $ImagePath).FullName
}

if ($SunshineLogPath) {
    $SunshineLogPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SunshineLogPath)
}

$launchArguments = @('-PreviewSeconds', $PreviewSeconds)
if ($PSBoundParameters.ContainsKey('IdleSeconds')) {
    $launchArguments += @('-IdleSeconds', $IdleSeconds)
}
if ($ImagePath) {
    $launchArguments += @('-ImagePath', $ImagePath)
}
if ($SunshineLogPath) {
    $launchArguments += @('-SunshineLogPath', $SunshineLogPath)
}
if ($WatchPresence) {
    $launchArguments += '-WatchPresence'
}
if ($WatchProbe) {
    $launchArguments += '-WatchProbe'
}
$executable = Join-Path $PSScriptRoot 'AutoBlack.exe'
if (-not (Test-Path -LiteralPath $executable -PathType Leaf)) {
    & (Join-Path $PSScriptRoot 'Build-AutoBlack.ps1')
}

& $executable @launchArguments | Out-Null
if ($LASTEXITCODE -ne 0) {
    throw "AutoBlack returned exit code $LASTEXITCODE."
}
