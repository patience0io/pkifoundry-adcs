<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It can change this computer: the RPC port range,
the CA's RPC endpoint, and inbound firewall rules. On a domain controller it can also create the
lab's firewall Group Policies.

1. Save this file in C:\PkiFoundry on the computer named in the command.
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\Set-LabNetworkPorts.ps1 -Algorithm SHA256

3. Open Windows PowerShell as an administrator and run the command Foundry shows.
   A domain controller example, which also writes the role Group Policies:

   Set-Location C:\PkiFoundry
   .\Set-LabNetworkPorts.ps1 -Lab -Role DomainController -RpcRange 40000-42000 -FirewallPolicy "AD - Firewall Domain Controllers|Lab Firewall Domain Controllers|DomainControllers|LAB-DC01|TCP:53,TCP:3389,TCP:5985"

   A CA that is not in a domain still gets local rules:

   .\Set-LabNetworkPorts.ps1 -Lab -Role CertificationAuthority -CaPort 42001 -FirewallPort TCP:135 -FirewallPort TCP:42001 -FirewallPort TCP:3389 -FirewallPort TCP:5985

4. A domain controller RPC range applies after you reboot that computer. This script does not reboot it.
   A CA endpoint applies after Certificate Services restarts, which this script does.
   Run gpupdate /force before you rely on a Group Policy this script created.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Restrict lab RPC ports and open the lab's inbound ports. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  DomainController with -RpcRange writes HKLM\SOFTWARE\Microsoft\Rpc\Internet so dynamic RPC
  uses that range instead of 49152-65535. Windows applies it at the next boot.

  CertificationAuthority with -CaPort pins the CertSrv Request DCOM endpoint to that one TCP
  port, then restarts Certificate Services. The RPC endpoint mapper stays on TCP 135.
  A Group Policy cannot pin CertSrv Request, so that setting stays on the CA.

  -FirewallPolicy is for a domain. Each value is five or six fields separated by | :
  policy name, group name, Domain or DomainControllers, computer names, inbound ports such as TCP:53,
  and an optional sixth field of outbound allowlist ports (such as TCP:445@10.10.10.30,TCP:25@10.10.10.32).
  The script creates that Group Policy with the Windows Server 2025 firewall posture on the
  domain, private, and public profiles: firewall on, inbound block, dropped packets logged,
  and successful connections logged. When the sixth field (outbound ports) is present, it also
  sets DefaultOutboundAction to block and allows only those explicit outbound endpoints.
  Authenticated Users can read it. Only the role group applies it. The Domain Controllers policy
  links to that OU. The others link to the domain. This is the lab's own policy. It does not
  import a toolkit backup.

  -FirewallPort and -OutboundFirewallPort values look like TCP:53, TCP:40000-42000, or
  TCP:3389@10.10.10.15 (restricting the remote IPv4 address). Each becomes a local allow rule
  whose name starts with Lab. Add -BlockOutbound to also block unmatched local outbound traffic.
  Use these on a computer that is not in the domain, such as the offline root. Do not pass
  -FirewallPort or -OutboundFirewallPort together with -FirewallPolicy.
  This script does not turn the firewall off.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [Parameter(Mandatory = $true)]
    [ValidateSet('DomainController', 'CertificationAuthority', 'Server')]
    [string] $Role,

    [ValidatePattern('^\d{4,5}-\d{4,5}$')]
    [string] $RpcRange,

    [int] $CaPort = 0,

    [string[]] $FirewallPort = @(),

    [string[]] $OutboundFirewallPort = @(),

    [switch] $BlockOutbound,

    [string[]] $FirewallPolicy = @()
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is an isolated lab machine.'
}
if ($FirewallPolicy.Count -gt 0 -and ($FirewallPort.Count -gt 0 -or $OutboundFirewallPort.Count -gt 0)) {
    Refuse 'Pass -FirewallPolicy or -FirewallPort/-OutboundFirewallPort, not both. A domain uses the Group Policies. A workgroup computer uses local rules.'
}
if ($Role -eq 'DomainController' -and [string]::IsNullOrWhiteSpace($RpcRange) -and $FirewallPort.Count -eq 0 -and $OutboundFirewallPort.Count -eq 0 -and $FirewallPolicy.Count -eq 0) {
    Refuse 'A domain controller run needs -RpcRange, -FirewallPort, -OutboundFirewallPort, -FirewallPolicy, or a combination.'
}
if ($Role -eq 'CertificationAuthority' -and $CaPort -eq 0 -and $FirewallPort.Count -eq 0 -and $OutboundFirewallPort.Count -eq 0 -and $FirewallPolicy.Count -eq 0) {
    Refuse 'A CA run needs -CaPort, -FirewallPort, -OutboundFirewallPort, -FirewallPolicy, or a combination.'
}
if ($CaPort -ne 0 -and ($CaPort -lt 1024 -or $CaPort -gt 65535)) {
    Refuse 'The CA port must be from 1024 to 65535.'
}
if ($Role -eq 'Server' -and $FirewallPort.Count -eq 0 -and $OutboundFirewallPort.Count -eq 0 -and $FirewallPolicy.Count -eq 0) {
    Refuse 'A server run needs -FirewallPort, -OutboundFirewallPort, or -FirewallPolicy.'
}

