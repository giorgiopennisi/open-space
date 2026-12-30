param(
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)*\z')]
    [string]$Version,
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root "artifacts"
$appOut = Join-Path $artifacts ("local-publish-" + [Guid]::NewGuid().ToString("N"))
$mcpOut = Join-Path $appOut "mcp"
$zipStaging = Join-Path $artifacts "$([IO.Path]::GetFileName($appOut)).zip"

if (-not $Version) {
    $Version = ([xml](Get-Content -LiteralPath (Join-Path $root "Directory.Build.props") -Raw)).Project.PropertyGroup.Version
}

$sc = if ($SelfContained) { "true" } else { "false" }

Push-Location -LiteralPath $root
try {
    Write-Host "Publishing OpenSpace.App ($Version, $Configuration, $Runtime, self-contained=$sc)..."
    dotnet publish src/OpenSpace.App/OpenSpace.App.csproj `
        -c $Configuration -r $Runtime --self-contained $sc "-p:Version=$Version" -o $appOut
    if ($LASTEXITCODE -ne 0) { throw "OpenSpace.App publish failed" }

    Write-Host "Publishing OpenSpace.Mcp into the mcp/ subfolder..."
    dotnet publish src/OpenSpace.Mcp/OpenSpace.Mcp.csproj `
        -c $Configuration -r $Runtime --self-contained $sc "-p:Version=$Version" -o $mcpOut
    if ($LASTEXITCODE -ne 0) { throw "OpenSpace.Mcp publish failed" }

    $zipPath = Join-Path $artifacts "OpenSpace-$Version-$Runtime-portable.zip"
    Compress-Archive -Path (Join-Path $appOut "*") -DestinationPath $zipStaging
    Move-Item -LiteralPath $zipStaging -Destination $zipPath -Force

    $hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    Write-Host "Portable archive: $zipPath"
    Write-Host "SHA256: $hash"
} finally {
    Pop-Location
    if ($zipStaging -and (Test-Path -LiteralPath $zipStaging -PathType Leaf)) {
        Remove-Item -LiteralPath $zipStaging -Force
    }
    if (Test-Path -LiteralPath $appOut -PathType Container) {
        $publishPath = (Resolve-Path -LiteralPath $appOut).ProviderPath
        $artifactsPath = (Resolve-Path -LiteralPath $artifacts).ProviderPath
        if ([IO.Path]::GetDirectoryName($publishPath) -ne $artifactsPath) {
            throw "Unexpected staging directory: $publishPath"
        }
        Remove-Item -LiteralPath $publishPath -Recurse -Force
    }
}
