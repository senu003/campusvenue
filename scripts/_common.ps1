Set-StrictMode -Version Latest

$script:CampusVenueRepoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$script:TestContainerName = 'campusvenue-test-postgres'
$script:TestVolumeName = 'campusvenue_test_pgdata'
$script:TestPostgresImage = 'postgres:16-alpine'
$script:TestBindHost = '127.0.0.1'
$script:TestHostPort = 5434
$script:TestDatabaseName = 'campusvenue_test'
$script:TestUserName = 'campusvenue_test_admin'
$script:DevContainerName = 'campusvenue-postgres'
$script:DevDatabaseName = 'campusvenue_dev'
$script:LocalTestEnvFile = Join-Path $script:CampusVenueRepoRoot '.env.test.local'
$script:SolutionPath = Join-Path $script:CampusVenueRepoRoot 'backend\CampusVenue.sln'

function Get-CampusVenueRepoRoot {
    return $script:CampusVenueRepoRoot
}

function Invoke-NativeQuiet {
    param(
        [Parameter(Mandatory = $true)][string]$FilePath,
        [string[]]$Arguments = @()
    )

    $prevEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $output = & $FilePath @Arguments 2>&1
        $exitCode = $LASTEXITCODE
        return [pscustomobject]@{
            ExitCode = $exitCode
            Output   = @($output | ForEach-Object { $_.ToString() })
        }
    }
    finally {
        $ErrorActionPreference = $prevEap
    }
}

function Get-GlobalJsonSdkConstraint {
    $globalJsonPath = Join-Path $script:CampusVenueRepoRoot 'global.json'
    if (-not (Test-Path $globalJsonPath)) {
        return $null
    }

    try {
        $parsed = Get-Content $globalJsonPath -Raw | ConvertFrom-Json
        if ($null -ne $parsed -and $null -ne $parsed.PSObject.Properties['sdk'] -and $null -ne $parsed.sdk -and $null -ne $parsed.sdk.PSObject.Properties['version'] -and -not [string]::IsNullOrWhiteSpace($parsed.sdk.version)) {
            return $parsed.sdk.version.Trim()
        }
    }
    catch {
        return $null
    }

    return $null
}

