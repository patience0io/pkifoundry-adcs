<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It creates a TPM virtual smart card on this lab
computer and enrolls the test user for the lab Smartcard Logon template, so you can sign in with a
smart card and a PIN without a card reader.

1. The VM needs a virtual TPM. On the Hyper-V host, with the VM turned off:

   Set-VMKeyProtector -VMName LAB-CL01 -NewLocalKeyProtector
   Enable-VMTPM -VMName LAB-CL01

   The VM lines PKI Foundry for AD CS shows already do this for the machines that run this script.
2. Save this file in D:\PkiFoundry on that computer, after it is joined to the lab domain and the
   lab templates are published. Compare the file hash with the one PKI Foundry for AD CS shows:

   Get-FileHash D:\PkiFoundry\New-LabVirtualSmartCard.ps1 -Algorithm SHA256

3. In an elevated Windows PowerShell session, create the card. You type the PIN twice; it is not stored:

   Set-Location D:\PkiFoundry
   .\New-LabVirtualSmartCard.ps1 -Lab -Create -CardName "P0 Lab - Virtual Smart Card"

   The PIN needs at least eight characters.

4. Sign in as the test user, open Windows PowerShell normally (not elevated), and enroll. Windows asks
   for the card PIN:

   Set-Location D:\PkiFoundry
   .\New-LabVirtualSmartCard.ps1 -Lab -Enroll -TemplateName "P0 Lab - Smartcard Logon"

5. Sign out. On the sign-in screen choose the smart card, type the PIN, then run klist to see the
   Kerberos tickets that sign-in got. Remove the card later with -Remove.
#>
#Requires -Version 5.1
<#
.SYNOPSIS
  Create a TPM virtual smart card and enroll for the lab Smartcard Logon template. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  -Create runs tpmvscmgr.exe create with /pin prompt, /adminkey random and /generate. The PIN is typed
  at the tpmvscmgr prompt, needs at least eight characters, and is not stored. The admin key is random, so a forgotten PIN means you
  remove the card and create another one; that is acceptable for a lab card and not for production.
  It needs an elevated session and a TPM that Windows reports as present and ready.

  -Enroll runs certreq -enroll -user for -TemplateName in the signed-in user's session. The template
  requests the Microsoft Smart Card Key Storage Provider, so the key is created on the virtual smart
  card and Windows asks for the PIN. Run it as the test user, not elevated, so the certificate lands
  in that user's store. It then shows the new certificate and its provider. If certreq cannot use the
  card, enroll from certmgr.msc instead: Personal, All Tasks, Request New Certificate, the template.

  Microsoft's virtual smart card documentation encourages customers to move to Windows Hello for
  Business or FIDO2. This lab uses a virtual smart card because it tests smart card logon and the
  certificate chain behind it without a reader.

  -Remove runs tpmvscmgr.exe destroy for -InstanceId. Without -InstanceId it lists the virtual smart
  card readers so you can choose one.

  Smart card logon also needs the issuing CA in NTAuth (an enterprise CA publishes itself there), a
  domain controller certificate with KDC Authentication (the lab Kerberos template), and a CRL that
  both the client and the domain controller can fetch. This script checks none of those; the lab
  steps before it build them.
#>
[CmdletBinding(DefaultParameterSetName = 'Create')]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true, ParameterSetName = 'Create')]
    [switch] $Create,

    [Parameter(ParameterSetName = 'Create')]
    [ValidateLength(1, 64)]
    [string] $CardName = 'Lab VSC',

    [Parameter(ParameterSetName = 'Create')]
    [switch] $AnotherCard,

    [Parameter(Mandatory = $true, ParameterSetName = 'Enroll')]
    [switch] $Enroll,

    [Parameter(Mandatory = $true, ParameterSetName = 'Enroll')]
    [ValidateLength(1, 64)]
    [string] $TemplateName,

    [Parameter(Mandatory = $true, ParameterSetName = 'Remove')]
    [switch] $Remove,

    [Parameter(ParameterSetName = 'Remove')]
    [string] $InstanceId
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

# Smart Card Logon EKU.
$smartCardLogon = '1.3.6.1.4.1.311.20.2.2'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

