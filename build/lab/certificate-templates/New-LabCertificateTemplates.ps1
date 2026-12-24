<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes Active Directory and the enterprise CA:
it duplicates certificate templates, publishes those duplicates, and enables certificate auto-enrollment.

1. Save this file in C:\PkiFoundry on the enterprise CA, after that CA is installed.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\New-LabCertificateTemplates.ps1 -Algorithm SHA256

3. Open Windows PowerShell as an Enterprise Admin and run the command Foundry shows. The names
   start with the organization, such as "Lab - Kerberos Authentication".

   Set-Location C:\PkiFoundry
   .\New-LabCertificateTemplates.ps1 -Lab -KerberosTemplate "Lab - Kerberos Authentication" -SmartcardTemplate "Lab - Smartcard Logon" -UserTemplate "Lab - User" -MachineTemplate "Lab - Machine" -WebTemplate "Lab - Web Server" -OcspTemplate "Lab - OCSP Response Signing"

   Add -CodeSigningTemplate "Lab - Code Signing" when the lab design includes code signing, and
   -SmartcardEnrollGroup "CORP\Domain Users" when it includes the virtual smart card test. The use
   cases add more: -RdpTemplate, -RdpAutoenrollGroup and -WebApprovalTemplate for the IIS site and
   Remote Desktop, -KraTemplate and -SecureEmailTemplate for S/MIME with key archival, and
   -NpsTemplate for NPS and the VPN. PKI Foundry for AD CS shows the full line for your design.

4. The Group Policy "PKI - Certificate Auto-Enrollment" is created only after the Kerberos duplicate
   exists and is published. Domain controllers then honor Autoenroll. This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Duplicate the lab certificate templates and turn on auto-enrollment. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  The domain controller template is a copy of Kerberos Authentication. It keeps Server Authentication,
  Client Authentication, Smart Card Logon, and KDC Authentication, and the flag that puts the domain
  DNS name in the subject alternative name. The subject common name is the domain controller DNS name.
  It supersedes Domain Controller, Domain Controller Authentication, and Kerberos Authentication.
  It stays on RSA and a cryptographic service provider, at 3072 bits, because Active Directory Web
  Services cannot use a key storage provider. The copy keeps the source security descriptor, which
  grants Domain Controllers Read, Enroll, and Autoenroll. Autoenroll is the extended right
  a05b8cc2-17bc-4802-a710-e7c15ab866a2. The version 1 Domain Controller template has no Autoenroll
  permission, so this script does not publish that template.

  The other duplicates use the Microsoft Software Key Storage Provider, except the smart card
  template, which requests the Microsoft Smart Card Key Storage Provider. RSA, 2048 bits.
  Pass -ScepTemplate only when the lab includes NDES.

  -CodeSigningTemplate copies the inbox Code Signing template. Its purpose stays Signature and it keeps
  the inbox permissions, so Domain Admins and Enterprise Admins can enroll. Nobody else is added.

  -SmartcardEnrollGroup grants that group Enroll on the Smartcard Logon duplicate, so a test user who is
  not an admin can enroll a virtual smart card. The inbox template lets only Domain Admins and Enterprise
  Admins enroll, and the duplicate keeps those rights.

  -RdpTemplate copies Computer (Machine) for Remote Desktop: Server Authentication and Remote Desktop
  Authentication (1.3.6.1.4.1.311.54.1.2), the subject built from the computer's DNS name, and
  Enroll plus Autoenroll for -RdpAutoenrollGroup, normally Domain Computers. The common name and the
  display name are the same, because the Remote Desktop policy matches the template name.

  -WebApprovalTemplate copies Web Server. The requester supplies the subject, such as web.corp.local,
  and every request waits for a CA manager to approve it. The inbox Enroll rights stay.
  -EcdsaP384 gives those two templates an ECDSA P-384 key. Without it they stay RSA 2048.

  -KraTemplate copies Key Recovery Agent with a five-year validity. Every request waits for a CA
  manager, and the inbox Enroll rights stay with Domain Admins and Enterprise Admins. The CA issues
  no certificate that outlives its own certificate or its ValidityPeriod setting, so the lab's KRA
  certificate can be shorter. -SecureEmailTemplate copies User with a cryptographic service provider
  and requires private key archival, so the CA keeps an encrypted copy of each key for the KRA.

  -NpsTemplate copies RAS and IAS Server. Its inbox rights let the RAS and IAS Servers group enroll
  and autoenroll, which is how the NPS server gets its certificate.

  After those templates are published, the script creates the Group Policy
  "PKI - Certificate Auto-Enrollment" and links it to the domain. Enabling that policy before a
  domain controller template has Autoenroll makes domain controllers stop requesting certificates.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    # Short Hardened lab. Preserve shorter template lifetimes.
    [switch] $LimitLeafValidity,

    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 64)]
    [string] $KerberosTemplate,

    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 64)]
    [string] $SmartcardTemplate,

    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 64)]
    [string] $UserTemplate,

    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 64)]
    [string] $MachineTemplate,

    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 64)]
    [string] $WebTemplate,

    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 64)]
    [string] $OcspTemplate,

    [ValidateLength(1, 64)]
    [string] $ScepTemplate,

    [ValidateLength(1, 64)]
    [string] $CodeSigningTemplate,

    [string] $SmartcardEnrollGroup,

    [ValidateLength(1, 64)]
    [string] $RdpTemplate,

    [string] $RdpAutoenrollGroup,

    [ValidateLength(1, 64)]
    [string] $WebApprovalTemplate,

    [ValidateLength(1, 64)]
    [string] $KraTemplate,

    [ValidateLength(1, 64)]
    [string] $SecureEmailTemplate,

    [ValidateLength(1, 64)]
    [string] $NpsTemplate,

    [switch] $EcdsaP384
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$gpoName = 'PKI - Certificate Auto-Enrollment'
# CT_FLAG_USE_LEGACY_PROVIDER. CNG templates clear it. The domain controller template keeps it.
$legacyProvider = 0x100
# CT_FLAG_SUBJECT_REQUIRE_DNS_AS_CN. The domain controller common name is its DNS name.
$dnsAsCn = 0x08000000
# CT_FLAG_PEND_ALL_REQUESTS: every request waits for a CA manager.
$pendAll = 0x2
# CT_FLAG_AUTO_ENROLLMENT.
$autoEnrollment = 0x20
# CT_FLAG_REQUIRE_PRIVATE_KEY_ARCHIVAL.
$archiveKey = 0x1
$enrollRight = [Guid]'0e10c968-78fb-11d2-90d4-00c04f79dc55'
$autoenrollRight = [Guid]'a05b8cc2-17bc-4802-a710-e7c15ab866a2'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab enterprise CA.'
}

