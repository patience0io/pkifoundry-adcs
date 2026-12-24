<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do.
Use this script on a classical (RSA or ECDSA) lab CA when you chose software-then-hardware
(Hardware-Protected in Memory) key protection. Parallel ML-DSA CAs stay on
Microsoft Software Key Storage Provider (or a PQC-capable HSM KSP) because Windows
TPM and PIV smart card providers currently support RSA and ECDSA only.

1. Save this file in C:\PkiFoundry on your classical lab CA (Offline Root or
   Enterprise Issuing CA) after the CA is installed.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\Protect-LabCaKeyInHardware.ps1 -Algorithm SHA256

3. Open Windows PowerShell as an administrator and run one of the two supported paths:

   Path A - Ceremony Archive + Smart Card / TPM Virtual Smart Card (-repairstore):
   (Mint in software -> archive ceremony backup offline -> bind to hardware KSP ->
    verify CertSvc signs a fresh CRL -> purge the software key container)

   Set-Location C:\PkiFoundry
   .\Protect-LabCaKeyInHardware.ps1 -Lab -Mode SmartCardRepairStore -ArchiveFolder C:\PkiFoundry\ceremony-backup

   Path B - Native Hyper-V vTPM Check (for disposable online Enterprise Issuing CAs):
   (Verifies vTPM and Microsoft Platform Crypto Provider readiness for in-situ key
    generation where DR relies on Offline Root re-issuance instead of PFX backup)

   Set-Location C:\PkiFoundry
   .\Protect-LabCaKeyInHardware.ps1 -Lab -Mode NativeVtpmVerify

4. This script does not store passwords, download software, or restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Bind a classical lab CA private key into hardware protection (software-then-hardware) or verify
  native Hyper-V vTPM readiness for disposable online Issuing CAs. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS writes this script into the lab folder so you can review it before
  running it. PKI Foundry for AD CS never executes it automatically.

  Two distinct private-key risks motivate this workflow:
    Risk 1 (On-Host Signing Abuse): An HSM or vTPM alone does not stop a host admin on an
      online Issuing CA (or an unchecked lone admin on an Offline Root) from invoking the
      key to forge certificates. Tier 0 isolation, jump hosts, role separation, auditing,
      and witnessed ceremonies defend against Risk 1.
    Risk 2 (Off-Host Key Exfiltration): Stealing a software private key off the VM lets an
      attacker mint certificates off-box with zero CA audit logs. Moving the CA key into a
      non-exportable hardware KSP (TPM Virtual Smart Card, YubiKey PIV, or native vTPM)
      and purging the software key container blocks live RAM/VHDX key exfiltration.

  Windows CNG technical boundary:
    - Microsoft Platform Crypto Provider (TPM KSP) rejects standard certutil -importpfx
      with 0x80090029 (NTE_NOT_SUPPORTED) because it enforces in-situ key generation.
    - Microsoft Smart Card Key Storage Provider (TPM Virtual Smart Card via tpmvscmgr or
      physical YubiKey PIV) natively supports importing an archived ceremony key, binding
      via certutil -repairstore my <Thumbprint>, updating CertSvc CSP registry, and
      purging the original software key container.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [ValidateSet('SmartCardRepairStore', 'NativeVtpmVerify')]
    [string] $Mode,

    [string] $ArchiveFolder = '',

    [string] $TargetProvider = 'Microsoft Smart Card Key Storage Provider',

    [switch] $CreateVirtualSmartCard
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine. Nothing was changed.'
}

function Invoke-CertUtil {
    param([string[]] $Arguments)
    $out = & certutil.exe @Arguments 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw "certutil $($Arguments -join ' ') failed (exit $LASTEXITCODE):`n$out"
    }
    return $out
}

