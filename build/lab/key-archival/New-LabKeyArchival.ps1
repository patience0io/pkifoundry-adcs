<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It builds the S/MIME use case in an isolated lab: a
test user with a mail address, a Key Recovery Agent (KRA) certificate, a CA that archives encryption
keys, a Secure Email certificate whose key the CA archives, and a recovery of that key. The lab has
no mail server, so nothing is sent or signed. You see the S/MIME certificate and you get its key back.

1. Run the templates step first with -KraTemplate and -SecureEmailTemplate, and publish the CRL.
2. Save this file in D:\PkiFoundry on each computer named below. Compare the file hash with the one
   PKI Foundry for AD CS shows:

   Get-FileHash D:\PkiFoundry\New-LabKeyArchival.ps1 -Algorithm SHA256

3. Run each mode in this order. PKI Foundry for AD CS shows the full lines for your design.

   On the domain controller, elevated, create the test user. The password is typed and not stored:
     .\New-LabKeyArchival.ps1 -Lab -User -UserName patient0
   On the issuing CA, elevated, signed in as the lab administrator who will hold the KRA key:
     .\New-LabKeyArchival.ps1 -Lab -RequestKra -TemplateName "P0 Lab - Key Recovery Agent" -CAConfig "LAB-ISSCA01.corp.local\P0 Lab Issuing CA"
     .\New-LabKeyArchival.ps1 -Lab -Approve -RequestId 14
     .\New-LabKeyArchival.ps1 -Lab -InstallKra -CAConfig "LAB-ISSCA01.corp.local\P0 Lab Issuing CA" -RequestId 14
   In the Certification Authority console, add the KRA certificate on the Recovery Agents tab (the
   -InstallKra output lists the clicks), then check that the CA uses it:
     .\New-LabKeyArchival.ps1 -Lab -CheckArchival
   On LAB-CL01, signed in as the test user, in a normal (not elevated) Windows PowerShell window:
     .\New-LabKeyArchival.ps1 -Lab -Enroll -TemplateName "P0 Lab - Secure Email"
   On the issuing CA, elevated, as the same administrator:
     .\New-LabKeyArchival.ps1 -Lab -Recover -UserName patient0@corp.local -CAConfig "LAB-ISSCA01.corp.local\P0 Lab Issuing CA"
