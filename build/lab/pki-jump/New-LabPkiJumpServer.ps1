<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It prepares a dedicated Tier 0 PKI
management jump server (Desktop Experience) with AD CS and Active Directory GUI/RSAT tools
so you can manage hardened Server Core Tier 0 PKI servers (certsrv.msc, certtmpl.msc,
pkiview.msc, dsa.msc, gpmc.msc, dnsmgmt.msc, and PowerShell remoting) from one bastion host.

1. Save this file in your working directory (such as C:\PkiFoundry or C:\PkiFoundry)
   on the domain-joined Desktop Experience jump server (for example, LAB-PKIJMP01).
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash .\New-LabPkiJumpServer.ps1 -Algorithm SHA256

3. Open Windows PowerShell as an administrator and run:

   .\New-LabPkiJumpServer.ps1 -Lab -ManagedServer LAB-DC01,LAB-ISSCA01,LAB-PKIWEB01,LAB-OCSP01

4. To manage Tier 0 PKI servers from this jump server:
   - Enterprise PKI health (CDP/AIA/OCSP): pkiview.msc
   - Certification Authority console:      certsrv.msc
   - Certificate Templates console:        certtmpl.msc
   - Active Directory & Group Policy:      dsa.msc, gpmc.msc, dnsmgmt.msc
   - Remote PowerShell (WSMan):            Enter-PSSession -ComputerName <Server>

Offline Root and Policy CAs stay strictly disconnected (no network adapter, console only).
This script downloads nothing and does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Configure a dedicated Tier 0 PKI management jump server (Desktop Experience). Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  Installs Windows RSAT and GUI management tools for AD CS, Active Directory, DNS, and Group Policy:
    - RSAT-ADCS-Mgmt (certsrv.msc, certtmpl.msc, pkiview.msc)
    - RSAT-Online-Responder (when available on this OS)
    - RSAT-AD-PowerShell and RSAT-ADDS-Tools (dsa.msc, dssite.msc)
    - RSAT-DNS-Server (dnsmgmt.msc)
    - GPMC (gpmc.msc)

  Enforces Network Level Authentication (NLA) for inbound RDP on the jump server and writes a
  plain-text management quick-reference (tier0-jump-tools.txt) into the working directory listing
  the managed Tier 0 servers and MMC/WSMan commands.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [string[]] $ManagedServer = @(),

    [string] $WorkDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab (or -ConfirmIntent) if this computer is the Tier 0 PKI jump server.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not joined to a domain. Join it to the AD domain first."
}

$installType = (Get-ItemProperty -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name InstallationType -ErrorAction SilentlyContinue).InstallationType
if ([string]$installType -eq 'Server Core') {
    Refuse "$($computer.Name) is Server Core. A Tier 0 PKI GUI jump server requires Windows Server Desktop Experience so certsrv.msc, certtmpl.msc, and pkiview.msc are available."
}

Write-Host "Tier 0 PKI jump server setup on $($computer.Name) ($($computer.Domain))."
Write-Host 'Installs AD CS / AD / DNS / GPO GUI management tools and enforces RDP NLA. PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$requiredFeatures = @('RSAT-ADCS-Mgmt', 'RSAT-AD-PowerShell', 'RSAT-ADDS-Tools', 'RSAT-DNS-Server', 'GPMC')
$optionalFeatures = @('RSAT-Online-Responder')
$toInstall = New-Object 'System.Collections.Generic.List[string]'

foreach ($name in $requiredFeatures) {
    $f = Get-WindowsFeature -Name $name -ErrorAction SilentlyContinue
    if ($null -eq $f) {
        Refuse "Windows feature '$name' is not available on this OS."
    }
    if (-not $f.Installed) {
        $toInstall.Add($name)
    }
}

foreach ($name in $optionalFeatures) {
    $f = Get-WindowsFeature -Name $name -ErrorAction SilentlyContinue
    if ($null -ne $f -and -not $f.Installed) {
        $toInstall.Add($name)
    }
}

if ($toInstall.Count -gt 0) {
    Write-Host ("Installing management tools: " + ($toInstall -join ', ') + ' ...')
    $res = Install-WindowsFeature -Name $toInstall.ToArray()
    if ([string]$res.RestartNeeded -eq 'Yes') {
        Write-Host 'Windows reports a reboot is needed to finish installing management tools. Reboot this jump server yourself; this script did not restart it.' -ForegroundColor Yellow
    }
}
else {
    Write-Host 'All required AD CS and AD RSAT management tools are already installed.'
}

# Require Network Level Authentication (NLA) for inbound RDP to the jump server.
$rdpKey = 'HKLM:\SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp'
if (Test-Path -LiteralPath $rdpKey) {
    Set-ItemProperty -LiteralPath $rdpKey -Name 'UserAuthentication' -Value 1
    Write-Host 'Enforced Network Level Authentication (NLA) on inbound RDP.'
}