function Get-LocalCaInfo {
    $cfgRoot = 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration'
    if (-not (Test-Path $cfgRoot)) {
        throw 'AD CS (CertSvc) configuration registry key was not found on this machine. Install the CA first.'
    }
    $active = (Get-ItemProperty -Path $cfgRoot -Name 'Active' -ErrorAction Stop).Active
    if ([string]::IsNullOrWhiteSpace($active)) {
        throw 'No active CA name was found under CertSvc\Configuration.'
    }
    $caPath = Join-Path $cfgRoot $active
    $cspPath = Join-Path $caPath 'CSP'
    $cspProps = Get-ItemProperty -Path $cspPath -ErrorAction Stop
    $caCerts = @(Get-ChildItem -Path 'Cert:\LocalMachine\My' | Where-Object {
        $_.Subject -like "*CN=$active*" -and $_.HasPrivateKey
    } | Sort-Object NotBefore -Descending)

    if ($caCerts.Count -eq 0) {
        throw "Could not find the active CA certificate for '$active' in Cert:\LocalMachine\My."
    }
    $cert = $caCerts[0]
    $oid = $cert.PublicKey.Oid.FriendlyName
    $oidValue = $cert.PublicKey.Oid.Value
    $isMlDsa = ($oid -like '*ML-DSA*') -or ($oidValue -like '2.16.840.1.101.3.4.3.1*')

    return [pscustomobject]@{
        CaName      = $active
        CaRegPath   = $caPath
        CspRegPath  = $cspPath
        CurrentKsp  = [string] $cspProps.Provider
        HashAlg     = [string] $cspProps.CNGHashAlgorithm
        Cert        = $cert
        Thumbprint  = $cert.Thumbprint
        KeyOidName  = $oid
        IsMlDsa     = $isMlDsa
    }
}

Write-Host "LAB ONLY. PKI Foundry for AD CS is not running this script."
Write-Host "Host: $env:COMPUTERNAME | Mode: $Mode"

if ($Mode -eq 'NativeVtpmVerify') {
    Write-Host ''
    Write-Host 'Path B checks whether this VM is ready for native Hyper-V vTPM (Microsoft Platform Crypto Provider)'
    Write-Host 'in-situ key generation for disposable online Enterprise Issuing CAs.'
    $confirm = Read-Host 'Type CONFIRM to continue'
    if ($confirm.Trim() -ine 'CONFIRM') {
        throw 'Confirmation did not match. Nothing was changed.'
    }

    $tpmCmd = Get-Command -Name Get-Tpm -ErrorAction SilentlyContinue
    if ($null -eq $tpmCmd) {
        throw 'Get-Tpm cmdlet is not available on this OS. Enable the Hyper-V vTPM in VM Settings -> Security first.'
    }
    $tpm = Get-Tpm
    Write-Host ("  TPM Present : {0}" -f $tpm.TpmPresent)
    Write-Host ("  TPM Ready   : {0}" -f $tpm.TpmReady)
    if (-not $tpm.TpmPresent -or -not $tpm.TpmReady) {
        throw 'Hyper-V vTPM is not present or ready. Enable Trusted Platform Module under Hyper-V VM Settings -> Security, reboot, and re-run.'
    }

    $csplist = Invoke-CertUtil -Arguments @('-csplist')
    if ($csplist -notlike '*Microsoft Platform Crypto Provider*') {
        throw 'certutil -csplist did not list Microsoft Platform Crypto Provider.'
    }

    Write-Host ''
    Write-Host 'OK: Hyper-V vTPM and Microsoft Platform Crypto Provider are ready.'
    Write-Host 'Technical note: Microsoft Platform Crypto Provider rejects certutil -importpfx (0x80090029 NTE_NOT_SUPPORTED)'
    Write-Host 'because it enforces in-situ generation. Use this provider for disposable online Enterprise Issuing CAs'
    Write-Host 'where DR relies on Offline Root re-issuance instead of PFX private key backups:'
    Write-Host ''
    Write-Host '  - For a new Issuing CA install, pass: -KeyStorageProvider "Microsoft Platform Crypto Provider"'
    Write-Host '  - For an existing classical Issuing CA, renew the CA certificate with a new key pair on'
    Write-Host '    Microsoft Platform Crypto Provider (and revoke/retire the old software-key Issuing CA when ready).'
    Write-Host '  - Parallel ML-DSA CAs must remain on Microsoft Software Key Storage Provider (or a PQC-capable HSM KSP).'
    Write-Host 'This script did not change any CA configuration or restart the computer.'
    exit 0
}

