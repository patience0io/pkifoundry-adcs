<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the CA, Active Directory, and the responder: it lets the responder
enroll for an OCSP signing certificate, installs the Online Responder, and adds a revocation configuration.
It has two runs, on two machines. The CA must already publish with Set-LabCaPublishing.ps1 -OcspUrl.

1. Save this file in D:\PkiFoundry on the enterprise CA (LAB-ISSCA01) and on the responder (LAB-OCSP01).
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash D:\PkiFoundry\New-LabOnlineResponder.ps1 -Algorithm SHA256

3. First run, on the enterprise CA, elevated, as an Enterprise Admin. It lets the responder's computer account
   enroll for OCSP Response Signing and has the CA issue that template:

   New-Item -ItemType Directory -Force -Path D:\PkiFoundry | Out-Null; Set-Location D:\PkiFoundry
   .\New-LabOnlineResponder.ps1 -Lab -PrepareCa -ResponderComputer LAB-OCSP01

4. Second run, on the domain-joined responder, elevated. Copy the CA certificate (.crt) from the PKI web server first:

   .\New-LabOnlineResponder.ps1 -Lab -CaConfig "LAB-ISSCA01.lab.example\Lab Issuing CA" -CaCertificate "D:\PkiFoundry\LAB-ISSCA01.lab.example_Lab Issuing CA.crt" -CrlUrl "http://pki.lab.example/pki/Lab Issuing CA.crl"

5. Open the Online Responder Management console and check that the configuration shows Working.
   This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Set up a lab Online Responder (OCSP) for an enterprise CA. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  PrepareCa run (-PrepareCa), on the enterprise CA:
    1. finds the responder's computer account in the CA's domain
    2. grants it Read and Enroll on the OCSPResponseSigning certificate template in AD
    3. adds OCSPResponseSigning to the templates this CA issues, if it is not there yet

  Install run (-CaConfig), on the responder:
    1. installs the ADCS-Online-Cert role service and configures the Online Responder
    2. adds a revocation configuration for the CA that:
         reads base CRLs from -CrlUrl (and delta CRLs from -DeltaCrlUrl)
         enrolls automatically for the OCSP signing template from -CaConfig and renews it
         refreshes the CRL every 15 minutes and signs responses with -HashAlgorithm (SHA256 for classical, NoHash for ML-DSA)

  It does not install a CA or IIS on its own, and it does not change the CA's AIA. Run
  Set-LabCaPublishing.ps1 -OcspUrl on the CA for that. It does not restart the computer.
#>
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true, ParameterSetName = 'PrepareCa')]
    [switch] $PrepareCa,

    [Parameter(Mandatory = $true, ParameterSetName = 'PrepareCa')]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9-]{0,14}$')]
    [string] $ResponderComputer,

    [Parameter(Mandatory = $true, ParameterSetName = 'Install')]
    [ValidatePattern('^[^\\]+\\[^\\]+$')]
    [string] $CaConfig,

    [Parameter(Mandatory = $true, ParameterSetName = 'Install')]
    [string] $CaCertificate,

    [Parameter(Mandatory = $true, ParameterSetName = 'Install')]
    [string[]] $CrlUrl,

    [Parameter(ParameterSetName = 'Install')]
    [string[]] $DeltaCrlUrl = @(),

    [string] $TemplateName = 'OCSPResponseSigning',

    # Hash algorithm for OCSP response signing: SHA256 for classical RSA/ECDSA responders, NoHash for ML-DSA PQC responders.
    [Parameter(ParameterSetName = 'Install')]
    [ValidateSet('SHA256', 'SHA384', 'SHA512', 'NoHash')]
    [string] $HashAlgorithm = 'SHA256'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$template = $TemplateName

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

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    throw "Refusing to continue. $($computer.Name) is not domain-joined. This script sets up the Online Responder for an enterprise CA, which needs AD. Nothing was changed."
}

if ($PSCmdlet.ParameterSetName -eq 'PrepareCa') {
    $caName = Get-CaSetting 'Active'
    $caType = Get-CaSetting 'CAType'
    if ($null -eq $caName -or $null -eq $caType -or ([int]$caType -ne 0 -and [int]$caType -ne 1)) {
        throw 'Refusing to continue. Run -PrepareCa on the enterprise CA. This computer has no enterprise CA configured. Nothing was changed.'
    }

    $netbios = $env:USERDOMAIN
    $account = "$netbios\$ResponderComputer`$"
    try {
        $sid = (New-Object System.Security.Principal.NTAccount($account)).Translate([System.Security.Principal.SecurityIdentifier])
    } catch {
        throw "Refusing to continue. The computer account $account was not found. Join $ResponderComputer to the domain first. Nothing was changed."
    }

    $configNc = ([ADSI]'LDAP://RootDSE').configurationNamingContext
    $templatePath = "LDAP://CN=$template,CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"
    if (-not [System.DirectoryServices.DirectoryEntry]::Exists($templatePath)) {
        throw "Refusing to continue. The $template template was not found in AD. Nothing was changed."
    }

    Write-Host "LAB ONLY. This grants $account Read and Enroll on the $template template in AD,"
    Write-Host "and has the CA '$caName' issue that template. PKI Foundry for AD CS is not running this script."
    $confirm = Read-Host 'Type CONFIRM to continue'
    if ($confirm.Trim() -ine 'CONFIRM') {
        throw 'Confirmation did not match. Nothing was changed.'
    }

    # Certificate-Enrollment and Certificate-AutoEnrollment extended rights.
    $enroll = [Guid]'0e10c968-78fb-11d2-90d4-00c04f79dc55'
    $autoenroll = [Guid]'a05b8cc2-17bc-4802-a710-e7c15ab866a2'
    # PowerShell adapts DirectoryEntry to its LDAP attributes. psbase reaches the .NET members.
    $entry = New-Object System.DirectoryServices.DirectoryEntry($templatePath)
    $entry.psbase.Options.SecurityMasks = [System.DirectoryServices.SecurityMasks]::Dacl
    $security = $entry.psbase.ObjectSecurity
    $security.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($sid, 'GenericRead', 'Allow')))
    $security.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($sid, 'ExtendedRight', 'Allow', $enroll)))
    $security.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($sid, 'ExtendedRight', 'Allow', $autoenroll)))
    $entry.psbase.ObjectSecurity = $security
    $entry.psbase.CommitChanges()

    Import-Module ADCSAdministration
    if ($null -eq (Get-CATemplate | Where-Object { $_.Name -eq $template })) {
        Add-CATemplate -Name $template -Force
    }

    Write-Host ''
    Write-Host "$account can enroll for $template, and the CA '$caName' issues it."
    Write-Host "Next: run the install part of this script on $ResponderComputer."
    return
}

