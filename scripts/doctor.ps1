[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_common.ps1')

$repoRoot = Get-CampusVenueRepoRoot
$failures = 0
$warnings = 0

function Write-CheckOk {
    param([string]$Label, [string]$Detail)
    Write-Host ("[OK]   {0}: {1}" -f $Label, $Detail) -ForegroundColor Green
}

function Write-CheckWarn {
    param([string]$Label, [string]$Detail)
    $script:warnings++
    Write-Host ("[WARN] {0}: {1}" -f $Label, $Detail) -ForegroundColor Yellow
}

function Write-CheckFail {
    param([string]$Label, [string]$Detail)
    $script:failures++
    Write-Host ("[FAIL] {0}: {1}" -f $Label, $Detail) -ForegroundColor Red
}

Write-Host '=== CampusVenue Environment Doctor ===' -ForegroundColor Cyan
Write-Host ("Repository: {0}" -f $repoRoot)

# 1. Core project configuration files
$globalJsonPath = Join-Path $repoRoot 'global.json'
if (Test-Path $globalJsonPath) {
    $sdkConstraint = Get-GlobalJsonSdkConstraint
    if ($sdkConstraint) {
        Write-CheckOk 'global.json' ("SDK constraint '{0}'" -f $sdkConstraint)
    }
    else {
        Write-CheckFail 'global.json' 'Found global.json, but sdk.version could not be parsed.'
    }
}
else {
    Write-CheckFail 'global.json' 'Missing repository global.json.'
}

foreach ($requiredRel in @('backend\CampusVenue.sln', 'frontend\package.json', 'docker-compose.yml', '.env.example')) {
    $full = Join-Path $repoRoot $requiredRel
    if (Test-Path $full) {
        Write-CheckOk 'Repo file' $requiredRel
    }
    else {
        Write-CheckFail 'Repo file' ("Missing {0}" -f $requiredRel)
    }
}

$dotEnvPath = Join-Path $repoRoot '.env'
if (Test-Path $dotEnvPath) {
    Write-CheckOk '.env' 'Present (local dev configuration)'
}
else {
    Write-CheckWarn '.env' 'Missing .env (run .\scripts\setup.ps1 to create from .env.example)'
}

# 2. .NET 10 SDK & PATH diagnostics
$sdkInfo = Resolve-DotNet10Sdk
if ($sdkInfo.Found) {
    Write-CheckOk '.NET 10 SDK' ("Found {0} at {1}" -f $sdkInfo.SdkVersion, $sdkInfo.SdkDir)
}
else {
    Write-CheckFail '.NET 10 SDK' 'No .NET 10.0.x SDK found in system or user locations.'
}

$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
$userPathEntries = @($userPath -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.TrimEnd('\').ToLowerInvariant() })
$machinePath = [Environment]::GetEnvironmentVariable('Path', 'Machine')
$machinePathEntries = @($machinePath -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | ForEach-Object { $_.TrimEnd('\').ToLowerInvariant() })
$userDotNetRoot = [Environment]::GetEnvironmentVariable('DOTNET_ROOT', 'User')

if ($sdkInfo.Found) {
    $sdkDirNorm = $sdkInfo.SdkDir.TrimEnd('\').ToLowerInvariant()
    if ($userDotNetRoot -and ($userDotNetRoot.TrimEnd('\').ToLowerInvariant() -eq $sdkDirNorm)) {
        Write-CheckOk 'User DOTNET_ROOT' $userDotNetRoot
    }
    else {
        Write-CheckWarn 'User DOTNET_ROOT' ("User DOTNET_ROOT is '{0}'; expected '{1}'. Run .\scripts\setup.ps1." -f $userDotNetRoot, $sdkInfo.SdkDir)
    }

    if ($userPathEntries -contains $sdkDirNorm) {
        Write-CheckOk 'User PATH (.dotnet)' ("Includes {0}" -f $sdkInfo.SdkDir)
    }
    else {
        Write-CheckWarn 'User PATH (.dotnet)' ("Missing {0}. Run .\scripts\setup.ps1." -f $sdkInfo.SdkDir)
    }

    if ($sdkInfo.ShadowedByPath) {
        Write-CheckWarn 'Active PATH dotnet' ("Current PATH resolves '{0}' (lacks .NET 10 SDK) ahead of '{1}'." -f $sdkInfo.ActiveDotNetExe, $sdkInfo.DotNetExe)
    }
    elseif ($sdkInfo.ActiveHasNet10) {
        Write-CheckOk 'Active PATH dotnet' ("Resolves directly to {0}" -f $sdkInfo.ActiveDotNetExe)
    }

    $sysDotNetNorm = "$env:ProgramFiles\dotnet".TrimEnd('\').ToLowerInvariant()
    if (($machinePathEntries -contains $sysDotNetNorm) -and -not ($machinePathEntries -contains $sdkDirNorm) -and ($sdkDirNorm -ne $sysDotNetNorm)) {
        Write-CheckWarn 'Machine PATH shadowing' ("Machine PATH contains '$env:ProgramFiles\dotnet\' (Windows merges Machine PATH before User PATH, affecting cmd.exe/IDEs). PowerShell profiles and scripts/ override this automatically.")
    }

    Enable-DotNet10InSession -SdkInfo $sdkInfo
    $efRes = Invoke-NativeQuiet -FilePath $sdkInfo.DotNetExe -Arguments @('ef', '--version')
    if ($efRes.ExitCode -eq 0) {
        $efVersion = ($efRes.Output | Select-Object -Last 1).Trim()
        Write-CheckOk 'dotnet-ef tool' ("Version {0}" -f $efVersion)
    }
    else {
        Write-CheckWarn 'dotnet-ef tool' 'dotnet-ef is not installed or unavailable (run .\scripts\setup.ps1).'
    }
}

$myDocs = [Environment]::GetFolderPath('MyDocuments')
$profileCandidates = @(
    $PROFILE.CurrentUserAllHosts,
    (Join-Path $myDocs 'PowerShell\profile.ps1'),
    (Join-Path $myDocs 'WindowsPowerShell\profile.ps1')
) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique

$configuredProfiles = @($profileCandidates | Where-Object { (Test-Path $_) -and ((Get-Content $_ -Raw) -match 'CampusVenue \.NET SDK PATH') })
$missingProfiles = @($profileCandidates | Where-Object { $configuredProfiles -notcontains $_ })
if ($missingProfiles.Count -eq 0) {
    Write-CheckOk 'PowerShell profiles' ("Configured ({0})" -f ($configuredProfiles -join ', '))
}
else {
    Write-CheckWarn 'PowerShell profiles' ("Not configured in: {0} (run .\scripts\setup.ps1 so new PowerShell windows prioritize .NET 10 SDK)." -f ($missingProfiles -join ', '))
}

# 3. Node.js & Frontend checks
$nodeCmd = Get-Command 'node' -ErrorAction SilentlyContinue
$npmCmd = Get-Command 'npm' -ErrorAction SilentlyContinue
if ($null -ne $nodeCmd -and $null -ne $npmCmd) {
    $nodeVer = (Invoke-NativeQuiet -FilePath 'node' -Arguments @('-v')).Output -join ''
    $npmVer = (Invoke-NativeQuiet -FilePath 'npm' -Arguments @('-v')).Output -join ''
    if ($nodeVer -match '^v(\d+)\.(\d+)\.') {
        $major = [int]$matches[1]
        $minor = [int]$matches[2]
        if (($major -gt 20) -or ($major -eq 20 -and $minor -ge 19)) {
            Write-CheckOk 'Node.js / npm' ("Node {0}, npm {1}" -f $nodeVer.Trim(), $npmVer.Trim())
        }
        else {
            Write-CheckWarn 'Node.js / npm' ("Node {0} (ESLint 10 requires >= 20.19.0 or >= 22.13.0)" -f $nodeVer.Trim())
        }
    }
    else {
        Write-CheckOk 'Node.js / npm' ("Node {0}, npm {1}" -f $nodeVer.Trim(), $npmVer.Trim())
    }
}
else {
    Write-CheckFail 'Node.js / npm' 'node or npm was not found on PATH.'
}

if (Test-Path (Join-Path $repoRoot 'frontend\node_modules')) {
    Write-CheckOk 'Frontend deps' 'frontend/node_modules present'
}
else {
    Write-CheckWarn 'Frontend deps' 'frontend/node_modules missing (run .\scripts\setup.ps1 or npm ci in frontend/).'
}

# 4. Docker & PostgreSQL containers
if (Test-DockerDaemonAvailable) {
    $dockerVer = (Invoke-NativeQuiet -FilePath 'docker' -Arguments @('--version')).Output -join ''
    Write-CheckOk 'Docker Engine' $dockerVer.Trim()

    $devInfo = Get-DockerContainerInspection -ContainerName $script:DevContainerName
    if ($devInfo.Exists) {
        $devDetail = ("status={0}, health={1}, port={2}" -f $devInfo.Status, $(if ($devInfo.HealthStatus) { $devInfo.HealthStatus } else { 'n/a' }), $(if ($devInfo.HostPort) { $devInfo.HostPort } else { 'n/a' }))
        if ($devInfo.Running) {
            Write-CheckOk 'Dev PostgreSQL' ("{0} ({1})" -f $script:DevContainerName, $devDetail)
        }
        else {
            Write-CheckWarn 'Dev PostgreSQL' ("{0} exists but is stopped ({1})" -f $script:DevContainerName, $devDetail)
        }
    }
    else {
        Write-CheckWarn 'Dev PostgreSQL' ("Container '{0}' not created yet (run docker compose up -d postgres or .\scripts\setup.ps1)." -f $script:DevContainerName)
    }

    $testInfo = Get-DockerContainerInspection -ContainerName $script:TestContainerName
    if ($testInfo.Exists) {
        if ($testInfo.Running) {
            $pgUser = if ($testInfo.Env.ContainsKey('POSTGRES_USER') -and $testInfo.Env['POSTGRES_USER']) { $testInfo.Env['POSTGRES_USER'] } else { $script:TestUserName }
            $ready = Wait-PostgresContainerReady -ContainerName $script:TestContainerName -PostgresUser $pgUser -TimeoutSeconds 5
            if ($ready) {
                $dbCheck = Invoke-NativeQuiet -FilePath 'docker' -Arguments @(
                    'exec', $script:TestContainerName, 'psql', '-U', $pgUser, '-d', 'postgres', '-tAc',
                    "SELECT 1 FROM pg_database WHERE datname = '$($script:TestDatabaseName)'"
                )
                if ($dbCheck.ExitCode -eq 0 -and ($dbCheck.Output -join '').Trim() -eq '1') {
                    Write-CheckOk 'Test PostgreSQL' ("{0} running on {1}:{2}, database '{3}' ready" -f $script:TestContainerName, $testInfo.HostIp, $testInfo.HostPort, $script:TestDatabaseName)
                }
                else {
                    Write-CheckWarn 'Test PostgreSQL' ("{0} running, but database '{1}' does not exist yet (run .\scripts\setup.ps1 or .\scripts\test-backend.ps1)." -f $script:TestContainerName, $script:TestDatabaseName)
                }
            }
            else {
                Write-CheckFail 'Test PostgreSQL' ("{0} is running but pg_isready failed." -f $script:TestContainerName)
            }
        }
        else {
            Write-CheckWarn 'Test PostgreSQL' ("{0} exists but is stopped (.\scripts\test-backend.ps1 will start it automatically)." -f $script:TestContainerName)
        }
    }
    else {
        Write-CheckWarn 'Test PostgreSQL' ("Isolated test container '{0}' not found yet (run .\scripts\setup.ps1)." -f $script:TestContainerName)
    }
}
else {
    Write-CheckFail 'Docker Engine' 'Docker CLI or Docker daemon is unavailable.'
}

# 5. Isolated test connection string & secret hygiene
try {
    $resolvedTestConn = Resolve-TestConnectionString
    if ($null -ne $resolvedTestConn) {
        $parsed = Assert-SafeTestConnectionString -ConnectionString $resolvedTestConn.ConnectionString
        $redacted = Redact-ConnectionString -ConnectionString $resolvedTestConn.ConnectionString
        Write-CheckOk 'Test connection' ("Source={0}; Target={1}" -f $resolvedTestConn.Source, $redacted)
    }
    else {
        Write-CheckWarn 'Test connection' 'CAMPUSVENUE_TEST_CONNECTION_STRING not persisted yet (run .\scripts\setup.ps1 or .\scripts\test-backend.ps1).'
    }
}
catch {
    Write-CheckFail 'Test connection' $_.Exception.Message
}

$gitCmd = Get-Command 'git' -ErrorAction SilentlyContinue
if ($null -ne $gitCmd) {
    $trackedSecrets = Invoke-NativeQuiet -FilePath 'git' -Arguments @('-C', $repoRoot, 'ls-files', '.env', '.env.test', '.env.test.local', '.env.local')
    if ($trackedSecrets.ExitCode -eq 0 -and $trackedSecrets.Output.Count -eq 0) {
        Write-CheckOk 'Git secret audit' 'No local env files are tracked by Git.'
    }
    elseif ($trackedSecrets.ExitCode -eq 0) {
        Write-CheckFail 'Git secret audit' ("Tracked local env files detected: {0}" -f ($trackedSecrets.Output -join ', '))
    }
}

Write-Host ''
Write-Host ("Summary: {0} failure(s), {1} warning(s)." -f $failures, $warnings) -ForegroundColor $(if ($failures -gt 0) { 'Red' } elseif ($warnings -gt 0) { 'Yellow' } else { 'Green' })

if ($failures -gt 0) {
    exit 1
}
exit 0
