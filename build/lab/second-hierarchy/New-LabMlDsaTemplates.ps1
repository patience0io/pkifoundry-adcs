<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes Active Directory and one extra
hierarchy's enterprise CA: it duplicates that hierarchy's templates and publishes them on this CA only.

1. Save this file in C:\PkiFoundry on that hierarchy's enterprise CA, after that CA is installed
   and its CRL is published.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\New-LabMlDsaTemplates.ps1 -Algorithm SHA256

3. Open Windows PowerShell as an Enterprise Admin and run the command Foundry shows, such as:

   Set-Location C:\PkiFoundry
   .\New-LabMlDsaTemplates.ps1 -Lab -WebTemplate "Lab - Web Server (ML-DSA-44)" -CodeSigningTemplate "Lab - Code Signing (ML-DSA-44)" -LeafMlDsaAlgorithm ML-DSA:44 -OcspTemplate "Lab - OCSP Response Signing (ML-DSA-65)" -OcspMlDsaAlgorithm ML-DSA:65

   A classical extra hierarchy passes -UserTemplate, -MachineTemplate and -WebTemplate instead.

4. Type this computer's name when asked. The script lists what this CA publishes when it finishes.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Duplicate and publish one extra hierarchy's templates on its enterprise CA. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  An extra hierarchy must not publish the lab's sign-in templates. A domain controller that
  auto-enrolls would then be able to get its certificate from this CA. This script does not create
  the auto-enrollment Group Policy and it does not publish a domain controller template.

  For an ML-DSA hierarchy (Microsoft's Pure ML-DSA pilot: ML-DSA-87 root -> ML-DSA-65 issuing CA ->
  ML-DSA-65 OCSP & ML-DSA-44 leaf), -WebTemplate copies Web Server and -CodeSigningTemplate copies Code
  Signing as signature-only pure ML-DSA templates (default ML-DSA:44, NoHash, Microsoft Software KSP).
  When -OcspTemplate is passed, OCSPResponseSigning is duplicated with -OcspMlDsaAlgorithm (default ML-DSA:65)
  for the dedicated PQC Online Responder.

  For a classical hierarchy, -UserTemplate, -MachineTemplate and -WebTemplate copy User, Machine
  and Web Server. The names include the algorithm. The copies keep the inbox Enroll rights.
  -RdpTemplate and -WebApprovalTemplate, passed together, publish Remote Desktop and the approved
  web template on this CA with ECDSA P-384 keys. The RSA hierarchy does not publish those two.

  A template is a forest-wide object. Only this CA publishes the copies, so only this CA issues
  them. The script does not touch the other CAs.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    # Short Hardened lab. Preserve shorter template lifetimes.
    [switch] $LimitLeafValidity,

    [ValidateLength(1, 64)]
    [string] $WebTemplate,

    [ValidateLength(1, 64)]
    [string] $CodeSigningTemplate,

    [ValidateLength(1, 64)]
    [string] $UserTemplate,

    [ValidateLength(1, 64)]
    [string] $MachineTemplate,

    [ValidateLength(1, 64)]
    [string] $RdpTemplate,

    [string] $RdpAutoenrollGroup,

    [ValidateLength(1, 64)]
    [string] $WebApprovalTemplate,

    [ValidateLength(1, 64)]
    [string] $OcspTemplate,

    [ValidateSet('ML-DSA:44', 'ML-DSA:65', 'ML-DSA:87')]
    [string] $LeafMlDsaAlgorithm = 'ML-DSA:44',

    [ValidateSet('', 'ML-DSA:44', 'ML-DSA:65', 'ML-DSA:87')]
    [string] $OcspMlDsaAlgorithm = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# CT_FLAG_USE_LEGACY_PROVIDER. A key storage provider template clears it.
$legacyProvider = 0x100
$software = 'Microsoft Software Key Storage Provider'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an extra lab enterprise CA.'
}