# =============================================================================
# Path A: SmartCardRepairStore (Software Ceremony Archive -> Hardware KSP -> Purge)
# =============================================================================
$ca = Get-LocalCaInfo
Write-Host ("Detected CA       : {0}" -f $ca.CaName)
Write-Host ("Thumbprint        : {0}" -f $ca.Thumbprint)
Write-Host ("Current KSP       : {0}" -f $ca.CurrentKsp)
Write-Host ("Public Key OID    : {0}" -f $ca.KeyOidName)
Write-Host ("Target Hardware   : {0}" -f $TargetProvider)

if ($ca.IsMlDsa) {
    throw "Refusing to continue. CA '$($ca.CaName)' uses ML-DSA ($($ca.KeyOidName)). Windows Smart Card / TPM KSPs support RSA and ECDSA only; keep ML-DSA on Microsoft Software Key Storage Provider or a PQC-capable HSM KSP. Nothing was changed."
}

$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$csplist = Invoke-CertUtil -Arguments @('-csplist')
if ($csplist -notlike ('*' + $TargetProvider + '*')) {
    throw "Refusing to continue. certutil -csplist does not list '$TargetProvider'. Nothing was changed."
}

# Step 1: Record current software key container name BEFORE rebinding so we can safely purge it afterward
$storeDump = Invoke-CertUtil -Arguments @('-store', 'my', $ca.Thumbprint)
$oldContainer = ''
foreach ($line in ($storeDump -split "`r?`n")) {
    if ($line -match 'Key Container\s*=\s*(.+)$') {
        $oldContainer = $Matches[1].Trim()
        break
    }
}
Write-Host ("Current key container : {0}" -f $(if ($oldContainer) { $oldContainer } else { '(not parsed)' }))

# Step 2: Ceremony backup (interactive password prompt at console; never stored in script)
if ([string]::IsNullOrWhiteSpace($ArchiveFolder)) { $ArchiveFolder = Join-Path (Get-Location).ProviderPath 'ceremony-backup' }
if (-not (Test-Path $ArchiveFolder)) {
    New-Item -ItemType Directory -Path $ArchiveFolder -Force | Out-Null
}
Write-Host ''
Write-Host "Step 1 of 4 - Archive the software CA key to '$ArchiveFolder' (type your ceremony backup password at the prompt)."
Write-Host 'IMPORTANT: Move this ceremony backup off the VM to sealed offline custody storage after binding completes.'
& certutil.exe -backupKey $ArchiveFolder
if ($LASTEXITCODE -ne 0) {
    throw "certutil -backupKey failed (exit $LASTEXITCODE). Nothing was rebound."
}

# Step 3: Optional TPM Virtual Smart Card creation
if ($CreateVirtualSmartCard) {
    $vscExe = Get-Command -Name tpmvscmgr.exe -ErrorAction SilentlyContinue
    if ($null -eq $vscExe) {
        throw 'tpmvscmgr.exe was not found on this host. Ensure a Hyper-V vTPM is enabled.'
    }
    Write-Host ''
    Write-Host 'Step 2 of 4 - Creating TPM Virtual Smart Card (you will be prompted interactively for the smart card PIN)...'
    & tpmvscmgr.exe create /name 'FoundryCaKeyVsc' /pin prompt /adminkey random /generate
    if ($LASTEXITCODE -ne 0) {
        throw "tpmvscmgr.exe create failed (exit $LASTEXITCODE). Confirm vTPM is enabled and ready."
    }
}

