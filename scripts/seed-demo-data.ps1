[CmdletBinding()]
param(
    [switch]$DryRun,
    [switch]$ResetPasswords,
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

function Get-RandomAlphabetChar {
    param([Parameter(Mandatory = $true)][string]$Alphabet)
    $idx = [System.Security.Cryptography.RandomNumberGenerator]::GetInt32(0, $Alphabet.Length)
    return $Alphabet[$idx]
}

function New-ReadableDemoPassword {
    $upper = 'ABCDEFGHJKLMNPQRSTUVWXYZ'
    $lower = 'abcdefghijkmnopqrstuvwxyz'
    $digits = '23456789'
    $symbols = '!@#$%&*'
    $all = $upper + $lower + $digits

    $chars = [System.Collections.Generic.List[char]]::new()
    # Prefix + guaranteed complexity classes + random suffix
    foreach ($ch in 'CvDemo'.ToCharArray()) { $chars.Add($ch) }
    $chars.Add((Get-RandomAlphabetChar -Alphabet $symbols))
    for ($i = 0; $i -lt 4; $i++) { $chars.Add((Get-RandomAlphabetChar -Alphabet $all)) }
    $chars.Add('-')
    $chars.Add((Get-RandomAlphabetChar -Alphabet $upper))
    $chars.Add((Get-RandomAlphabetChar -Alphabet $lower))
    for ($i = 0; $i -lt 4; $i++) { $chars.Add((Get-RandomAlphabetChar -Alphabet $digits)) }
    $chars.Add((Get-RandomAlphabetChar -Alphabet $symbols))
    return -join $chars
}

function Read-ExistingAccountPasswords {
    param([string]$Path)

    $map = @{}
    if (-not (Test-Path $Path)) {
        return $map
    }

    foreach ($line in Get-Content $Path) {
        if ($line -match '^\|\s*`?([A-Za-z0-9._%+\-]+@demo\.campus\.internal)`?\s*\|\s*`([^`]+)`\s*\|') {
            $map[$matches[1].ToLowerInvariant()] = $matches[2]
        }
    }
    return $map
}

function Sync-SeededMediaToDockerContainer {
    param(
        [string]$ContainerName,
        [string]$HostStorageRoot,
        [string[]]$StorageKeys
    )

    if (-not (Test-DockerDaemonAvailable)) {
        return
    }

    $info = Get-DockerContainerInspection -ContainerName $ContainerName
    if (-not $info.Exists -or -not $info.Running) {
        if ($StorageKeys.Count -gt 0) {
            Write-Host "[NOTE] Container '$ContainerName' is not running. Seeded media is stored on host at '$HostStorageRoot'." -ForegroundColor Yellow
        }
        return
    }

    $syncedCount = 0
    foreach ($key in $StorageKeys) {
        if ([string]::IsNullOrWhiteSpace($key)) { continue }
        $relWin = $key -replace '/', '\'
        $hostFile = Join-Path $HostStorageRoot $relWin
        if (-not (Test-Path $hostFile)) { continue }

        $unixKey = $key.Replace('\', '/')
        if ($unixKey -notmatch '^(venues|events)/[a-f0-9]+/[a-f0-9]+\.(png|jpg|webp)$') { continue }

        $remoteDir = Split-Path $unixKey -Parent
        $remoteDir = $remoteDir.Replace('\', '/')
        $b64 = [Convert]::ToBase64String([System.IO.File]::ReadAllBytes($hostFile))

        $cmd = "mkdir -p '/app/storage/venue-media/$remoteDir' && base64 -d > '/app/storage/venue-media/$unixKey'"
        $b64 | docker exec -i $ContainerName sh -c $cmd | Out-Null
        if ($LASTEXITCODE -eq 0) {
            $syncedCount++
        }
    }

    if ($syncedCount -gt 0) {
        Write-Host ("Synced {0} media file(s) to running Docker container '{1}'." -f $syncedCount, $ContainerName) -ForegroundColor Green
    }
}

Write-Host '=== CampusVenue Realistic Demo Dataset Seeder ===' -ForegroundColor Cyan

# 1. Resolve .NET 10 SDK
$sdkInfo = Resolve-DotNet10Sdk
Enable-DotNet10InSession -SdkInfo $sdkInfo
Write-Host ("Using .NET SDK {0}" -f $sdkInfo.SdkVersion) -ForegroundColor Green

# 2. Enforce strict database & environment safety
$target = Resolve-CampusVenueDevConnectionString
$redacted = Redact-ConnectionString -ConnectionString $target.ConnectionString
Write-Host ("Verified target DB ({0}): {1}" -f $target.Source, $redacted) -ForegroundColor Green

# 3. Check PostgreSQL container if targeting localhost:5432
if (Test-DockerDaemonAvailable) {
    $pgInfo = Get-DockerContainerInspection -ContainerName $script:DevContainerName
    if ($pgInfo.Exists -and -not $pgInfo.Running) {
        throw "Development PostgreSQL container '$($script:DevContainerName)' is stopped. Start it with: docker compose up -d postgres"
    }
}

# 4. Prepare local account definitions & generated passwords (never committed)
$accountRoster = @(
    @{ Email = 'uniadmin@demo.campus.internal'; Roles = 'UniversityAdmin'; Scope = 'Platform & User Directory (enroll MFA via UI before accessing Users/Admin tools)'; Mfa = 'Disabled initially (enroll in UI)' },
    @{ Email = 'facility.central@demo.campus.internal'; Roles = 'FacilityAdmin'; Scope = 'Manages SEN-AUD-01, ENG-LT-A, ENG-LAB-202'; Mfa = 'Optional (Disabled)' },
    @{ Email = 'facility.arts@demo.campus.internal'; Roles = 'FacilityAdmin'; Scope = 'Manages HUM-SEM-204, INNOV-MPH-01, ST-PAV-02, HUM-ARCH-99'; Mfa = 'Optional (Disabled)' },
    @{ Email = 'coordinator.tech@demo.campus.internal'; Roles = 'EventCoordinator'; Scope = 'Owns Engineering Symposium, Research Bootcamp, Draft Hackathon, 2 unlinked reservations'; Mfa = 'Optional (Disabled)' },
    @{ Email = 'coordinator.culture@demo.campus.internal'; Roles = 'EventCoordinator'; Scope = 'Owns Cultural Evening, Draft Debate Invitational, 1 unlinked reservation'; Mfa = 'Optional (Disabled)' },
    @{ Email = 'requester.student@demo.campus.internal'; Roles = 'EventCoordinator'; Scope = 'Student booking requester (Pending, Conditional, AwaitingConfirmation, Rejected, 1 unlinked reservation)'; Mfa = 'Optional (Disabled)' },
    @{ Email = 'participant@demo.campus.internal'; Roles = 'Participant'; Scope = 'Normal university user / attendee (read-only public catalog & availability; blocked from admin/coordinator actions)'; Mfa = 'Optional (Disabled)' },
    @{ Email = 'staff.candidate@demo.campus.internal'; Roles = 'Participant'; Scope = 'Safe target account for testing User Management role assignment'; Mfa = 'Optional (Disabled)' }
)

if (-not (Test-Path $localDir)) {
    New-Item -ItemType Directory -Path $localDir -Force | Out-Null
}

$existingPasswords = Read-ExistingAccountPasswords -Path $accountsDocPath
$credentialEntries = @()
foreach ($acc in $accountRoster) {
    $emailLower = $acc.Email.ToLowerInvariant()
    $hasExistingDocPwd = (-not $ResetPasswords) -and $existingPasswords.ContainsKey($emailLower)
    $pwd = if ($hasExistingDocPwd) {
        $existingPasswords[$emailLower]
    }
    else {
        New-ReadableDemoPassword
    }
    $credentialEntries += [pscustomobject]@{
        Email         = $acc.Email
        Password      = $pwd
        ResetIfExists = (-not $hasExistingDocPwd)
        Roles         = $acc.Roles
        Scope         = $acc.Scope
        Mfa           = $acc.Mfa
    }
}

$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__DefaultConnection = $target.ConnectionString
$env:VenueMediaStorage__Provider = 'Local'
$env:VenueMediaStorage__RootPath = $hostStorageRoot

if ($DryRun) {
    Push-Location $apiProjectDir
    try {
        & $sdkInfo.DotNetExe run --project $apiProjectPath -c $Configuration --no-launch-profile -- `
            --seed-demo-data --dry-run --manifest-file $manifestPath
        exit $LASTEXITCODE
    }
    finally {
        Pop-Location
    }
}

$tempInputPath = Join-Path $localDir (".seed-input-{0}.tmp.json" -f [Guid]::NewGuid().ToString('N'))
try {
    $payload = [pscustomobject]@{
        resetPasswords = [bool]$ResetPasswords
        accounts       = @($credentialEntries | ForEach-Object { @{ email = $_.Email; password = $_.Password; resetIfExists = [bool]$_.ResetIfExists } })
    }
    $payloadJson = $payload | ConvertTo-Json -Depth 4
    Set-Content -Path $tempInputPath -Value $payloadJson -Encoding UTF8

    Write-Host 'Seeding realistic CampusVenue demo data into campusvenue_dev...' -ForegroundColor Cyan
    Push-Location $apiProjectDir
    try {
        & $sdkInfo.DotNetExe run --project $apiProjectPath -c $Configuration --no-launch-profile -- `
            --seed-demo-data --manifest-file $manifestPath --input-file $tempInputPath
        $exitCode = $LASTEXITCODE
    }
    finally {
        Pop-Location
    }

    if ($exitCode -ne 0) {
        throw "Demo data seeding failed with exit code $exitCode."
    }
}
finally {
    if (Test-Path $tempInputPath) {
        Remove-Item -Path $tempInputPath -Force -ErrorAction SilentlyContinue
    }
}

# 5. Load manifest to sync media files & report exact counts
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
$storageKeys = @($manifest.storageKeys)
Sync-SeededMediaToDockerContainer -ContainerName 'campusvenue-api' -HostStorageRoot $hostStorageRoot -StorageKeys $storageKeys

# 6. Write local-only credentials file (.local/demo-accounts.md — git-ignored)
$timestampUtc = (Get-Date).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ss UTC')
$mdLines = New-Object System.Collections.Generic.List[string]
$mdLines.Add('# CampusVenue Local Demo Account Credentials (LOCAL ONLY — DO NOT COMMIT)')
$mdLines.Add('')
$mdLines.Add('> [!CAUTION]')
$mdLines.Add('> This file contains generated local development passwords for `campusvenue_dev` only.')
$mdLines.Add('> `.local/` is excluded by `.gitignore`. Never commit or share this file outside your workstation.')
$mdLines.Add('')
$mdLines.Add("- **Generated / Verified At**: $timestampUtc")
$mdLines.Add("- **Target Database**: ``campusvenue_dev``")
$mdLines.Add("- **Application URL**: http://localhost:3000")
$mdLines.Add("- **API Swagger URL**: http://localhost:5000/swagger")
$mdLines.Add('')
$mdLines.Add('## 1. Demo Accounts')
$mdLines.Add('')
$mdLines.Add('| Email | Password | Assigned Roles | MFA Status | Scope & Purpose |')
$mdLines.Add('| --- | --- | --- | --- | --- |')
foreach ($entry in $credentialEntries) {
    $mdLines.Add("| ``$($entry.Email)`` | ``$($entry.Password)`` | ``$($entry.Roles)`` | $($entry.Mfa) | $($entry.Scope) |")
}
$mdLines.Add('')
$mdLines.Add('## 2. Login Instructions')
$mdLines.Add('')
$mdLines.Add('1. Ensure PostgreSQL, Backend API, and Frontend SPA are running (either via `docker compose up -d` or local `dotnet run` + `npm run dev`).')
$mdLines.Add('2. Open `http://localhost:3000` in your browser.')
$mdLines.Add('3. Click **Sign In** in the top navigation bar.')
$mdLines.Add('4. Copy an email and password from the table above and click **Sign In**.')
$mdLines.Add('5. Use **Sign Out** in the top-right header before switching between demo personas.')
$mdLines.Add('')
$mdLines.Add('## 3. UniversityAdmin MFA Enrollment Instructions (Required)')
$mdLines.Add('')
$mdLines.Add('`uniadmin@demo.campus.internal` starts with `TwoFactorEnabled = false` so MFA is enrolled normally through the UI without bypassing security policies:')
$mdLines.Add('')
$mdLines.Add('1. Sign in as `uniadmin@demo.campus.internal` using its password from the table above.')
$mdLines.Add('2. Notice the **Users** tab is hidden and administrative mutations return `403` because your session does not yet have `amr=mfa`.')
$mdLines.Add('3. On **My Account**, locate the **Two-Factor Authentication** card and click **Enable Two-Factor**.')
$mdLines.Add('4. Scan the locally generated QR code (or copy the **Manual Setup Key**) into an authenticator app (Google Authenticator, Microsoft Authenticator, Bitwarden, 1Password, etc.).')
$mdLines.Add('5. Enter your current password and the 6-digit TOTP code, then click **Verify & Enable MFA**.')
$mdLines.Add('6. Save the 10 single-use recovery codes displayed in the modal and click **I Have Saved These Codes**.')
$mdLines.Add('7. Click **Sign Out** in the header, then **Sign In** again with `uniadmin@demo.campus.internal` and complete the 6-digit authenticator challenge.')
$mdLines.Add('8. Confirm the **Users** tab is now visible and administrative actions succeed.')
$mdLines.Add('')
$mdLines.Add('## 4. Regenerating or Cleaning Up')
$mdLines.Add('')
$mdLines.Add('- Reset demo passwords and refresh this file: `.\scripts\seed-demo-data.ps1 -ResetPasswords`')
$mdLines.Add('- Preview cleanup safely: `.\scripts\clean-demo-data.ps1 -DryRun`')
$mdLines.Add('- Clean demo records: `.\scripts\clean-demo-data.ps1`')

Set-Content -Path $accountsDocPath -Value $mdLines -Encoding UTF8

Write-Host ''
Write-Host '=== Demo Dataset Seeded Successfully ===' -ForegroundColor Green
Write-Host ("  Manifest:         {0}" -f $manifestPath)
Write-Host ("  Credentials doc:  {0} (git-ignored)" -f $accountsDocPath)
Write-Host ("  Users:            {0}" -f @($manifest.userIds).Count)
Write-Host ("  Buildings:        {0}" -f @($manifest.buildingIds).Count)
Write-Host ("  Venues:           {0}" -f @($manifest.venueIds).Count)
Write-Host ("  Equipment types:  {0}" -f @($manifest.equipmentTypeIds).Count)
Write-Host ("  Access. features: {0}" -f @($manifest.accessibilityFeatureIds).Count)
Write-Host ("  Venue media:      {0}" -f @($manifest.venueMediaIds).Count)
Write-Host ("  Coverages/Blocks: {0} / {1}" -f @($manifest.venueCalendarCoverageIds).Count, @($manifest.venueCalendarBlockIds).Count)
Write-Host ("  Booking requests: {0}" -f @($manifest.bookingRequestIds).Count)
Write-Host ("  Confirmed res.:   {0}" -f @($manifest.confirmedReservationIds).Count)
Write-Host ("  Events/Sessions:  {0} / {1}" -f @($manifest.eventIds).Count, @($manifest.eventSessionIds).Count)
Write-Host ("  Registrations:    {0}" -f @($manifest.eventRegistrationIds).Count)
Write-Host ("  Digital tickets:  {0}" -f @($manifest.eventTicketIds).Count)
exit 0
