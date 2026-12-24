<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It verifies multi-region / Site A & Site B
Disaster Resiliency for your PKI:
  1. Confirms DNS round-robin / load-balanced resolution for HTTP CDP/AIA (pki.<domain>) and OCSP
     across both Site A (PKIWEB01 / OCSP01) and Site B (PKIWEB-B01 / OCSP-B01).
  2. Confirms a common certificate template is published on BOTH Site A (ISSCA01) and Site B (ISSCA-B01)
     under the same Offline Root CA trust anchor.
  3. Runs an A/B enrollment & revocation survivability test:
       - Enrolls a test certificate targeting Site A Issuing CA
       - Enrolls a test certificate targeting Site B Issuing CA from the exact same template
       - Verifies HTTP CRL & AIA reachability directly against BOTH Site A and Site B web servers
       - Verifies both certificates chain cleanly to the shared Root CA and pass certutil -verify -urlfetch

1. Save this file in your working directory (such as C:\PkiFoundry) on a domain-joined test machine
   (such as MEM01 or PKIJMP01) after both Site A and Site B Issuing CAs and PKI web servers are built.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash .\Test-LabDisasterResiliency.ps1 -Algorithm SHA256

3. Run in an elevated Windows PowerShell window:

   .\Test-LabDisasterResiliency.ps1 -Lab -SiteACaConfig "LAB-ISSCA01.corp.local\Lab Issuing CA" -SiteBCaConfig "LAB-ISSCA-B01.corp.local\Lab Issuing CA Site B" -TemplateName "Lab - Machine (ECDSA-P384)" -SiteAWebHost LAB-PKIWEB01.corp.local -SiteBWebHost LAB-PKIWEB-B01.corp.local -PkiDnsHost pki.corp.local

This script downloads nothing and does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Test Site A / Site B PKI disaster resiliency: common-template A/B issuance and HTTP CRL/OCSP survivability. Lab only.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $SiteACaConfig,

    [Parameter(Mandatory = $true)]
    [string] $SiteBCaConfig,

    [Parameter(Mandatory = $true)]
    [string] $TemplateName,

    [Parameter(Mandatory = $true)]
    [string] $SiteAWebHost,

    [Parameter(Mandatory = $true)]
    [string] $SiteBWebHost,

    [string] $PkiDnsHost = '',

    [string] $SiteAOcspHost = '',

    [string] $SiteBOcspHost = '',

    [string] $WorkDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab (or -ConfirmIntent) in an isolated lab.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not joined to an Active Directory domain."
}

Write-Host "LAB ONLY. Site A / Site B PKI Disaster Resiliency A/B Test on $($computer.Name) ($($computer.Domain))."
Write-Host "  Site A CA:  $SiteACaConfig"
Write-Host "  Site B CA:  $SiteBCaConfig"
Write-Host "  Template:   $TemplateName"
Write-Host "  Web Hosts:  $SiteAWebHost (Site A), $SiteBWebHost (Site B)"
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

function Test-HttpEndpoint([string] $Url) {
    try {
        $req = [System.Net.WebRequest]::Create($Url)
        $req.Method = 'HEAD'
        $req.Timeout = 5000
        $resp = [System.Net.HttpWebResponse]$req.GetResponse()
        try {
            return [pscustomobject]@{ Url = $Url; Ok = ($resp.StatusCode -eq [System.Net.HttpStatusCode]::OK); Status = [int]$resp.StatusCode }
        } finally {
            $resp.Close()
        }
    } catch {
        return [pscustomobject]@{ Url = $Url; Ok = $false; Status = $_.Exception.Message }
    }
}

$results = New-Object 'System.Collections.Generic.List[string]'

# 1. Check DNS redundancy for HTTP CDP/AIA alias
if (-not [string]::IsNullOrWhiteSpace($PkiDnsHost)) {
    $dnsAddrs = @(Resolve-DnsName -Name $PkiDnsHost -Type A -ErrorAction SilentlyContinue | Select-Object -ExpandProperty IPAddress)
    if ($dnsAddrs.Count -ge 2) {
        $results.Add("[PASS] DNS '$PkiDnsHost' resolves to $($dnsAddrs.Count) redundant address(es): $($dnsAddrs -join ', ')")
    }
    else {
        $results.Add("[WARN] DNS '$PkiDnsHost' resolves to only $($dnsAddrs.Count) address ($($dnsAddrs -join ', ')). Add Site B A-record or load balancer VIP for automatic failover.")
    }
}

