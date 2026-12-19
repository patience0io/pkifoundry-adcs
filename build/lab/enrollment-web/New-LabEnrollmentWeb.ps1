<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It installs the Certificate Enrollment Policy Web Service
and the Certificate Enrollment Web Service on this server, for computers in this forest.

The HTTPS certificate is enrolled from the lab enterprise CA. Authentication is Kerberos.
Key-based renewal and cross-forest enrollment are not configured.

1. Join LAB-CES01 to the lab domain. ces.<domain> must resolve to this server, or pass this computer's own DNS name.
2. Save this file in D:\PkiFoundry.
3. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash D:\PkiFoundry\New-LabEnrollmentWeb.ps1 -Algorithm SHA256

4. Open Windows PowerShell as an Enterprise Admin and run:

   Set-Location D:\PkiFoundry
   .\New-LabEnrollmentWeb.ps1 -Lab -CAConfig "LAB-ISSCA01.corp.local\Lab Issuing CA" -DnsName ces.corp.local

5. TCP 443 is recorded in the lab design. This script does not change the firewall and does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Install lab enrollment web services (CEP and CES). In-forest only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  The Foundry command passes the lab web duplicate. That template lets the enrollee supply the
  subject so CEP can request a specific DNS name. Enroll stays with administrators, plus the
  account running this script, because the service certificate has to be issued immediately.
  Broader enrollment uses the approval copy. The certificate is stored in the computer's personal
  store and used by both web services.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $CAConfig,

    [Parameter(Mandatory = $true)]
    [string] $DnsName,

    [string] $TemplateName = 'WebServer'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$template = $TemplateName
$enrollRight = [Guid]'0e10c968-78fb-11d2-90d4-00c04f79dc55'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

function Get-CaActive {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
    if ($null -eq $key) { return $null }
    try { return $key.GetValue('Active', $null) } finally { $key.Close() }
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab server.'
}
if ($DnsName -notmatch '^[A-Za-z0-9][A-Za-z0-9.-]{0,253}[A-Za-z0-9]$') {
    Refuse 'DnsName must be a DNS host name, such as ces.corp.local.'
}
if ($null -ne (Get-CaActive)) {
    Refuse 'A certification authority is configured on this computer. CEP and CES stay on their own server.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not domain-joined. This lab enrolls only inside the forest."
}

Write-Host "LAB ONLY. This installs CEP and CES on $($computer.Name) for $DnsName, using '$CAConfig'."
Write-Host 'Kerberos, in this forest only. PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$configNc = ([ADSI]'LDAP://RootDSE').configurationNamingContext
$templatePath = "LDAP://CN=$template,CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"
if (-not [System.DirectoryServices.DirectoryEntry]::Exists($templatePath)) {
    Refuse "The $template template was not found in Active Directory."
}
$me = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
$entry = New-Object System.DirectoryServices.DirectoryEntry($templatePath)
$security = $entry.psbase.ObjectSecurity
$security.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($me, 'GenericRead', 'Allow')))
$security.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($me, 'ExtendedRight', 'Allow', $enrollRight)))
$entry.psbase.ObjectSecurity = $security
$entry.psbase.CommitChanges()

$listed = & certutil -config $CAConfig -CATemplates 2>&1 | Out-String
if ($listed -notmatch [regex]::Escape($template)) {
    & certutil -config $CAConfig -SetCATemplates "+$template" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "certutil could not publish $template on $CAConfig (exit $LASTEXITCODE)."
    }
}

Install-WindowsFeature ADCS-Enroll-Web-Pol, ADCS-Enroll-Web-Svc -IncludeManagementTools | Out-Null
Import-Module PKI
$issued = Get-Certificate -Url ldap: -Template $template -SubjectName "CN=$DnsName" -DnsName $DnsName -CertStoreLocation Cert:\LocalMachine\My
if ([string]$issued.Status -ne 'Issued' -or $null -eq $issued.Certificate) {
    throw "The CA did not issue the HTTPS certificate (status $($issued.Status))."
}
$thumb = $issued.Certificate.Thumbprint

Import-Module ADCSDeployment
Install-AdcsEnrollmentPolicyWebService -AuthenticationType Kerberos -SSLCertThumbprint $thumb -Force | Out-Null
Install-AdcsEnrollmentWebService -CAConfig $CAConfig -AuthenticationType Kerberos -SSLCertThumbprint $thumb -Force | Out-Null

Write-Host ''
Write-Host "CEP and CES are installed on $($computer.Name) for $DnsName."
Write-Host 'Enrollment is Kerberos, for computers in this forest. TCP 443 is recorded in the lab design.'
Write-Host 'This script did not enable key-based renewal or cross-forest enrollment, and it did not change the firewall.'