$groups = @([Security.Principal.WindowsIdentity]::GetCurrent().Groups | ForEach-Object { $_.Value })
if (@($groups | Where-Object { $_ -match '^S-1-5-21-\d+-\d+-\d+-519$' }).Count -eq 0) {
    Refuse 'This session is not a member of Enterprise Admins.'
}

Add-Type -AssemblyName System.DirectoryServices
$root = [ADSI]'LDAP://RootDSE'
$configNc = [string]$root.configurationNamingContext
$containerDn = "CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"
$containerPath = "LDAP://$containerDn"
if (-not [System.DirectoryServices.DirectoryEntry]::Exists($containerPath)) {
    Refuse 'The Certificate Templates container was not found. Install the enterprise CA first.'
}
$container = New-Object System.DirectoryServices.DirectoryEntry($containerPath)
function Get-LabTemplatePath([string] $Name) {
    return "LDAP://CN=$Name,$containerDn"
}
if (-not [string]::IsNullOrWhiteSpace($RdpTemplate) -and [string]::IsNullOrWhiteSpace($RdpAutoenrollGroup)) {
    Refuse 'Pass -RdpAutoenrollGroup with -RdpTemplate, such as "CORP\Domain Computers".'
}

function New-LabOid([string] $DisplayName) {
    $oidRoot = New-Object System.DirectoryServices.DirectoryEntry("LDAP://CN=OID,CN=Public Key Services,CN=Services,$configNc")
    $baseOid = ''
    if ($oidRoot.Properties['msPKI-Cert-Template-OID'].Count -gt 0) {
        $baseOid = [string]$oidRoot.Properties['msPKI-Cert-Template-OID'][0]
    }
    if ([string]::IsNullOrWhiteSpace($baseOid)) {
        $baseOid = '1.3.6.1.4.1.311.21.8.' + (Get-Random -Minimum 10000000 -Maximum 99999999) + '.' + (Get-Random -Minimum 10000000 -Maximum 99999999)
    }
    $subId = Get-Random -Minimum 10000000 -Maximum 99999999
    $oid = "$baseOid.1.$subId"
    # AD enforces a 64-character max on CN. Match AD CS's <SubId>.<32-char hex> RDN format (41 chars).
    $oidCn = "$subId." + ([guid]::NewGuid().ToString('N').ToUpperInvariant())
    $entry = $oidRoot.Children.Add('CN=' + $oidCn, 'msPKI-Enterprise-Oid')
    if (-not [string]::IsNullOrWhiteSpace($DisplayName)) {
        $entry.Properties['displayName'].Value = $DisplayName
    }
    $entry.Properties['flags'].Value = 1
    $entry.Properties['msPKI-Cert-Template-OID'].Value = $oid
    try {
        $entry.CommitChanges()
    } catch {
        throw "Failed to create OID object CN=$oidCn ($oid): $($_.Exception.Message)"
    }
    $entry.Close()
    $oidRoot.Close()
    return $oid
}

