<#
HOW TO USE
PKI Foundry for AD CS does not run this file, and never downloads third-party software.
This optional helper prepares SMTP01 for SMTP2Graph (https://github.com/SMTP2Graph/SMTP2Graph),
an open-source SMTP-to-Microsoft Graph relay that centralizes OAuth2 credentials and outbound
HTTPS 443 egress so Tier 0 Issuing CAs stay locked down with only internal TCP 25 to SMTP01.

Prerequisites (operator-managed):
  1. Download the official SMTP2Graph release package from https://github.com/SMTP2Graph/SMTP2Graph
     and note its SHA-256 hash.
  2. Create an Entra ID App Registration with Application permission Mail.Send and scope it via
     Exchange Online RBAC for Applications to a single dedicated PKI alert sender mailbox.
  3. On SMTP01, run this script to:
     - Verify the downloaded package SHA-256 hash (if -PackagePath and -ExpectedSha256 are passed)
     - Create strict IP-restricted inbound TCP 25 firewall rule (Issuing CAs / PKIJMP only)
     - Create outbound HTTPS 443 allowlist rule for Microsoft Graph on SMTP01
     - Prompt interactively for the Entra ID client secret and store it encrypted with Windows DPAPI
       (never embedded in any script or plaintext config file)
     - Write a ready-to-review smtp2graph-config.json template in <WorkDir>

Example:
  Set-Location C:\PkiFoundry
  .\New-LabSmtp2GraphRelay.ps1 -Lab -AllowedClientIp 10.10.10.22 -TenantId "<tenant-guid>" -ClientId "<app-guid>" -SenderMailbox "pki-alerts@example.com"

This script downloads nothing and does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Prepare SMTP01 for the optional third-party SMTP2Graph relay (IP-restricted TCP 25 -> Microsoft Graph HTTPS 443). Lab only.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string[]] $AllowedClientIp,

    [ValidateRange(1, 65535)]
    [int] $Port = 25,

    [string] $TenantId = '<YOUR-ENTRA-TENANT-ID>',

    [string] $ClientId = '<YOUR-ENTRA-APP-CLIENT-ID>',

    [string] $SenderMailbox = 'pki-alerts@lab.local',

    [string] $PackagePath = '',

    [string] $ExpectedSha256 = '',

    [string] $WorkDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab (or -ConfirmIntent) on your lab SMTP relay host (SMTP01).'
}

$allowed = New-Object 'System.Collections.Generic.List[string]'
foreach ($raw in $AllowedClientIp) {
    if ([string]::IsNullOrWhiteSpace($raw)) { continue }
    $ipObj = $null
    if (-not [System.Net.IPAddress]::TryParse($raw.Trim(), [ref]$ipObj)) {
        Refuse "Invalid IPv4/IPv6 address in -AllowedClientIp: '$raw'."
    }
    $allowed.Add($ipObj.ToString())
}
if ($allowed.Count -eq 0) {
    Refuse 'Pass at least one Issuing CA or PKIJMP IP address via -AllowedClientIp so SMTP2Graph stays strictly IP-restricted.'
}

if (-not [string]::IsNullOrWhiteSpace($PackagePath)) {
    if (-not (Test-Path -LiteralPath $PackagePath)) {
        Refuse "SMTP2Graph package not found at '$PackagePath'."
    }
    $actual = (Get-FileHash -LiteralPath $PackagePath -Algorithm SHA256).Hash
    if ([string]::IsNullOrWhiteSpace($ExpectedSha256)) {
        Refuse "Pass -ExpectedSha256 to verify '$PackagePath'. Computed SHA-256: $actual"
    }
    if (-not [string]::Equals($actual, $ExpectedSha256.Trim(), [StringComparison]::OrdinalIgnoreCase)) {
        Refuse "SHA-256 mismatch for '$PackagePath'. Expected $ExpectedSha256, got $actual."
    }
    Write-Host "Verified SMTP2Graph package SHA-256: $actual"
}

