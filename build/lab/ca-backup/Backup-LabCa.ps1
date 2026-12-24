<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It backs up one lab CA, or restores that backup onto the same CA.

This is a lab drill. It is not a production disaster-recovery procedure. It does not copy the backup to
another server, and it does not rebuild a CA from scratch. On the offline root, copy the backup folder
onto the transfer disk this lab already uses. The root has no network.

1. Save this file in C:\PkiFoundry on the CA.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\Backup-LabCa.ps1 -Algorithm SHA256

3. Back up. The password is typed at the console and is not written into a file. A new folder is created under the path you pass:

   Set-Location C:\PkiFoundry
   .\Backup-LabCa.ps1 -Lab -BackupFolder C:\PkiFoundry\ca-backup

4. Restore that same backup onto this CA. Pass the folder the backup created:

   .\Backup-LabCa.ps1 -Lab -Restore -BackupFolder C:\PkiFoundry\ca-backup\<the folder the backup created>

5. This script does not restart the computer. Backup and restore stop and start Certificate Services themselves.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Back up a lab CA, or restore that backup onto the same CA. Lab drill only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  -BackupFolder is the parent folder for a new timestamped backup, or, with -Restore, the folder
  a previous run of this script created. The password protects the CA key in the backup. It is read
  with Read-Host -AsSecureString and is not stored.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $BackupFolder,

    [switch] $Restore
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

function Get-CaName {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
    if ($null -eq $key) { return $null }
    try { return [string]$key.GetValue('Active', $null) } finally { $key.Close() }
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab CA.'
}

$caName = Get-CaName
if ([string]::IsNullOrWhiteSpace($caName)) {
    Refuse 'This computer has no certification authority configured.'
}

if ($Restore -and -not (Test-Path -LiteralPath $BackupFolder)) {
    Refuse "The backup folder was not found: $BackupFolder"
}

$action = 'back up'
if ($Restore) { $action = 'restore' }
Write-Host "LAB ONLY. This will $action the CA '$caName' on this same computer."
Write-Host 'This is a lab drill, not a production disaster-recovery procedure. PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$password = Read-Host -AsSecureString -Prompt 'Backup password (not stored)'
if ($null -eq $password -or $password.Length -eq 0) {
    throw 'No password was entered. Nothing was changed.'
}

Import-Module ADCSAdministration
if ($Restore) {
    Restore-CA -Path $BackupFolder -Password $password -Force
    Write-Host ''
    Write-Host "Restored '$caName' from $BackupFolder."
    return
}

if (-not (Test-Path -LiteralPath $BackupFolder)) {
    New-Item -ItemType Directory -Force -Path $BackupFolder | Out-Null
}
$dest = Join-Path $BackupFolder (Get-Date -Format 'yyyyMMdd-HHmmss')
Backup-CA -Path $dest -Password $password -Force
Write-Host ''
Write-Host "Backed up '$caName' to $dest."
Write-Host "Restore drill, on this same CA: .\Backup-LabCa.ps1 -Lab -Restore -BackupFolder `"$dest`""
Write-Host 'If this is the offline root, copy that folder onto the transfer disk. This script does not copy it.'