$classical = -not [string]::IsNullOrWhiteSpace($UserTemplate)
if ($classical) {
    if ([string]::IsNullOrWhiteSpace($MachineTemplate) -or [string]::IsNullOrWhiteSpace($WebTemplate)) {
        Refuse 'A classical hierarchy needs -UserTemplate, -MachineTemplate and -WebTemplate.'
    }
}
elseif ([string]::IsNullOrWhiteSpace($WebTemplate) -or [string]::IsNullOrWhiteSpace($CodeSigningTemplate)) {
    Refuse 'An ML-DSA hierarchy needs -WebTemplate and -CodeSigningTemplate.'
}

$groups = @([Security.Principal.WindowsIdentity]::GetCurrent().Groups | ForEach-Object { $_.Value })
if (@($groups | Where-Object { $_ -match '^S-1-5-21-\d+-\d+-\d+-519$' }).Count -eq 0) {
    Refuse 'This session is not a member of Enterprise Admins.'
}

$service = Get-Service -Name CertSvc -ErrorAction SilentlyContinue
if ($null -eq $service -or $service.Status -ne 'Running') {
    Refuse 'Certificate Services is not running on this computer. Install this hierarchy''s enterprise CA first.'
}

Add-Type -AssemblyName System.DirectoryServices
$root = [ADSI]'LDAP://RootDSE'
$configNc = [string]$root.configurationNamingContext
$containerDn = "CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"
$containerPath = "LDAP://$containerDn"
if (-not [System.DirectoryServices.DirectoryEntry]::Exists($containerPath)) {
    Refuse 'The Certificate Templates container was not found.'
}
$container = New-Object System.DirectoryServices.DirectoryEntry($containerPath)
function Get-LabTemplatePath([string] $Name) {
    return "LDAP://CN=$Name,$containerDn"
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

function Copy-LabTemplate([string] $Source, [string] $NewName, [string] $Algorithm, [string[]] $Eku, [int] $EnrollmentFlags) {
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

    if ($LimitLeafValidity -and $Source -notin @('OCSPResponseSigning', 'KeyRecoveryAgent')) {
        $limit = -[TimeSpan]::FromDays(365).Ticks
        if (-not $attrs.ContainsKey('pKIExpirationPeriod') -or
            [BitConverter]::ToInt64([byte[]]$attrs['pKIExpirationPeriod'], 0) -lt $limit) {
            $attrs['pKIExpirationPeriod'] = [BitConverter]::GetBytes([long]$limit)
        }
    }
    $attrs['displayName'] = [string]$NewName
    $attrs['msPKI-Cert-Template-OID'] = [string]$oid
    if ($attrs.ContainsKey('flags')) {
        $attrs['flags'] = [int]([int]$attrs['flags'] -band (-bnot 0x10000))
    }
    $minKeySize = switch ($Algorithm) {
        'ECDSA_P384' { 384 }
        'ECDSA_P521' { 521 }
        'ML-DSA:44'  { 10496 }
        'ML-DSA:65'  { 15616 }
        'ML-DSA:87'  { 20736 }
        default      { 2048 }
    }
    $attrs['msPKI-Minimal-Key-Size'] = [int]$minKeySize
    if (-not [string]::IsNullOrWhiteSpace($Algorithm)) {
        # Per [MS-CRTD] 2.18, CNG algorithms on v3/v4 templates are packed into msPKI-RA-Application-Policies, not a standalone LDAP attribute.
        $bt = [char]96
        $isMlDsa = $Algorithm -like 'ML-DSA:*'
        $hashAlg = switch ($Algorithm) {
            'ECDSA_P384' { 'SHA384' }
            'ECDSA_P521' { 'SHA512' }
            'ML-DSA:44'  { 'NoHash' }
            'ML-DSA:65'  { 'NoHash' }
            'ML-DSA:87'  { 'NoHash' }
            default      { 'SHA256' }
        }
        # ML-DSA is strictly signature-only (no encryption or key encipherment):
        # pKIDefaultKeySpec = 2 (AT_SIGNATURE), pKIKeyUsage = 0x80 (digitalSignature), msPKI-Key-Usage = 2 (NCRYPT_ALLOW_SIGNING_FLAG).
        $cngKeyUsage = if ($isMlDsa) { '2' } else { '16777215' }
        $cngPolicy = "msPKI-Asymmetric-Algorithm${bt}PZPWSTR${bt}${Algorithm}${bt}msPKI-Hash-Algorithm${bt}PZPWSTR${bt}${hashAlg}${bt}msPKI-Key-Usage${bt}DWORD${bt}${cngKeyUsage}${bt}"
        $attrs['msPKI-RA-Application-Policies'] = [string]$cngPolicy
        if ($isMlDsa) {
            $attrs['pKIDefaultKeySpec'] = [int]2
            $attrs['pKIKeyUsage'] = [byte[]]@(0x80)
        }
    }
    if ($EnrollmentFlags -ne 0) {
        $ef = if ($attrs.ContainsKey('msPKI-Enrollment-Flag')) { [int]$attrs['msPKI-Enrollment-Flag'] } else { 0 }
        $attrs['msPKI-Enrollment-Flag'] = [int]($ef -bor $EnrollmentFlags)
    }
    if ($null -ne $Eku -and @($Eku).Count -gt 0) {
        $attrs['pKIExtendedKeyUsage'] = [string[]]$Eku
        $attrs['msPKI-Certificate-Application-Policy'] = [string[]]$Eku
    }
    $pkFlags = if ($attrs.ContainsKey('msPKI-Private-Key-Flag')) { [int]$attrs['msPKI-Private-Key-Flag'] } else { 0 }
    $attrs['msPKI-Private-Key-Flag'] = [int]($pkFlags -band (-bnot $legacyProvider))
    $attrs['pKIDefaultCSPs'] = [string[]]@('1,' + $software)
    $attrs['msPKI-Template-Schema-Version'] = [int]3
    # A copy of a version 1 template has no application policies, so it gets its extended key usages.
    if (-not $attrs.ContainsKey('msPKI-Certificate-Application-Policy') -and $attrs.ContainsKey('pKIExtendedKeyUsage')) {
        $ekus = @($attrs['pKIExtendedKeyUsage'] | ForEach-Object { [string]$_ })
        $attrs['msPKI-Certificate-Application-Policy'] = [string[]]$ekus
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
    if ($Account -match '(^|\\)(Domain Users|Authenticated Users)$' -and ($Template -eq $WebTemplate -or $Template -eq $WebApprovalTemplate)) {
        throw "Refusing to continue. $Account is not granted Enroll on $Template. Nothing else was changed."
    }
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
    $listed = & certutil.exe -CATemplates 2>&1 | Out-String
    if ($listed -match ('(?m)^' + [regex]::Escape($Name) + ':')) {
        Write-Host "$Name is already published on this CA."
        return
    }
    & certutil.exe -SetCATemplates "+$Name" | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "certutil could not publish $Name (exit $LASTEXITCODE)."
    }
    Write-Host "Published $Name on this CA."
}

$computer = $env:COMPUTERNAME
Write-Host "LAB ONLY. This duplicates templates and publishes them on $computer only."
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

if ($classical) {
    Copy-LabTemplate -Source 'User' -NewName $UserTemplate
    Copy-LabTemplate -Source 'Machine' -NewName $MachineTemplate
    Copy-LabTemplate -Source 'WebServer' -NewName $WebTemplate
    Publish-LabTemplate $UserTemplate
    Publish-LabTemplate $MachineTemplate
    Publish-LabTemplate $WebTemplate
    if ([string]::IsNullOrWhiteSpace($WebApprovalTemplate) -and [string]::IsNullOrWhiteSpace($RdpTemplate)) {
        $autoApproval = if ($WebTemplate.Length -le 55) { $WebTemplate + ' Approval' } else { $WebTemplate.Substring(0, 55) + ' Approval' }
        Copy-LabTemplate -Source 'WebServer' -NewName $autoApproval -EnrollmentFlags 2
        Publish-LabTemplate $autoApproval
        Write-Host "$autoApproval waits for a CA manager. $WebTemplate keeps supply-in-request for IIS and CEP and stays limited to administrator Enroll."
    }
    if (-not [string]::IsNullOrWhiteSpace($WebApprovalTemplate)) {
        if ($WebApprovalTemplate -match 'ECDSA') {
            Copy-LabTemplate -Source 'WebServer' -NewName $WebApprovalTemplate -Algorithm 'ECDSA_P384' -EnrollmentFlags 2
        }
        else {
            Copy-LabTemplate -Source 'WebServer' -NewName $WebApprovalTemplate -EnrollmentFlags 2
        }
        Publish-LabTemplate $WebApprovalTemplate
        Write-Host "$WebApprovalTemplate waits for a CA manager. $WebTemplate keeps supply-in-request and stays limited to administrator Enroll."
    }
    if (-not [string]::IsNullOrWhiteSpace($RdpTemplate)) {
        if ([string]::IsNullOrWhiteSpace($RdpAutoenrollGroup)) {
            Refuse 'Pass -RdpAutoenrollGroup with -RdpTemplate.'
        }
        $autoEnrollment = 0x20
        $enrollRight = [Guid]'0e10c968-78fb-11d2-90d4-00c04f79dc55'
        $autoenrollRight = [Guid]'a05b8cc2-17bc-4802-a710-e7c15ab866a2'
        Copy-LabTemplate -Source 'Machine' -NewName $RdpTemplate -Algorithm 'ECDSA_P384' -EnrollmentFlags $autoEnrollment -Eku @('1.3.6.1.5.5.7.3.1', '1.3.6.1.4.1.311.54.1.2')
        Grant-LabTemplateRight -Template $RdpTemplate -Account $RdpAutoenrollGroup -Rights @($enrollRight, $autoenrollRight)
        Publish-LabTemplate $RdpTemplate
        Write-Host "$RdpAutoenrollGroup can enroll and autoenroll for $RdpTemplate."
    }
}
else {
    Copy-LabTemplate -Source 'WebServer' -NewName $WebTemplate -Algorithm $LeafMlDsaAlgorithm
    $mlApproval = if ($WebTemplate.Length -le 55) { $WebTemplate + ' Approval' } else { $WebTemplate.Substring(0, 55) + ' Approval' }
    Copy-LabTemplate -Source 'WebServer' -NewName $mlApproval -Algorithm $LeafMlDsaAlgorithm -EnrollmentFlags 2
    Copy-LabTemplate -Source 'CodeSigning' -NewName $CodeSigningTemplate -Algorithm $LeafMlDsaAlgorithm
    Publish-LabTemplate $WebTemplate
    Publish-LabTemplate $mlApproval
    Publish-LabTemplate $CodeSigningTemplate
    Write-Host "$mlApproval waits for a CA manager. $WebTemplate keeps supply-in-request and stays limited to administrator Enroll."
    Write-Host "Published pure ML-DSA leaf templates ($LeafMlDsaAlgorithm, signature-only) on this CA."
    if (-not [string]::IsNullOrWhiteSpace($OcspTemplate)) {
        $ocspAlg = if ([string]::IsNullOrWhiteSpace($OcspMlDsaAlgorithm)) { 'ML-DSA:65' } else { $OcspMlDsaAlgorithm }
        Copy-LabTemplate -Source 'OCSPResponseSigning' -NewName $OcspTemplate -Algorithm $ocspAlg
        Publish-LabTemplate $OcspTemplate
        Write-Host "Published ML-DSA OCSP signing template '$OcspTemplate' ($ocspAlg) on this CA."
    }
}
$container.Close()

Write-Host ''
Write-Host 'Templates this CA publishes now:'
& certutil.exe -CATemplates
Write-Host 'Only the templates this command published should be listed. If a template from another CA is, remove it here with: certutil -SetCATemplates -<name>'