$computer = $env:COMPUTERNAME
Write-Host "LAB ONLY. This configures $Role ports on $computer. PKI Foundry for AD CS is not running this script."
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

if ($FirewallPolicy.Count -gt 0) {
    $joined = Get-CimInstance -ClassName Win32_ComputerSystem
    if (-not $joined.PartOfDomain) {
        Refuse "$computer is not domain-joined, so it cannot write firewall Group Policies."
    }
    foreach ($featureName in @('GPMC', 'RSAT-AD-PowerShell')) {
        $feature = Get-WindowsFeature -Name $featureName
        if (-not $feature.Installed) {
            $added = Install-WindowsFeature -Name $featureName
            if ([string]$added.RestartNeeded -eq 'Yes') {
                throw 'Group Policy or Active Directory tools need a reboot before the firewall policies can be created. Reboot this lab machine yourself, then run this script again. This script did not restart the computer.'
            }
        }
    }
    Import-Module ActiveDirectory
    Import-Module GroupPolicy
}

if ($Role -eq 'DomainController' -and -not [string]::IsNullOrWhiteSpace($RpcRange)) {
    $key = 'HKLM:\SOFTWARE\Microsoft\Rpc\Internet'
    if (-not (Test-Path -LiteralPath $key)) {
        New-Item -Path $key -Force | Out-Null
    }
    New-ItemProperty -Path $key -Name 'Ports' -PropertyType MultiString -Value $RpcRange -Force | Out-Null
    New-ItemProperty -Path $key -Name 'PortsInternetAvailable' -PropertyType String -Value 'Y' -Force | Out-Null
    New-ItemProperty -Path $key -Name 'UseInternetPorts' -PropertyType String -Value 'Y' -Force | Out-Null
    Write-Host "RPC on this domain controller is restricted to TCP $RpcRange. Reboot this computer yourself before you rely on it. This script did not reboot it."
}

if ($Role -eq 'CertificationAuthority' -and $CaPort -ne 0) {
    $service = Get-Service -Name CertSvc -ErrorAction SilentlyContinue
    if ($null -eq $service) {
        Refuse 'Certificate Services is not installed on this computer.'
    }
    # CertSrv Request. A static endpoint is one TCP port, plus the mapper on TCP 135.
    $appId = '{D99E6E74-FC88-11D0-B498-00A0C90312F3}'
    $appKey = "HKLM:\SOFTWARE\Classes\AppID\$appId"
    if (-not (Test-Path -LiteralPath $appKey)) {
        New-Item -Path $appKey -Force | Out-Null
    }
    New-ItemProperty -Path $appKey -Name 'Endpoints' -PropertyType MultiString -Value "ncacn_ip_tcp,0,$CaPort" -Force | Out-Null
    Restart-Service -Name CertSvc -Force
    Write-Host "CertSrv Request now listens on TCP $CaPort. Certificate Services was restarted."
}

function Split-FirewallToken([string] $Token) {
    $source = $null
    $endpoint = $Token
    if ($Token.Contains('@')) {
        $at = $Token.Split('@', 2)
        $endpoint = $at[0]
        $source = $at[1].Trim()
        if ($source -notmatch '^\d{1,3}(\.\d{1,3}){3}(/\d{1,2})?$') {
            Refuse "A source address after @ must be an IPv4 address or CIDR such as 10.10.10.15. '$Token' is not."
        }
    }
    $parts = $endpoint.Split(':', 2)
    if ($parts.Length -ne 2 -or $parts[0] -notin @('TCP', 'UDP')) {
        Refuse "A firewall port must look like TCP:53 or TCP:3389@10.10.10.15. '$Token' does not."
    }
    return [pscustomobject]@{ Protocol = $parts[0]; Port = $parts[1]; Source = $source }
}

