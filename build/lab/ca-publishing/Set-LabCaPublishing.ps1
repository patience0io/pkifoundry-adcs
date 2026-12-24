<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the CA: it rewrites where the CA publishes CRLs and its certificate,
and which locations it puts in the certificates it issues.
Run it on each online CA (LAB-ISSCA01 in the design inventory) right after the CA is installed, before it issues certificates.

1. Save this file in C:\PkiFoundry on the CA.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\Set-LabCaPublishing.ps1 -Algorithm SHA256

3. Open an elevated Windows PowerShell session and run it with the web server's URL and share.
   Add -OcspUrl when the design includes an Online Responder, and optionally -FilePrefix for a shorter URL slug:

   New-Item -ItemType Directory -Force -Path C:\PkiFoundry | Out-Null; Set-Location C:\PkiFoundry
   .\Set-LabCaPublishing.ps1 -Lab -HttpBaseUrl http://pki.lab.example/pki -PublishShare \\LAB-PKIWEB01.lab.example\PKI -OcspUrl http://LAB-OCSP01.lab.example/ocsp

4. Check the result with: certutil -getreg CA\CRLPublicationURLs, then confirm the HTTP 200 checks printed at the end.
5. This script restarts the Certificate Services service. It does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Point a lab CA's CDP and AIA at the PKI web server using HTTP-first, space-free URLs, and publish a new CRL. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Best-practice CDP and AIA layout applied by this script:
    - Space-free, lowercase URL slug (-FilePrefix, or auto-derived from the CA name) so URLs never contain %20
      and never leak the CA server's internal DNS hostname (%1_) into issued certificates.
    - HTTP is placed FIRST so off-network, non-domain, Linux/macOS, and mobile clients validate immediately
      without waiting for an LDAP timeout.
    - UNC paths (-PublishShare) are NEVER embedded in issued certificates and NEVER added to AIA; -PublishShare
      is used only as a server-side CRL write target (flag 65) and to copy the CA certificate (.crt) directly.
    - On an Enterprise CA, Active Directory LDAP receives Base/Delta CRLs and CA certs (publish-only flags 65 / 1)
      without leaking internal AD distinguished names into certificates. Pass -IncludeLdapInCerts if you also
      want LDAP embedded as a secondary fallback after HTTP.
    - HTTP only (never HTTPS) for CDP, AIA, and OCSP to prevent circular TLS revocation loops.

  Resulting registry entries:
    CDP  65:<CertEnroll>\<slug>%8%9.crl             publish base and delta CRLs locally
          6:<HttpBaseUrl>/<slug>%8%9.crl            FIRST in issued certs & base CRLs (flags 2,4)
         65:ldap:///CN=%7%8,CN=%2,CN=CDP,...        enterprise CA: publish to AD (or 79: with -IncludeLdapInCerts)
         65:<PublishShare>\<slug>%8%9.crl           with -PublishShare: server-side write only (never in certs)
    AIA   1:<CertEnroll>\<slug>%4.crt               publish locally
          2:<HttpBaseUrl>/<slug>%4.crt              FIRST in issued certificates (flag 2, no %1_ hostname)
          1:ldap:///CN=%7,CN=AIA,...                enterprise CA: publish to AD (or 3: with -IncludeLdapInCerts)
         32:<OcspUrl>                               with -OcspUrl: OCSP responder URL in issued certificates

  Then it restarts Certificate Services, publishes a new CRL, copies the CA certificate as <slug>.crt to
  CertEnroll and -PublishShare, and runs a read-only HTTP HEAD check against the published URLs.

  Certificates issued before this run keep the locations they were issued with. The CA's own
  certificate keeps the locations its issuer put in it.

  It does not install a CA, IIS, or an Online Responder. It does not restart the computer.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $HttpBaseUrl,

    [string] $PublishShare,

    [string] $OcspUrl,

    # Optional short URL-safe filename prefix (letters, digits, hyphens). Auto-derived from the CA name when omitted.
    [string] $FilePrefix = '',

    # Optional: also embed LDAP CDP/AIA URLs into issued certificates (placed AFTER HTTP). Off by default per modern PKI best practices.
    [switch] $IncludeLdapInCerts
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Get-CaSetting([string] $Name) {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
    if ($null -eq $key) { return $null }
    try {
        $active = [string]$key.GetValue('Active', $null)
        if ([string]::IsNullOrWhiteSpace($active)) { return $null }
        if ($Name -eq 'Active') { return $active }
        $caKey = $key.OpenSubKey($active)
        if ($null -eq $caKey) { return $null }
        try { return $caKey.GetValue($Name, $null) } finally { $caKey.Close() }
    } finally { $key.Close() }
}

