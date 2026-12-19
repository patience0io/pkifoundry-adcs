<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It joins this computer to the lab domain.

1. On the lab server, create D:\PkiFoundry and save this file there as Join-LabDomain.ps1.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash D:\PkiFoundry\Join-LabDomain.ps1 -Algorithm SHA256

3. Open an elevated Windows PowerShell session and run the line PKI Foundry for AD CS shows for this server. For example:

   Set-Location D:\PkiFoundry
   .\Join-LabDomain.ps1 -Lab -DomainName lab.example -ExpectedName LAB-ISSCA01 -DnsServer 10.10.10.10 -JoinAccount LAB\Administrator

4. Type CONFIRM when asked, then enter the password of a domain account that may join computers.
5. Restart the computer to finish the join, then sign in with a domain account.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Join this lab computer to the lab domain. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Before it changes anything it checks that this computer is in a workgroup, that its
  name is -ExpectedName, that it uses -DnsServer for DNS, and that DNS can find a domain
  controller for -DomainName. Then it asks you to type CONFIRM, asks for a
  domain account that may join computers (the password goes to Windows; this script
  does not keep or print it), and joins the domain with Add-Computer.

  It refuses a computer that is joined to another domain, a name that is not
  -ExpectedName, a computer that does not use -DnsServer, and a domain that DNS cannot
  find. A computer already joined to -DomainName is left as it is.

  It does not restart the computer, move it to an OU, install roles, or change its name,
  address, or DNS settings. It does not download anything.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string] $DomainName,

    [string] $ExpectedName,

    [string] $DnsServer,

    [string] $JoinAccount,

    [Parameter(Mandatory = $true)]
    [switch] $Lab
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is in an isolated lab.'
}

$DomainName = $DomainName.Trim()
if ($DomainName -notmatch '^(?=.{3,253}$)([A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\.)+[A-Za-z]{2,63}$') {
    throw "Refusing to continue. '$DomainName' is not a DNS domain name such as lab.example."
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
$name = $env:COMPUTERNAME
if ($computer.PartOfDomain) {
    if ($computer.Domain -ieq $DomainName) {
        Write-Host "$name is already joined to $DomainName. Nothing was changed."
        return
    }
    throw "Refusing to continue. $name is joined to $($computer.Domain), not $DomainName. This script joins a workgroup computer only."
}

if ($ExpectedName -and $name -ine $ExpectedName.Trim()) {
    throw "Refusing to continue. This computer is named $name, not $ExpectedName. Rename it, restart, and run this again: the domain keeps the name it joins with."
}

if ($DnsServer) {
    $servers = @(Get-DnsClientServerAddress -AddressFamily IPv4 | ForEach-Object { $_.ServerAddresses })
    if ($servers -notcontains $DnsServer.Trim()) {
        $shown = if ($servers.Count -eq 0) { 'none' } else { ($servers | Sort-Object -Unique) -join ', ' }
        throw "Refusing to continue. This computer does not use the lab DNS server $DnsServer (it uses: $shown). Point its lab adapter at $DnsServer, then run this again."
    }
}

$record = "_ldap._tcp.dc._msdcs.$DomainName"
$found = $null
try {
    $found = @(Resolve-DnsName -Name $record -Type SRV -DnsOnly -ErrorAction Stop | Where-Object { $_.Type -eq 'SRV' })
}
catch {
    $found = @()
}
if ($found.Count -eq 0) {
    throw "Refusing to continue. DNS found no domain controller for $DomainName ($record). Check that the domain controller is promoted and that this computer uses its DNS server."
}
$controllers = @($found | ForEach-Object { $_.NameTarget } | Sort-Object -Unique)

Write-Host "LAB ONLY. This joins $name to $DomainName."
Write-Host "Domain controller found in DNS: $($controllers -join ', ')."
Write-Host 'It asks for a domain account that may join computers. It does not restart the computer. PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$message = "A $DomainName account that may join computers to the domain"
$credential = if ($JoinAccount) { Get-Credential -UserName $JoinAccount.Trim() -Message $message } else { Get-Credential -Message $message }
if ($null -eq $credential) {
    throw 'No account was given. Nothing was changed.'
}

Add-Computer -DomainName $DomainName -Credential $credential -Force -WarningAction SilentlyContinue
Write-Host "Joined $name to $DomainName. Restart this computer to finish, then sign in with a domain account."