# Write a read-only operator quick-reference in the working directory.
$folder = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
New-Item -ItemType Directory -Force -Path $folder | Out-Null
$guidePath = Join-Path $folder 'tier0-jump-tools.txt'
$targets = @($ManagedServer | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$lines = New-Object 'System.Collections.Generic.List[string]'
$lines.Add("Tier 0 PKI Jump Server: $($computer.Name) ($($computer.Domain))")
$lines.Add("Configured: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz')")
$lines.Add('')
$lines.Add('GUI Management Consoles (run from Start or Win+R):')
$lines.Add('  pkiview.msc   - Enterprise PKI health (AIA, CDP, OCSP, expiration checks)')
$lines.Add('  certsrv.msc   - Certification Authority management (connect to remote Issuing CA)')
$lines.Add('  certtmpl.msc  - Certificate Templates management')
$lines.Add('  dsa.msc       - Active Directory Users and Computers')
$lines.Add('  gpmc.msc      - Group Policy Management')
$lines.Add('  dnsmgmt.msc   - DNS Manager')
$lines.Add('')
if ($targets.Count -gt 0) {
    $lines.Add('Managed Online Tier 0 PKI Servers (firewall-restricted to this jump server IP):')
    foreach ($srv in $targets) {
        $lines.Add("  - $srv  (WinRM: Enter-PSSession -ComputerName $srv | RDP: mstsc /v:$srv)")
    }
    $lines.Add('')
}
$lines.Add('Security Boundary Reminder:')
$lines.Add('  Offline Root and Policy CAs have NO network adapter and are NEVER managed over the network.')
$lines.Add('  Use the Hyper-V console or local physical console + controlled transfer media (PKITRANSFER) only.')

[System.IO.File]::WriteAllText($guidePath, ($lines.ToArray() -join "`r`n") + "`r`n", [System.Text.Encoding]::UTF8)
Write-Host "Wrote operator quick-reference: $guidePath"

# Add Public Users Desktop shortcuts for CA Administrators on Desktop Experience.
$publicDesktop = Join-Path $env:PUBLIC 'Desktop'
if (Test-Path -LiteralPath $publicDesktop) {
    $shell = New-Object -ComObject WScript.Shell
    $sys32 = Join-Path $env:SystemRoot 'System32'
    $mmc = Join-Path $sys32 'mmc.exe'
    $shortcuts = @(
        @{ Name = 'Enterprise PKI (pkiview.msc)';       Target = $mmc; Args = "`"$(Join-Path $sys32 'pkiview.msc')`"";   Check = (Join-Path $sys32 'pkiview.msc') },
        @{ Name = 'Certification Authority (certsrv.msc)'; Target = $mmc; Args = "`"$(Join-Path $sys32 'certsrv.msc')`""; Check = (Join-Path $sys32 'certsrv.msc') },
        @{ Name = 'Certificate Templates (certtmpl.msc)';  Target = $mmc; Args = "`"$(Join-Path $sys32 'certtmpl.msc')`""; Check = (Join-Path $sys32 'certtmpl.msc') },
        @{ Name = 'Online Responder (ocsp.msc)';        Target = $mmc; Args = "`"$(Join-Path $sys32 'ocsp.msc')`"";      Check = (Join-Path $sys32 'ocsp.msc') },
        @{ Name = 'Active Directory (dsa.msc)';         Target = $mmc; Args = "`"$(Join-Path $sys32 'dsa.msc')`"";       Check = (Join-Path $sys32 'dsa.msc') },
        @{ Name = 'Group Policy (gpmc.msc)';            Target = $mmc; Args = "`"$(Join-Path $sys32 'gpmc.msc')`"";      Check = (Join-Path $sys32 'gpmc.msc') },
        @{ Name = 'CertEnroll Folder';                  Target = (Join-Path $sys32 'CertEnroll'); Args = '';              Check = (Join-Path $sys32 'CertEnroll') },
        @{ Name = 'PKI Foundry Working Folder';         Target = $folder; Args = '';                                      Check = $folder }
    )
    $created = 0
    foreach ($sc in $shortcuts) {
        if (-not (Test-Path -LiteralPath $sc.Check)) { continue }
        $lnk = $shell.CreateShortcut((Join-Path $publicDesktop ($sc.Name + '.lnk')))
        $lnk.TargetPath = $sc.Target
        if (-not [string]::IsNullOrWhiteSpace($sc.Args)) { $lnk.Arguments = $sc.Args }
        $lnk.WorkingDirectory = $folder
        $lnk.Save()
        $created++
    }
    Write-Host "Added $created CA admin shortcut(s) to Public Desktop ($publicDesktop)."
}

Write-Host 'Tier 0 PKI jump server setup complete. Run pkiview.msc or certsrv.msc to verify remote PKI management. This script did not restart the computer.'
