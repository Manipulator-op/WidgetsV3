$ErrorActionPreference = "Stop"

$releaseDir = ".\release"
$zipPath = ".\SnapIsle-v1.0.0-win-x64.zip"

if (Test-Path $releaseDir) { Remove-Item $releaseDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

Write-Host "Building standalone SnapIsle (win-x64, single-file, self-contained)..." -ForegroundColor Cyan

dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -p:DebugType=None `
  -p:DebugSymbols=false `
  -o $releaseDir

Write-Host "Creating distributable ZIP: $zipPath ..." -ForegroundColor Cyan
Compress-Archive -Path "$releaseDir\*" -DestinationPath $zipPath -Force

Write-Host ""
Write-Host "Done! Upload this file directly to GitHub Releases:" -ForegroundColor Green
Write-Host "  $((Resolve-Path $zipPath).Path)" -ForegroundColor Yellow