function Test-Elevated {
    $principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-LabVirtualCard {
    # tpmvscmgr creates each card as a reader with an instance ID like ROOT\SMARTCARDREADER\0000.
    @(Get-PnpDevice -PresentOnly -ErrorAction SilentlyContinue |
        Where-Object { [string]$_.InstanceId -like 'ROOT\SMARTCARDREADER\*' })
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab computer.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
$tool = Join-Path $env:SystemRoot 'System32\tpmvscmgr.exe'

if ($PSCmdlet.ParameterSetName -eq 'Create') {
    if (-not (Test-Elevated)) {
        Refuse 'Creating a virtual smart card needs an elevated Windows PowerShell session.'
    }
    if (-not (Test-Path $tool)) {
        Refuse "$tool was not found. This Windows edition has no TPM virtual smart card tool."
    }
    $tpm = Get-Tpm
    if (-not $tpm.TpmPresent -or -not $tpm.TpmReady) {
        Refuse ("Windows reports no TPM that is present and ready (present: $($tpm.TpmPresent), ready: $($tpm.TpmReady)). " +
            "Turn off the VM, then on the Hyper-V host run Set-VMKeyProtector -VMName $($computer.Name) -NewLocalKeyProtector and Enable-VMTPM -VMName $($computer.Name).")
    }
    $existing = Get-LabVirtualCard
    if ($existing.Count -gt 0 -and -not $AnotherCard) {
        Write-Host 'This computer already has a virtual smart card reader:'
        $existing | ForEach-Object { Write-Host "  $($_.FriendlyName)  $($_.InstanceId)" }
        Write-Host 'Nothing was created. Use that card, pass -AnotherCard to create a second one, or remove one with -Remove.'
        return
    }

    Write-Host "LAB ONLY. This creates the TPM virtual smart card '$CardName' on $($computer.Name)."
    Write-Host 'tpmvscmgr asks for the PIN twice. The admin key is random and is not shown. PKI Foundry for AD CS is not running this script.'
    $confirm = Read-Host 'Type CONFIRM to continue'
    if ($confirm.Trim() -ine 'CONFIRM') {
        throw 'Confirmation did not match. Nothing was changed.'
    }
    & $tool create /name "$CardName" /pin prompt /adminkey random /generate
    if ($LASTEXITCODE -ne 0) {
        throw "tpmvscmgr could not create the card (exit $LASTEXITCODE)."
    }
    Write-Host 'Created. Now sign in as the test user and run this script with -Enroll, not elevated.'
    return
}

if ($PSCmdlet.ParameterSetName -eq 'Remove') {
    if (-not (Test-Elevated)) {
        Refuse 'Removing a virtual smart card needs an elevated Windows PowerShell session.'
    }
    $cards = Get-LabVirtualCard
    if ([string]::IsNullOrWhiteSpace($InstanceId)) {
        if ($cards.Count -eq 0) {
            Write-Host 'No virtual smart card reader was found. Nothing was changed.'
            return
        }
        Write-Host 'Virtual smart card readers on this computer. Pass one InstanceId with -InstanceId:'
        $cards | ForEach-Object { Write-Host "  $($_.FriendlyName)  $($_.InstanceId)" }
        return
    }
    if (@($cards | Where-Object { $_.InstanceId -eq $InstanceId }).Count -eq 0) {
        Refuse "$InstanceId is not a virtual smart card reader on this computer."
    }
    $confirm = Read-Host "Type REMOVE to delete the card at $InstanceId and every key on it"
    if ($confirm -cne 'REMOVE') {
        throw 'The confirmation did not match. Nothing was changed.'
    }
    & $tool destroy /instance $InstanceId
    if ($LASTEXITCODE -ne 0) {
        throw "tpmvscmgr could not remove the card (exit $LASTEXITCODE)."
    }
    Write-Host "Removed $InstanceId."
    return
}

# Enroll, as the test user.
if (Test-Elevated) {
    Refuse 'Enroll in a normal Windows PowerShell window signed in as the test user, so the certificate goes to that user and not to an administrator.'
}
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not domain-joined."
}
if ((Get-LabVirtualCard).Count -eq 0) {
    Refuse 'No virtual smart card reader was found. Create the card first with -Create in an elevated session.'
}

$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
Write-Host "LAB ONLY. This enrolls $user for '$TemplateName' onto the virtual smart card. Windows asks for the card PIN."
$started = Get-Date
& certreq.exe -enroll -user "$TemplateName"
if ($LASTEXITCODE -ne 0) {
    throw "certreq could not enroll for $TemplateName (exit $LASTEXITCODE). Check that the template is published and that this user can enroll, or enroll from certmgr.msc: Personal, All Tasks, Request New Certificate."
}

$issued = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object {
        $_.NotBefore -ge $started.AddMinutes(-10) -and @($_.EnhancedKeyUsageList | Where-Object { $_.ObjectId -eq $smartCardLogon }).Count -gt 0
    } | Sort-Object NotBefore -Descending)
if ($issued.Count -eq 0) {
    throw 'certreq finished, but no new Smart Card Logon certificate is in the current user store.'
}
$certificate = $issued[0]
Write-Host "Issued: $($certificate.Subject), thumbprint $($certificate.Thumbprint), valid until $($certificate.NotAfter)."
$details = & certutil.exe -user -store My $certificate.Thumbprint 2>&1 | Out-String
if ($details -match 'Smart Card') {
    Write-Host 'Its key is on the smart card (Microsoft Smart Card Key Storage Provider).'
}
else {
    Write-Warning 'certutil does not show a smart card provider for this certificate. Check the template Cryptography settings.'
}
Write-Host 'Next: sign out, choose the smart card on the sign-in screen, type the PIN, then run klist.'