function Copy-LabTemplate {
    param(
        [string] $Source,
        [string] $NewName,
        [int] $KeySize,
        [string] $Provider,
        [bool] $UseCng,
        [bool] $DomainController,
        [int] $EnrollmentFlags = 0,
        [int] $PrivateKeyFlags = 0,
        [string[]] $Eku = @(),
        [int] $ValidityYears = 0,
        [int] $SchemaVersion = 0,
        [string] $Algorithm = ''
    )
    $sourcePath = Get-LabTemplatePath $Source
    if (-not [System.DirectoryServices.DirectoryEntry]::Exists($sourcePath)) {
        Refuse "The $Source template was not found in Active Directory."
    }
    $existingPath = Get-LabTemplatePath $NewName
    if ([System.DirectoryServices.DirectoryEntry]::Exists($existingPath)) {
        Write-Host "$NewName already exists. It was not created again."
        return
    }
    $sourceEntry = New-Object System.DirectoryServices.DirectoryEntry($sourcePath)
    $oid = New-LabOid $NewName

    # Build the final [MS-CRTD] attribute map in memory first, then write each attribute ONCE to the new DirectoryEntry.
    # Never call .Clear() on an uncommitted DirectoryEntry (ADSI PutEx ADS_PROPERTY_CLEAR causes LDAP 0x57 attribute conversion errors).
    $copyProps = @(
        'flags', 'revision',
        'pKIDefaultKeySpec', 'pKIKeyUsage', 'pKIMaxIssuingDepth', 'pKICriticalExtensions',
        'pKIExpirationPeriod', 'pKIOverlapPeriod', 'pKIExtendedKeyUsage', 'pKIDefaultCSPs',
        'msPKI-RA-Signature', 'msPKI-Enrollment-Flag', 'msPKI-Private-Key-Flag',
        'msPKI-Certificate-Name-Flag', 'msPKI-Minimal-Key-Size', 'msPKI-Template-Schema-Version',
        'msPKI-Template-Minor-Revision', 'msPKI-Certificate-Application-Policy',
        'msPKI-RA-Application-Policies', 'msPKI-RA-Policies', 'msPKI-Certificate-Policy',
        'msPKI-Supersede-Templates'
    )
    $attrs = New-Object 'System.Collections.Hashtable' ([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($prop in $copyProps) {
        if (-not $sourceEntry.Properties.Contains($prop)) { continue }
        $vals = $sourceEntry.Properties[$prop]
        if ($vals.Count -eq 0) { continue }
        if ($vals.Count -eq 1) {
            $attrs[$prop] = $vals[0]
        } else {
            $arr = New-Object 'System.Collections.Generic.List[object]'
            for ($i = 0; $i -lt $vals.Count; $i++) { $arr.Add($vals[$i]) }
            $attrs[$prop] = $arr.ToArray()
        }
    }

    $attrs['displayName'] = [string]$NewName
    $attrs['msPKI-Cert-Template-OID'] = [string]$oid
    if ($attrs.ContainsKey('flags')) {
        # Clear CT_FLAG_IS_DEFAULT (0x10000) so the duplicate is a custom template, not marked built-in.
        $attrs['flags'] = [int]([int]$attrs['flags'] -band (-bnot 0x10000))
    }
    $attrs['msPKI-Minimal-Key-Size'] = [int]$KeySize
    $pkFlags = if ($attrs.ContainsKey('msPKI-Private-Key-Flag')) { [int]$attrs['msPKI-Private-Key-Flag'] } else { 0 }
    if ($UseCng) { $pkFlags = $pkFlags -band (-bnot $legacyProvider) } else { $pkFlags = $pkFlags -bor $legacyProvider }
    if ($PrivateKeyFlags -ne 0) { $pkFlags = $pkFlags -bor $PrivateKeyFlags }
    $attrs['msPKI-Private-Key-Flag'] = [int]$pkFlags
    $attrs['pKIDefaultCSPs'] = [string[]]@('1,' + $Provider)

    if (-not [string]::IsNullOrWhiteSpace($Algorithm)) {
        # Per [MS-CRTD] 2.18, CNG algorithms on v3/v4 templates are packed into msPKI-RA-Application-Policies, not a standalone LDAP attribute.
        $bt = [char]96
        $hashAlg = if ($Algorithm -eq 'ECDSA_P384') { 'SHA384' } elseif ($Algorithm -eq 'ECDSA_P521') { 'SHA512' } else { 'SHA256' }
        $cngPolicy = "msPKI-Asymmetric-Algorithm${bt}PZPWSTR${bt}${Algorithm}${bt}msPKI-Hash-Algorithm${bt}PZPWSTR${bt}${hashAlg}${bt}msPKI-Key-Usage${bt}DWORD${bt}16777215${bt}"
        $attrs['msPKI-RA-Application-Policies'] = [string]$cngPolicy
    }
    if ($UseCng) { $attrs['msPKI-Template-Schema-Version'] = [int]3 }
    if ($SchemaVersion -gt 0) { $attrs['msPKI-Template-Schema-Version'] = [int]$SchemaVersion }
    if ($EnrollmentFlags -ne 0) {
        $ef = if ($attrs.ContainsKey('msPKI-Enrollment-Flag')) { [int]$attrs['msPKI-Enrollment-Flag'] } else { 0 }
        $attrs['msPKI-Enrollment-Flag'] = [int]($ef -bor $EnrollmentFlags)
    }
    if ($Eku.Count -gt 0) {
        $attrs['pKIExtendedKeyUsage'] = [string[]]$Eku
    }
    # A version 2 or 3 template takes its application policies from msPKI-Certificate-Application-Policy.
    # A copy of a version 1 template has none, so it gets the extended key usages, as the template console does.
    $schemaVer = if ($attrs.ContainsKey('msPKI-Template-Schema-Version')) { [int]$attrs['msPKI-Template-Schema-Version'] } else { 1 }
    if ($schemaVer -ge 2 -and ($Eku.Count -gt 0 -or -not $attrs.ContainsKey('msPKI-Certificate-Application-Policy'))) {
        if ($attrs.ContainsKey('pKIExtendedKeyUsage')) {
            $ekus = @($attrs['pKIExtendedKeyUsage'] | ForEach-Object { [string]$_ })
            $attrs['msPKI-Certificate-Application-Policy'] = [string[]]$ekus
        }
    }
    if ($ValidityYears -gt 0) {
        # pKIExpirationPeriod is a negative interval in 100-nanosecond units, little-endian.
        $ticks = [long]([TimeSpan]::FromDays(365 * $ValidityYears).Ticks) * -1
        $attrs['pKIExpirationPeriod'] = [byte[]]([BitConverter]::GetBytes($ticks))
    }
    if ($LimitLeafValidity -and $Source -notin @('OCSPResponseSigning', 'KeyRecoveryAgent')) {
        $limit = -[TimeSpan]::FromDays(365).Ticks
        if (-not $attrs.ContainsKey('pKIExpirationPeriod') -or
            [BitConverter]::ToInt64([byte[]]$attrs['pKIExpirationPeriod'], 0) -lt $limit) {
            $attrs['pKIExpirationPeriod'] = [BitConverter]::GetBytes([long]$limit)
        }
    }
    if ($DomainController) {
        $nameFlag = if ($attrs.ContainsKey('msPKI-Certificate-Name-Flag')) { [int]$attrs['msPKI-Certificate-Name-Flag'] } else { 0 }
        $attrs['msPKI-Certificate-Name-Flag'] = [int]($nameFlag -bor $dnsAsCn)
        $supList = New-Object 'System.Collections.Generic.List[string]'
        if ($attrs.ContainsKey('msPKI-Supersede-Templates')) {
            foreach ($existingSup in @($attrs['msPKI-Supersede-Templates'])) {
                $s = [string]$existingSup
                if (-not $supList.Contains($s)) { $supList.Add($s) }
            }
        }
        foreach ($sup in @('DomainController', 'DomainControllerAuthentication', 'KerberosAuthentication')) {
            if (-not $supList.Contains($sup)) { $supList.Add($sup) }
        }
        $attrs['msPKI-Supersede-Templates'] = $supList.ToArray()
    }

    $copy = $container.Children.Add('CN=' + $NewName, 'pKICertificateTemplate')
    foreach ($key in $attrs.Keys) {
        $val = $attrs[$key]
        if ($null -eq $val) { continue }
        if ($val -is [byte[]]) {
            $copy.Properties[$key].Value = [byte[]]$val
        } elseif ($val -is [System.Array]) {
            foreach ($item in $val) { $copy.Properties[$key].Add($item) | Out-Null }
        } else {
            $copy.Properties[$key].Value = $val
        }
    }
    try {
        $copy.CommitChanges()
    } catch {
        $inner = $_.Exception.InnerException
        $ext = if ($null -ne $inner -and $inner.PSObject.Properties['ExtendedErrorMessage']) { " Extended: $($inner.ExtendedErrorMessage)" } else { '' }
        $dump = ($attrs.Keys | Sort-Object | ForEach-Object { "$_=$($attrs[$_].GetType().Name)" }) -join ', '
        throw "Failed to commit template '$NewName' (copied from '$Source'): $($_.Exception.Message)$ext Attributes: $dump"
    }
    # Copy only the DACL (Access) from the source template after creation so Autoenroll (a05b8cc2-17bc-4802-a710-e7c15ab866a2)
    # is preserved without attempting to write Owner/SACL during initial object creation.
    try {
        $copy.psbase.Options.SecurityMasks = [System.DirectoryServices.SecurityMasks]::Dacl
        $copy.psbase.ObjectSecurity.SetSecurityDescriptorBinaryForm(
            $sourceEntry.psbase.ObjectSecurity.GetSecurityDescriptorBinaryForm(),
            [System.Security.AccessControl.AccessControlSections]::Access)
        $copy.psbase.CommitChanges()
    } catch {
        $inner = $_.Exception.InnerException
        $ext = if ($null -ne $inner -and $inner.PSObject.Properties['ExtendedErrorMessage']) { " Extended: $($inner.ExtendedErrorMessage)" } else { '' }
        throw "Created template '$NewName' but failed to copy source DACL from '$Source': $($_.Exception.Message)$ext"
    }
    $copy.Close()
    $sourceEntry.Close()
    Write-Host "Created $NewName from $Source."
}

function Grant-LabTemplateRight([string] $Template, [string] $Account, [Guid[]] $Rights) {
    $broad = $Account -match '(^|\\)(Domain Users|Authenticated Users)$'
    if ($broad -and ($Template -eq $WebTemplate -or $Template -eq $WebApprovalTemplate)) {
        throw "Refusing to continue. $Account is not granted Enroll on $Template. A web template that lets the enrollee supply the subject stays limited to administrators. Nothing else was changed."
    }
    # Adding the same rule twice changes nothing.
    $sid = (New-Object System.Security.Principal.NTAccount($Account)).Translate([System.Security.Principal.SecurityIdentifier])
    $entry = New-Object System.DirectoryServices.DirectoryEntry((Get-LabTemplatePath $Template))
    $entry.psbase.Options.SecurityMasks = [System.DirectoryServices.SecurityMasks]::Dacl
    $rules = $entry.psbase.ObjectSecurity
    foreach ($right in $Rights) {
        $rules.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($sid, 'ExtendedRight', 'Allow', $right)))
    }
    $entry.psbase.ObjectSecurity = $rules
    $entry.psbase.CommitChanges()
    $entry.Close()
}

