<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It builds the 802.1X and VPN use case in an isolated
lab: Network Policy Server (NPS) and an IKEv2 VPN on LAB-NPS01, a server certificate from the RAS and
IAS Server template, and a VPN connection on LAB-CL01 that signs in with the test user's certificate
over EAP-TLS. A Hyper-V switch is not an 802.1X authenticator, so the VPN is the client that NPS
really authenticates. The wired 802.1X policy is staged for a switch you may add later.

1. Run the templates step first with -NpsTemplate, and publish the CRL. Join LAB-NPS01 to the domain.
   -Server adds LAB-NPS01 to RAS and IAS Servers when you run it as a domain administrator.
2. Save this file in D:\PkiFoundry on each computer named below. Compare the file hash with the one
   PKI Foundry for AD CS shows:

   Get-FileHash D:\PkiFoundry\New-LabNps.ps1 -Algorithm SHA256

3. Run each mode in this order. PKI Foundry for AD CS shows the full lines for your design.

   On LAB-NPS01, elevated, as a domain administrator:
     .\New-LabNps.ps1 -Lab -Server -PoolStart 10.20.0.55 -PoolEnd 10.20.0.60
   In the NPS console on LAB-NPS01, create the network policy "Lab VPN EAP-TLS" (the -Server output
   lists the clicks), then check it:
     .\New-LabNps.ps1 -Lab -Check
   On LAB-CL01, signed in as the test user, in a normal (not elevated) Windows PowerShell window:
     .\New-LabNps.ps1 -Lab -Client -ServerName LAB-NPS01.corp.local -TemplateName "P0 Lab - User"
   Connect "Lab VPN" from Settings, Network and internet, VPN. Then on LAB-NPS01 run -Check again: it
   shows the NPS event that granted access.
   On a lab domain controller, elevated, stage the wired 802.1X policy:
     .\New-LabNps.ps1 -Lab -WiredPolicy
#>
#Requires -Version 5.1
<#
.SYNOPSIS
  NPS and an IKEv2 VPN with EAP-TLS, and a staged wired 802.1X policy. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  -Server installs the Network Policy and Access Services and Remote Access roles (Routing and the
  VPN), registers the server in Active Directory with netsh nps add registeredserver, which adds it to
  RAS and IAS Servers, purges the computer's Kerberos tickets so the new group counts, and triggers
  auto-enrollment for the RAS and IAS Server template. It then configures Routing and Remote Access
  as a VPN server on this one network adapter with a static address pool, and turns on success and
  failure auditing for Network Policy Server. NPS needs the Desktop Experience. With
  -RadiusClientName and -RadiusClientAddress it also adds a RADIUS client, such as a switch, and asks
  for the shared secret, which is not stored.

  The network policy is made in the NPS console, because Microsoft documents its wizard and not the
  netsh attribute IDs for it. -Check reads netsh nps show np, the server certificate, the VPN status,
  and the latest NPS grant (event 6272) or denial (event 6273).

  -Client requests a user certificate from the lab User template as the signed-in user and adds the
  VPN connection "Lab VPN" with IKEv2 and EAP-TLS (New-EapConfiguration -Tls -UserCertificate).

  -WiredPolicy creates the Group Policy "NET - Wired 802.1X (staged)", linked to the domain, which
  starts Wired AutoConfig (dot3svc) on every domain computer. Add the IEEE 802.3 profile in the
  Group Policy editor when you have a switch: a Hyper-V switch sends no 802.1X requests, so computers
  keep their network without it. This script does not restart the computer.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [Parameter(Mandatory = $true, ParameterSetName = 'Server')]
    [switch] $Server,

    [Parameter(Mandatory = $true, ParameterSetName = 'Check')]
    [switch] $Check,

    [Parameter(Mandatory = $true, ParameterSetName = 'Client')]
    [switch] $Client,

    [Parameter(Mandatory = $true, ParameterSetName = 'WiredPolicy')]
    [switch] $WiredPolicy,

    [Parameter(Mandatory = $true, ParameterSetName = 'Server')]
    [ValidatePattern('^\d{1,3}(\.\d{1,3}){3}$')]
    [string] $PoolStart,

    [Parameter(Mandatory = $true, ParameterSetName = 'Server')]
    [ValidatePattern('^\d{1,3}(\.\d{1,3}){3}$')]
    [string] $PoolEnd,

    [Parameter(ParameterSetName = 'Server')]
    [ValidatePattern('^[A-Za-z0-9-]{1,32}$')]
    [string] $RadiusClientName,

    [Parameter(ParameterSetName = 'Server')]
    [ValidatePattern('^\d{1,3}(\.\d{1,3}){3}$')]
    [string] $RadiusClientAddress,

    [Parameter(Mandatory = $true, ParameterSetName = 'Client')]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9.-]*[A-Za-z0-9]$')]
    [string] $ServerName,

    [Parameter(Mandatory = $true, ParameterSetName = 'Client')]
    [ValidateLength(1, 64)]
    [string] $TemplateName,

    [string] $VpnName = 'Lab VPN',

    [string] $PolicyName = 'Lab VPN EAP-TLS'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$policyName = $PolicyName
