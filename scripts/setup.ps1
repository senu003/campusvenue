[CmdletBinding()]
param(
    [switch]$SkipFrontendInstall,
    [switch]$FixSystemPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot '_common.ps1')

$repoRoot = Get-CampusVenueRepoRoot
Write-Host '=== CampusVenue Developer Environment Setup ===' -ForegroundColor Cyan

# 1. Discover and configure .NET 10 SDK
$sdkInfo = Resolve-DotNet10Sdk
if (-not $sdkInfo.Found) {
    throw 'No .NET 10 SDK (10.0.x) found on this machine. Install the .NET 10 SDK (https://dotnet.microsoft.com/download/dotnet/10.0) and re-run .\scripts\setup.ps1.'
}

Write-Host ("Using .NET SDK {0} at {1}" -f $sdkInfo.SdkVersion, $sdkInfo.SdkDir) -ForegroundColor Green
Enable-DotNet10InSession -SdkInfo $sdkInfo

# Persist user-level DOTNET_ROOT and User PATH entries
$currentUserDotNetRoot = [Environment]::GetEnvironmentVariable('DOTNET_ROOT', 'User')
if ($currentUserDotNetRoot -ne $sdkInfo.SdkDir) {
    [Environment]::SetEnvironmentVariable('DOTNET_ROOT', $sdkInfo.SdkDir, 'User')
    Write-Host ("Set User DOTNET_ROOT = {0}" -f $sdkInfo.SdkDir) -ForegroundColor Green
}

