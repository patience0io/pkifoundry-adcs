<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It creates a group Managed Service Account for NDES,
then installs the Network Device Enrollment Service. It does not install a third-party policy module.
No password is created or stored. Active Directory rotates the managed password.

1. Join LAB-NDES01 to the lab domain, then save this file in D:\PkiFoundry.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash D:\PkiFoundry\New-LabNdes.ps1 -Algorithm SHA256

3. On the domain controller, as an Enterprise Admin, create the account. This reuses a KDS root key
   when one exists. The account is not a domain admin.

   Set-Location D:\PkiFoundry
   .\New-LabNdes.ps1 -Lab -SetupGmsa -GmsaName gMSA-Ndes -AllowedNdesServer LAB-NDES01

4. On LAB-NDES01, as an Enterprise Admin, install NDES. -TemplateName is the lab SCEP duplicate.
   The device URL stays HTTP. That is an isolated-lab choice. This script does not change the firewall.

   Set-Location D:\PkiFoundry
   .\New-LabNdes.ps1 -Lab -Install -CAConfig "LAB-ISSCA01.corp.local\Lab Issuing CA" -TemplateName "Lab - SCEP (RSA-2048)" -GmsaName gMSA-Ndes

5. Devices enroll at http://<this-server>/CertSrv/mscep.
   The administration page /CertSrv/mscep_admin accepts Negotiate:Kerberos only. A browser has to be
   in the domain and use this server's DNS name. This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Install a lab Network Device Enrollment Service under a gMSA. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  -SetupGmsa creates gMSA-Ndes and allows only the NDES computer to retrieve the managed password.
  -Install installs that account on LAB-NDES01, grants it Read and Enroll on the lab SCEP template,
  and installs NDES. The installer receives an empty SecureString. No password is typed.

  -TemplateName is required for -Install. There is no inbox template default.

  After the role is installed, Default Web Site/CertSrv/mscep_admin uses Windows authentication with
  Negotiate:Kerberos only, kernel-mode authentication off, and extended protection Required. The
  device endpoint /CertSrv/mscep is left on HTTP so a device that is not in the domain can still
  enroll. That is an isolated-lab choice.
  Cited from https://www.gradenegger.eu/en/disabling-ntlm-and-enforcing-kerberos-at-the-network-device-enrollment-service-ndes-administration-web-page/
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [switch] $SetupGmsa,

    [switch] $Install,

    [string] $GmsaName = 'gMSA-Ndes',

    [string] $AllowedNdesServer,

    [string] $CAConfig,

    [string] $TemplateName
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$enrollRight = [Guid]'0e10c968-78fb-11d2-90d4-00c04f79dc55'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

function Get-CaSetting([string] $Name) {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
    if ($null -eq $key) { return $null }
    try { return $key.GetValue($Name, $null) } finally { $key.Close() }
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab server.'
}
if ($SetupGmsa -eq $Install) {
    Refuse 'Pass -SetupGmsa on the domain controller, or -Install on LAB-NDES01. Not both, and not neither.'
}
if ($GmsaName -notmatch '^[A-Za-z0-9][A-Za-z0-9-]{0,14}$') {
    Refuse 'GmsaName must be 1 to 15 letters, digits, or hyphens.'
}

if (-not (Get-Command Get-ADDomain -ErrorAction SilentlyContinue)) {
    Install-WindowsFeature RSAT-AD-PowerShell | Out-Null
}
Import-Module ActiveDirectory

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not domain-joined."
}

Write-Host "LAB ONLY. PKI Foundry for AD CS is not running this script."
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

if ($SetupGmsa) {
    if ([string]::IsNullOrWhiteSpace($AllowedNdesServer)) {
        Refuse 'Pass -AllowedNdesServer with the NDES computer name, for example LAB-NDES01.'
    }
    Import-Module Kds -ErrorAction SilentlyContinue
    $kdsKeys = @(Get-KdsRootKey -ErrorAction SilentlyContinue)
    if ($kdsKeys.Count -eq 0) {
        Add-KdsRootKey -EffectiveTime ((Get-Date).AddHours(-10)) | Out-Null
        Write-Host 'Created KDS Root Key (effective immediately for lab gMSA use).'
    }
    else {
        Write-Host "Found existing KDS Root Key(s): $($kdsKeys.Count)."
    }

    $domain = Get-ADDomain
    $dnsHost = "$GmsaName.$($domain.DNSRoot)"
    $short = ($AllowedNdesServer.Trim() -split '\.')[0]
    $comp = Get-ADComputer -Identity $short -ErrorAction SilentlyContinue
    if ($null -eq $comp) {
        Refuse "Computer account '$short' was not found. Join the NDES server first."
    }
    $existing = Get-ADServiceAccount -Filter "Name -eq '$GmsaName'" -ErrorAction SilentlyContinue
    if ($null -eq $existing) {
        New-ADServiceAccount -Name $GmsaName -DNSHostName $dnsHost -PrincipalsAllowedToRetrieveManagedPassword $comp.DistinguishedName -Description 'AD CS lab NDES gMSA' | Out-Null
        Write-Host "Created gMSA '$GmsaName$' for $short. It is not a Domain Admin."
    }
    else {
        Set-ADServiceAccount -Identity $GmsaName -PrincipalsAllowedToRetrieveManagedPassword $comp.DistinguishedName
        Write-Host "Updated gMSA '$GmsaName$' so only $short can retrieve the managed password."
    }
    Write-Host "Next: on $short, run .\New-LabNdes.ps1 -Lab -Install -GmsaName $GmsaName -CAConfig <CA> -TemplateName <lab SCEP template>."
    return
}