$connectionName = $VpnName
$wiredGpo = 'NET - Wired 802.1X (staged)'
$serverAuthentication = '1.3.6.1.5.5.7.3.1'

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

function Get-ServerCertificate([string] $Fqdn) {
    @(Get-ChildItem Cert:\LocalMachine\My | Where-Object {
            $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) -and
            (@($_.EnhancedKeyUsageList | ForEach-Object { $_.ObjectId }) -contains $serverAuthentication) -and
            (@($_.DnsNameList | ForEach-Object { [string]$_.Unicode }) -contains $Fqdn) -and
            $_.Issuer -ne $_.Subject
        } | Sort-Object NotAfter -Descending)
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is in an isolated lab.'
}
Write-Host 'LAB ONLY. PKI Foundry for AD CS is not running this script.'

$mode = $PSCmdlet.ParameterSetName
if ($mode -ne 'Client' -and -not (Test-Elevated)) {
    Refuse "Run -$mode in an elevated Windows PowerShell window."
}
$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not domain-joined."
}
$fqdn = "$($computer.Name).$($computer.Domain)"

if ($mode -eq 'WiredPolicy') {
    if ($computer.DomainRole -lt 4) {
        Refuse 'Run -WiredPolicy on a lab domain controller.'
    }
    Import-Module GroupPolicy
    Import-Module ActiveDirectory
    $domain = Get-ADDomain
    Write-Host "This creates '$wiredGpo', linked to $($domain.DNSRoot), which starts Wired AutoConfig on domain computers."
    Confirm-Typed 'Type the domain name again to continue' ([string]$domain.DNSRoot)
    if ($null -eq (Get-GPO -Name $wiredGpo -ErrorAction SilentlyContinue)) {
        New-GPO -Name $wiredGpo -Comment 'Lab only. Starts Wired AutoConfig. Add the IEEE 802.3 profile for EAP-TLS when the lab has an 802.1X switch.' | Out-Null
    }
    # Start = 2 is automatic. This writes the service setting itself, so it stays if the policy is removed.
    Set-GPRegistryValue -Name $wiredGpo -Key 'HKLM\SYSTEM\CurrentControlSet\Services\dot3svc' -ValueName 'Start' -Type DWord -Value 2 | Out-Null
    $links = @((Get-GPInheritance -Target $domain.DistinguishedName).GpoLinks | ForEach-Object { $_.DisplayName })
    if ($links -notcontains $wiredGpo) {
        New-GPLink -Name $wiredGpo -Target $domain.DistinguishedName -LinkEnabled Yes | Out-Null
    }
    Write-Host "Linked '$wiredGpo'. When the lab has an 802.1X switch, edit it:"
    Write-Host '  Computer Configuration, Policies, Windows Settings, Security Settings, Wired Network (IEEE 802.3) Policies.'
    Write-Host '  Create a policy, turn on IEEE 802.1X authentication, choose "Microsoft: Smart Card or other certificate",'
    Write-Host "  and trust the lab root. Add the switch as a RADIUS client of LAB-NPS01 with -RadiusClientName and -RadiusClientAddress."
    return
}

