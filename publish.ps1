# Builds a self-contained DeskDancer into dist\<runtime>. No .NET install is needed to run the result.
#   .\publish.ps1              -> win-x64
#   .\publish.ps1 linux-x64    -> Linux build
#
# Only some characters can be built in, from deployment-pack.json or from here:
#   .\publish.ps1 -Characters "vulpix,deerling"
#   .\publish.ps1 -DeploymentPack my-pack.json
# DESKDANCER_CHARACTERS and DESKDANCER_DEPLOYMENT_PACK do the same as the parameters.
param(
  [string]$Runtime = "win-x64",
  [string]$Characters = "",
  [string]$DeploymentPack = ""
)
$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot

# Avalonia's build step sends anonymous usage data to its vendor unless this is set.
$env:AVALONIA_TELEMETRY_OPTOUT = "1"

if (-not $Characters) { $Characters = $env:DESKDANCER_CHARACTERS }
if (-not $DeploymentPack) { $DeploymentPack = $env:DESKDANCER_DEPLOYMENT_PACK }

# MSBuild reads a comma or semicolon in a property on its command line as a
# separator between properties, so they are escaped here and read back as a list.
$extra = @()
if ($Characters) {
  $escaped = $Characters -replace ',', '%2c' -replace ';', '%3b'
  $extra += "-p:IncludeCharacters=$escaped"
}
if ($DeploymentPack) { $extra += "-p:DeploymentPack=$DeploymentPack" }

dotnet publish src/DeskDancer -c Release -r $Runtime --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:DebugType=none -o "dist/$Runtime" @extra
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Done: dist\$Runtime"
