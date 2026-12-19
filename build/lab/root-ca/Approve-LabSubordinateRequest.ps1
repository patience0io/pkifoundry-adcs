<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the root CA: it signs a subordinate CA certificate.
Run it on the lab standalone root, after New-LabRootCa.ps1 and after the enterprise CA machine wrote its request.

1. Copy the request file from the enterprise CA machine into D:\PkiFoundry on the root.
2. Open an elevated Windows PowerShell session on the root and run:

   Set-Location D:\PkiFoundry
   .\Approve-LabSubordinateRequest.ps1 -Lab -RequestFile D:\PkiFoundry\lab-issuing.req -CertificateFile D:\PkiFoundry\lab-issuing.cer

3. Read the request the script prints. Type the subordinate CA common name to issue it.
4. Carry lab-issuing.cer back to the enterprise CA machine, with the root .crt and .crl.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Submit, issue, and retrieve one lab subordinate CA request on the standalone root. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  A standalone CA holds every request as pending. This script does the three steps
  Microsoft's two-tier lab guide does by hand:
    certreq -submit     records the request on this root and returns a request ID
    certutil -resubmit  issues that pending request
    certreq -retrieve   writes the issued certificate to -CertificateFile

  It prints certutil -dump of the request first and asks you to type the subject's
  common name. Before it submits, it sets Policy\CAPathLength to 1 and restarts
  Certificate Services. The issued certificate then has path length 0, so the
  subordinate cannot sign another CA. It refuses to run on a domain-joined computer
  or on a CA that is not a standalone root. It does not revoke, delete, or change
  any other request.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $RequestFile,

    [Parameter(Mandatory = $true)]
    [string] $CertificateFile,

    [Parameter(Mandatory = $true)]
    [switch] $Lab
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Resolve-LabPath([string] $Path) {
    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }
    $base = [string](Get-Location).ProviderPath
    if ([string]::IsNullOrWhiteSpace($base)) { $base = [System.IO.Directory]::GetCurrentDirectory() }
    return [System.IO.Path]::GetFullPath((Join-Path $base $Path))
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

function Invoke-Native([string] $Exe, [string[]] $Arguments) {
    $output = & $Exe @Arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw "$Exe $($Arguments -join ' ') failed with exit $LASTEXITCODE. $output"
    }
    return $output
}

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}

$RequestFile = Resolve-LabPath $RequestFile
$CertificateFile = Resolve-LabPath $CertificateFile
if (-not (Test-Path -LiteralPath $RequestFile)) {
    throw "Refusing to continue. The request file was not found: $RequestFile"
}
if (Test-Path -LiteralPath $CertificateFile) {
    throw "Refusing to continue. $CertificateFile already exists. Choose a new -CertificateFile path. Nothing was issued."
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if ($computer.PartOfDomain) {
    throw "Refusing to continue. $($computer.Name) is joined to a domain. This helper is for the workgroup lab root. Nothing was issued."
}

$configuration = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
if ($null -eq $configuration) {
    throw 'Refusing to continue. No certification authority is configured on this computer. Nothing was issued.'
}
try {
    $active = [string]$configuration.GetValue('Active', $null)
    $caKey = $null
    if (-not [string]::IsNullOrWhiteSpace($active)) { $caKey = $configuration.OpenSubKey($active) }
    if ($null -eq $caKey) {
        throw 'Refusing to continue. No certification authority is configured on this computer. Nothing was issued.'
    }
    try { $caType = $caKey.GetValue('CAType', $null) } finally { $caKey.Close() }
} finally {
    $configuration.Close()
}
if ($null -eq $caType -or [int]$caType -ne 3) {
    throw 'Refusing to continue. The CA on this computer is not a standalone root (CAType 3). Nothing was issued.'
}

$config = $env:COMPUTERNAME + '\' + $active
$dump = Invoke-Native 'certutil.exe' @('-dump', $RequestFile)
Write-Host $dump
if ($dump -notmatch 'Subject Type\s*=\s*CA' -and $dump -notmatch 'CA:\s*TRUE') {
    throw 'Refusing to continue. certutil -dump does not show a CA basic constraint. Nothing was issued.'
}
$subjMatch = [regex]::Match($dump, '(?m)^\s*Subject:\s*\r?\n\s*(.+)$')
$subject = if ($subjMatch.Success) { $subjMatch.Groups[1].Value.Trim() } else { '' }
$cnMatch = [regex]::Match($subject, 'CN=([^,]+)')
$commonName = if ($cnMatch.Success) { $cnMatch.Groups[1].Value.Trim() } else { '' }
if ([string]::IsNullOrWhiteSpace($commonName)) {
    throw 'Refusing to continue. certutil -dump did not include a subject common name. Nothing was issued.'
}
Write-Host "Requested Subject: $subject"
Write-Host "LAB ONLY. This root ($config) will sign the subordinate CA request above. PKI Foundry for AD CS is not running this script."
$typed = Read-Host "Type the subject common name ($commonName) to issue this certificate"
if ($typed.Trim() -ne $commonName) {
    throw 'The common name did not match. Nothing was issued.'
}

# The root certificate stays able to sign this one subordinate. Path length 1 here means
# the certificate being signed gets path length 0 and cannot sign another CA.
Write-Host 'Setting Policy\CAPathLength to 1 so the issued certificate has path length 0.'
Invoke-Native 'certutil.exe' @('-setreg', 'Policy\CAPathLength', '1') | Out-Null
Restart-Service -Name CertSvc
Wait-LabCertSvcReady -TimeoutSeconds 30

# A pending request is the expected result on a standalone root, so the exit code is not
# treated as failure here. The request ID in the output is what proves the submission.
$submitted = & certreq.exe -q -config $config -submit $RequestFile 2>&1 | Out-String
$idMatch = [regex]::Match($submitted, 'RequestId:\s*"?(\d+)"?')
if (-not $idMatch.Success) {
    throw "certreq -submit did not return a request ID. Nothing else was done. $submitted"
}
$requestId = $idMatch.Groups[1].Value

Invoke-Native 'certutil.exe' @('-config', $config, '-resubmit', $requestId) | Out-Null
Invoke-Native 'certreq.exe' @('-q', '-config', $config, '-retrieve', $requestId, $CertificateFile) | Out-Null
if (-not (Test-Path -LiteralPath $CertificateFile)) {
    throw "Request $requestId was issued, but certreq -retrieve did not write $CertificateFile. Retrieve it with certreq -retrieve $requestId."
}

Write-Host "Issued request $requestId. The certificate is at $CertificateFile."
Write-Host 'Carry it to the enterprise CA machine with the root certificate and CRL from C:\Windows\System32\CertSrv\CertEnroll.'