$toolsDir = Join-Path $sdkInfo.SdkDir 'tools'
$existingUserPath = [Environment]::GetEnvironmentVariable('Path', 'User')
$userParts = @($existingUserPath -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$desiredUserEntries = @($sdkInfo.SdkDir)
if (Test-Path $toolsDir) {
    $desiredUserEntries += $toolsDir
}
$desiredNorms = @($desiredUserEntries | ForEach-Object { $_.TrimEnd('\').ToLowerInvariant() })
$filteredUserParts = @($userParts | Where-Object { $desiredNorms -notcontains $_.TrimEnd('\').ToLowerInvariant() })
$newUserPath = ($desiredUserEntries + $filteredUserParts) -join ';'

if ($newUserPath -ne $existingUserPath) {
    [Environment]::SetEnvironmentVariable('Path', $newUserPath, 'User')
    Write-Host ("Updated User PATH to include {0}" -f ($desiredUserEntries -join '; ')) -ForegroundColor Green
}

# Configure PowerShell CurrentUserAllHosts profiles so new PowerShell terminals prioritize .NET 10 SDK
$profileBlock = @'
# >>> CampusVenue .NET SDK PATH >>>
$campusVenueDotNetRoot = if (-not [string]::IsNullOrWhiteSpace($env:DOTNET_ROOT) -and (Test-Path (Join-Path $env:DOTNET_ROOT 'dotnet.exe'))) {
    $env:DOTNET_ROOT
} elseif (Test-Path (Join-Path $HOME '.dotnet\dotnet.exe')) {
    Join-Path $HOME '.dotnet'
} else {
    $null
}
if ($campusVenueDotNetRoot) {
    $env:DOTNET_ROOT = $campusVenueDotNetRoot
    $cvPathParts = @($env:PATH -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $cvFiltered = @($cvPathParts | Where-Object { $_.TrimEnd('\') -ine $campusVenueDotNetRoot.TrimEnd('\') })
    $env:PATH = (@($campusVenueDotNetRoot) + $cvFiltered) -join ';'
}
Remove-Variable campusVenueDotNetRoot, cvPathParts, cvFiltered -ErrorAction SilentlyContinue
# <<< CampusVenue .NET SDK PATH <<<
'@

$myDocs = [Environment]::GetFolderPath('MyDocuments')
$profileTargets = @(
    $PROFILE.CurrentUserAllHosts,
    (Join-Path $myDocs 'PowerShell\profile.ps1'),
    (Join-Path $myDocs 'WindowsPowerShell\profile.ps1')
) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique

foreach ($profilePath in $profileTargets) {
    $profileDir = Split-Path $profilePath -Parent
    if (-not (Test-Path $profileDir)) {
        New-Item -ItemType Directory -Path $profileDir -Force | Out-Null
    }

    $existingContent = if (Test-Path $profilePath) { Get-Content $profilePath -Raw } else { '' }
    $normalizedBlock = ($profileBlock -replace "`r?`n", "`r`n") + "`r`n"
    $pattern = '(?s)# >>> CampusVenue \.NET SDK PATH >>>.*?# <<< CampusVenue \.NET SDK PATH <<<\r?\n?'
    if ($existingContent -match $pattern) {
        $evaluator = [System.Text.RegularExpressions.MatchEvaluator]{ param($m) $normalizedBlock }
        $updatedContent = ([regex]$pattern).Replace($existingContent, $evaluator)
    }
    elseif ([string]::IsNullOrWhiteSpace($existingContent)) {
        $updatedContent = $normalizedBlock
    }
    else {
        $separator = if ($existingContent.EndsWith("`n")) { "`r`n" } else { "`r`n`r`n" }
        $updatedContent = $existingContent + $separator + $normalizedBlock
    }

    $normExisting = $existingContent -replace "`r?`n", "`n"
    $normUpdated = $updatedContent -replace "`r?`n", "`n"
    if ($normUpdated -ne $normExisting) {
        Set-Content -Path $profilePath -Value $updatedContent -Encoding UTF8 -NoNewline
        Write-Host ("Configured PowerShell profile: {0}" -f $profilePath) -ForegroundColor Green
    }
}

# Check Machine PATH shadowing (system-wide change requires explicit -FixSystemPath + Admin)
$machinePath = [Environment]::GetEnvironmentVariable('Path', 'Machine')
$machineParts = @($machinePath -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$sysDotNetNorm = "$env:ProgramFiles\dotnet".TrimEnd('\').ToLowerInvariant()
$sdkDirNorm = $sdkInfo.SdkDir.TrimEnd('\').ToLowerInvariant()
$machineHasSysDotNet = @($machineParts | Where-Object { $_.TrimEnd('\').ToLowerInvariant() -eq $sysDotNetNorm }).Count -gt 0
$machineHasSdkDir = @($machineParts | Where-Object { $_.TrimEnd('\').ToLowerInvariant() -eq $sdkDirNorm }).Count -gt 0

if ($machineHasSysDotNet -and ($sdkDirNorm -ne $sysDotNetNorm) -and -not $machineHasSdkDir) {
    if ($FixSystemPath) {
        $isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
        if (-not $isAdmin) {
            throw '-FixSystemPath requires an elevated Administrator PowerShell session.'
        }
        $updatedMachineParts = New-Object System.Collections.Generic.List[string]
        $inserted = $false
        foreach ($part in $machineParts) {
            if (-not $inserted -and ($part.TrimEnd('\').ToLowerInvariant() -eq $sysDotNetNorm)) {
                $updatedMachineParts.Add($sdkInfo.SdkDir)
                $inserted = $true
            }
            $updatedMachineParts.Add($part)
        }
        [Environment]::SetEnvironmentVariable('Path', ($updatedMachineParts -join ';'), 'Machine')
        Write-Host ("Updated Machine PATH so {0} precedes {1}\dotnet\" -f $sdkInfo.SdkDir, $env:ProgramFiles) -ForegroundColor Green
    }
    else {
        Write-Host ("[NOTE] Machine PATH contains '{0}\dotnet\' (runtime-only), which precedes User PATH in non-PowerShell shells (cmd.exe/IDEs)." -f $env:ProgramFiles) -ForegroundColor Yellow
        Write-Host '       PowerShell terminals and scripts/ automatically prioritize your .NET 10 SDK. To update Machine PATH too, run an Admin PowerShell: .\scripts\setup.ps1 -FixSystemPath' -ForegroundColor Yellow
    }
}

# 2. Verify dotnet-ef CLI tool
$efRes = Invoke-NativeQuiet -FilePath $sdkInfo.DotNetExe -Arguments @('ef', '--version')
if ($efRes.ExitCode -ne 0) {
    Write-Host 'Installing dotnet-ef global tool (10.0.x)...' -ForegroundColor Cyan
    $installEf = Invoke-NativeQuiet -FilePath $sdkInfo.DotNetExe -Arguments @('tool', 'install', '--global', 'dotnet-ef', '--version', '10.0.*')
    if ($installEf.ExitCode -ne 0) {
        Write-Host ("[WARN] Failed to install dotnet-ef: {0}" -f ($installEf.Output -join ' ')) -ForegroundColor Yellow
    }
}
else {
    Write-Host ("dotnet-ef ready: {0}" -f (($efRes.Output | Select-Object -Last 1).Trim())) -ForegroundColor Green
}

# 3. Ensure .env exists (without overwriting existing user overrides)
$dotEnvPath = Join-Path $repoRoot '.env'
$dotEnvExamplePath = Join-Path $repoRoot '.env.example'
if (-not (Test-Path $dotEnvPath) -and (Test-Path $dotEnvExamplePath)) {
    Copy-Item -Path $dotEnvExamplePath -Destination $dotEnvPath
    Write-Host 'Created .env from .env.example (git-ignored).' -ForegroundColor Green
}
elseif (Test-Path $dotEnvPath) {
    Write-Host '.env already exists; preserved existing configuration.' -ForegroundColor Green
}

# 4. Start dev PostgreSQL container via Docker Compose (non-destructive) and prepare isolated test PostgreSQL
if (-not (Test-DockerDaemonAvailable)) {
    throw 'Docker Desktop / Docker Engine is not running. Start Docker Desktop and re-run .\scripts\setup.ps1.'
}

$devInfo = Get-DockerContainerInspection -ContainerName $script:DevContainerName
if (-not $devInfo.Exists -or -not $devInfo.Running) {
    Write-Host 'Ensuring development PostgreSQL container (campusvenue-postgres) is running...' -ForegroundColor Cyan
    $composeRes = Invoke-NativeQuiet -FilePath 'docker' -Arguments @('compose', '-f', (Join-Path $repoRoot 'docker-compose.yml'), 'up', '-d', 'postgres')
    if ($composeRes.ExitCode -ne 0) {
        throw "Failed to start development PostgreSQL via docker compose: $($composeRes.Output -join ' ')"
    }
}
else {
    Write-Host 'Development PostgreSQL container (campusvenue-postgres) is already running.' -ForegroundColor Green
}

$testDbInfo = Ensure-TestPostgresContainer
$resolvedTest = Resolve-TestConnectionString
$testConnStr = if ($null -ne $resolvedTest) { $resolvedTest.ConnectionString } else { $testDbInfo.ConnectionString }

if ([string]::IsNullOrWhiteSpace($testConnStr)) {
    throw 'Could not resolve CAMPUSVENUE_TEST_CONNECTION_STRING for isolated test database. Set it manually or inspect Docker container configuration.'
}

$null = Assert-SafeTestConnectionString -ConnectionString $testConnStr
Save-LocalTestEnvFile -ConnectionString $testConnStr
[Environment]::SetEnvironmentVariable('CAMPUSVENUE_TEST_CONNECTION_STRING', $testConnStr, 'User')
$env:CAMPUSVENUE_TEST_CONNECTION_STRING = $testConnStr
Broadcast-EnvironmentChange

$redactedTestConn = Redact-ConnectionString -ConnectionString $testConnStr
Write-Host ("Configured isolated test database connection (.env.test.local & User env): {0}" -f $redactedTestConn) -ForegroundColor Green

# 5. Restore backend dependencies
Write-Host 'Restoring backend NuGet packages...' -ForegroundColor Cyan
& $sdkInfo.DotNetExe restore $script:SolutionPath
if ($LASTEXITCODE -ne 0) {
    throw "dotnet restore failed with exit code $LASTEXITCODE."
}

# 6. Install frontend dependencies unless skipped
if (-not $SkipFrontendInstall) {
    $frontendDir = Join-Path $repoRoot 'frontend'
    Write-Host 'Installing frontend dependencies (npm ci)...' -ForegroundColor Cyan
    Push-Location $frontendDir
    try {
        npm ci
        if ($LASTEXITCODE -ne 0) {
            throw "npm ci failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }
}

Write-Host ''
Write-Host 'Setup complete. Next recommended commands:' -ForegroundColor Cyan
Write-Host '  .\scripts\doctor.ps1'
Write-Host '  .\scripts\test-backend.ps1'
