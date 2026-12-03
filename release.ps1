# Publishes a release to GitHub. Installed apps pick it up as an update.
#
# Steps for a new version:
#   1. Raise <VersionPrefix> in Directory.Build.props (e.g. 1.0.0 -> 1.0.1).
#   2. Commit everything and push it to GitHub.
#   3. Run:  .\release.ps1 -Notes "What changed"
#
# The release is built from the pushed commit, so what people install always matches the code on GitHub.
# Releases are built on this PC because the plugin compiles against files BepInEx generated from the game.
param(
    [Parameter(Mandatory)] [string]$Notes
)
. "$PSScriptRoot\scripts\BuildCommon.ps1"

$version = Get-BuildProperty 'VersionPrefix'
$repoUrl = Get-BuildProperty 'RepositoryUrl'
$tag = "v$version"
$out = Join-Path $RepoRoot 'out'

# ---- Checks: refuse anything that would make the release differ from the code on GitHub.
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'GitHub CLI (gh) is not installed.' }
if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) { throw 'Velopack (vpk) is not installed: dotnet tool install -g vpk' }
Invoke-Checked 'GitHub sign-in check' { gh auth status --hostname github.com *> $null }

$appProject = [xml](Get-Content (Join-Path $RepoRoot 'src\RaidLABotApp\RaidLABotApp.csproj') -Raw)
$velopackVersion = ($appProject.Project.ItemGroup.PackageReference | Where-Object Include -eq 'Velopack').Version
$vpkVersion = ((dotnet tool list -g | Select-String '^\s*vpk\s+(\S+)').Matches.Groups[1].Value)
if ($vpkVersion -ne $velopackVersion) {
    throw "vpk $vpkVersion doesn't match the app's Velopack $velopackVersion. Run: dotnet tool update -g vpk --version $velopackVersion"
}

Push-Location $RepoRoot
try {
    if (git status --porcelain) { throw 'There are uncommitted changes. Commit (or discard) them first.' }
    Invoke-Checked 'git fetch' { git fetch --quiet origin }
    $head = git rev-parse HEAD
    if ($head -ne (git rev-parse origin/main)) { throw 'This commit is not what GitHub has on main. Push it (or pull) first.' }
    if (git ls-remote --tags origin "refs/tags/$tag") { throw "$tag is already released. Raise VersionPrefix in Directory.Build.props." }
}
finally { Pop-Location }

# ---- Build and package.
Build-Bot -OutDir (Join-Path $out 'publish')

$token = gh auth token
$releases = Join-Path $out 'releases'
if (Test-Path $releases) { Remove-Item $releases -Recurse -Force }
New-Item -ItemType Directory $releases | Out-Null

if (gh release list --repo $repoUrl --limit 1) {
    Write-Host 'Fetching the previous release (so updates download only what changed)...'
    Invoke-Checked 'Downloading the previous release' { vpk download github --repoUrl $repoUrl --token $token -o $releases }
}

$notesFile = Join-Path $out 'release-notes.md'
Set-Content $notesFile $Notes -Encoding utf8

Write-Host "Packaging version $version..."
Invoke-Checked 'Packaging' {
    vpk pack --packId RaidLABot --packVersion $version --packTitle 'Raid LA Bot' --packAuthors 'Raid LA Bot' `
        --packDir (Join-Path $out 'publish') --mainExe RaidLABot.exe --releaseNotes $notesFile -o $releases
}

Write-Host "Publishing $tag to GitHub..."
Invoke-Checked 'Upload' {
    vpk upload github --repoUrl $repoUrl --token $token -o $releases --publish `
        --releaseName "Raid LA Bot $version" --tag $tag --targetCommitish $head
}

Write-Host "Released $tag. Installers: $repoUrl/releases/tag/$tag" -ForegroundColor Green