Write-Host "LAB ONLY. Preparing SMTP2Graph relay boundary on $env:COMPUTERNAME (TCP $Port -> Microsoft Graph HTTPS 443)."
Write-Host "Attribution: SMTP2Graph is an optional third-party open-source project (https://github.com/SMTP2Graph/SMTP2Graph)."
Write-Host "Allowed internal client IP(s): $($allowed -join ', ')"
Write-Host 'PKI Foundry for AD CS is not running this script and never embeds credentials.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$folder = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
$relayDir = Join-Path $folder 'SMTP2Graph'
New-Item -ItemType Directory -Force -Path $relayDir | Out-Null

# 1. Scope inbound TCP 25 strictly to allowed internal CAs / PKIJMP (+ localhost for local smoke tests)
$inRule = 'ADCS-Lab-SMTP2Graph-In'
Get-NetFirewallRule -DisplayName $inRule -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
$fwRemote = @($allowed.ToArray()) + @('127.0.0.1')
New-NetFirewallRule -DisplayName $inRule -Direction Inbound -Protocol TCP -LocalPort $Port -RemoteAddress $fwRemote -Action Allow -Profile Domain,Private | Out-Null
Write-Host "Created IP-restricted inbound firewall rule '$inRule' for: $($fwRemote -join ', ')."

# 2. Allow outbound HTTPS 443 ONLY on SMTP01 for Microsoft Graph / Entra ID token exchange
$outRule = 'ADCS-Lab-SMTP2Graph-Graph-Out'
Get-NetFirewallRule -DisplayName $outRule -ErrorAction SilentlyContinue | Remove-NetFirewallRule -ErrorAction SilentlyContinue
New-NetFirewallRule -DisplayName $outRule -Direction Outbound -Protocol TCP -RemotePort 443 -Action Allow -Profile Domain,Private | Out-Null
Write-Host "Created outbound HTTPS 443 allow rule '$outRule' on $env:COMPUTERNAME (CAs never get this rule)."

# 3. Optional interactive DPAPI secret capture (never written in plaintext)
$secretFile = Join-Path $relayDir 'entra-client-secret.dpapi'
$capture = Read-Host 'Store Entra ID client secret encrypted with Windows DPAPI now? (Y/N)'
if ($capture.Trim() -ieq 'Y') {
    $sec = Read-Host 'Enter Entra ID App Client Secret' -AsSecureString
    $enc = ConvertFrom-SecureString -SecureString $sec
    [System.IO.File]::WriteAllText($secretFile, $enc, [System.Text.Encoding]::ASCII)
    Write-Host "Stored DPAPI-encrypted secret at $secretFile (decryptable only under this account on $env:COMPUTERNAME)."
}

# 4. Write sanitized configuration template (no secrets embedded)
$configPath = Join-Path $relayDir 'smtp2graph-config.json'
$configObj = [ordered]@{
    attribution        = 'https://github.com/SMTP2Graph/SMTP2Graph'
    listenPort         = $Port
    allowedClientIps   = @($allowed.ToArray())
    tenantId           = $TenantId
    clientId           = $ClientId
    senderMailbox      = $SenderMailbox
    tokenEndpoint      = 'https://login.microsoftonline.com'
    graphEndpoint      = 'https://graph.microsoft.com/v1.0'
    dpapiSecretPath    = $secretFile
    notes              = 'Never store plaintext secrets in this file. Scope Entra Mail.Send via Exchange Online RBAC for Applications to the single alert mailbox.'
}
$json = $configObj | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($configPath, $json, [System.Text.Encoding]::UTF8)

Write-Host ''
Write-Host "Wrote SMTP2Graph configuration template: $configPath"
Write-Host 'Next steps:'
Write-Host '  1. Extract your SHA-256-verified SMTP2Graph release into C:\PkiFoundry\SMTP2Graph.'
Write-Host '  2. Start SMTP2Graph using the configuration above and verify outbound TLS to login.microsoftonline.com and graph.microsoft.com.'
Write-Host '  3. Run New-LabPkiAlerting.ps1 -SendTestAlert from an Issuing CA to confirm end-to-end Graph delivery.'
Write-Host 'This script did not restart the computer.'