function Get-DotNetCandidatePaths {
    $candidates = New-Object System.Collections.Generic.List[string]

    foreach ($root in @(
        $env:DOTNET_ROOT,
        [Environment]::GetEnvironmentVariable('DOTNET_ROOT', 'User'),
        [Environment]::GetEnvironmentVariable('DOTNET_ROOT', 'Machine'),
        (Join-Path $env:USERPROFILE '.dotnet'),
        (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet')
    )) {
        if (-not [string]::IsNullOrWhiteSpace($root)) {
            $exe = Join-Path $root 'dotnet.exe'
            if (Test-Path $exe) {
                $candidates.Add((Resolve-Path $exe).Path)
            }
        }
    }

    $cmdDotnet = Get-Command 'dotnet' -ErrorAction SilentlyContinue
    if ($null -ne $cmdDotnet -and -not [string]::IsNullOrWhiteSpace($cmdDotnet.Source) -and (Test-Path $cmdDotnet.Source)) {
        $candidates.Add((Resolve-Path $cmdDotnet.Source).Path)
    }

    foreach ($sysRoot in @(
        "$env:ProgramFiles\dotnet",
        "${env:ProgramFiles(x86)}\dotnet"
    )) {
        if (-not [string]::IsNullOrWhiteSpace($sysRoot)) {
            $exe = Join-Path $sysRoot 'dotnet.exe'
            if (Test-Path $exe) {
                $candidates.Add((Resolve-Path $exe).Path)
            }
        }
    }

    return @($candidates | Select-Object -Unique)
}

function Get-DotNetSdksForExecutable {
    param([Parameter(Mandatory = $true)][string]$DotNetExe)

    $res = Invoke-NativeQuiet -FilePath $DotNetExe -Arguments @('--list-sdks')
    if ($res.ExitCode -ne 0) {
        return @()
    }

    $sdks = @()
    foreach ($line in $res.Output) {
        if ($line -match '^\s*(10\.0\.\d+(?:-[^\s]+)?)\s+\[(.+)\]\s*$') {
            $sdks += [pscustomobject]@{
                Version = $matches[1]
                BaseDir = $matches[2]
            }
        }
    }
    return $sdks
}

function Resolve-DotNet10Sdk {
    $activeCmd = Get-Command 'dotnet' -ErrorAction SilentlyContinue
    $activeExe = if ($null -ne $activeCmd) { $activeCmd.Source } else { $null }
    $activeHasNet10 = $false

    if (-not [string]::IsNullOrWhiteSpace($activeExe) -and (Test-Path $activeExe)) {
        $activeSdks = @(Get-DotNetSdksForExecutable -DotNetExe $activeExe)
        if ($activeSdks.Count -gt 0) {
            $activeHasNet10 = $true
        }
    }

    $candidates = Get-DotNetCandidatePaths
    foreach ($exe in $candidates) {
        $sdks = @(Get-DotNetSdksForExecutable -DotNetExe $exe)
        if ($sdks.Count -gt 0) {
            $selected = $sdks | Sort-Object Version -Descending | Select-Object -First 1
            $sdkDir = Split-Path $exe -Parent
            $shadowed = (-not [string]::IsNullOrWhiteSpace($activeExe)) -and ($activeExe.TrimEnd('\') -ine $exe.TrimEnd('\')) -and (-not $activeHasNet10)

            return [pscustomobject]@{
                Found            = $true
                DotNetExe        = $exe
                SdkDir           = $sdkDir
                SdkVersion       = $selected.Version
                AllNet10Versions = @($sdks | ForEach-Object { $_.Version })
                ActiveDotNetExe  = $activeExe
                ActiveHasNet10   = $activeHasNet10
                ShadowedByPath   = $shadowed
            }
        }
    }

    return [pscustomobject]@{
        Found            = $false
        DotNetExe        = $null
        SdkDir           = $null
        SdkVersion       = $null
        AllNet10Versions = @()
        ActiveDotNetExe  = $activeExe
        ActiveHasNet10   = $false
        ShadowedByPath   = $false
    }
}

function Enable-DotNet10InSession {
    param([Parameter(Mandatory = $true)]$SdkInfo)

    if (-not $SdkInfo.Found) {
        throw 'No .NET 10 SDK (10.0.x) installation was found in user or system locations. Install .NET 10 SDK (10.0.100+) and retry.'
    }

    $env:DOTNET_ROOT = $SdkInfo.SdkDir
    $toolsDir = Join-Path $SdkInfo.SdkDir 'tools'
    $desiredFirst = @($SdkInfo.SdkDir)
    if (Test-Path $toolsDir) {
        $desiredFirst += $toolsDir
    }

    $existing = @($env:PATH -split ';' | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $normalizedDesired = @($desiredFirst | ForEach-Object { $_.TrimEnd('\').ToLowerInvariant() })
    $remaining = @($existing | Where-Object { $normalizedDesired -notcontains $_.TrimEnd('\').ToLowerInvariant() })
    $env:PATH = ($desiredFirst + $remaining) -join ';'
}

function New-TestConnectionString {
    param(
        [Parameter(Mandatory = $true)][string]$HostName,
        [Parameter(Mandatory = $true)][int]$Port,
        [Parameter(Mandatory = $true)][string]$Database,
        [Parameter(Mandatory = $true)][string]$Username,
        [Parameter(Mandatory = $true)][string]$Password
    )

    $csb = [System.Data.Common.DbConnectionStringBuilder]::new()
    $csb['Host'] = $HostName
    $csb['Port'] = $Port
    $csb['Database'] = $Database
    $csb['Username'] = $Username
    $csb['Password'] = $Password
    $csb['Include Error Detail'] = 'true'
    return $csb.psbase.ConnectionString
}

function Redact-ConnectionString {
    param([Parameter(Mandatory = $true)][string]$ConnectionString)

    try {
        $csb = [System.Data.Common.DbConnectionStringBuilder]::new()
        $csb.psbase.ConnectionString = $ConnectionString
        foreach ($secretKey in @('Password', 'Pwd')) {
            if ($csb.ContainsKey($secretKey)) {
                $csb[$secretKey] = '***'
            }
        }
        return $csb.psbase.ConnectionString
    }
    catch {
        return '<redacted invalid connection string>'
    }
}

function Get-ParsedConnectionStringDetails {
    param([Parameter(Mandatory = $true)][string]$ConnectionString)

    try {
        $csb = [System.Data.Common.DbConnectionStringBuilder]::new()
        $csb.psbase.ConnectionString = $ConnectionString
    }
    catch {
        throw 'CAMPUSVENUE_TEST_CONNECTION_STRING is not a valid PostgreSQL connection string.'
    }

    $dbName = if ($csb.ContainsKey('Database')) { [string]$csb['Database'] } elseif ($csb.ContainsKey('Initial Catalog')) { [string]$csb['Initial Catalog'] } else { '' }
    $hostName = if ($csb.ContainsKey('Host')) { [string]$csb['Host'] } elseif ($csb.ContainsKey('Server')) { [string]$csb['Server'] } else { 'localhost' }
    $port = if ($csb.ContainsKey('Port')) { [string]$csb['Port'] } else { '5432' }
    $user = if ($csb.ContainsKey('Username')) { [string]$csb['Username'] } elseif ($csb.ContainsKey('User Id')) { [string]$csb['User Id'] } else { '' }

    return [pscustomobject]@{
        Database = $dbName.Trim()
        Host     = $hostName.Trim()
        Port     = $port.Trim()
        Username = $user.Trim()
    }
}

function Assert-SafeTestConnectionString {
    param([Parameter(Mandatory = $true)][string]$ConnectionString)

    if ([string]::IsNullOrWhiteSpace($ConnectionString)) {
        throw 'CAMPUSVENUE_TEST_CONNECTION_STRING cannot be empty.'
    }

    $details = Get-ParsedConnectionStringDetails -ConnectionString $ConnectionString
    if ([string]::IsNullOrWhiteSpace($details.Database)) {
        throw "CAMPUSVENUE_TEST_CONNECTION_STRING must explicitly specify a test database (for example '$($script:TestDatabaseName)')."
    }

    if ($details.Database -ieq $script:DevDatabaseName) {
        throw "Refusing to use '$($script:DevDatabaseName)' for backend integration tests. Configure CAMPUSVENUE_TEST_CONNECTION_STRING to use '$($script:TestDatabaseName)'."
    }

    return $details
}

function Read-EnvFileMap {
    param([Parameter(Mandatory = $true)][string]$Path)

    $map = @{}
    if (-not (Test-Path $Path)) {
        return $map
    }

    foreach ($rawLine in Get-Content $Path) {
        $line = $rawLine.Trim()
        if ([string]::IsNullOrWhiteSpace($line) -or $line.StartsWith('#')) {
            continue
        }
        $idx = $line.IndexOf('=')
        if ($idx -gt 0) {
            $key = $line.Substring(0, $idx).Trim()
            $val = $line.Substring($idx + 1).Trim()
            if (($val.StartsWith('"') -and $val.EndsWith('"')) -or ($val.StartsWith("'") -and $val.EndsWith("'"))) {
                $val = $val.Substring(1, $val.Length - 2)
            }
            $map[$key] = $val
        }
    }

    return $map
}

function Save-LocalTestEnvFile {
    param([Parameter(Mandatory = $true)][string]$ConnectionString)

    $null = Assert-SafeTestConnectionString -ConnectionString $ConnectionString
    $lines = @(
        '# CampusVenue local isolated test configuration (git-ignored, never commit)',
        "CAMPUSVENUE_TEST_CONNECTION_STRING=$ConnectionString"
    )
    Set-Content -Path $script:LocalTestEnvFile -Value $lines -Encoding UTF8
}

function Get-DockerContainerInspection {
    param([Parameter(Mandatory = $true)][string]$ContainerName)

    $res = Invoke-NativeQuiet -FilePath 'docker' -Arguments @('inspect', $ContainerName)
    if ($res.ExitCode -ne 0) {
        return [pscustomobject]@{ Exists = $false }
    }

    $json = @((($res.Output -join "`n") | ConvertFrom-Json))
    if ($json.Count -eq 0 -or $null -eq $json[0]) {
        return [pscustomobject]@{ Exists = $false }
    }

    $container = $json[0]
    $envMap = @{}
    foreach ($entry in @($container.Config.Env)) {
        $idx = $entry.IndexOf('=')
        if ($idx -gt 0) {
            $envMap[$entry.Substring(0, $idx)] = $entry.Substring($idx + 1)
        }
    }

    $hostPort = $null
    $hostIp = '127.0.0.1'
    $portBindings = if ($null -ne $container.HostConfig -and $null -ne $container.HostConfig.PSObject.Properties['PortBindings']) { $container.HostConfig.PortBindings } else { $null }
    $tcpBinding = @(if ($null -ne $portBindings -and $null -ne $portBindings.PSObject.Properties['5432/tcp']) { $portBindings.'5432/tcp' })
    if ($tcpBinding.Count -gt 0 -and $null -ne $tcpBinding[0]) {
        $binding = $tcpBinding[0]
        if ($null -ne $binding.PSObject.Properties['HostPort'] -and -not [string]::IsNullOrWhiteSpace($binding.HostPort)) {
            $hostPort = [int]$binding.HostPort
        }
        if ($null -ne $binding.PSObject.Properties['HostIp'] -and -not [string]::IsNullOrWhiteSpace($binding.HostIp)) {
            $hostIp = $binding.HostIp
        }
    }

    $healthStatus = $null
    if ($null -ne $container.State -and $null -ne $container.State.PSObject.Properties['Health'] -and $null -ne $container.State.Health -and $null -ne $container.State.Health.PSObject.Properties['Status']) {
        $healthStatus = $container.State.Health.Status
    }

    return [pscustomobject]@{
        Exists       = $true
        Running      = [bool]$container.State.Running
        Status       = [string]$container.State.Status
        HealthStatus = $healthStatus
        HostIp       = $hostIp
        HostPort     = $hostPort
        Env          = $envMap
    }
}

function New-RandomTestPassword {
    $bytes = New-Object byte[] 24
    [System.Security.Cryptography.RandomNumberGenerator]::Fill($bytes)
    return ([Convert]::ToBase64String($bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_')
}

function Test-DockerDaemonAvailable {
    $cmd = Get-Command 'docker' -ErrorAction SilentlyContinue
    if ($null -eq $cmd) {
        return $false
    }
    $res = Invoke-NativeQuiet -FilePath 'docker' -Arguments @('info', '--format', '{{.ServerVersion}}')
    return ($res.ExitCode -eq 0)
}

function Wait-PostgresContainerReady {
    param(
        [Parameter(Mandatory = $true)][string]$ContainerName,
        [Parameter(Mandatory = $true)][string]$PostgresUser,
        [int]$TimeoutSeconds = 30
    )

    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        $ready = Invoke-NativeQuiet -FilePath 'docker' -Arguments @(
            'exec', $ContainerName, 'pg_isready', '-U', $PostgresUser, '-d', 'postgres'
        )
        if ($ready.ExitCode -eq 0) {
            return $true
        }
        Start-Sleep -Milliseconds 750
    }

    return $false
}

function Ensure-TestPostgresContainer {
    if (-not (Test-DockerDaemonAvailable)) {
        throw 'Docker Desktop / Docker Engine is not running or not installed. Start Docker and retry.'
    }

    $info = Get-DockerContainerInspection -ContainerName $script:TestContainerName
    $pgUser = $script:TestUserName
    $pgPass = $null
    $hostPort = $script:TestHostPort

    if ($info.Exists) {
        if (-not [string]::IsNullOrWhiteSpace($info.Env['POSTGRES_USER'])) {
            $pgUser = $info.Env['POSTGRES_USER']
        }
        if (-not [string]::IsNullOrWhiteSpace($info.Env['POSTGRES_PASSWORD'])) {
            $pgPass = $info.Env['POSTGRES_PASSWORD']
        }
        if ($null -ne $info.HostPort) {
            $hostPort = $info.HostPort
        }

        if (-not $info.Running) {
            Write-Host "Starting existing isolated test PostgreSQL container '$($script:TestContainerName)'..." -ForegroundColor Cyan
            $startRes = Invoke-NativeQuiet -FilePath 'docker' -Arguments @('start', $script:TestContainerName)
            if ($startRes.ExitCode -ne 0) {
                throw "Failed to start container '$($script:TestContainerName)': $($startRes.Output -join ' ')"
            }
        }
    }
    else {
        $existingMap = Read-EnvFileMap -Path $script:LocalTestEnvFile
        if ($existingMap.ContainsKey('CAMPUSVENUE_TEST_CONNECTION_STRING') -and -not [string]::IsNullOrWhiteSpace($existingMap['CAMPUSVENUE_TEST_CONNECTION_STRING'])) {
            $csb = [System.Data.Common.DbConnectionStringBuilder]::new()
            $csb.psbase.ConnectionString = $existingMap['CAMPUSVENUE_TEST_CONNECTION_STRING']
            if ($csb.ContainsKey('Password') -and -not [string]::IsNullOrWhiteSpace([string]$csb['Password'])) {
                $pgPass = [string]$csb['Password']
            }
            if ($csb.ContainsKey('Username') -and -not [string]::IsNullOrWhiteSpace([string]$csb['Username'])) {
                $pgUser = [string]$csb['Username']
            }
        }

        if ([string]::IsNullOrWhiteSpace($pgPass)) {
            $pgPass = New-RandomTestPassword
        }

        Write-Host "Creating isolated test PostgreSQL container '$($script:TestContainerName)' on $($script:TestBindHost):$hostPort..." -ForegroundColor Cyan
        $tempEnvFile = [System.IO.Path]::GetTempFileName()
        try {
            Set-Content -Path $tempEnvFile -Value @(
                "POSTGRES_DB=$($script:TestDatabaseName)",
                "POSTGRES_USER=$pgUser",
                "POSTGRES_PASSWORD=$pgPass"
            ) -Encoding ASCII

            $runRes = Invoke-NativeQuiet -FilePath 'docker' -Arguments @(
                'run', '-d',
                '--name', $script:TestContainerName,
                '--restart', 'unless-stopped',
                '--env-file', $tempEnvFile,
                '-p', "$($script:TestBindHost):$hostPort`:5432",
                '-v', "$($script:TestVolumeName):/var/lib/postgresql/data",
                '--health-cmd', "pg_isready -U $pgUser -d $($script:TestDatabaseName)",
                '--health-interval', '5s',
                '--health-timeout', '5s',
                '--health-retries', '5',
                $script:TestPostgresImage
            )
            if ($runRes.ExitCode -ne 0) {
                throw "Failed to create test PostgreSQL container '$($script:TestContainerName)': $($runRes.Output -join ' ')"
            }
        }
        finally {
            if (Test-Path $tempEnvFile) {
                Remove-Item $tempEnvFile -Force -ErrorAction SilentlyContinue
            }
        }
    }

    if (-not (Wait-PostgresContainerReady -ContainerName $script:TestContainerName -PostgresUser $pgUser -TimeoutSeconds 30)) {
        throw "Isolated test PostgreSQL container '$($script:TestContainerName)' did not become ready within 30 seconds."
    }

    $dbExistsRes = Invoke-NativeQuiet -FilePath 'docker' -Arguments @(
        'exec', $script:TestContainerName,
        'psql', '-U', $pgUser, '-d', 'postgres', '-tAc',
        "SELECT 1 FROM pg_database WHERE datname = '$($script:TestDatabaseName)'"
    )
    if ($dbExistsRes.ExitCode -ne 0) {
        throw "Failed to query databases in '$($script:TestContainerName)': $($dbExistsRes.Output -join ' ')"
    }

    if (($dbExistsRes.Output -join '').Trim() -ne '1') {
        Write-Host "Creating database '$($script:TestDatabaseName)' inside '$($script:TestContainerName)'..." -ForegroundColor Cyan
        $createDbRes = Invoke-NativeQuiet -FilePath 'docker' -Arguments @(
            'exec', $script:TestContainerName,
            'psql', '-U', $pgUser, '-d', 'postgres', '-c',
            "CREATE DATABASE `"$($script:TestDatabaseName)`";"
        )
        if ($createDbRes.ExitCode -ne 0) {
            throw "Failed to create test database '$($script:TestDatabaseName)': $($createDbRes.Output -join ' ')"
        }
    }

    $conn = $null
    if (-not [string]::IsNullOrWhiteSpace($pgPass)) {
        $conn = New-TestConnectionString -HostName $script:TestBindHost -Port $hostPort -Database $script:TestDatabaseName -Username $pgUser -Password $pgPass

        if (-not $info.Exists) {
            Save-LocalTestEnvFile -ConnectionString $conn
        }
    }

    return [pscustomobject]@{
        ContainerName    = $script:TestContainerName
        Host             = $script:TestBindHost
        Port             = $hostPort
        Database         = $script:TestDatabaseName
        Username         = $pgUser
        ConnectionString = $conn
    }
}

function Resolve-TestConnectionString {
    param([switch]$PersistIfDiscovered)

    if (-not [string]::IsNullOrWhiteSpace($env:CAMPUSVENUE_TEST_CONNECTION_STRING)) {
        $null = Assert-SafeTestConnectionString -ConnectionString $env:CAMPUSVENUE_TEST_CONNECTION_STRING
        return [pscustomobject]@{
            ConnectionString = $env:CAMPUSVENUE_TEST_CONNECTION_STRING
            Source           = 'Process environment'
        }
    }

    $envFileMap = Read-EnvFileMap -Path $script:LocalTestEnvFile
    if ($envFileMap.ContainsKey('CAMPUSVENUE_TEST_CONNECTION_STRING') -and -not [string]::IsNullOrWhiteSpace($envFileMap['CAMPUSVENUE_TEST_CONNECTION_STRING'])) {
        $conn = $envFileMap['CAMPUSVENUE_TEST_CONNECTION_STRING']
        $null = Assert-SafeTestConnectionString -ConnectionString $conn
        return [pscustomobject]@{
            ConnectionString = $conn
            Source           = '.env.test.local'
        }
    }

    $userEnvConn = [Environment]::GetEnvironmentVariable('CAMPUSVENUE_TEST_CONNECTION_STRING', 'User')
    if (-not [string]::IsNullOrWhiteSpace($userEnvConn)) {
        $null = Assert-SafeTestConnectionString -ConnectionString $userEnvConn
        return [pscustomobject]@{
            ConnectionString = $userEnvConn
            Source           = 'User environment variable'
        }
    }

    if (Test-DockerDaemonAvailable) {
        $container = Get-DockerContainerInspection -ContainerName $script:TestContainerName
        if ($container.Exists -and -not [string]::IsNullOrWhiteSpace($container.Env['POSTGRES_PASSWORD'])) {
            $pgUser = if (-not [string]::IsNullOrWhiteSpace($container.Env['POSTGRES_USER'])) { $container.Env['POSTGRES_USER'] } else { $script:TestUserName }
            $hostPort = if ($null -ne $container.HostPort) { $container.HostPort } else { $script:TestHostPort }

            $conn = New-TestConnectionString -HostName $script:TestBindHost -Port $hostPort -Database $script:TestDatabaseName -Username $pgUser -Password $container.Env['POSTGRES_PASSWORD']

            if ($PersistIfDiscovered) {
                Save-LocalTestEnvFile -ConnectionString $conn
            }

            return [pscustomobject]@{
                ConnectionString = $conn
                Source           = "Docker container '$($script:TestContainerName)'"
            }
        }
    }

    return $null
}

function Broadcast-EnvironmentChange {
    try {
        if (-not ('CampusVenue.Win32.NativeMethods' -as [type])) {
            Add-Type -Namespace 'CampusVenue.Win32' -Name 'NativeMethods' -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true, CharSet = System.Runtime.InteropServices.CharSet.Auto)]
public static extern System.IntPtr SendMessageTimeout(
    System.IntPtr hWnd,
    uint Msg,
    System.UIntPtr wParam,
    string lParam,
    uint fuFlags,
    uint uTimeout,
    out System.UIntPtr lpdwResult);
'@
        }
        $result = [System.UIntPtr]::Zero
        $null = [CampusVenue.Win32.NativeMethods]::SendMessageTimeout(
            [IntPtr]0xffff,
            0x001A,
            [UIntPtr]::Zero,
            'Environment',
            0x0002,
            2000,
            [ref]$result
        )
    }
    catch {
        # Best effort only; new terminals still pick up HKCU environment changes on launch.
    }
}

function Resolve-CampusVenueDevConnectionString {
    if (-not [string]::IsNullOrWhiteSpace($env:ASPNETCORE_ENVIRONMENT) -and
        $env:ASPNETCORE_ENVIRONMENT -ine 'Development') {
        throw "Refusing to run demo data tooling when ASPNETCORE_ENVIRONMENT='$($env:ASPNETCORE_ENVIRONMENT)'. Only 'Development' is permitted."
    }

    $connStr = $null
    $source = $null

    if (-not [string]::IsNullOrWhiteSpace($env:ConnectionStrings__DefaultConnection)) {
        $connStr = $env:ConnectionStrings__DefaultConnection
        $source = 'Process environment (ConnectionStrings__DefaultConnection)'
    }
    else {
        $dotEnvPath = Join-Path $script:CampusVenueRepoRoot '.env'
        $envMap = Read-EnvFileMap -Path $dotEnvPath
        if ($envMap.ContainsKey('ConnectionStrings__DefaultConnection') -and -not [string]::IsNullOrWhiteSpace($envMap['ConnectionStrings__DefaultConnection'])) {
            $connStr = $envMap['ConnectionStrings__DefaultConnection']
            $source = '.env'
        }
    }

    if ([string]::IsNullOrWhiteSpace($connStr)) {
        $appSettingsDevPath = Join-Path $script:CampusVenueRepoRoot 'backend\CampusVenue.Api\appsettings.Development.json'
        if (Test-Path $appSettingsDevPath) {
            $parsed = Get-Content $appSettingsDevPath -Raw | ConvertFrom-Json
            if ($null -ne $parsed -and $null -ne $parsed.ConnectionStrings -and -not [string]::IsNullOrWhiteSpace($parsed.ConnectionStrings.DefaultConnection)) {
                $connStr = [string]$parsed.ConnectionStrings.DefaultConnection
                $source = 'appsettings.Development.json'
            }
        }
    }

    if ([string]::IsNullOrWhiteSpace($connStr)) {
        throw 'Could not resolve ConnectionStrings__DefaultConnection from environment, .env, or appsettings.Development.json.'
    }

    $details = Get-ParsedConnectionStringDetails -ConnectionString $connStr
    if ($details.Database -ieq $script:TestDatabaseName) {
        throw "Refusing to run demo data tooling against isolated test database '$($script:TestDatabaseName)'. Only '$($script:DevDatabaseName)' is allowed."
    }
    if ($details.Database -cne $script:DevDatabaseName) {
        throw "Refusing to run demo data tooling against database '$($details.Database)'. Only '$($script:DevDatabaseName)' is allowed."
    }

    $allowedHosts = @('localhost', '127.0.0.1', '::1', 'postgres', 'campusvenue-postgres')
    if ($allowedHosts -notcontains $details.Host.ToLowerInvariant()) {
        throw "Refusing to run demo data tooling against non-local host '$($details.Host)'."
    }

    return [pscustomobject]@{
        ConnectionString = $connStr
        Source           = $source
        Details          = $details
    }
}
