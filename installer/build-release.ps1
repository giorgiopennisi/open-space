param(
    [string]$Version = "1.0.0",
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$appOut = Join-Path $root "artifacts\publish\app"
$mcpOut = Join-Path $appOut "mcp"

New-Item -ItemType Directory -Force -Path $appOut, $mcpOut | Out-Null

$sc = if ($SelfContained) { "true" } else { "false" }

Write-Host "Publishing OpenSpace.App ($Version, $Configuration, $Runtime, self-contained=$sc)..."
dotnet publish (Join-Path $root "src\OpenSpace.App\OpenSpace.App.csproj") `
    -c $Configuration -r $Runtime --self-contained $sc "-p:Version=$Version" -o $appOut

Write-Host "Publishing OpenSpace.Mcp ($Version, $Configuration, $Runtime, self-contained=$sc) into mcp/ subfolder..."
dotnet publish (Join-Path $root "src\OpenSpace.Mcp\OpenSpace.Mcp.csproj") `
    -c $Configuration -r $Runtime --self-contained $sc "-p:Version=$Version" -o $mcpOut

$zipPath = Join-Path $root "artifacts\OpenSpace-$Version-$Runtime-portable.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path (Join-Path $appOut "*") -DestinationPath $zipPath -Force

$hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash
Write-Host "Portable archive: $zipPath"
Write-Host "SHA256: $hash"