foreach ($item in $FirewallPort) {
    $parsed = Split-FirewallToken $item
    $suffix = if ($parsed.Source) { " from $($parsed.Source)" } else { '' }
    $name = "Lab $($parsed.Protocol) $($parsed.Port)$suffix"
    $present = Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue
    if ($null -eq $present) {
        $ruleArgs = @{
            DisplayName = $name
            Direction   = 'Inbound'
            Action      = 'Allow'
            Protocol    = $parsed.Protocol
            LocalPort   = $parsed.Port
            Profile     = 'Any'
        }
        if ($parsed.Source) {
            $ruleArgs['RemoteAddress'] = $parsed.Source
        }
        New-NetFirewallRule @ruleArgs | Out-Null
        Write-Host "Allowed inbound $($parsed.Protocol) $($parsed.Port)$suffix."
    }
}

foreach ($item in $OutboundFirewallPort) {
    $parsed = Split-FirewallToken $item
    $suffix = if ($parsed.Source) { " to $($parsed.Source)" } else { '' }
    $name = "Lab Outbound $($parsed.Protocol) $($parsed.Port)$suffix"
    $present = Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue
    if ($null -eq $present) {
        $ruleArgs = @{
            DisplayName = $name
            Direction   = 'Outbound'
            Action      = 'Allow'
            Protocol    = $parsed.Protocol
            RemotePort  = $parsed.Port
            Profile     = 'Any'
        }
        if ($parsed.Source) {
            $ruleArgs['RemoteAddress'] = $parsed.Source
        }
        New-NetFirewallRule @ruleArgs | Out-Null
        Write-Host "Allowed outbound $($parsed.Protocol) $($parsed.Port)$suffix."
    }
}
if ($BlockOutbound) {
    Set-NetFirewallProfile -Profile Domain, Private, Public -Enabled True -DefaultOutboundAction Block | Out-Null
    Write-Host 'Set local Windows Firewall default outbound action to Block (only explicit allowlist endpoints permitted).'
}

function Set-FirewallPosture([string] $Name, [bool] $DenyOutbound = $false) {
    # Cited from the Windows Server 2025 Security Baseline v2602 firewall posture.
    # DefaultInboundAction 1 is block. DefaultOutboundAction 1 is block (hardened allowlist) or 0 is allow.
    $outAction = if ($DenyOutbound) { 1 } else { 0 }
    foreach ($profile in @('DomainProfile', 'PrivateProfile', 'PublicProfile')) {
        $key = "HKLM\SOFTWARE\Policies\Microsoft\WindowsFirewall\$profile"
        Set-GPRegistryValue -Name $Name -Key $key -ValueName 'EnableFirewall' -Type DWord -Value 1 | Out-Null
        Set-GPRegistryValue -Name $Name -Key $key -ValueName 'DefaultInboundAction' -Type DWord -Value 1 | Out-Null
        Set-GPRegistryValue -Name $Name -Key $key -ValueName 'DefaultOutboundAction' -Type DWord -Value $outAction | Out-Null
        Set-GPRegistryValue -Name $Name -Key $key -ValueName 'DisableNotifications' -Type DWord -Value 1 | Out-Null
        Set-GPRegistryValue -Name $Name -Key $key -ValueName 'LogDroppedPackets' -Type DWord -Value 1 | Out-Null
        Set-GPRegistryValue -Name $Name -Key $key -ValueName 'LogSuccessfulConnections' -Type DWord -Value 1 | Out-Null
    }
}

function Add-FirewallAllow([string] $Name, [string] $Token, [string] $Direction = 'In') {
    $parsed = Split-FirewallToken $Token
    $protocol = if ($parsed.Protocol -eq 'TCP') { '6' } else { '17' }
    $isOut = $Direction -eq 'Out'
    $prep = if ($isOut) { ' to ' } else { ' from ' }
    $suffix = if ($parsed.Source) { "$prep$($parsed.Source)" } else { '' }
    $prefix = if ($isOut) { 'Lab Outbound ' } else { 'Lab ' }
    $ruleName = "$prefix$($parsed.Protocol) $($parsed.Port)$suffix"
    $ra = if ($parsed.Source) { "RA4=$($parsed.Source)|" } else { '' }
    $portField = if ($isOut) { "RPort=$($parsed.Port)" } else { "LPort=$($parsed.Port)" }
    $value = "v2.30|Action=Allow|Active=TRUE|Dir=$Direction|Protocol=$protocol|$portField|${ra}Name=$ruleName|"
    Set-GPRegistryValue -Name $Name -Key 'HKLM\SOFTWARE\Policies\Microsoft\WindowsFirewall\FirewallRules' -ValueName $ruleName -Type String -Value $value | Out-Null
}

