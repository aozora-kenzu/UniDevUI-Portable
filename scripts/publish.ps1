param(
    [switch]$SelfContained,
    [string]$OutputDir = "dist\win-x64"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $repoRoot "src\UniDevUI.App\UniDevUI.App.csproj"
$resolvedOut = if ([System.IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $repoRoot $OutputDir }
$selfContainedFlag = if ($SelfContained.IsPresent) { "true" } else { "false" }

Write-Host "Publishing UniDevUI v2 (win-x64, SelfContained=$selfContainedFlag) to $resolvedOut ..."

& dotnet publish $projectPath `
    -c Release `
    -r win-x64 `
    --self-contained $selfContainedFlag `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=$selfContainedFlag `
    -p:PublishTrimmed=false `
    -p:DebugType=none `
    -o $resolvedOut

if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE"
}

$exePath = Join-Path $resolvedOut "UniDevUI.exe"
if (-not (Test-Path $exePath)) {
    throw "Expected output executable was not produced: $exePath"
}

$sizeMb = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)
Write-Host "Published: $exePath ($sizeMb MB)"