function ConvertTo-UrlSlug([string] $Text) {
    $clean = ($Text.ToLowerInvariant() -replace '[^a-z0-9]+', '-').Trim('-')
    if ([string]::IsNullOrWhiteSpace($clean)) { $clean = 'ca' }
    if ($clean.Length -gt 48) { $clean = $clean.Substring(0, 48).TrimEnd('-') }
    return $clean
}

function Assert-HttpUrl([string] $Value, [string] $Name) {
    $parsed = $null
    if (-not [Uri]::TryCreate($Value, [UriKind]::Absolute, [ref]$parsed) -or $parsed.Scheme -ne 'http') {
        throw "Refusing to continue. $Name must be an absolute http:// URL. Revocation locations must use plain HTTP (not HTTPS) to avoid circular TLS validation loops. Nothing was changed."
    }
}

function Get-CertSvcRecentErrors {
    try {
        $events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'Microsoft-Windows-CertificationAuthority' } -MaxEvents 5 -ErrorAction SilentlyContinue)
        if ($events.Count -eq 0) { return '' }
        $lines = foreach ($e in $events) {
            "[{0:yyyy-MM-dd HH:mm:ss} Event {1} ({2})] {3}" -f $e.TimeCreated, $e.Id, $e.LevelDisplayName, (($e.Message -replace '\s+', ' ').Trim())
        }
        return "`r`nRecent Application log entries for Microsoft-Windows-CertificationAuthority:`r`n  " + ($lines -join "`r`n  ")
    } catch {
        return ''
    }
}

function Wait-LabCertSvcReady([int] $TimeoutSeconds = 30) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $lastPing = ''
    while ([DateTime]::UtcNow -lt $deadline) {
        $svc = Get-Service -Name CertSvc -ErrorAction SilentlyContinue
        if ($null -eq $svc) {
            throw 'Certificate Services (CertSvc) service was not found on this computer.'
        }
        if ($svc.Status -eq 'Stopped') {
            $details = Get-CertSvcRecentErrors
            throw "Certificate Services (CertSvc) stopped unexpectedly after restart.$details"
        }
        if ($svc.Status -eq 'Running') {
            $pingOut = & certutil.exe -pingadmin 2>&1 | Out-String
            if ($LASTEXITCODE -eq 0) { return }
            $lastPing = $pingOut.Trim()
        }
        Start-Sleep -Seconds 1
    }
    $svcFinal = Get-Service -Name CertSvc -ErrorAction SilentlyContinue
    $statusText = if ($null -ne $svcFinal) { [string]$svcFinal.Status } else { 'Missing' }
    $details = Get-CertSvcRecentErrors
    throw "Certificate Services (CertSvc, status: $statusText) did not answer certutil -pingadmin within $TimeoutSeconds seconds. Last ping output: $lastPing$details"
}

function Invoke-Certutil([string[]] $Arguments, [switch] $IncludeEventLogOnError) {
    $output = & certutil.exe @Arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        $details = if ($IncludeEventLogOnError) { Get-CertSvcRecentErrors } else { '' }
        throw "certutil $($Arguments -join ' ') failed with exit $LASTEXITCODE. $output$details"
    }
}

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}

