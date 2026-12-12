[CmdletBinding()]
param(
    [switch]$DryRun,
    [switch]$Force,
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_common.ps1')

$repoRoot = Get-CampusVenueRepoRoot
$apiProjectDir = Join-Path $repoRoot 'backend\CampusVenue.Api'
$apiProjectPath = Join-Path $apiProjectDir 'CampusVenue.Api.csproj'
$localDir = Join-Path $repoRoot '.local'
$manifestPath = Join-Path $localDir 'demo-manifest.json'
$accountsDocPath = Join-Path $localDir 'demo-accounts.md'
$hostStorageRoot = Join-Path $apiProjectDir 'storage\venue-media'

function Remove-SeededMediaFromDockerContainer {
    param(
        [string]$ContainerName,
        [string[]]$StorageKeys
    )

    if ($StorageKeys.Count -eq 0 -or -not (Test-DockerDaemonAvailable)) {
        return
    }

    $info = Get-DockerContainerInspection -ContainerName $ContainerName
    if (-not $info.Exists -or -not $info.Running) {
        return
    }

    $removed = 0
    foreach ($key in $StorageKeys) {
        if ([string]::IsNullOrWhiteSpace($key)) { continue }
        $unixKey = $key.Replace('\', '/')
        if ($unixKey -notmatch '^(venues|events)/[a-f0-9]+/[a-f0-9]+\.(png|jpg|webp)$') { continue }

        docker exec $ContainerName rm -f "/app/storage/venue-media/$unixKey" | Out-Null
        if ($LASTEXITCODE -eq 0) {
            $removed++
        }
    }

    if ($removed -gt 0) {
        Write-Host ("Removed {0} manifest-tracked media file(s) from Docker container '{1}'." -f $removed, $ContainerName) -ForegroundColor Green
    }
}

Write-Host '=== CampusVenue Manifest-Scoped Demo Data Cleanup ===' -ForegroundColor Cyan

# 1. Resolve .NET 10 SDK
$sdkInfo = Resolve-DotNet10Sdk
Enable-DotNet10InSession -SdkInfo $sdkInfo
Write-Host ("Using .NET SDK {0}" -f $sdkInfo.SdkVersion) -ForegroundColor Green

# 2. Enforce strict database & environment safety
$target = Resolve-CampusVenueDevConnectionString
$redacted = Redact-ConnectionString -ConnectionString $target.ConnectionString
Write-Host ("Verified target DB ({0}): {1}" -f $target.Source, $redacted) -ForegroundColor Green

# 3. Ensure manifest exists
if (-not (Test-Path $manifestPath)) {
    throw "No local manifest found at '$manifestPath'. Refusing to delete records without a manifest so genuine user data is never touched."
}

$manifestBefore = Get-Content $manifestPath -Raw | ConvertFrom-Json
if ($manifestBefore.targetDatabase -cne 'campusvenue_dev') {
    throw "Manifest targets '$($manifestBefore.targetDatabase)' instead of 'campusvenue_dev'. Refusing to proceed."
}

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__DefaultConnection = $target.ConnectionString
$env:VenueMediaStorage__Provider = 'Local'
$env:VenueMediaStorage__RootPath = $hostStorageRoot

# 4. Run dry-run preview first
Write-Host 'Inspecting manifest-tracked records in campusvenue_dev...' -ForegroundColor Cyan
Push-Location $apiProjectDir
try {
    & $sdkInfo.DotNetExe run --project $apiProjectPath -c $Configuration --no-launch-profile -- `
        --clean-demo-data --dry-run --manifest-file $manifestPath
    $previewExit = $LASTEXITCODE
}
finally {
    Pop-Location
}

if ($previewExit -ne 0) {
    throw "Cleanup dry-run preview failed with exit code $previewExit."
}

if ($DryRun) {
    exit 0
}

# 5. Require explicit confirmation unless -Force is supplied
if (-not $Force) {
    Write-Host ''
    Write-Host 'WARNING: Only records tracked in .local/demo-manifest.json will be deleted.' -ForegroundColor Yellow
    Write-Host 'Genuine user accounts, buildings, venues, media, bookings, and events will NOT be modified.' -ForegroundColor Yellow
    if ([Console]::IsInputRedirected) {
        Write-Host "Type 'CLEAN DEMO DATA' to confirm cleanup against campusvenue_dev: " -NoNewline
        $confirmation = [Console]::In.ReadLine()
    }
    else {
        $confirmation = Read-Host "Type 'CLEAN DEMO DATA' to confirm cleanup against campusvenue_dev"
    }
    if ($confirmation -cne 'CLEAN DEMO DATA') {
        Write-Host 'Cleanup cancelled by user. No records were modified.' -ForegroundColor Yellow
        exit 0
    }
}

$preCleanStorageKeys = @($manifestBefore.storageKeys)

# 6. Execute manifest-scoped cleanup
Push-Location $apiProjectDir
try {
    & $sdkInfo.DotNetExe run --project $apiProjectPath -c $Configuration --no-launch-profile -- `
        --clean-demo-data --manifest-file $manifestPath
    $cleanExit = $LASTEXITCODE
}
finally {
    Pop-Location
}

if ($cleanExit -ne 0) {
    throw "Demo data cleanup failed with exit code $cleanExit."
}

# 7. Clean manifest-tracked media keys in Docker container if running
Remove-SeededMediaFromDockerContainer -ContainerName 'campusvenue-api' -StorageKeys $preCleanStorageKeys

# 8. Remove local credentials file only if full manifest cleanup completed
if (-not (Test-Path $manifestPath)) {
    if (Test-Path $accountsDocPath) {
        Remove-Item -Path $accountsDocPath -Force
        Write-Host ("Removed local demo credentials document '{0}'." -f $accountsDocPath) -ForegroundColor Green
    }
}
else {
    Write-Host ("Preserved '{0}' because some demo records were kept due to non-manifest dependents." -f $accountsDocPath) -ForegroundColor Yellow
}

exit 0