# Install run, on the responder.
if ($null -ne (Get-CaSetting 'Active')) {
    throw 'Refusing to continue. A certification authority is configured on this computer. The design keeps the Online Responder on its own server. Nothing was changed.'
}

if (-not (Test-Path -LiteralPath $CaCertificate)) {
    throw "Refusing to continue. $CaCertificate was not found. Copy the CA certificate from the PKI web server first. Nothing was changed."
}
$caCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2((Resolve-Path -LiteralPath $CaCertificate).ProviderPath)

foreach ($url in @($CrlUrl) + @($DeltaCrlUrl)) {
    $parsed = $null
    if (-not [Uri]::TryCreate($url, [UriKind]::Absolute, [ref]$parsed) -or $parsed.Scheme -notin @('http', 'ldap')) {
        throw "Refusing to continue. '$url' is not an http:// or ldap:// CRL URL. Nothing was changed."
    }
}

$caName = $CaConfig.Split('\')[1]
$identifier = $caName

Write-Host "LAB ONLY. This installs the Online Responder on $($computer.Name) and adds a revocation configuration"
Write-Host "named '$identifier' for $CaConfig ($($caCert.Subject)), reading CRLs from:"
@($CrlUrl) + @($DeltaCrlUrl) | ForEach-Object { Write-Host "  $_" }
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$installed = Get-WindowsFeature -Name ADCS-Online-Cert
if (-not $installed.Installed) {
    $feature = Install-WindowsFeature -Name ADCS-Online-Cert -IncludeManagementTools
    if ([string]$feature.RestartNeeded -eq 'Yes') {
        throw 'The Online Responder role needs a reboot before it can be configured. Reboot this lab machine yourself, then run this script again. This script did not restart the computer.'
    }
    Import-Module ADCSDeployment
    Install-AdcsOnlineResponder -Force | Out-Null
} else {
    Write-Host 'The Online Responder role service is already installed. Adding the revocation configuration only.'
}

$admin = New-Object -ComObject 'CertAdm.OCSPAdmin'
$admin.GetConfiguration($computer.Name, $true)
foreach ($existing in $admin.OCSPCAConfigurationCollection) {
    if ($existing.Identifier -eq $identifier) {
        throw "Refusing to continue. A revocation configuration named '$identifier' already exists. The Online Responder is installed. Nothing else was changed."
    }
}

# Signing flags, from certadm.h:
#   OCSP_SF_SILENT 0x001, OCSP_SF_ALLOW_SIGNINGCERT_AUTORENEWAL 0x004, OCSP_SF_AUTODISCOVER_SIGNINGCERT 0x010,
#   OCSP_SF_RESPONDER_ID_NAME 0x080, OCSP_SF_ALLOW_SIGNINGCERT_AUTOENROLLMENT 0x200.
# Together they match the console's "Automatically select a signing certificate" with "Auto-Enroll for an OCSP signing certificate".
$signingFlags = 0x001 -bor 0x004 -bor 0x010 -bor 0x080 -bor 0x200

$config = $admin.OCSPCAConfigurationCollection.CreateCAConfiguration($identifier, $caCert.RawData)
$config.HashAlgorithm = $HashAlgorithm
$config.SigningFlags = $signingFlags
$config.SigningCertificateTemplate = $template
$config.CAConfig = $CaConfig
$config.ReminderDuration = 90
# The Microsoft revocation provider that reads CRLs.
$config.ProviderCLSID = '{4956d17f-88fd-4198-b287-1e6e65883b19}'

$properties = New-Object -ComObject 'CertAdm.OCSPPropertyCollection'
[void]$properties.CreateProperty('BaseCrlUrls', [string[]]$CrlUrl)
if (@($DeltaCrlUrl).Count -gt 0) {
    [void]$properties.CreateProperty('DeltaCrlUrls', [string[]]$DeltaCrlUrl)
}
[void]$properties.CreateProperty('RevocationErrorCode', 0)
# Minutes between CRL refreshes, in milliseconds.
[void]$properties.CreateProperty('RefreshTimeOut', 15 * 60 * 1000)
$config.ProviderProperties = $properties.GetAllProperties()

$admin.SetConfiguration($computer.Name, $true)

Write-Host ''
Write-Host "The Online Responder has a revocation configuration for $CaConfig (template: $template, hash: $HashAlgorithm)."
Write-Host 'Its signing certificate is enrolled in the background. Open the Online Responder Management console and check that the configuration shows Working.'
Write-Host 'Then run certutil -url on a certificate issued after Set-LabCaPublishing.ps1 -OcspUrl, and choose OCSP (from AIA).'
Write-Host 'This script did not restart the computer.'