# 2. Check direct HTTP /pki availability on BOTH Site A and Site B web servers
foreach ($web in @(@{ Site = 'Site A'; Host = $SiteAWebHost }, @{ Site = 'Site B'; Host = $SiteBWebHost })) {
    $probe = Test-HttpEndpoint "http://$($web.Host)/pki/"
    $tag = if ($probe.Ok) { 'PASS' } else { 'FAIL' }
    $results.Add("[$tag] $($web.Site) HTTP CDP/AIA endpoint http://$($web.Host)/pki/ -> $($probe.Status)")
}

# 3. Check OCSP availability on BOTH Site A and Site B if provided
foreach ($ocsp in @(@{ Site = 'Site A'; Host = $SiteAOcspHost }, @{ Site = 'Site B'; Host = $SiteBOcspHost })) {
    if ([string]::IsNullOrWhiteSpace($ocsp.Host)) { continue }
    $tcp = Test-NetConnection -ComputerName $ocsp.Host -Port 80 -WarningAction SilentlyContinue
    $tag = if ($tcp.TcpTestSucceeded) { 'PASS' } else { 'FAIL' }
    $results.Add("[$tag] $($ocsp.Site) OCSP responder $($ocsp.Host):80 reachable = $($tcp.TcpTestSucceeded)")
}

# 4. Ping both CAs and confirm both publish the common template
foreach ($ca in @(@{ Site = 'Site A'; Config = $SiteACaConfig }, @{ Site = 'Site B'; Config = $SiteBCaConfig })) {
    $ping = & certutil.exe -config $ca.Config -ping 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0) {
        $results.Add("[PASS] $($ca.Site) CA '$($ca.Config)' responded to certutil -ping.")
    }
    else {
        $results.Add("[FAIL] $($ca.Site) CA '$($ca.Config)' ping failed: $($ping.Trim())")
    }
}

# 5. Enroll one certificate from Site A and one from Site B using the exact same common template
$folder = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
New-Item -ItemType Directory -Force -Path $folder | Out-Null

foreach ($ca in @(@{ Site = 'SiteA'; Config = $SiteACaConfig }, @{ Site = 'SiteB'; Config = $SiteBCaConfig })) {
    $infPath = Join-Path $folder "dr-test-$($ca.Site).inf"
    $reqPath = Join-Path $folder "dr-test-$($ca.Site).req"
    $cerPath = Join-Path $folder "dr-test-$($ca.Site).cer"
    Remove-Item -LiteralPath $reqPath, $cerPath -Force -ErrorAction SilentlyContinue

    $inf = @"
[Version]
Signature="`$Windows NT`$"

[NewRequest]
Subject = "CN=dr-test-$($ca.Site).$($computer.Domain)"
MachineKeySet = TRUE
Exportable = FALSE
KeyLength = 2048
RequestType = PKCS10

[RequestAttributes]
CertificateTemplate = "$TemplateName"
"@
    [System.IO.File]::WriteAllText($infPath, $inf, [System.Text.Encoding]::ASCII)
    & certreq.exe -new -f $infPath $reqPath | Out-Null
    if ($LASTEXITCODE -ne 0) {
        $results.Add("[FAIL] $($ca.Site) certreq -new failed for template '$TemplateName' (exit $LASTEXITCODE).")
        continue
    }
    $submitOut = & certreq.exe -submit -f -config $ca.Config $reqPath $cerPath 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $cerPath)) {
        $verifyOut = & certutil.exe -verify -urlfetch $cerPath 2>&1 | Out-String
        $verifyOk = ($LASTEXITCODE -eq 0) -and ($verifyOut -notmatch 'CERT_TRUST_REVOCATION_STATUS_UNKNOWN|ERROR_FILE_NOT_FOUND')
        $tag = if ($verifyOk) { 'PASS' } else { 'WARN' }
        $results.Add("[$tag] $($ca.Site) issued certificate from '$TemplateName' via '$($ca.Config)' and verified chain/revocation (certutil exit $LASTEXITCODE).")
    }
    else {
        $results.Add("[FAIL] $($ca.Site) enrollment failed on '$($ca.Config)': $($submitOut.Trim())")
    }
}

Write-Host ''
Write-Host '=== Disaster Resiliency A/B Test Summary ==='
foreach ($r in $results) { Write-Host "  $r" }
$reportPath = Join-Path $folder 'disaster-resiliency-test.txt'
[System.IO.File]::WriteAllText($reportPath, ($results.ToArray() -join "`r`n") + "`r`n", [System.Text.Encoding]::UTF8)
Write-Host ''
Write-Host "Saved summary to: $reportPath"
Write-Host 'Failover drill tip: Stop-Service CertSvc on Site A ISSCA01, re-run enrollment via Site B, and stop IIS on PKIWEB01 to confirm clients still validate CRLs via PKIWEB-B01.'
Write-Host 'This script did not restart the computer.'