# Step 4: Verify smart card / token is present and import PFX non-exportable into TargetProvider
$pfxFiles = @()
if (Test-Path $ArchiveFolder) {
    $pfxFiles = @(Get-ChildItem -Path $ArchiveFolder -Filter '*.p12' -ErrorAction SilentlyContinue)
    if ($pfxFiles.Count -eq 0) {
        $pfxFiles = @(Get-ChildItem -Path $ArchiveFolder -Filter '*.pfx' -ErrorAction SilentlyContinue)
    }
}
if ($pfxFiles.Count -eq 0) {
    throw "No .p12/.pfx ceremony backup file was found in '$ArchiveFolder'. The ceremony archive must succeed before the key is imported."
}
$pfxPath = $pfxFiles[0].FullName

Write-Host ''
Write-Host "Step 2/3 of 4 - Importing '$pfxPath' non-exportable into '$TargetProvider'..."
Write-Host 'Insert your YubiKey / smart card (or ensure your TPM Virtual Smart Card is ready) and enter the backup password + token PIN when prompted.'
& certutil.exe -csp $TargetProvider -importpfx $pfxPath NoExport
if ($LASTEXITCODE -ne 0) {
    throw "certutil -csp '$TargetProvider' -importpfx failed (exit $LASTEXITCODE). Verify the smart card / vSC is inserted and unlocked, and retry."
}

Write-Host ''
Write-Host "Step 3 of 4 - Rebinding CA certificate $($ca.Thumbprint) to '$TargetProvider' via certutil -repairstore..."
Invoke-CertUtil -Arguments @('-csp', $TargetProvider, '-repairstore', 'my', $ca.Thumbprint) | Out-Null

Write-Host "Updating CertSvc CSP registry to '$TargetProvider'..."
Set-ItemProperty -Path $ca.CspRegPath -Name 'Provider' -Value $TargetProvider
Set-ItemProperty -Path $ca.CspRegPath -Name 'ProviderType' -Value 0 -Type DWord

Write-Host 'Restarting CertSvc and publishing a fresh CRL to verify hardware-backed signing...'
Restart-Service -Name 'CertSvc' -Force
Start-Sleep -Seconds 3
$svc = Get-Service -Name 'CertSvc'
if ($svc.Status -ne 'Running') {
    throw "CertSvc did not reach Running state after rebinding to '$TargetProvider'. Review Event Viewer Application log before purging the software key."
}
Invoke-CertUtil -Arguments @('-crl') | Out-Null
Write-Host "OK: CertSvc started cleanly and signed a fresh CRL using '$TargetProvider'."

# Step 5: Purge original software key container ONLY after verified hardware signing
Write-Host ''
Write-Host 'Step 4 of 4 - Purge original software key container from Microsoft Software Key Storage Provider.'
if ([string]::IsNullOrWhiteSpace($oldContainer)) {
    Write-Host 'WARNING: Could not determine the original software key container name automatically.'
    Write-Host 'Inspect: certutil -csp "Microsoft Software Key Storage Provider" -key'
    Write-Host 'Then delete the old software key manually with: certutil -csp "Microsoft Software Key Storage Provider" -delkey "<ContainerName>"'
}
else {
    Write-Host "Hardware signing is verified. Removing software key container '$oldContainer' is optional."
    Write-Host "Confirm you have copied '$pfxPath' to offline sealed ceremony storage and removed it from the VM."
    $purgeAns = Read-Host "Type PURGE to delete software key container '$oldContainer' (or press Enter to skip for now)"
    $doPurge = ($purgeAns.Trim() -ieq 'PURGE')
    if ($doPurge) {
        Invoke-CertUtil -Arguments @('-csp', 'Microsoft Software Key Storage Provider', '-delkey', $oldContainer) | Out-Null
        Write-Host "OK: Purged software key container '$oldContainer' from Microsoft Software Key Storage Provider."
        Write-Host "Remember to securely delete '$ArchiveFolder' from this VM after verifying your offline ceremony copy."
    }
    else {
        Write-Host "Skipped software key purge for now. When ready, run:"
        Write-Host "  certutil -csp `"Microsoft Software Key Storage Provider`" -delkey `"$oldContainer`""
    }
}

Write-Host ''
Write-Host "Done. CA '$($ca.CaName)' is now bound to '$TargetProvider'. This script did not restart the computer."
