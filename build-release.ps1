$ErrorActionPreference = "Stop"

Write-Host "Publishing standalone WidgetsV3.exe (win-x64, single-file, self-contained)..." -ForegroundColor Cyan

dotnet publish -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true `
  -o ".\release"

Write-Host ""
Write-Host "Build complete! Your release binary is ready at: .\release\WidgetsV3.exe" -ForegroundColor Green
