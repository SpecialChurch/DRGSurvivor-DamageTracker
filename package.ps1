# Builds DamageTracker and makes a zip for r2modman "Import local mod".
# If the version is new, the zip is also published as a GitHub release (needs gh, and the code committed and pushed).
# Authors: Turtle-12 & SlyVitality
# The window stays open at the end and the full output is saved to build-log.txt.
# -NoRelease builds the zip only. -NoPause skips the final prompt.

param([switch]$NoPause, [switch]$NoRelease)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$log = Join-Path $PSScriptRoot "build-log.txt"
Start-Transcript -Path $log -Force | Out-Null

function Publish-Release($ver, $zip) {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw "gh is not installed." }
    if (-not (Test-Path ".git")) { throw "this folder is not a git repo." }
    $tag = "v$ver"
    if ((gh release list --limit 200 --json tagName --jq '.[].tagName') -contains $tag) {
        Write-Host "Release $tag already exists, nothing to publish."
        return
    }
    git fetch --quiet
    if (git status --porcelain) { throw "uncommitted changes. Commit and push, then run package.bat again to publish $tag." }
    $head = git rev-parse HEAD
    $default = git symbolic-ref --quiet --short refs/remotes/origin/HEAD
    if (-not $default) { $default = "origin/master" }
    if ($head -ne (git rev-parse $default)) { throw "this commit is not the tip of $default. Push or pull, then run package.bat again to publish $tag." }
    # Notes are the commit subjects since the last release's tag. GitHub's generated notes name contributors by their
    # GitHub accounts, and only the nicknames go on the release.
    $prev = git tag --merged $head --sort=-v:refname | Select-Object -First 1
    $subjects = if ($prev) { git log "$prev..$head" --format="- %s" } else { git log $head --format="- %s" }
    $notes = Join-Path $env:TEMP "damagetracker-release-notes.md"
    [IO.File]::WriteAllText($notes, (($subjects | Out-String).Trim() + "`n"), (New-Object Text.UTF8Encoding $false))
    gh release create $tag $zip --target $head --title "DamageTracker $ver" --notes-file $notes
    if ($LASTEXITCODE -ne 0) { throw "gh release create failed." }
    Write-Host "Published release $tag" -ForegroundColor Green
}

try {
    if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
        throw "dotnet was not found. Install the .NET SDK (6 or newer), then open a new window and try again."
    }
    Write-Host "dotnet version: $(dotnet --version)"

    $ver = (Get-Content manifest.json -Raw | ConvertFrom-Json).version_number
    $code = [regex]::Match((Get-Content Plugin.cs -Raw), 'Version\s*=\s*"([^"]+)"').Groups[1].Value
    if ($ver -ne $code) { throw "Version mismatch: manifest.json says $ver, Plugin.cs says $code. Bump both." }

    dotnet build -c Release -p:CopyToProfile=false
    if ($LASTEXITCODE -ne 0) { throw "Build failed. Scroll up or open build-log.txt to see the error lines." }

    $dll = Join-Path $PSScriptRoot "bin\Release\net6.0\DamageTracker.dll"
    if (-not (Test-Path $dll)) { throw "Build reported success but $dll was not found." }

    $pkg = Join-Path $PSScriptRoot "package"
    if (Test-Path $pkg) { Remove-Item $pkg -Recurse -Force }
    New-Item -ItemType Directory $pkg | Out-Null

    Copy-Item manifest.json, icon.png, README.md, LICENSE $pkg
    Copy-Item $dll $pkg

    $zip = Join-Path $PSScriptRoot "SpecialChurch-DamageTracker-$ver.zip"
    Compress-Archive -Path "$pkg\*" -DestinationPath $zip -Force
    Write-Host ""
    Write-Host "SUCCESS: created $zip" -ForegroundColor Green

    if (-not $NoRelease) {
        try { Publish-Release $ver $zip }
        catch { Write-Host "Release not published: $($_.Exception.Message)" -ForegroundColor Yellow }
    }
}
catch {
    Write-Host ""
    Write-Host "FAILED: $($_.Exception.Message)" -ForegroundColor Red
}
finally {
    Stop-Transcript | Out-Null
    Write-Host ""
    Write-Host "Full output saved to $log"
    if (-not $NoPause) { Read-Host "Press Enter to close" }
}
