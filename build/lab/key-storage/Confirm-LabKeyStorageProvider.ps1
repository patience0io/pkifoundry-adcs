<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It only reads this computer.
Install the vendor's key storage provider yourself before you run it. This script does not download
or install a provider.

1. Save this file in D:\PkiFoundry on each CA, before the CA install.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash D:\PkiFoundry\Confirm-LabKeyStorageProvider.ps1 -Algorithm SHA256

3. Open Windows PowerShell as an administrator and run:

   Set-Location D:\PkiFoundry
   .\Confirm-LabKeyStorageProvider.ps1 -Lab -Provider "Your HSM Key Storage Provider"

4. certutil -csplist must already list that provider. Then mark this step done and install the CA.
   This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Check that a custom key storage provider is installed. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  The CA scripts pass this provider name as Algorithm#Provider. ML-DSA still requires the provider
  to list that parameter set. This script does not install the provider.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [string] $Provider
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine. Nothing was changed.'
}

Write-Host "LAB ONLY. This checks that certutil -csplist lists '$Provider'. Install that provider yourself first."
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$listed = & certutil.exe -csplist 2>&1 | Out-String
if ($listed -notlike ('*' + $Provider + '*')) {
    throw "Refusing to continue. certutil -csplist does not list '$Provider'. Install it, then run this script again. Nothing was changed."
}

Write-Host "OK: '$Provider' is listed. Mark this step done, then install the CA. This script did not restart the computer."
