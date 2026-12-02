param(
    [string]$Configuration = "Release",
    [string]$OutZip = ""
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$distDir = Join-Path $root "dist"
$releaseDir = Join-Path $root "release"
if ([string]::IsNullOrWhiteSpace($OutZip)) {
    $OutZip = Join-Path $releaseDir "GardenSandbox-win-x64.zip"
}

Write-Host "[1/4] Running PrivateServer.Tests..."
dotnet test (Join-Path $root "PrivateServer.sln") --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[2/4] Publishing PrivateServer ($Configuration)..."
if (Test-Path $distDir) { Remove-Item $distDir -Recurse -Force }
dotnet publish (Join-Path $root "PrivateServer\PrivateServer.csproj") -c $Configuration -o $distDir --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "[3/4] Staging release files..."
$stageDir = Join-Path $releaseDir "stage"
if (Test-Path $stageDir) { Remove-Item $stageDir -Recurse -Force }
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

Copy-Item (Join-Path $distDir "*") $stageDir -Recurse -Force -Exclude "data", "cache", "*.log", "private_save.json", "master_data.bin"
Copy-Item (Join-Path $root "Play_GardenSandbox.bat") $stageDir -Force
Copy-Item (Join-Path $root "Sync_Account_Scenes.bat") $stageDir -Force
Copy-Item (Join-Path $root "README.md") $stageDir -Force
Copy-Item (Join-Path $root "import_besthttp_scenes.py") $stageDir -Force

$pluginDll = Join-Path $root "PrivateServerRedirect\bin\$Configuration\net6.0\PrivateServerRedirect.dll"
if (Test-Path $pluginDll) {
    $pluginDest = Join-Path $stageDir "BepInEx\plugins"
    New-Item -ItemType Directory -Path $pluginDest -Force | Out-Null
    Copy-Item $pluginDll $pluginDest -Force
}

Write-Host "[4/4] Creating $OutZip..."
if (Test-Path $OutZip) { Remove-Item $OutZip -Force }
Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $OutZip -Force
Remove-Item $stageDir -Recurse -Force
Write-Host "Done: $OutZip"
