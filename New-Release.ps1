[CmdletBinding()]
param(
    [string]$SdkRoot,
    [string]$FrameworkReferenceRoot,
    [switch]$Publish,
    [switch]$Draft,
    [string]$NotesFile
)

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $dist = Join-Path $PSScriptRoot 'dist'
    [void][IO.Directory]::CreateDirectory($dist)
    $exe = Join-Path $dist 'AutoBlack.exe'
    & .\Build-AutoBlack.ps1 -OutputPath $exe -SdkRoot $SdkRoot -FrameworkReferenceRoot $FrameworkReferenceRoot
    $version = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a three-part AutoBlack product version.' }
    $tag = 'v' + $version
    $updater = Join-Path $dist 'Update-AutoBlack.ps1'
    Copy-Item -LiteralPath .\Update-AutoBlack.ps1 -Destination $updater -Force
    $portable = Join-Path $dist 'AutoBlack-Windows.zip'
    $files = @($exe, $updater, 'README.md', 'README.zh-CN.md', 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'notices')
    Compress-Archive -LiteralPath $files -DestinationPath $portable -Force
    $assets = @($exe, $portable, $updater)
    if ($Publish -or $Draft) {
        if (!(Get-Command gh -ErrorAction SilentlyContinue)) { throw 'Publishing requires the authenticated GitHub CLI (gh).' }
        $head = git rev-parse HEAD
        $tagged = git rev-parse --verify "refs/tags/$tag^{commit}"
        if ($LASTEXITCODE -ne 0 -or $head -ne $tagged) { throw "Check out the commit tagged $tag before publishing." }
        $status = git status --porcelain
        if ($LASTEXITCODE -ne 0 -or $status) { throw 'The source must match the release tag. Commit pending source changes before publishing.' }
        $source = Join-Path $dist 'AutoBlack-Source.zip'
        git archive --format=zip "--output=$source" $tag
        if ($LASTEXITCODE -ne 0) { throw 'Cannot create matching source archive.' }
        $assets += $source
    }
    $sums = Join-Path $dist 'SHA256SUMS.txt'
    $lines = foreach ($asset in $assets) {
        (Get-FileHash -LiteralPath $asset -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($asset)
    }
    [IO.File]::WriteAllLines($sums, [string[]]$lines, [Text.Encoding]::ASCII)
    if ($Publish -or $Draft) {
        $releases = gh release list --limit 100 --json tagName,isDraft
        if ($LASTEXITCODE -ne 0) { throw 'Cannot check existing releases.' }
        $existing = ($releases | ConvertFrom-Json) | Where-Object tagName -eq $tag
        if ($existing) {
            if (!$existing.isDraft) { throw "$tag is already public." }
        } else {
            $notes = if ($NotesFile) { @('--notes-file', (Resolve-Path -LiteralPath $NotesFile).Path) } else { @('--generate-notes') }
            gh release create $tag --verify-tag --draft --title "AutoBlack $version" @notes
            if ($LASTEXITCODE -ne 0) { throw 'Cannot create draft release.' }
        }
        gh release upload $tag @assets $sums --clobber
        if ($LASTEXITCODE -ne 0) { throw 'Upload incomplete. The release remains a draft.' }
        if ($Publish) {
            gh release edit $tag --draft=false --latest
            if ($LASTEXITCODE -ne 0) { throw 'The draft could not be published.' }
        }
    }
    Write-Output "AutoBlack $version artifacts: $dist"
} finally {
    Pop-Location
}