if ([string]::IsNullOrWhiteSpace($CAConfig) -or [string]::IsNullOrWhiteSpace($TemplateName)) {
    Refuse '-Install needs -CAConfig and -TemplateName. There is no inbox template default.'
}
if ($null -ne (Get-CaSetting 'Active')) {
    Refuse 'A certification authority is configured on this computer. NDES stays on its own server.'
}

$gmsa = Get-ADServiceAccount -Identity $GmsaName -ErrorAction SilentlyContinue
if ($null -eq $gmsa) {
    Refuse "gMSA '$GmsaName' was not found. Run -SetupGmsa on the domain controller first."
}
if (Get-Command Install-ADServiceAccount -ErrorAction SilentlyContinue) {
    Install-ADServiceAccount -Identity $GmsaName
    if (-not (Test-ADServiceAccount -Identity $GmsaName)) {
        Refuse "Test-ADServiceAccount failed for '$GmsaName'. Confirm this computer is allowed to retrieve the managed password, then reboot or refresh Kerberos tickets."
    }
}
$sid = New-Object System.Security.Principal.SecurityIdentifier $gmsa.SID.Value
$domainInfo = Get-ADDomain
$accountName = $domainInfo.NetBIOSName + '\' + $GmsaName + '$'

$configNc = ([ADSI]'LDAP://RootDSE').configurationNamingContext
$templatePath = "LDAP://CN=$TemplateName,CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"
if (-not [System.DirectoryServices.DirectoryEntry]::Exists($templatePath)) {
    throw "Refusing to continue. The $TemplateName template was not found in Active Directory. Nothing else was changed on the CA."
}
$entry = New-Object System.DirectoryServices.DirectoryEntry($templatePath)
$security = $entry.psbase.ObjectSecurity
$security.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($sid, 'GenericRead', 'Allow')))
$security.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($sid, 'ExtendedRight', 'Allow', $enrollRight)))
$entry.psbase.ObjectSecurity = $security
$entry.psbase.CommitChanges()

$listed = & certutil -config $CAConfig -CATemplates 2>&1 | Out-String
if ($listed -notmatch [regex]::Escape($TemplateName)) {
    & certutil -config $CAConfig -SetCATemplates "+$TemplateName" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "certutil could not publish $TemplateName on $CAConfig (exit $LASTEXITCODE)."
    }
}

Install-WindowsFeature ADCS-Device-Enrollment -IncludeManagementTools | Out-Null
Import-Module ADCSDeployment
$empty = New-Object System.Security.SecureString
Install-AdcsNetworkDeviceEnrollmentService -CAConfig $CAConfig -ServiceAccountName $accountName -ServiceAccountPassword $empty -RAName 'Lab NDES' -RACompany 'Lab' -RAEmail "ndes@$($domainInfo.DNSRoot)" -Force | Out-Null

$mscep = 'HKLM:\SOFTWARE\Microsoft\Cryptography\MSCEP'
if (-not (Test-Path -LiteralPath $mscep)) {
    New-Item -Path $mscep -Force | Out-Null
}
Set-ItemProperty -Path $mscep -Name EncryptionTemplate -Value $TemplateName
Set-ItemProperty -Path $mscep -Name GeneralPurposeTemplate -Value $TemplateName
Set-ItemProperty -Path $mscep -Name SignatureTemplate -Value $TemplateName

Import-Module WebAdministration
$admin = 'Default Web Site/CertSrv/mscep_admin'
$windows = 'system.webServer/security/authentication/windowsAuthentication'
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Location $admin -Filter $windows -Name 'enabled' -Value 'True'
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Location $admin -Filter $windows -Name 'useKernelMode' -Value 'False'
Clear-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Location $admin -Filter "$windows/providers"
Add-WebConfiguration -PSPath 'MACHINE/WEBROOT/APPHOST' -Location $admin -Filter "$windows/providers" -Value @{ value = 'Negotiate:Kerberos' }
Set-WebConfigurationProperty -PSPath 'MACHINE/WEBROOT/APPHOST' -Location $admin -Filter "$windows/extendedProtection" -Name 'tokenChecking' -Value 'Require'

Write-Host ''
Write-Host "NDES is installed on $($computer.Name) as $accountName. SCEP uses $TemplateName from $CAConfig."
Write-Host "Enrollment URL: http://$($computer.Name).$($domainInfo.DNSRoot)/CertSrv/mscep"
Write-Host 'The device URL is HTTP. That is an isolated-lab choice.'
Write-Host "Administration URL: http://$($computer.Name).$($domainInfo.DNSRoot)/CertSrv/mscep_admin"
Write-Host 'The administration page accepts Negotiate:Kerberos only. Use a domain-joined browser and this DNS name.'
Write-Host 'HTTP 80 is recorded in the lab design. This script did not change the firewall.'
