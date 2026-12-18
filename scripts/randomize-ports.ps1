#Requires -Version 5.1
<#
.SYNOPSIS
    Assigns unique, collision-free local development (and optionally production Docker) ports
    for a FullStackTemplate repository or downstream fork so multiple repos can run and be
    debugged simultaneously.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [int] $SqlPort = 0,
    [int] $ApiHttpPort = 0,
    [int] $ApiHttpsPort = 0,
    [int] $ClientPort = 0,
    [int] $ProdHostPort = 0,
    [switch] $IncludeDeployDocs
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
Set-Location $repoRoot

function Read-Utf8Text {
    param([Parameter(Mandatory)][string] $Path)
    return [System.IO.File]::ReadAllText($Path, [System.Text.UTF8Encoding]::new($false))
}

function Write-Utf8Text {
    param(
        [Parameter(Mandatory)][string] $Path,
        [Parameter(Mandatory)][string] $Content
    )
    $parent = Split-Path -Parent $Path
    if (-not [string]::IsNullOrWhiteSpace($parent) -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    [System.IO.File]::WriteAllText($Path, $Content, [System.Text.UTF8Encoding]::new($false))
}

function Set-JsonProperty {
    param(
        [Parameter(Mandatory)][psobject] $Object,
        [Parameter(Mandatory)][string] $Name,
        [AllowNull()] $Value
    )
    if ($null -ne $Object.PSObject.Properties[$Name]) {
        $Object.$Name = $Value
    }
    else {
        Add-Member -InputObject $Object -MemberType NoteProperty -Name $Name -Value $Value
    }
}

function Remove-JsonProperty {
    param(
        [Parameter(Mandatory)][psobject] $Object,
        [Parameter(Mandatory)][string] $Name
    )
    if ($null -ne $Object.PSObject.Properties[$Name]) {
        $Object.PSObject.Properties.Remove($Name) | Out-Null
    }
}

function Get-ExcludedTcpRanges {
    $ranges = [System.Collections.Generic.List[object]]::new()
    if (-not (Get-Command netsh -ErrorAction SilentlyContinue)) {
        return , $ranges
    }

    try {
        $lines = & netsh interface ipv4 show excludedportrange protocol=tcp 2>$null
        foreach ($line in $lines) {
            if ($line -match '^\s*(\d+)\s+(\d+)\b') {
                $ranges.Add([pscustomobject]@{
                    Start = [int]$Matches[1]
                    End   = [int]$Matches[2]
                })
            }
        }
    }
    catch {
        # Best-effort only
    }

    return , $ranges
}

function Get-ReservedPorts {
    param([Parameter(Mandatory)][string] $CurrentRepoRoot)

    $reserved = [System.Collections.Generic.HashSet[int]]::new()

    # Well-known dev, browser-unsafe, and template baseline ports
    $defaults = @(
        3000, 4045, 4200, 5000, 5041, 5060, 5061, 5432, 5500, 5672,
        5985, 6000, 6379, 6566, 6665, 6666, 6667, 6668, 6669, 6697,
        7127, 8000, 8080, 8884, 9222, 10080, 11434, 14333, 62949
    )
    foreach ($p in $defaults) {
        [void]$reserved.Add($p)
    }

    # Currently listening local TCP ports
    try {
        $listeners = [System.Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
        foreach ($ep in $listeners) {
            [void]$reserved.Add([int]$ep.Port)
        }
    }
    catch {
        # Best-effort only
    }

    # Sibling repositories under parent folder
    $parentDir = Split-Path -Parent $CurrentRepoRoot
    $resolvedCurrent = (Resolve-Path -LiteralPath $CurrentRepoRoot).Path
    if (-not [string]::IsNullOrWhiteSpace($parentDir) -and (Test-Path -LiteralPath $parentDir)) {
        foreach ($dir in (Get-ChildItem -LiteralPath $parentDir -Directory -ErrorAction SilentlyContinue)) {
            if ($dir.FullName -ieq $resolvedCurrent) {
                continue
            }

            $composePath = Join-Path $dir.FullName 'docker-compose.yml'
            if (Test-Path -LiteralPath $composePath) {
                $composeText = Read-Utf8Text $composePath
                foreach ($m in [regex]::Matches($composeText, '(\d+):1433\b')) {
                    [void]$reserved.Add([int]$m.Groups[1].Value)
                }
            }

            $launchPath = Join-Path $dir.FullName 'API/Properties/launchSettings.json'
            if (Test-Path -LiteralPath $launchPath) {
                $launchText = Read-Utf8Text $launchPath
                foreach ($m in [regex]::Matches($launchText, 'https?://(?:localhost|127\.0\.0\.1|0\.0\.0\.0|\*):(\d+)')) {
                    [void]$reserved.Add([int]$m.Groups[1].Value)
                }
            }

            $angularPath = Join-Path $dir.FullName 'Client/angular.json'
            if (Test-Path -LiteralPath $angularPath) {
                $angularText = Read-Utf8Text $angularPath
                foreach ($m in [regex]::Matches($angularText, '"port"\s*:\s*(\d+)')) {
                    [void]$reserved.Add([int]$m.Groups[1].Value)
                }
            }

            $readmePath = Join-Path $dir.FullName 'README.md'
            if (Test-Path -LiteralPath $readmePath) {
                $readmeText = Read-Utf8Text $readmePath
                foreach ($m in [regex]::Matches($readmeText, '(\d+):8080\b|http://localhost:(\d+)')) {
                    if ($m.Groups[1].Success) { [void]$reserved.Add([int]$m.Groups[1].Value) }
                    if ($m.Groups[2].Success) { [void]$reserved.Add([int]$m.Groups[2].Value) }
                }
            }
        }
    }

    return , $reserved
}

function Test-PortAvailable {
    param(
        [Parameter(Mandatory)][int] $Port,
        [Parameter(Mandatory)][System.Collections.Generic.HashSet[int]] $ReservedPorts,
        [Parameter(Mandatory)][AllowEmptyCollection()][System.Collections.Generic.List[object]] $ExcludedRanges
    )
    if ($ReservedPorts.Contains($Port)) {
        return $false
    }
    foreach ($range in $ExcludedRanges) {
        if ($Port -ge $range.Start -and $Port -le $range.End) {
            return $false
        }
    }
    return $true
}

function Select-RandomPort {
    param(
        [Parameter(Mandatory)][int] $Min,
        [Parameter(Mandatory)][int] $Max,
        [Parameter(Mandatory)][System.Collections.Generic.HashSet[int]] $ReservedPorts,
        [Parameter(Mandatory)][AllowEmptyCollection()][System.Collections.Generic.List[object]] $ExcludedRanges
    )
    for ($attempt = 0; $attempt -lt 500; $attempt++) {
        $candidate = Get-Random -Minimum $Min -Maximum ($Max + 1)
        if (Test-PortAvailable -Port $candidate -ReservedPorts $ReservedPorts -ExcludedRanges $ExcludedRanges) {
            [void]$ReservedPorts.Add($candidate)
            return $candidate
        }
    }
    throw "Unable to find a collision-free TCP port in range $Min..$Max after 500 attempts."
}

$excludedRanges = Get-ExcludedTcpRanges
$reservedPorts = Get-ReservedPorts -CurrentRepoRoot $repoRoot

if ($SqlPort -le 0) { $SqlPort = Select-RandomPort -Min 14340 -Max 14999 -ReservedPorts $reservedPorts -ExcludedRanges $excludedRanges }
else { [void]$reservedPorts.Add($SqlPort) }

if ($ApiHttpPort -le 0) { $ApiHttpPort = Select-RandomPort -Min 5100 -Max 5899 -ReservedPorts $reservedPorts -ExcludedRanges $excludedRanges }
else { [void]$reservedPorts.Add($ApiHttpPort) }

if ($ApiHttpsPort -le 0) { $ApiHttpsPort = Select-RandomPort -Min 7130 -Max 7899 -ReservedPorts $reservedPorts -ExcludedRanges $excludedRanges }
else { [void]$reservedPorts.Add($ApiHttpsPort) }

if ($ClientPort -le 0) { $ClientPort = Select-RandomPort -Min 4210 -Max 4899 -ReservedPorts $reservedPorts -ExcludedRanges $excludedRanges }
else { [void]$reservedPorts.Add($ClientPort) }

if ($IncludeDeployDocs) {
    if ($ProdHostPort -le 0) { $ProdHostPort = Select-RandomPort -Min 49152 -Max 65535 -ReservedPorts $reservedPorts -ExcludedRanges $excludedRanges }
    else { [void]$reservedPorts.Add($ProdHostPort) }
}

# Detect currently configured ports in this repository
$composePath = Join-Path $repoRoot 'docker-compose.yml'
$devSettingsPath = Join-Path $repoRoot 'API/appsettings.Development.json'
$launchSettingsPath = Join-Path $repoRoot 'API/Properties/launchSettings.json'
$angularJsonPath = Join-Path $repoRoot 'Client/angular.json'
$proxyConfPath = Join-Path $repoRoot 'Client/proxy.conf.json'
$readmePath = Join-Path $repoRoot 'README.md'

$oldSql = 14333
if (Test-Path -LiteralPath $composePath) {
    $m = [regex]::Match((Read-Utf8Text $composePath), '(\d+):1433\b')
    if ($m.Success) { $oldSql = [int]$m.Groups[1].Value }
}
elseif (Test-Path -LiteralPath $devSettingsPath) {
    $m = [regex]::Match((Read-Utf8Text $devSettingsPath), 'Server=localhost,(\d+)')
    if ($m.Success) { $oldSql = [int]$m.Groups[1].Value }
}

$oldHttp = 5041
$oldHttps = 7127
if (Test-Path -LiteralPath $launchSettingsPath) {
    $launchJson = Read-Utf8Text $launchSettingsPath | ConvertFrom-Json
    if ($null -ne $launchJson.profiles -and $null -ne $launchJson.profiles.PSObject.Properties['http']) {
        $m = [regex]::Match([string]$launchJson.profiles.http.applicationUrl, 'http://(?:localhost|127\.0\.0\.1|0\.0\.0\.0|\*):(\d+)')
        if ($m.Success) { $oldHttp = [int]$m.Groups[1].Value }
    }
    if ($null -ne $launchJson.profiles -and $null -ne $launchJson.profiles.PSObject.Properties['https']) {
        $m = [regex]::Match([string]$launchJson.profiles.https.applicationUrl, 'https://(?:localhost|127\.0\.0\.1|0\.0\.0\.0|\*):(\d+)')
        if ($m.Success) { $oldHttps = [int]$m.Groups[1].Value }
    }
}

$oldClient = 4200
if (Test-Path -LiteralPath $angularJsonPath) {
    $angText = Read-Utf8Text $angularJsonPath
    $m = [regex]::Match($angText, '"port"\s*:\s*(\d+)')
    if ($m.Success) {
        $oldClient = [int]$m.Groups[1].Value
    }
}

$oldProd = 62949
if (Test-Path -LiteralPath $readmePath) {
    $readmeText = Read-Utf8Text $readmePath
    $m = [regex]::Match($readmeText, '(\d+):8080\b')
    if ($m.Success) {
        $oldProd = [int]$m.Groups[1].Value
    }
}

Write-Host "Target ports for ${repoRoot}:" -ForegroundColor Cyan
Write-Host "  SQL Server host port : $SqlPort (was $oldSql)"
Write-Host "  API HTTP port        : $ApiHttpPort (was $oldHttp)"
Write-Host "  API HTTPS port       : $ApiHttpsPort (was $oldHttps)"
Write-Host "  Angular Client port  : $ClientPort (was $oldClient)"
if ($IncludeDeployDocs) {
    Write-Host "  Prod Docker host port: $ProdHostPort (was $oldProd)"
}

function Update-FileIfChanged {
    param(
        [Parameter(Mandatory)][string] $RelativePath,
        [Parameter(Mandatory)][scriptblock] $Transform
    )
    $fullPath = Join-Path $repoRoot $RelativePath
    if (-not (Test-Path -LiteralPath $fullPath)) {
        return
    }
    $original = Read-Utf8Text $fullPath
    $updated = & $Transform $original
    if ($null -eq $updated -or $updated -eq $original) {
        return
    }
    if ($PSCmdlet.ShouldProcess($RelativePath, "Update ports ($SqlPort / $ApiHttpPort / $ApiHttpsPort / $ClientPort)")) {
        Write-Utf8Text -Path $fullPath -Content $updated
        Write-Host "  Updated $RelativePath" -ForegroundColor Green
    }
}

# 1. docker-compose.yml (keep name, container_name, and volumes untouched)
Update-FileIfChanged 'docker-compose.yml' {
    param($text)
    [regex]::Replace($text, "([`"']?)$([regex]::Escape("$oldSql")):1433([`"']?)", "`${1}${SqlPort}:1433`${2}")
}

# 2. API/appsettings.Development.json
Update-FileIfChanged 'API/appsettings.Development.json' {
    param($text)
    [regex]::Replace($text, "(?i)Server=localhost,$([regex]::Escape("$oldSql"));", "Server=localhost,$SqlPort;")
}

# 3. Data fallback connection strings (when present)
foreach ($dataRel in @('Data/AppDbContextFactory.cs', 'Data/DataServiceCollectionExtensions.cs')) {
    Update-FileIfChanged $dataRel {
        param($text)
        [regex]::Replace($text, "(?i)Server=localhost,$([regex]::Escape("$oldSql"));", "Server=localhost,$SqlPort;")
    }
}

# 4. API/Properties/launchSettings.json
Update-FileIfChanged 'API/Properties/launchSettings.json' {
    param($text)
    $json = $text | ConvertFrom-Json
    if ($null -ne $json.profiles) {
        if ($null -ne $json.profiles.PSObject.Properties['http']) {
            Set-JsonProperty $json.profiles.http 'applicationUrl' "http://0.0.0.0:$ApiHttpPort"
        }
        if ($null -ne $json.profiles.PSObject.Properties['https']) {
            Set-JsonProperty $json.profiles.https 'applicationUrl' "https://0.0.0.0:$ApiHttpsPort;http://0.0.0.0:$ApiHttpPort"
        }
    }
    ($json | ConvertTo-Json -Depth 12) + "`n"
}

# 5. Client/angular.json
Update-FileIfChanged 'Client/angular.json' {
    param($text)
    $json = $text | ConvertFrom-Json
    if ($null -ne $json.projects -and $null -ne $json.projects.PSObject.Properties['App.Client']) {
        $serve = $json.projects.'App.Client'.architect.serve
        if ($null -eq $serve.PSObject.Properties['options']) {
            Set-JsonProperty $serve 'options' ([pscustomobject]@{})
        }
        Set-JsonProperty $serve.options 'host' '0.0.0.0'
        Set-JsonProperty $serve.options 'allowedHosts' $true
        Set-JsonProperty $serve.options 'proxyConfig' 'proxy.conf.json'
        Set-JsonProperty $serve.options 'port' ([int]$ClientPort)
    }
    ($json | ConvertTo-Json -Depth 16) + "`n"
}

# 6. Client/proxy.conf.json
Update-FileIfChanged 'Client/proxy.conf.json' {
    param($text)
    [regex]::Replace($text, "http://(?:localhost|127\.0\.0\.1):$([regex]::Escape("$oldHttp"))\b", "http://127.0.0.1:$ApiHttpPort")
}

# 7. Client/.vscode/launch.json (Visual Studio .esproj Chrome/Edge launch profiles)
$clientLaunchRel = 'Client/.vscode/launch.json'
$clientLaunchFull = Join-Path $repoRoot $clientLaunchRel
$clientLaunchObj = [ordered]@{
    version        = '0.2.0'
    configurations = @(
        [ordered]@{
            name    = 'localhost (Chrome)'
            type    = 'chrome'
            request = 'launch'
            url     = "http://localhost:$ClientPort"
            webRoot = '${workspaceFolder}'
        },
        [ordered]@{
            name    = 'localhost (Edge)'
            type    = 'msedge'
            request = 'launch'
            url     = "http://localhost:$ClientPort"
            webRoot = '${workspaceFolder}'
        }
    )
}
$clientLaunchText = ($clientLaunchObj | ConvertTo-Json -Depth 8) + "`n"
$existingClientLaunch = if (Test-Path -LiteralPath $clientLaunchFull) { Read-Utf8Text $clientLaunchFull } else { '' }
if ($existingClientLaunch -ne $clientLaunchText) {
    if ($PSCmdlet.ShouldProcess($clientLaunchRel, "Set Visual Studio Client Chrome/Edge launch URL to http://localhost:$ClientPort")) {
        Write-Utf8Text -Path $clientLaunchFull -Content $clientLaunchText
        Write-Host "  Updated $clientLaunchRel" -ForegroundColor Green
    }
}

# 8. App.slnLaunch
Update-FileIfChanged 'App.slnLaunch' {
    param($text)
    $arr = @($text | ConvertFrom-Json)
    foreach ($profile in $arr) {
        if ($null -ne $profile.PSObject.Properties['Projects']) {
            foreach ($proj in $profile.Projects) {
                if ([string]$proj.Path -match 'App\.Client\.esproj$') {
                    Set-JsonProperty $proj 'DebugTarget' 'localhost (Chrome)'
                }
            }
        }
    }
    (ConvertTo-Json -InputObject ([object[]]$arr) -Depth 10) + "`n"
}

# 9. .vscode/launch.json
Update-FileIfChanged '.vscode/launch.json' {
    param($text)
    $json = $text | ConvertFrom-Json
    if ($null -ne $json.PSObject.Properties['configurations']) {
        foreach ($cfg in $json.configurations) {
            if ($cfg.name -eq 'Attach to API (.NET)') {
                Remove-JsonProperty $cfg 'processName'
                Set-JsonProperty $cfg 'processId' '${command:pickProcess}'
            }
            elseif ($cfg.name -eq 'Launch API (.NET Core)') {
                Remove-JsonProperty $cfg 'serverReadyAction'
                if ($null -eq $cfg.PSObject.Properties['env'] -or $null -eq $cfg.env) {
                    Set-JsonProperty $cfg 'env' ([pscustomobject]@{})
                }
                Set-JsonProperty $cfg.env 'ASPNETCORE_ENVIRONMENT' 'Development'
                Set-JsonProperty $cfg.env 'ASPNETCORE_URLS' "http://0.0.0.0:$ApiHttpPort"
            }
            elseif ($cfg.type -in @('chrome', 'msedge')) {
                Set-JsonProperty $cfg 'url' "http://localhost:$ClientPort"
            }
        }
    }

    if ($null -ne $json.PSObject.Properties['compounds']) {
        $apiAndClient = @($json.compounds | Where-Object { $_.name -eq 'Full Stack (API + Client)' })
        $watch = @($json.compounds | Where-Object { $_.name -eq 'Full Stack (watch)' })
        $others = @($json.compounds | Where-Object { $_.name -notin @('Full Stack (API + Client)', 'Full Stack (watch)') })
        $json.compounds = [object[]]@($apiAndClient + $watch + $others)
    }

    ($json | ConvertTo-Json -Depth 16) + "`n"
}

# 10. .agents/AGENTS.md
Update-FileIfChanged '.agents/AGENTS.md' {
    param($text)
    $updated = [regex]::Replace(
        $text,
        '(?m)^(\s*-\s*Local SQL Server \(Docker\):\s*`)localhost,\d+(`.*)$',
        "`${1}localhost,$SqlPort`$2"
    )
    $updated = [regex]::Replace(
        $updated,
        '(?m)^(\s*-\s*Local \.NET API:\s*`)http://localhost:\d+(` / `)https://localhost:\d+(`.*)$',
        "`${1}http://localhost:$ApiHttpPort`${2}https://localhost:$ApiHttpsPort`$3"
    )
    $updated = [regex]::Replace(
        $updated,
        '(?m)^(\s*-\s*Local Angular Dev Server:\s*`)http://localhost:\d+(` \(proxies `/api` to `)http://localhost:\d+(`\))$',
        "`${1}http://localhost:$ClientPort`${2}http://localhost:$ApiHttpPort`$3"
    )
    $updated
}

# 11. Local dev references in docs/contributing.md (or CONTRIBUTING.md), README.md, Client/README.md
$docCandidates = @('README.md', 'Client/README.md')
foreach ($name in @('docs/contributing.md', 'docs/CONTRIBUTING.md')) {
    $candidatePath = Join-Path $repoRoot $name
    if (Test-Path -LiteralPath $candidatePath) {
        $docCandidates += $name
        break
    }
}

foreach ($relDoc in $docCandidates) {
    Update-FileIfChanged $relDoc {
        param($text)
        $u = $text
        $u = [regex]::Replace($u, "localhost,$([regex]::Escape("$oldSql"))\b", "localhost,$SqlPort")
        $u = [regex]::Replace($u, "(?i)(port\s*``?)$([regex]::Escape("$oldSql"))(``?)", "`${1}${SqlPort}`${2}")
        $u = [regex]::Replace($u, "http://localhost:$([regex]::Escape("$oldHttp"))(?=[/`"'\s\)]|$)", "http://localhost:$ApiHttpPort")
        $u = [regex]::Replace($u, "https://localhost:$([regex]::Escape("$oldHttps"))(?=[/`"'\s\)]|$)", "https://localhost:$ApiHttpsPort")
        $u = [regex]::Replace($u, "http://localhost:$([regex]::Escape("$oldClient"))(?=[/`"'\s\)]|$)", "http://localhost:$ClientPort")
        $u
    }
}

# 12. Optional deployment host port update
if ($IncludeDeployDocs -and $ProdHostPort -gt 0 -and $oldProd -ne $ProdHostPort) {
    $deployTargets = @('README.md')
    $deployDir = Join-Path $repoRoot 'docs/deployment'
    if (Test-Path -LiteralPath $deployDir) {
        foreach ($f in (Get-ChildItem -LiteralPath $deployDir -Filter '*.md' -File)) {
            $deployTargets += "docs/deployment/$($f.Name)"
        }
    }
    foreach ($relDeploy in $deployTargets) {
        Update-FileIfChanged $relDeploy {
            param($text)
            [regex]::Replace($text, "\b$([regex]::Escape("$oldProd"))\b", "$ProdHostPort")
        }
    }
}