$caName = Get-CaSetting 'Active'
if ($null -eq $caName) {
    throw 'Refusing to continue. No certification authority is configured on this computer. Run this on the CA after it is installed. Nothing was changed.'
}

Assert-HttpUrl $HttpBaseUrl '-HttpBaseUrl'
$httpBase = $HttpBaseUrl.TrimEnd('/')
if (-not [string]::IsNullOrWhiteSpace($OcspUrl)) { Assert-HttpUrl $OcspUrl '-OcspUrl' }

$slug = if ([string]::IsNullOrWhiteSpace($FilePrefix)) { ConvertTo-UrlSlug $caName } else { ConvertTo-UrlSlug $FilePrefix }
if ($slug -notmatch '^[a-z0-9][a-z0-9-]{0,47}$') {
    throw "Refusing to continue. -FilePrefix must contain letters, digits, or hyphens (1-48 chars). Nothing was changed."
}

$share = $null
if (-not [string]::IsNullOrWhiteSpace($PublishShare)) {
    if ($PublishShare -notmatch '^\\\\[^\\]+\\[^\\]+') {
        throw 'Refusing to continue. -PublishShare must be a UNC path such as \\LAB-PKIWEB01.lab.example\PKI. Nothing was changed.'
    }
    $share = $PublishShare.TrimEnd('\')
    if (-not (Test-Path -LiteralPath $share)) {
        throw "Refusing to continue. $share is not reachable from this computer. Check the web server script ran with this CA's computer account as -PublisherAccount. Nothing was changed."
    }
}

# CAType: 0 enterprise root, 1 enterprise subordinate, 3 standalone root, 4 standalone subordinate.
$caType = [int](Get-CaSetting 'CAType')
$enterprise = $caType -eq 0 -or $caType -eq 1
$configDn = [string](Get-CaSetting 'DSConfigDN')
if ($caType -eq 3) {
    Write-Warning 'This is a standalone root. If it is offline it cannot reach the share, so publish without -PublishShare and copy its CRL and certificate to the web server yourself.'
}

$certEnroll = Join-Path $env:windir 'system32\CertSrv\CertEnroll'
$cdp = New-Object 'System.Collections.Generic.List[string]'
$aia = New-Object 'System.Collections.Generic.List[string]'

# 1. Local CertEnroll write-only targets (never embedded in certificates)
$cdp.Add("65:$certEnroll\$slug%8%9.crl")
$aia.Add("1:$certEnroll\$slug%4.crt")

# 2. HTTP FIRST (primary client-facing URLs, space-free slug, no %1_ internal CA hostname)
$cdp.Add("6:$httpBase/$slug%8%9.crl")
$aia.Add("2:$httpBase/$slug%4.crt")

# 3. Active Directory LDAP (publish-only by default; optionally embedded AFTER HTTP with -IncludeLdapInCerts)
if ($enterprise) {
    $cdpFlags = if ($IncludeLdapInCerts) { '79' } else { '65' }
    $aiaFlags = if ($IncludeLdapInCerts) { '3' } else { '1' }
    $cdp.Add("${cdpFlags}:ldap:///CN=%7%8,CN=%2,CN=CDP,CN=Public Key Services,CN=Services,%6%10")
    $aia.Add("${aiaFlags}:ldap:///CN=%7,CN=AIA,CN=Public Key Services,CN=Services,%6%11")
} elseif (-not [string]::IsNullOrWhiteSpace($configDn) -and $IncludeLdapInCerts) {
    $cdp.Add('10:ldap:///CN=%7%8,CN=%2,CN=CDP,CN=Public Key Services,CN=Services,%6%10')
    $aia.Add('2:ldap:///CN=%7,CN=AIA,CN=Public Key Services,CN=Services,%6%11')
}

# 4. OCSP responder URL (when present)
if (-not [string]::IsNullOrWhiteSpace($OcspUrl)) {
    $aia.Add("32:$OcspUrl")
}

# 5. Optional UNC share for CRL publishing ONLY (flag 65 = server write only; never embedded in certificates, never added to AIA)
if ($null -ne $share) {
    $cdp.Add("65:$share\$slug%8%9.crl")
}

Write-Host "LAB ONLY. This replaces the CDP and AIA settings of the CA '$caName' on $env:COMPUTERNAME (URL slug: $slug) with:"
$cdp | ForEach-Object { Write-Host "  CDP $_" }
$aia | ForEach-Object { Write-Host "  AIA $_" }
Write-Host 'Then it restarts Certificate Services and publishes a new CRL. PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

# certutil -setreg turns a literal \n into the separator between REG_MULTI_SZ entries.
Invoke-Certutil @('-setreg', 'CA\CRLPublicationURLs', ($cdp -join '\n'))
Invoke-Certutil @('-setreg', 'CA\CACertPublicationURLs', ($aia -join '\n'))

Restart-Service -Name CertSvc
Wait-LabCertSvcReady -TimeoutSeconds 30
Invoke-Certutil @('-crl') -IncludeEventLogOnError

# Copy the CA's active certificate(s) using the clean space-free slug so the HTTP AIA URL resolves immediately
# (AD CS only writes AIA files automatically during CA install or renewal).
$caCerts = @(Get-ChildItem -LiteralPath $certEnroll -Filter '*.crt' | Sort-Object LastWriteTime -Descending)
if ($caCerts.Count -gt 0) {
    $latestCert = $caCerts[0]
    $slugCertLocal = Join-Path $certEnroll "$slug.crt"
    if (-not [string]::Equals($latestCert.FullName, $slugCertLocal, [StringComparison]::OrdinalIgnoreCase)) {
        Copy-Item -LiteralPath $latestCert.FullName -Destination $slugCertLocal -Force
    }
    if ($null -ne $share) {
        Copy-Item -LiteralPath $latestCert.FullName -Destination (Join-Path $share "$slug.crt") -Force
        # Also copy any numbered renewal certs (<slug>(1).crt, etc.) if present.
        foreach ($extraCert in $caCerts | Select-Object -Skip 1) {
            if ($extraCert.Name -match '\((\d+)\)\.crt$') {
                $idx = $Matches[1]
                Copy-Item -LiteralPath $extraCert.FullName -Destination (Join-Path $share "$slug($idx).crt") -Force
            }
        }
    }
}

Write-Host ''
Write-Host "The CA '$caName' now publishes HTTP-first with space-free slug '$slug' at $httpBase."
$crlUrl = "$httpBase/$slug.crl"
$crtUrl = "$httpBase/$slug.crt"
Write-Host "  HTTP CDP: $crlUrl"
Write-Host "  HTTP AIA: $crtUrl"
if (-not [string]::IsNullOrWhiteSpace($OcspUrl)) {
    Write-Host "  OCSP AIA: $OcspUrl"
}

# Quick read-only HTTP HEAD reachability check for the published CDP & AIA URLs (headers only; downloads nothing).
foreach ($checkUrl in @($crlUrl, $crtUrl)) {
    try {
        $req = [System.Net.HttpWebRequest]::Create($checkUrl)
        $req.Method = 'HEAD'
        $req.Timeout = 5000
        $resp = $req.GetResponse()
        try {
            Write-Host ("  OK   HTTP {0}: {1}" -f [int]$resp.StatusCode, $checkUrl) -ForegroundColor Green
        } finally {
            $resp.Close()
        }
    } catch {
        Write-Warning "Could not reach $checkUrl yet ($($_.Exception.Message)). Confirm DNS for $(([Uri]$httpBase).Host) and IIS /$(([Uri]$httpBase).AbsolutePath.Trim('/')) are reachable."
    }
}

Write-Host 'Issue a test certificate, then run certutil -verify -urlfetch on it to verify every location.'
Write-Host 'This script restarted Certificate Services. It did not restart the computer.'
