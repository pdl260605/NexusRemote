# ==============================================================================
# NexusRemote - All-In-One Single-File Build & Publish Script
# Packages the entire application (Agent + Client GUI + Terminal) into 1 single file
# ==============================================================================

Write-Host "=================================================================" -ForegroundColor Cyan
Write-Host "   NexusRemote: Publishing Single-File Executable (win-x64)...   " -ForegroundColor Cyan
Write-Host "=================================================================" -ForegroundColor Cyan

$root = $PSScriptRoot
$projectPath = Join-Path $root "src\NexusRemote.Client\NexusRemote.Client.csproj"
$publishDir = Join-Path $root "publish"

if (Test-Path $publishDir) {
    Write-Host "Cleaning previous publish output..." -ForegroundColor Yellow
    Remove-Item $publishDir -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "Publishing self-contained Single-File executable to: $publishDir" -ForegroundColor Green
dotnet publish $projectPath `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $publishDir

if ($LASTEXITCODE -eq 0) {
    Get-ChildItem $publishDir -Filter "*.pdb" | Remove-Item -Force -ErrorAction SilentlyContinue
    Copy-Item (Join-Path $root "allow-firewall.bat") (Join-Path $publishDir "allow-firewall.bat") -Force
    Copy-Item (Join-Path $root "install-nexusremote.ps1") (Join-Path $publishDir "install-nexusremote.ps1") -Force
    Copy-Item (Join-Path $root "setup-nexusremote.bat") (Join-Path $publishDir "setup-nexusremote.bat") -Force
    Write-Host ""
    Write-Host "=================================================================" -ForegroundColor Green
    Write-Host "  BUILD SUCCESSFUL!" -ForegroundColor Green
    Write-Host "  Single-file executable: $publishDir\NexusRemote.exe" -ForegroundColor Yellow
    Write-Host "=================================================================" -ForegroundColor Green
    Write-Host ""
    Write-Host "How to use:"
    Write-Host "1. Double-click NexusRemote.exe: Launches full GUI with embedded Agent."
    Write-Host "2. Run 'NexusRemote.exe --service': Runs silently in background as Windows Service."
    Write-Host "3. Run 'NexusRemote.exe --install-service': 1-click Windows Service installation."
    Write-Host ""
} else {
    Write-Host "Build failed with exit code $LASTEXITCODE" -ForegroundColor Red
}