function Add-FirewallPolicy([string] $Spec) {
    $field = $Spec.Split('|')
    if ($field.Length -ne 5 -and $field.Length -ne 6) {
        Refuse "A firewall policy has five or six fields separated by |. '$Spec' does not."
    }
    $policy = $field[0]
    $group = $field[1]
    $link = $field[2]
    if ($link -notin @('Domain', 'DomainControllers')) {
        Refuse 'The firewall link must be Domain or DomainControllers.'
    }
    $computers = @($field[3].Split(',') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $ports = @($field[4].Split(',') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $outPorts = @()
    $denyOutbound = $false
    if ($field.Length -eq 6) {
        $denyOutbound = $true
        $outPorts = @($field[5].Split(',') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    }
    if ($computers.Count -eq 0 -or $ports.Count -eq 0) {
        Refuse 'A firewall policy needs a computer and at least one inbound port.'
    }
    foreach ($name in $computers) {
        if ($name -notmatch '^[A-Za-z0-9-]+$') {
            Refuse "Computer name '$name' is not a host name."
        }
    }

    $domain = Get-ADDomain
    $gpo = Get-GPO -Name $policy -ErrorAction SilentlyContinue
    if ($null -eq $gpo) {
        $comment = if ($denyOutbound) {
            'Lab only. Firewall on, inbound and outbound blocked, logging on, and explicit role allowlists. Not an imported backup.'
        } else {
            'Lab only. Firewall on, inbound blocked, logging on, and this role''s ports. Not an imported backup.'
        }
        $gpo = New-GPO -Name $policy -Comment $comment
    }
    Set-FirewallPosture $policy $denyOutbound
    foreach ($token in $ports) {
        Add-FirewallAllow $policy $token 'In'
    }
    foreach ($token in $outPorts) {
        Add-FirewallAllow $policy $token 'Out'
    }

    $present = Get-ADGroup -LDAPFilter "(sAMAccountName=$group)" -ErrorAction SilentlyContinue
    if ($null -eq $present) {
        New-ADGroup -Name $group -SamAccountName $group -GroupScope Global -GroupCategory Security -Path $domain.UsersContainer | Out-Null
    }
    foreach ($name in $computers) {
        $account = Get-ADComputer -LDAPFilter "(name=$name)" -ErrorAction SilentlyContinue
        if ($null -eq $account) {
            Refuse "$name is not a computer in $($domain.DNSRoot). Join it, then run this script again."
        }
        $members = @(Get-ADGroupMember -Identity $group -ErrorAction SilentlyContinue)
        $already = @($members | Where-Object { $_.DistinguishedName -eq $account.DistinguishedName })
        if ($already.Count -eq 0) {
            Add-ADGroupMember -Identity $group -Members $account.DistinguishedName
        }
    }

    Set-GPPermission -Name $policy -TargetName 'Authenticated Users' -TargetType Group -PermissionLevel GpoRead -Replace -Confirm:$false | Out-Null
    Set-GPPermission -Name $policy -TargetName $group -TargetType Group -PermissionLevel GpoApply -Replace -Confirm:$false | Out-Null

    $target = if ($link -eq 'DomainControllers') { $domain.DomainControllersContainer } else { $domain.DistinguishedName }
    $inheritance = Get-GPInheritance -Target $target
    $names = @()
    if ($null -ne $inheritance.GpoLinks) {
        $names = @($inheritance.GpoLinks | ForEach-Object { $_.DisplayName })
    }
    if ($names -notcontains $policy) {
        New-GPLink -Name $policy -Target $target -LinkEnabled Yes | Out-Null
    }
    Write-Host "GPO '$policy' allows $($ports -join ', ') for $group."
}

foreach ($spec in $FirewallPolicy) {
    Add-FirewallPolicy $spec
}

Write-Host 'Done. This script did not turn the firewall off, and it did not restart the computer.'
