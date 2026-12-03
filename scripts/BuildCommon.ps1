# Shared by build.ps1 (development) and release.ps1 (releases), so both put the app together the same way.
# Dot-source it: . "$PSScriptRoot\scripts\BuildCommon.ps1"

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path $PSScriptRoot -Parent

# The exact BepInEx build the bot is made and tested with (bleeding edge 793, IL2CPP, x64).
# The zip is checked against this hash, so every copy of the app bundles byte-identical files.
$BepInExUrl = 'https://builds.bepinex.dev/projects/bepinex_be/793/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.793%2Bdbc82f0.zip'
$BepInExSha256 = '5B63D7D0E92A2448CCD13B738FF95FF1CC1026C6D718555D4DF8E6C824953AC4'
$BepInExZip = Join-Path $RepoRoot 'downloads\bepinex.zip'

function Invoke-Checked([string]$What, [scriptblock]$Command) {
    & $Command
    if ($LASTEXITCODE -ne 0) { throw "$What failed (exit code $LASTEXITCODE)." }
}

# Reads a property such as VersionPrefix from Directory.Build.props.
function Get-BuildProperty([string]$Name) {
    $props = [xml](Get-Content (Join-Path $RepoRoot 'Directory.Build.props') -Raw)
    $value = $props.Project.PropertyGroup | ForEach-Object { $_.$Name } | Where-Object { $_ } | Select-Object -First 1
    if (-not $value) { throw "Directory.Build.props has no $Name." }
    return $value.Trim()
}

function Get-BepInExZip {
    if (-not (Test-Path $BepInExZip)) {
        Write-Host 'Downloading BepInEx...'
        New-Item -ItemType Directory -Force (Split-Path $BepInExZip) | Out-Null
        Invoke-WebRequest $BepInExUrl -OutFile $BepInExZip -UseBasicParsing
    }
    $hash = (Get-FileHash $BepInExZip -Algorithm SHA256).Hash
    if ($hash -ne $BepInExSha256) {
        throw "downloads\bepinex.zip isn't the expected BepInEx build (SHA-256 $hash). Delete it and run again to re-download."
    }
    return $BepInExZip
}

# Runs the tests, builds the plugin, and publishes the app to $OutDir with everything it installs into
# Raid in $OutDir\mod. $VersionSuffix marks development builds (e.g. "dev" gives 1.0.0-dev).
function Build-Bot([string]$OutDir, [string]$VersionSuffix = '') {
    $version = @()
    if ($VersionSuffix) { $version = @("-p:VersionSuffix=$VersionSuffix") }

    Write-Host 'Running tests...'
    Invoke-Checked 'Tests' { dotnet test (Join-Path $RepoRoot 'src\RaidLABot.Tests\RaidLABot.Tests.csproj') -c Release --nologo -v quiet }

    Write-Host 'Building the plugin...'
    Invoke-Checked 'Plugin build' { dotnet build (Join-Path $RepoRoot 'src\RaidLABot\RaidLABot.csproj') -c Release --nologo -v quiet @version }
    $plugin = Join-Path $RepoRoot 'src\RaidLABot\bin\Release\net6.0\RaidLABot.dll'

    Write-Host 'Building the app...'
    if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
    Invoke-Checked 'App build' {
        dotnet publish (Join-Path $RepoRoot 'src\RaidLABotApp\RaidLABotApp.csproj') -c Release -r win-x64 --self-contained `
            -o $OutDir --nologo -v quiet @version
    }

    Write-Host 'Adding the mod files...'
    $mod = Join-Path $OutDir 'mod'
    Expand-Archive (Get-BepInExZip) -DestinationPath $mod
    Copy-Item $plugin (Join-Path $mod 'BepInEx\plugins') -Force
    Copy-Item (Join-Path $RepoRoot 'licenses') (Join-Path $OutDir 'licenses') -Recurse
}
