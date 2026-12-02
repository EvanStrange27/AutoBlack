[CmdletBinding()]
param(
    [string]$RepositoryUrl = 'https://github.com/EvanStrange27/AutoBlack',
    [string]$InstallDirectory = (Join-Path $env:LOCALAPPDATA 'Programs\AutoBlack'),
    [switch]$Start,
    [switch]$Interactive
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
if ($Interactive) { Add-Type -AssemblyName System.Windows.Forms }

function Show-Status([string]$Message) {
    if ($Interactive) {
        [void][Windows.Forms.MessageBox]::Show($Message, 'AutoBlack')
    } else {
        Write-Output $Message
    }
}

function Start-InstalledApp([string]$Path, [string]$Arguments) {
    $options = @{FilePath=$Path; WorkingDirectory=[IO.Path]::GetDirectoryName($Path); WindowStyle='Hidden'; PassThru=$true}
    if ($Arguments) { $options.ArgumentList = $Arguments }
    $process = Start-Process @options
    try {
        if ($process.WaitForExit(1000) -and $process.ExitCode -ne 0) {
            throw "AutoBlack exited during startup (code $($process.ExitCode))."
        }
    } finally { $process.Dispose() }
}

function Install-Release {
    if ($RepositoryUrl.TrimEnd('/') -notmatch '\Ahttps://github\.com/([a-zA-Z0-9-]+)/([a-zA-Z0-9_.-]+)\z') {
        throw 'Enter an HTTPS GitHub repository URL, such as https://github.com/OWNER/AutoBlack.'
    }
    $owner = $Matches[1]
    $repoName = $Matches[2] -replace '\.git$',''
    if (!$repoName -or $repoName -in '.', '..') { throw 'Invalid GitHub repository name.' }
    $slug = $owner + '/' + $repoName
    $dir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($InstallDirectory)
    $exe = Join-Path $dir 'AutoBlack.exe'
    $headers = @{'User-Agent'='AutoBlack-Updater'; Accept='application/vnd.github+json'}
    $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$slug/releases/latest" -Headers $headers -TimeoutSec 30
    if ($release.draft -or $release.prerelease -or $release.tag_name -notmatch '^v(\d+\.\d+\.\d+)$') { throw 'No stable AutoBlack release was found.' }
    $version = [version]$Matches[1]
    $asset = @($release.assets | Where-Object { $_.name -ceq 'AutoBlack.exe' -and $_.state -eq 'uploaded' })
    if ($asset.Count -ne 1 -or $asset[0].digest -notmatch '^sha256:([0-9a-fA-F]{64})$') { throw 'Missing release executable or SHA-256 digest.' }
    $sha256 = $Matches[1]
    $downloadUrl = "https://github.com/$slug/releases/download/$($release.tag_name)/AutoBlack.exe"
    if ($asset[0].browser_download_url -ne $downloadUrl) { throw 'Unexpected release asset URL.' }

    $running = @(Get-CimInstance Win32_Process -Filter "Name='AutoBlack.exe'" | Where-Object { $_.ExecutablePath -eq $exe })
    if (Test-Path -LiteralPath $exe -PathType Leaf) {
        if ((Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash -eq $sha256) {
            if ($Start -and !$running.Count) { Start-InstalledApp $exe '' }
            Show-Status "AutoBlack $version is up to date."
            return
        }
        $installed = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion -as [version]
        if ($installed -and $installed -gt $version) { throw "Installed version $installed is newer than release $version." }
    }
    if ($Interactive) {
        $answer = [Windows.Forms.MessageBox]::Show("Install AutoBlack $version from github.com/$slug? A running copy in this folder will restart.", 'AutoBlack', 'YesNo', 'Question')
        if ($answer -ne 'Yes') { return }
    }
    [void][IO.Directory]::CreateDirectory($dir)
    $temp = Join-Path $dir ('.AutoBlack-' + [guid]::NewGuid().ToString('N') + '.tmp')
    $backup = $temp + '.previous'
    $stopped = $false
    $replaced = $false
    $arguments = ''
    try {
        Invoke-WebRequest -UseBasicParsing -Uri $downloadUrl -OutFile $temp -TimeoutSec 90
        if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $sha256) { throw 'SHA-256 check failed.' }
        if ([Reflection.AssemblyName]::GetAssemblyName($temp).Name -cne 'AutoBlack' -or
            [Diagnostics.FileVersionInfo]::GetVersionInfo($temp).ProductVersion -ne $version.ToString()) {
            throw 'The executable identity or version does not match the release.'
        }
        $running = @(Get-CimInstance Win32_Process -Filter "Name='AutoBlack.exe'" | Where-Object { $_.ExecutablePath -eq $exe })
        if ($running.Count -gt 1) { throw 'Exit other running copies of AutoBlack and try again.' }
        if ($running.Count -eq 1) {
            $instance = $running[0]
            if ($instance.CommandLine -notmatch '^\s*(?:"[^"]*"|\S+)\s*(.*)$') { throw 'Cannot recover the launch arguments.' }
            $arguments = $Matches[1]
            $process = [Diagnostics.Process]::GetProcessById($instance.ProcessId)
            try {
                try { $quit = [Threading.EventWaitHandle]::OpenExisting("Local\AutoBlack.UpdateExit.$($process.Id)") }
                catch { throw 'Exit the older version from the tray, then run the updater again.' }
                try {
                    [void]$quit.Set()
                    if (!$process.WaitForExit(22000)) { throw 'Restore the display and close any AutoBlack dialog, then try again.' }
                    $stopped = $true
                } finally { [void]$quit.Reset(); $quit.Dispose() }
            } finally { $process.Dispose() }
        }
        if ([IO.File]::Exists($exe)) {
            [IO.File]::Replace($temp, $exe, $backup, $true)
        } else {
            [IO.File]::Move($temp, $exe)
        }
        $replaced = $true
        if ($stopped -or $Start) { Start-InstalledApp $exe $arguments }
    } catch {
        if ($replaced -and [IO.File]::Exists($backup)) { [IO.File]::Replace($backup, $exe, $temp, $true) }
        if ($stopped) { Start-InstalledApp $exe $arguments }
        throw
    } finally {
        if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
    }
    if ([IO.File]::Exists($backup)) { [IO.File]::Delete($backup) }
    Show-Status "Installed AutoBlack $version in $dir."
}

$lock = [Threading.Mutex]::new($false, 'Local\AutoBlack.ReleaseUpdate')
$owned = $false
try {
    try { $owned = $lock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $owned = $true }
    if (!$owned) { throw 'Another AutoBlack update is already running.' }
    Install-Release
} catch {
    if (!$Interactive) { throw }
    [void][Windows.Forms.MessageBox]::Show($_.Exception.Message, 'AutoBlack', 'OK', 'Error')
    exit 1
} finally {
    if ($owned) { $lock.ReleaseMutex() }
    $lock.Dispose()
}