#>
#Requires -Version 5.1
<#
.SYNOPSIS
  S/MIME with key archival and recovery: test user, KRA, archival, enrollment, recovery. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  The steps follow Microsoft's "Configure key archival and recover private keys" for AD CS. The KRA
  template is a copy of Key Recovery Agent that requires CA manager approval and is not auto-enrolled.
  Keep the KRA certificate long-lived: an archived key can only be recovered with the KRA key it was
  encrypted to. Before a KRA certificate expires, enroll and add its replacement, and keep the old key
  for the keys archived under it. The CA archives only keys requested after archival is turned on.

  -User creates the test user with mail and userPrincipalName set to name@domain, so the Secure
  Email certificate carries the address. The password is typed with Read-Host -AsSecureString.

  -RequestKra creates a key in the current user's store and submits a request to the KRA template.
  The request waits. -Approve issues one request ID on this CA. -InstallKra retrieves the KRA
  certificate into the current user's store and lists the console steps that add it to the CA.
  -CheckArchival reads certutil -CAInfo kracount and kraused and refuses to report success until the
  CA uses at least one KRA certificate.

  -Enroll requests a Secure Email certificate as the signed-in user. The template requires key
  archival, so Windows encrypts the private key to the CA's exchange certificate and the CA keeps it.

  -Recover runs certutil -GetKey for the user, which writes the encrypted recovery blob, then certutil
  -RecoverKey, which decrypts it with the KRA key in your store and writes a PFX. certutil asks for the
  PFX password. Delete the PFX when you have looked at it.
  This script does not restart the computer.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true, ParameterSetName = 'User')]
    [switch] $User,

    [Parameter(Mandatory = $true, ParameterSetName = 'RequestKra')]
    [switch] $RequestKra,

    [Parameter(Mandatory = $true, ParameterSetName = 'Approve')]
    [switch] $Approve,

    [Parameter(Mandatory = $true, ParameterSetName = 'InstallKra')]
    [switch] $InstallKra,

    [Parameter(Mandatory = $true, ParameterSetName = 'CheckArchival')]
    [switch] $CheckArchival,

    [Parameter(Mandatory = $true, ParameterSetName = 'Enroll')]
    [switch] $Enroll,

    [Parameter(Mandatory = $true, ParameterSetName = 'Recover')]
    [switch] $Recover,

    [Parameter(Mandatory = $true, ParameterSetName = 'User')]
    [Parameter(Mandatory = $true, ParameterSetName = 'Recover')]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._@-]*$')]
    [string] $UserName,

    [Parameter(Mandatory = $true, ParameterSetName = 'RequestKra')]
    [Parameter(Mandatory = $true, ParameterSetName = 'Enroll')]
    [ValidateLength(1, 64)]
    [string] $TemplateName,

    [Parameter(Mandatory = $true, ParameterSetName = 'RequestKra')]
    [Parameter(Mandatory = $true, ParameterSetName = 'InstallKra')]
    [Parameter(Mandatory = $true, ParameterSetName = 'Recover')]
    [string] $CAConfig,

    [Parameter(Mandatory = $true, ParameterSetName = 'Approve')]
    [Parameter(Mandatory = $true, ParameterSetName = 'InstallKra')]
    [ValidateRange(1, 2147483647)]
    [int] $RequestId,

    [string] $WorkDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$baseDir = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
$folder = Join-Path $baseDir 'key-archival'
# Secure Email.
$secureEmail = '1.3.6.1.5.5.7.3.4'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

function Confirm-Typed([string] $Prompt, [string] $Expected) {
    $typed = Read-Host 'Type CONFIRM to continue'
    if ($typed.Trim() -ine 'CONFIRM') {
        throw 'Confirmation did not match. Nothing was changed.'
    }
}