if ($mode -eq 'Client') {
    if (Test-Elevated) {
        Refuse 'Run -Client in a normal Windows PowerShell window signed in as the test user, so the certificate and the VPN connection belong to that user.'
    }
    $existing = @(Get-ChildItem Cert:\CurrentUser\My | Where-Object {
            $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date) -and
            (@($_.EnhancedKeyUsageList | ForEach-Object { $_.ObjectId }) -contains '1.3.6.1.5.5.7.3.2') -and
            $_.Issuer -ne $_.Subject
        })
    if ($existing.Count -eq 0) {
        Write-Host "Requesting '$TemplateName' for $([Security.Principal.WindowsIdentity]::GetCurrent().Name)."
        $result = Get-Certificate -Url ldap: -Template $TemplateName -CertStoreLocation Cert:\CurrentUser\My
        if ($result.Status -ne 'Issued') {
            throw "The request is $($result.Status), not issued. Check that the template is published and that the user can enroll."
        }
        Write-Host "Issued $($result.Certificate.Subject), valid until $($result.Certificate.NotAfter)."
    }
    else {
        Write-Host "Using the existing client authentication certificate $($existing[0].Subject)."
    }
    if ($null -ne (Get-VpnConnection -Name $connectionName -ErrorAction SilentlyContinue)) {
        Write-Host "'$connectionName' already exists. It was not changed."
    }
    else {
        $eap = New-EapConfiguration -Tls -UserCertificate
        Add-VpnConnection -Name $connectionName -ServerAddress $ServerName -TunnelType Ikev2 -EncryptionLevel Required `
            -AuthenticationMethod Eap -EapConfigXmlStream $eap.EapConfigXmlStream -RememberCredential
        Write-Host "Added '$connectionName' to $ServerName with IKEv2 and EAP-TLS."
    }
    Write-Host "Connect it from Settings, Network and internet, VPN. Windows picks the certificate. Then run -Check on $($ServerName.Split('.')[0])."
    return
}

if ($mode -eq 'Server') {
    if ($null -eq (Get-Command Get-WindowsFeature -ErrorAction SilentlyContinue)) {
        Refuse 'Run -Server on Windows Server.'
    }
    if (Test-Path 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Server\ServerLevels') {
        $levels = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Server\ServerLevels'
        if (-not ($levels.PSObject.Properties.Name -contains 'Server-Gui-Shell')) {
            Refuse 'NPS needs the Desktop Experience. This server is Server Core.'
        }
    }
    Write-Host "This installs NPS and the VPN on $($computer.Name), registers it in Active Directory, and gives VPN clients $PoolStart to $PoolEnd."
    Confirm-Typed 'Type this computer name again to continue' $computer.Name

    $features = @('NPAS', 'RemoteAccess', 'DirectAccess-VPN', 'Routing')
    $missing = @($features | Where-Object { -not (Get-WindowsFeature -Name $_).Installed })
    if ($missing.Count -gt 0) {
        $installed = Install-WindowsFeature -Name $missing -IncludeManagementTools
        if ($installed.RestartNeeded -eq 'Yes') {
            Write-Host 'Windows asks for a restart to finish the roles. Restart this computer yourself, then run -Server again.'
            return
        }
        Write-Host "Installed $($missing -join ', ')."
    }

    & netsh.exe nps add registeredserver | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Write-Warning 'netsh could not register NPS in Active Directory. Run this as a domain administrator, or add this computer to RAS and IAS Servers yourself.'
    }
    & auditpol.exe /set /subcategory:"Network Policy Server" /success:enable /failure:enable | Out-Null

    $certificates = Get-ServerCertificate $fqdn
    if ($certificates.Count -eq 0) {
        # The computer's ticket still lists its old groups. Purging it lets enrollment see RAS and IAS Servers.
        & klist.exe -li 0x3e7 purge | Out-Null
        & certutil.exe -pulse | Out-Null
        Start-Sleep -Seconds 20
        $certificates = Get-ServerCertificate $fqdn
    }
    if ($certificates.Count -eq 0) {
        Write-Warning "No certificate with Server Authentication and $fqdn yet. Check that the RAS and IAS Server template is published, then run certutil -pulse and -Server again."
    }
    else {
        Write-Host "Server certificate: $($certificates[0].Subject), valid until $($certificates[0].NotAfter)."
    }

    $status = Get-RemoteAccess -ErrorAction SilentlyContinue
    if ($null -eq $status -or [string]$status.VpnStatus -ne 'Installed') {
        Install-RemoteAccess -VpnType Vpn -IPAddressRange $PoolStart, $PoolEnd
        Write-Host "Configured the VPN with the address pool $PoolStart to $PoolEnd."
    }
    else {
        Write-Host 'The VPN is already configured. Its address pool was not changed.'
    }

    if (-not [string]::IsNullOrWhiteSpace($RadiusClientName) -and -not [string]::IsNullOrWhiteSpace($RadiusClientAddress)) {
        Write-Host "Add the RADIUS client in the NPS console (nps.msc): $RadiusClientName at $RadiusClientAddress."
        Write-Host 'Type the shared secret there. This script does not put the secret on a command line.'
    }

    Write-Host ''
    Write-Host 'Now create the network policy in the NPS console (nps.msc):'
    Write-Host '  1. Policies, Network Policies, New.'
    Write-Host "  2. Name it '$policyName'. Type of network access server: Remote Access Server (VPN-Dial up)."
    Write-Host '  3. Conditions: add Windows Groups and choose the group of your test users, such as Domain Users.'
    Write-Host '  4. Access granted. Authentication methods: add EAP type "Microsoft: Smart Card or other certificate",'
    Write-Host '     edit it and pick this server''s certificate. Clear every other method.'
    Write-Host '  5. Finish, and keep the policy first in the processing order.'
    Write-Host 'Then run -Check.'
    return
}

# Check.
$policies = & netsh.exe nps show np 2>&1 | Out-String
if ($policies -match [regex]::Escape($policyName)) {
    Write-Host "PASS  NPS has the network policy '$policyName'."
}
else {
    Write-Host "FAIL  NPS has no network policy named '$policyName'. Create it in the NPS console." -ForegroundColor Yellow
}
$certificates = Get-ServerCertificate $fqdn
if ($certificates.Count -gt 0) {
    Write-Host "PASS  Server certificate $($certificates[0].Subject), valid until $($certificates[0].NotAfter)."
}
else {
    Write-Host "FAIL  No issued certificate with Server Authentication and $fqdn." -ForegroundColor Yellow
}
$status = Get-RemoteAccess -ErrorAction SilentlyContinue
if ($null -ne $status -and [string]$status.VpnStatus -eq 'Installed') {
    Write-Host 'PASS  The VPN is configured.'
}
else {
    Write-Host 'FAIL  The VPN is not configured. Run -Server.' -ForegroundColor Yellow
}
$events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Security'; Id = 6272, 6273 } -MaxEvents 3 -ErrorAction SilentlyContinue)
if ($events.Count -eq 0) {
    Write-Host 'No NPS grant or denial yet. Connect Lab VPN from LAB-CL01, then run -Check again.'
}
foreach ($item in $events) {
    $verb = if ($item.Id -eq 6272) { 'granted' } else { 'denied' }
    $first = ($item.Message -split "`r?`n" | Select-Object -First 1)
    Write-Host "$($item.TimeCreated): NPS $verb access. $first"
}
