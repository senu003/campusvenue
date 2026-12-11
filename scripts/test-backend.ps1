[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$Filter = '',
    [switch]$NoBuild,
    [switch]$SkipRestore,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$ExtraArgs = @()
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_common.ps1')

Write-Host '=== CampusVenue Backend Test Runner ===' -ForegroundColor Cyan

# 1. Discover and activate .NET 10 SDK in current session
$sdkInfo = Resolve-DotNet10Sdk
Enable-DotNet10InSession -SdkInfo $sdkInfo
Write-Host ("Using .NET SDK {0} ({1})" -f $sdkInfo.SdkVersion, $sdkInfo.DotNetExe) -ForegroundColor Green

# 2. Resolve and verify isolated test database configuration (never campusvenue_dev)
$resolved = Resolve-TestConnectionString
$useManagedContainer = $true

if ($null -ne $resolved) {
    $parsed = Assert-SafeTestConnectionString -ConnectionString $resolved.ConnectionString
    $isLocalPort5434 = ($parsed.Host -in @('localhost', '127.0.0.1', '::1')) -and ($parsed.Port -eq "$($script:TestHostPort)")
    if (-not $isLocalPort5434 -and ($resolved.Source -eq 'Process environment')) {
        $useManagedContainer = $false
    }
}

if ($useManagedContainer) {
    $containerState = Ensure-TestPostgresContainer
    if ($null -eq $resolved) {
        $connStr = $containerState.ConnectionString
        if ([string]::IsNullOrWhiteSpace($connStr)) {
            throw "Unable to derive CAMPUSVENUE_TEST_CONNECTION_STRING from '$($script:TestContainerName)'. Run .\scripts\setup.ps1 or set CAMPUSVENUE_TEST_CONNECTION_STRING."
        }
        $null = Assert-SafeTestConnectionString -ConnectionString $connStr
        Save-LocalTestEnvFile -ConnectionString $connStr
        $resolved = [pscustomobject]@{
            ConnectionString = $connStr
            Source           = '.env.test.local (derived from container)'
        }
    }
    elseif (-not (Test-Path $script:LocalTestEnvFile)) {
        Save-LocalTestEnvFile -ConnectionString $resolved.ConnectionString
    }
}

$null = Assert-SafeTestConnectionString -ConnectionString $resolved.ConnectionString
$env:CAMPUSVENUE_TEST_CONNECTION_STRING = $resolved.ConnectionString

$redacted = Redact-ConnectionString -ConnectionString $resolved.ConnectionString
Write-Host ("Test DB ({0}): {1}" -f $resolved.Source, $redacted) -ForegroundColor Green

# 3. Restore and execute tests
$solutionPath = $script:SolutionPath
if (-not $SkipRestore -and -not $NoBuild) {
    Write-Host 'Restoring backend dependencies...' -ForegroundColor Cyan
    & $sdkInfo.DotNetExe restore $solutionPath
    if ($LASTEXITCODE -ne 0) {
        exit $LASTEXITCODE
    }
}

$testArgs = @('test', $solutionPath, '-c', $Configuration)
if ($NoBuild) {
    $testArgs += '--no-build'
}
elseif (-not $SkipRestore) {
    $testArgs += '--no-restore'
}

if (-not [string]::IsNullOrWhiteSpace($Filter)) {
    $testArgs += @('--filter', $Filter)
}

if ($ExtraArgs.Count -gt 0) {
    $testArgs += $ExtraArgs
}

Write-Host ("Running: dotnet {0}" -f ($testArgs -join ' ')) -ForegroundColor Cyan
& $sdkInfo.DotNetExe @testArgs
exit $LASTEXITCODE
