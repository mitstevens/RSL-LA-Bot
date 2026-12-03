# Development build: runs the tests and puts a "-dev" build of the app in .\app.
# Opening .\app\RaidLABot.exe installs its copy of the bot into Raid (when Raid is closed), replacing
# whatever version was there. To go back to the released version, open the installed app again.
# Releases are made with release.ps1, never from this folder.
. "$PSScriptRoot\scripts\BuildCommon.ps1"

$running = Get-Process -Name RaidLABot -ErrorAction SilentlyContinue
if ($running) {
    Write-Host 'Please close the Raid LA Bot app first.' -ForegroundColor Yellow
    exit 1
}

Build-Bot -OutDir (Join-Path $RepoRoot 'app') -VersionSuffix 'dev'
Write-Host "Done: .\app\RaidLABot.exe is version $(Get-BuildProperty 'VersionPrefix')-dev." -ForegroundColor Green