function Test-Elevated {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Test-OnCa {
    return $null -ne (Get-Service -Name CertSvc -ErrorAction SilentlyContinue)
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is in an isolated lab.'
}
Write-Host 'LAB ONLY. PKI Foundry for AD CS is not running this script.'

$mode = $PSCmdlet.ParameterSetName
if ($mode -ne 'Enroll' -and -not (Test-Elevated)) {
    Refuse "Run -$mode in an elevated Windows PowerShell window."
}
if ($mode -in @('RequestKra', 'Approve', 'InstallKra', 'CheckArchival', 'Recover') -and -not (Test-OnCa)) {
    Refuse "Run -$mode on the lab issuing CA."
}
New-Item -ItemType Directory -Path $folder -Force | Out-Null

if ($mode -eq 'User') {
    $computer = Get-CimInstance -ClassName Win32_ComputerSystem
    if ($computer.DomainRole -lt 4) {
        Refuse 'Run -User on a lab domain controller.'
    }
    Import-Module ActiveDirectory
    $domain = Get-ADDomain
    $sam = $UserName.Split('@')[0]
    $address = "$sam@$($domain.DNSRoot)"
    $existing = Get-ADUser -Filter "SamAccountName -eq '$sam'" -Properties mail -ErrorAction SilentlyContinue
    if ($null -ne $existing) {
        if ([string]$existing.mail -ne $address) {
            Write-Host "$sam exists with mail '$($existing.mail)'. This sets it to $address."
            Confirm-Typed 'Type the user name again to continue' $sam
            Set-ADUser -Identity $existing -EmailAddress $address
        }
        Write-Host "$sam is ready: mail and sign-in name $address."
        return
    }
    Write-Host "This creates the lab test user $sam with the mail address $address."
    Confirm-Typed 'Type the user name again to continue' $sam
    $password = Read-Host -Prompt "Password for $sam (not stored)" -AsSecureString
    New-ADUser -Name $sam -SamAccountName $sam -UserPrincipalName $address -EmailAddress $address `
        -DisplayName "Lab test user $sam" -AccountPassword $password -Enabled $true | Out-Null
    Write-Host "Created $sam with mail and sign-in name $address. Sign in to LAB-CL01 as $address for -Enroll."
    return
}

if ($mode -eq 'RequestKra') {
    Write-Host "This creates a KRA key for $env:USERDOMAIN\$env:USERNAME and requests '$TemplateName'. The key that recovers archived keys stays in this user's store on this computer."
    Confirm-Typed 'Type the template name again to continue' $TemplateName
    $inf = Join-Path $folder 'kra.inf'
    $lines = @(
        '[Version]',
        'Signature="$Windows NT$"',
        '',
        '[NewRequest]',
        'Subject = "CN=Lab Key Recovery Agent"',
        'KeyLength = 2048',
        'KeySpec = 1',
        'ProviderName = "Microsoft Enhanced RSA and AES Cryptographic Provider"',
        'ProviderType = 24',
        'MachineKeySet = FALSE',
        'Exportable = FALSE',
        'HashAlgorithm = sha256',
        'RequestType = PKCS10',
        '',
        '[RequestAttributes]',
        "CertificateTemplate = ""$TemplateName"""
    )
    Set-Content -Path $inf -Value $lines -Encoding ASCII
    $req = Join-Path $folder 'kra.req'
    & certreq.exe -new -q -f -user $inf $req | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "certreq could not create the request (exit $LASTEXITCODE)."
    }
    $answer = & certreq.exe -submit -q -config $CAConfig $req (Join-Path $folder 'kra.cer') 2>&1 | Out-String
    Write-Host $answer
    if ($answer -notmatch 'RequestId:\s*"?(\d+)') {
        throw 'certreq did not report a request ID. Check the template name and that your account can enroll for it.'
    }
    $id = $Matches[1]
    Write-Host "KRA request $id is waiting. Approve it with -Approve -RequestId $id, then run -InstallKra -RequestId $id."
    return
}

if ($mode -eq 'Approve') {
    Write-Host "Request $RequestId on this CA:"
    & certutil.exe -view -restrict "RequestId=$RequestId" -out 'RequestID,RequesterName,CommonName,DispositionMessage,CertificateTemplate' | Write-Host
    Confirm-Typed 'Type the request ID again to approve it' ([string]$RequestId)
    & certutil.exe -resubmit $RequestId
    if ($LASTEXITCODE -ne 0) {
        throw "certutil could not approve request $RequestId (exit $LASTEXITCODE). You need Issue and Manage Certificates on this CA."
    }
    Write-Host "Approved request $RequestId."
    return
}

if ($mode -eq 'InstallKra') {
    $cer = Join-Path $folder 'kra.cer'
    $answer = & certreq.exe -retrieve -q -f -config $CAConfig $RequestId $cer 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $cer)) {
        Write-Host $answer
        throw "Request $RequestId is not issued yet. Approve it first."
    }
    & certreq.exe -accept -q -user $cer | Out-Null
    if ($LASTEXITCODE -ne 0) {
        throw "certreq could not install the KRA certificate (exit $LASTEXITCODE). Run -InstallKra as the user who ran -RequestKra."
    }
    $kra = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cer)
    Write-Host "Installed the KRA certificate $($kra.Thumbprint), valid until $($kra.NotAfter), with its key, for $env:USERNAME."
    Write-Host 'The CA caps every certificate at its ValidityPeriod setting and its own certificate, so the date can be earlier than the template asks for.'
    Write-Host ''
    Write-Host 'Now add it to the CA. In the Certification Authority console (certsrv.msc):'
    Write-Host '  1. Right-click the CA, choose Properties, and open the Recovery Agents tab.'
    Write-Host '  2. Choose "Archive the key". Leave "Number of recovery agents to use" at 1.'
    Write-Host "  3. Choose Add, and pick the certificate with thumbprint $($kra.Thumbprint)."
    Write-Host '  4. Choose OK, and let the console restart Active Directory Certificate Services.'
    Write-Host 'Then run -CheckArchival.'
    return
}

if ($mode -eq 'CheckArchival') {
    $count = & certutil.exe -CAInfo kracount 2>&1 | Out-String
    $used = & certutil.exe -CAInfo kraused 2>&1 | Out-String
    Write-Host $count
    Write-Host $used
    $usedValue = 0
    if ($used -match 'KRA cert used count:\s*(\d+)') { $usedValue = [int]$Matches[1] }
    elseif ($used -match ':\s*(\d+)\s') { $usedValue = [int]$Matches[1] }
    if ($usedValue -lt 1) {
        Write-Warning 'The CA does not use a KRA certificate yet, so it archives no keys. Add it on the Recovery Agents tab and restart Certificate Services.'
        return
    }
    & certutil.exe -CAInfo kra | Write-Host
    Write-Host 'The CA archives keys for templates that require it. Enroll the test user now. Keys from earlier requests are not archived.'
    return
}

if ($mode -eq 'Enroll') {
    if (Test-Elevated) {
        Refuse 'Enroll in a normal Windows PowerShell window signed in as the test user, so the certificate and the archived key belong to that user.'
    }
    $who = [Security.Principal.WindowsIdentity]::GetCurrent().Name
    Write-Host "Requesting '$TemplateName' for $who. Windows encrypts the private key to the CA, which keeps it for the KRA."
    $result = Get-Certificate -Url ldap: -Template $TemplateName -CertStoreLocation Cert:\CurrentUser\My
    if ($result.Status -ne 'Issued') {
        throw "The request is $($result.Status), not issued. Check that the template is published, that the user has a mail address, and that the CA has a KRA."
    }
    $certificate = $result.Certificate
    $ekus = @($certificate.EnhancedKeyUsageList | ForEach-Object { $_.ObjectId })
    $san = $certificate.Extensions | Where-Object { $_.Oid.Value -eq '2.5.29.17' } | ForEach-Object { $_.Format($false) }
    Write-Host "Issued: $($certificate.Subject), serial $($certificate.SerialNumber), valid until $($certificate.NotAfter)."
    Write-Host "Alternative name: $san"
    if ($ekus -contains $secureEmail) {
        Write-Host 'It has Secure Email, so a mail client could sign and encrypt with it.'
    }
    else {
        Write-Warning 'It does not have Secure Email. Check the template the lab published.'
    }
    Write-Host "Write down the serial number. On the CA, run -Recover -UserName $($who.Split('\')[-1]) to get the key back."
    return
}

# Recover.
Write-Host "This writes the encrypted recovery blob for $UserName, then decrypts it with your KRA key into a PFX in $folder."
Confirm-Typed 'Type the user name again to continue' $UserName
$safe = ($UserName -replace '[^A-Za-z0-9._-]', '_')
$blob = Join-Path $folder "$safe.rec"
$pfx = Join-Path $folder "$safe.pfx"
& certutil.exe -config $CAConfig -GetKey $UserName $blob
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $blob)) {
    throw "certutil found no archived key for $UserName (exit $LASTEXITCODE). The CA archives only keys requested after archival was turned on."
}
Write-Host 'certutil asks for a password to protect the PFX. It is not stored.'
& certutil.exe -RecoverKey $blob $pfx
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $pfx)) {
    throw "certutil could not recover the key (exit $LASTEXITCODE). Run -Recover as the user who holds the KRA key."
}
Write-Host "Recovered $pfx. certutil -dump asks for the password again and shows the certificate and its private key:"
& certutil.exe -dump $pfx
Write-Host "Delete $pfx when you are done. It holds the test user's private key."