function Publish-LabTemplate([string] $Name) {
    # certutil lists one template per line as "Name: Display name -- ...". Match the whole name, so
    # "Web Server" is not taken for "Web Server Approval".
    $listed = & certutil.exe -CATemplates 2>&1 | Out-String
    if ($listed -match ('(?m)^' + [regex]::Escape($Name) + ':')) {
        Write-Host "$Name is already published."
        return
    }
    & certutil.exe -SetCATemplates "+$Name" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "certutil could not publish $Name (exit $LASTEXITCODE)."
    }
    Write-Host "Published $Name."
}

$computer = $env:COMPUTERNAME
Write-Host "LAB ONLY. This duplicates certificate templates on $computer and then enables auto-enrollment."
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$csp = 'Microsoft RSA SChannel Cryptographic Provider'
$software = 'Microsoft Software Key Storage Provider'
$smartCard = 'Microsoft Smart Card Key Storage Provider'
Copy-LabTemplate -Source 'KerberosAuthentication' -NewName $KerberosTemplate -KeySize 3072 -Provider $csp -UseCng $false -DomainController $true
Copy-LabTemplate -Source 'SmartcardLogon' -NewName $SmartcardTemplate -KeySize 2048 -Provider $smartCard -UseCng $true -DomainController $false
Copy-LabTemplate -Source 'User' -NewName $UserTemplate -KeySize 2048 -Provider $software -UseCng $true -DomainController $false
Copy-LabTemplate -Source 'Machine' -NewName $MachineTemplate -KeySize 2048 -Provider $software -UseCng $true -DomainController $false
Copy-LabTemplate -Source 'WebServer' -NewName $WebTemplate -KeySize 2048 -Provider $software -UseCng $true -DomainController $false
Copy-LabTemplate -Source 'OCSPResponseSigning' -NewName $OcspTemplate -KeySize 2048 -Provider $software -UseCng $true -DomainController $false
if (-not [string]::IsNullOrWhiteSpace($ScepTemplate)) {
    Copy-LabTemplate -Source 'IPSECIntermediateOffline' -NewName $ScepTemplate -KeySize 2048 -Provider $software -UseCng $true -DomainController $false
}
if (-not [string]::IsNullOrWhiteSpace($CodeSigningTemplate)) {
    Copy-LabTemplate -Source 'CodeSigning' -NewName $CodeSigningTemplate -KeySize 2048 -Provider $software -UseCng $true -DomainController $false
}
if (-not [string]::IsNullOrWhiteSpace($SmartcardEnrollGroup)) {
    Grant-LabTemplateRight -Template $SmartcardTemplate -Account $SmartcardEnrollGroup -Rights @($enrollRight)
    Write-Host "$SmartcardEnrollGroup can enroll for $SmartcardTemplate."
}
$enhanced = 'Microsoft Enhanced RSA and AES Cryptographic Provider'
# -EcdsaP384 is the internal web and Remote Desktop key on an ECDSA hierarchy. Other templates stay as they are.
$webKey = 2048
$webAlgorithm = ''
if ($EcdsaP384) { $webKey = 384; $webAlgorithm = 'ECDSA_P384' }
if (-not [string]::IsNullOrWhiteSpace($RdpTemplate)) {
    # Server Authentication and Remote Desktop Authentication.
    Copy-LabTemplate -Source 'Machine' -NewName $RdpTemplate -KeySize $webKey -Provider $software -UseCng $true -DomainController $false `
        -EnrollmentFlags $autoEnrollment -Eku @('1.3.6.1.5.5.7.3.1', '1.3.6.1.4.1.311.54.1.2') -Algorithm $webAlgorithm
    Grant-LabTemplateRight -Template $RdpTemplate -Account $RdpAutoenrollGroup -Rights @($enrollRight, $autoenrollRight)
    Write-Host "$RdpAutoenrollGroup can enroll and autoenroll for $RdpTemplate."
}
if (-not [string]::IsNullOrWhiteSpace($WebApprovalTemplate)) {
    Copy-LabTemplate -Source 'WebServer' -NewName $WebApprovalTemplate -KeySize $webKey -Provider $software -UseCng $true -DomainController $false `
        -EnrollmentFlags $pendAll -Algorithm $webAlgorithm
}
if (-not [string]::IsNullOrWhiteSpace($KraTemplate)) {
    Copy-LabTemplate -Source 'KeyRecoveryAgent' -NewName $KraTemplate -KeySize 2048 -Provider $enhanced -UseCng $false -DomainController $false `
        -EnrollmentFlags $pendAll -ValidityYears 5
}
if (-not [string]::IsNullOrWhiteSpace($SecureEmailTemplate)) {
    # A version 2 template on a cryptographic service provider, with an exchange key the CA can archive.
    Copy-LabTemplate -Source 'User' -NewName $SecureEmailTemplate -KeySize 2048 -Provider $enhanced -UseCng $false -DomainController $false `
        -PrivateKeyFlags $archiveKey -SchemaVersion 2
}
if (-not [string]::IsNullOrWhiteSpace($NpsTemplate)) {
    Copy-LabTemplate -Source 'RASAndIASServer' -NewName $NpsTemplate -KeySize 2048 -Provider $software -UseCng $true -DomainController $false `
        -EnrollmentFlags $autoEnrollment
}

Publish-LabTemplate $KerberosTemplate
Publish-LabTemplate $SmartcardTemplate
Publish-LabTemplate $UserTemplate
Publish-LabTemplate $MachineTemplate
Publish-LabTemplate $WebTemplate
Publish-LabTemplate $OcspTemplate
if (-not [string]::IsNullOrWhiteSpace($ScepTemplate)) {
    Publish-LabTemplate $ScepTemplate
}
if (-not [string]::IsNullOrWhiteSpace($CodeSigningTemplate)) {
    Publish-LabTemplate $CodeSigningTemplate
}
foreach ($optional in @($RdpTemplate, $WebApprovalTemplate, $KraTemplate, $SecureEmailTemplate, $NpsTemplate)) {
    if (-not [string]::IsNullOrWhiteSpace($optional)) {
        Publish-LabTemplate $optional
    }
}

# The policy comes after the Kerberos duplicate is published. AEPolicy 7 renews expired certificates,
# updates pending certificates, removes revoked certificates, and updates certificates that use templates.
foreach ($featureName in @('GPMC', 'RSAT-AD-PowerShell')) {
    $feature = Get-WindowsFeature -Name $featureName
    if (-not $feature.Installed) {
        $added = Install-WindowsFeature -Name $featureName
        if ([string]$added.RestartNeeded -eq 'Yes') {
            throw 'Group Policy or Active Directory tools need a reboot before the auto-enrollment policy can be created. Reboot this lab machine yourself, then run this script again. The templates are already published. This script did not restart the computer.'
        }
    }
}
Import-Module ActiveDirectory
Import-Module GroupPolicy
$domain = Get-ADDomain
$gpo = Get-GPO -Name $gpoName -ErrorAction SilentlyContinue
if ($null -eq $gpo) {
    $gpo = New-GPO -Name $gpoName -Comment 'Lab only. Certificate auto-enrollment, after the lab templates are published.'
}
Set-GPRegistryValue -Name $gpoName -Key 'HKLM\SOFTWARE\Policies\Microsoft\Cryptography\AutoEnrollment' -ValueName 'AEPolicy' -Type DWord -Value 7 | Out-Null
Set-GPRegistryValue -Name $gpoName -Key 'HKLM\SOFTWARE\Policies\Microsoft\Cryptography\AutoEnrollment' -ValueName 'OfflineExpirationPercent' -Type DWord -Value 10 | Out-Null
Set-GPRegistryValue -Name $gpoName -Key 'HKLM\SOFTWARE\Policies\Microsoft\Cryptography\AutoEnrollment' -ValueName 'OfflineExpirationStoreNames' -Type String -Value 'MY' | Out-Null
$linked = @()
$inheritance = Get-GPInheritance -Target $domain.DistinguishedName
if ($null -ne $inheritance.GpoLinks) {
    $linked = @($inheritance.GpoLinks | ForEach-Object { $_.DisplayName })
}
if ($linked -notcontains $gpoName) {
    New-GPLink -Name $gpoName -Target $domain.DistinguishedName -LinkEnabled Yes | Out-Null
}
$container.Close()
Write-Host "GPO '$gpoName' is linked to $($domain.DNSRoot). On a domain controller, run: gpupdate /force"
Write-Host 'This script did not restart the computer.'
