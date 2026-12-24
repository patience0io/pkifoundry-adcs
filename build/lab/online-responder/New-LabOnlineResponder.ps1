<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It changes the CA, Active Directory, and the responder: it lets the responder
enroll for an OCSP signing certificate, installs the Online Responder, adds a revocation configuration, and has the CA
list the serial numbers it issued so the responder does not answer good for a certificate the CA never issued.
It has three runs, on two machines. The CA must already publish with Set-LabCaPublishing.ps1 -OcspUrl.

1. Save this file in C:\PkiFoundry on the enterprise CA (LAB-ISSCA01) and on the responder (LAB-OCSP01).
2. Compare the file hash with the one PKI Foundry for AD CS shows for this script:

   Get-FileHash C:\PkiFoundry\New-LabOnlineResponder.ps1 -Algorithm SHA256

3. First run, on the enterprise CA, elevated, as an Enterprise Admin. It lets the responder's computer account
   enroll for OCSP Response Signing and has the CA issue that template:

   New-Item -ItemType Directory -Force -Path C:\PkiFoundry | Out-Null; Set-Location C:\PkiFoundry
   .\New-LabOnlineResponder.ps1 -Lab -PrepareCa -ResponderComputer LAB-OCSP01

4. Second run, on the domain-joined responder, elevated. Copy the CA certificate (.crt) from the PKI web server first:

   .\New-LabOnlineResponder.ps1 -Lab -CaConfig "LAB-ISSCA01.lab.example\Lab Issuing CA" -CaCertificate "C:\PkiFoundry\LAB-ISSCA01.lab.example_Lab Issuing CA.crt" -CrlUrl "http://pki.lab.example/pki/Lab Issuing CA.crl"

   It also shares a folder where the CA writes the serial numbers it issued, turns on Online Responder auditing,
   and restarts the Online Responder service. Run it again for a configuration that already exists to add those.

5. Third run, back on the enterprise CA, elevated, right after the second. Until it runs, the responder does not
   answer good for any certificate from this CA:

   .\New-LabOnlineResponder.ps1 -Lab -ExportSerials -ResponderComputer LAB-OCSP01

6. Open the Online Responder Management console and check that the configuration shows Working.
   This script does not restart the computer.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Set up a lab Online Responder (OCSP) for an enterprise CA. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  PrepareCa run (-PrepareCa), on the enterprise CA:
    1. finds the responder's computer account in the CA's domain
    2. grants it Read and Enroll on the OCSPResponseSigning certificate template in AD
    3. adds OCSPResponseSigning to the templates this CA issues, if it is not there yet

  Install run (-CaConfig), on the responder:
    1. installs the ADCS-Online-Cert role service and configures the Online Responder
    2. adds a revocation configuration for the CA that:
         reads base CRLs from -CrlUrl (and delta CRLs from -DeltaCrlUrl)
         enrolls automatically for the OCSP signing template from -CaConfig and renews it
         refreshes the CRL every 15 minutes and signs responses with -HashAlgorithm (SHA256 for classical, NoHash for ML-DSA)
    3. creates C:\OcspIssuedSerials\<CA name>, shared as OcspSerials$ and writable only by the CA's computer account, and points the
       configuration's IssuedSerialNumbersDirectories at it (Microsoft KB 2960124). Without it, the responder answers
       good for any serial number that is not on the CRL, even one the CA never issued.
    4. turns on Online Responder auditing (Certification Services in the Security log) and restarts the service
  Run it again where the configuration already exists and it adds steps 3 and 4 to that configuration.

  ExportSerials run (-ExportSerials), on the enterprise CA, after the install run:
    1. writes Export-LabIssuedSerials.ps1 into a folder only SYSTEM and Administrators can change
    2. registers a task that runs it as SYSTEM every -ExportEveryMinutes minutes (15 by default): it lists the issued
       certificates (certutil -view, disposition 20) and writes one empty file per serial number into the responder's share
    3. runs the task once now and reports what it wrote
  A certificate the CA has just issued is not answered good until the next export. Run it again with another
  -ResponderComputer to add a second responder.

  It does not install a CA or IIS on its own, and it does not change the CA's AIA. Run
  Set-LabCaPublishing.ps1 -OcspUrl on the CA for that. It does not restart the computer.
#>
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(Mandatory = $true)]
    [switch] $Lab,

    [Parameter(Mandatory = $true, ParameterSetName = 'PrepareCa')]
    [switch] $PrepareCa,

    [Parameter(Mandatory = $true, ParameterSetName = 'ExportSerials')]
    [switch] $ExportSerials,

    [Parameter(Mandatory = $true, ParameterSetName = 'PrepareCa')]
    [Parameter(Mandatory = $true, ParameterSetName = 'ExportSerials')]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9-]{0,14}$')]
    [string] $ResponderComputer,

    [Parameter(ParameterSetName = 'ExportSerials')]
    [ValidateRange(5, 1440)]
    [int] $ExportEveryMinutes = 15,

    [Parameter(Mandatory = $true, ParameterSetName = 'Install')]
    [ValidatePattern('^[^\\]+\\[^\\]+$')]
    [string] $CaConfig,

    [Parameter(Mandatory = $true, ParameterSetName = 'Install')]
    [string] $CaCertificate,

    [Parameter(Mandatory = $true, ParameterSetName = 'Install')]
    [string[]] $CrlUrl,

    [Parameter(ParameterSetName = 'Install')]
    [string[]] $DeltaCrlUrl = @(),

    [string] $TemplateName = 'OCSPResponseSigning',

    # Hash algorithm for OCSP response signing: SHA256 for classical RSA/ECDSA responders, NoHash for ML-DSA PQC responders.
    [Parameter(ParameterSetName = 'Install')]
    [ValidateSet('SHA256', 'SHA384', 'SHA512', 'NoHash')]
    [string] $HashAlgorithm = 'SHA256'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$template = $TemplateName
$serialShare = 'OcspSerials$'
# Audit Certification Services, by GUID so it does not depend on the display language.
$certServicesAudit = '{0CCE9221-69AE-11D9-BED3-505054503030}'

# The folder name for one CA's serial numbers. The install run and the export run must agree on it.
function Get-SerialFolderName([string] $CaName) {
    return ($CaName.Trim() -replace '[^A-Za-z0-9 ._-]', '-')
}

function Get-CaSetting([string] $Name) {
    $key = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\CertSvc\Configuration')
    if ($null -eq $key) { return $null }
    try {
        $active = [string]$key.GetValue('Active', $null)
        if ([string]::IsNullOrWhiteSpace($active)) { return $null }
        if ($Name -eq 'Active') { return $active }
        $caKey = $key.OpenSubKey($active)
        if ($null -eq $caKey) { return $null }
        try { return $caKey.GetValue($Name, $null) } finally { $caKey.Close() }
    } finally { $key.Close() }
}

if (-not $Lab) {
    throw 'Refusing to continue. Read this script, then pass -Lab if this computer is an isolated lab machine.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
if (-not $computer.PartOfDomain) {
    throw "Refusing to continue. $($computer.Name) is not domain-joined. This script sets up the Online Responder for an enterprise CA, which needs AD. Nothing was changed."
}

if ($PSCmdlet.ParameterSetName -eq 'PrepareCa') {
    $caName = Get-CaSetting 'Active'
    $caType = Get-CaSetting 'CAType'
    if ($null -eq $caName -or $null -eq $caType -or ([int]$caType -ne 0 -and [int]$caType -ne 1)) {
        throw 'Refusing to continue. Run -PrepareCa on the enterprise CA. This computer has no enterprise CA configured. Nothing was changed.'
    }

    $netbios = $env:USERDOMAIN
    $account = "$netbios\$ResponderComputer`$"
    try {
        $sid = (New-Object System.Security.Principal.NTAccount($account)).Translate([System.Security.Principal.SecurityIdentifier])
    } catch {
        throw "Refusing to continue. The computer account $account was not found. Join $ResponderComputer to the domain first. Nothing was changed."
    }

    $configNc = ([ADSI]'LDAP://RootDSE').configurationNamingContext
    $templatePath = "LDAP://CN=$template,CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"
    if (-not [System.DirectoryServices.DirectoryEntry]::Exists($templatePath)) {
        throw "Refusing to continue. The $template template was not found in AD. Nothing was changed."
    }

    Write-Host "LAB ONLY. This grants $account Read and Enroll on the $template template in AD,"
    Write-Host "and has the CA '$caName' issue that template. PKI Foundry for AD CS is not running this script."
    $confirm = Read-Host 'Type CONFIRM to continue'
    if ($confirm.Trim() -ine 'CONFIRM') {
        throw 'Confirmation did not match. Nothing was changed.'
    }

    # Certificate-Enrollment and Certificate-AutoEnrollment extended rights.
    $enroll = [Guid]'0e10c968-78fb-11d2-90d4-00c04f79dc55'
    $autoenroll = [Guid]'a05b8cc2-17bc-4802-a710-e7c15ab866a2'
    # PowerShell adapts DirectoryEntry to its LDAP attributes. psbase reaches the .NET members.
    $entry = New-Object System.DirectoryServices.DirectoryEntry($templatePath)
    $entry.psbase.Options.SecurityMasks = [System.DirectoryServices.SecurityMasks]::Dacl
    $security = $entry.psbase.ObjectSecurity
    $security.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($sid, 'GenericRead', 'Allow')))
    $security.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($sid, 'ExtendedRight', 'Allow', $enroll)))
    $security.AddAccessRule((New-Object System.DirectoryServices.ActiveDirectoryAccessRule($sid, 'ExtendedRight', 'Allow', $autoenroll)))
    $entry.psbase.ObjectSecurity = $security
    $entry.psbase.CommitChanges()

    Import-Module ADCSAdministration
    if ($null -eq (Get-CATemplate | Where-Object { $_.Name -eq $template })) {
        Add-CATemplate -Name $template -Force
    }

    Write-Host ''
    Write-Host "$account can enroll for $template, and the CA '$caName' issues it."
    Write-Host "Next: run the install part of this script on $ResponderComputer."
    return
}

if ($PSCmdlet.ParameterSetName -eq 'ExportSerials') {
    $caName = Get-CaSetting 'Active'
    $caType = Get-CaSetting 'CAType'
    if ($null -eq $caName -or $null -eq $caType -or ([int]$caType -ne 0 -and [int]$caType -ne 1)) {
        throw 'Refusing to continue. Run -ExportSerials on the enterprise CA. This computer has no enterprise CA configured. Nothing was changed.'
    }
    $commonName = Get-CaSetting 'CommonName'
    if ([string]::IsNullOrWhiteSpace([string]$commonName)) { $commonName = $caName }
    $target = '\\' + $ResponderComputer + '\' + $serialShare + '\' + (Get-SerialFolderName ([string]$commonName))
    $workFolder = Join-Path $env:ProgramData 'PkiFoundry'
    $worker = Join-Path $workFolder 'Export-LabIssuedSerials.ps1'
    $targetsFile = Join-Path $workFolder 'issued-serials-targets.txt'
    $logFile = Join-Path $workFolder 'issued-serials.log'
    $taskName = 'PKI Foundry - Export issued serial numbers'

    Write-Host "LAB ONLY. This registers the task '$taskName' on this CA. Every $ExportEveryMinutes minutes, as SYSTEM, it lists"
    Write-Host "the certificates '$commonName' issued and writes one empty file per serial number into:"
    Write-Host "  $target"
    Write-Host 'It writes its script into a folder that only SYSTEM and Administrators can change. PKI Foundry for AD CS is not running this script.'
    $confirm = Read-Host 'Type CONFIRM to continue'
    if ($confirm.Trim() -ine 'CONFIRM') {
        throw 'Confirmation did not match. Nothing was changed.'
    }

    # A script that runs as SYSTEM must not sit where a standard user can replace it.
    New-Item -ItemType Directory -Force -Path $workFolder | Out-Null
    $acl = Get-Acl -LiteralPath $workFolder
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($rule in @($acl.Access)) { [void]$acl.RemoveAccessRule($rule) }
    $inherit = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
    foreach ($sidText in @('S-1-5-18', 'S-1-5-32-544')) {
        $sid = New-Object System.Security.Principal.SecurityIdentifier($sidText)
        $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', $inherit, 'None', 'Allow')))
    }
    Set-Acl -LiteralPath $workFolder -AclObject $acl

    $targets = New-Object 'System.Collections.Generic.List[string]'
    if (Test-Path -LiteralPath $targetsFile) {
        foreach ($line in [System.IO.File]::ReadAllLines($targetsFile)) {
            if (-not [string]::IsNullOrWhiteSpace($line)) { $targets.Add($line.Trim()) }
        }
    }
    if (-not ($targets | Where-Object { $_ -ieq $target })) { $targets.Add($target) }
    [System.IO.File]::WriteAllLines($targetsFile, $targets.ToArray(), [System.Text.Encoding]::ASCII)

    $workerCode = @'
#Requires -Version 5.1
# Issued serial number export for the Online Responder. Written by New-LabOnlineResponder.ps1 -ExportSerials.
# Runs as SYSTEM on the CA. Writes one empty file per issued serial number into each folder in issued-serials-targets.txt.
Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'
$folder = Split-Path -Parent $MyInvocation.MyCommand.Path
$log = Join-Path $folder 'issued-serials.log'
function Write-Log([string] $Text) {
    Add-Content -LiteralPath $log -Value ('[' + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss zzz') + '] ' + $Text)
}
try {
    $targets = @([System.IO.File]::ReadAllLines((Join-Path $folder 'issued-serials-targets.txt')) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $raw = & certutil.exe -view -restrict 'Disposition=20' -out SerialNumber csv 2>&1
    if ($LASTEXITCODE -ne 0) { throw ('certutil -view failed: ' + ($raw | Out-String)) }
    # The CSV has a header line and one quoted serial number per line.
    $serials = @($raw | ForEach-Object { ([string]$_).Trim().Trim('"') } | Where-Object { $_ -match '^[0-9a-fA-F]+$' } | ForEach-Object { $_.ToLowerInvariant() })
    $failed = 0
    foreach ($target in $targets) {
        try {
            if (-not (Test-Path -LiteralPath $target)) { throw 'the folder is not reachable' }
            $have = @{}
            foreach ($file in @(Get-ChildItem -LiteralPath $target -File)) { $have[$file.Name.ToLowerInvariant()] = $true }
            $added = 0
            foreach ($serial in $serials) {
                if (-not $have.ContainsKey($serial)) {
                    [System.IO.File]::Create((Join-Path $target $serial)).Dispose()
                    $added++
                }
            }
            Write-Log ($target + ': ' + $serials.Count + ' issued, ' + $added + ' added.')
        }
        catch {
            $failed++
            Write-Log ('FAILED ' + $target + ': ' + $_.Exception.Message)
            try {
                if (-not [System.Diagnostics.EventLog]::SourceExists('PKI-Foundry-Alerts')) { New-EventLog -LogName Application -Source 'PKI-Foundry-Alerts' }
                Write-EventLog -LogName Application -Source 'PKI-Foundry-Alerts' -EventId 4101 -EntryType Error -Message ('The issued serial number export to ' + $target + ' failed: ' + $_.Exception.Message + ' Until it runs, the Online Responder does not answer good for certificates issued since the last export.')
            }
            catch { }
        }
    }
    if ($failed -gt 0) { exit 1 }
}
catch {
    Write-Log ('FAILED: ' + $_.Exception.Message)
    exit 1
}
'@
    [System.IO.File]::WriteAllText($worker, $workerCode, [System.Text.Encoding]::ASCII)

    $action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ('-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' + $worker + '"')
    $trigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) -RepetitionInterval (New-TimeSpan -Minutes $ExportEveryMinutes) -RepetitionDuration (New-TimeSpan -Days 3650)
    $principal = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\SYSTEM' -LogonType ServiceAccount -RunLevel Highest
    $settings = New-ScheduledTaskSettingsSet -StartWhenAvailable -MultipleInstances IgnoreNew -ExecutionTimeLimit (New-TimeSpan -Minutes 30)
    Register-ScheduledTask -TaskName $taskName -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description 'Writes the serial numbers this CA issued into the Online Responder folders in issued-serials-targets.txt (Microsoft KB 2960124).' -Force | Out-Null

    Start-ScheduledTask -TaskName $taskName
    $deadline = (Get-Date).AddMinutes(5)
    do {
        Start-Sleep -Seconds 2
        $state = [string](Get-ScheduledTask -TaskName $taskName).State
    } while ($state -eq 'Running' -and (Get-Date) -lt $deadline)
    $result = (Get-ScheduledTaskInfo -TaskName $taskName).LastTaskResult

    Write-Host ''
    if (Test-Path -LiteralPath $logFile) {
        Get-Content -LiteralPath $logFile -Tail ([Math]::Max(1, $targets.Count)) | ForEach-Object { Write-Host "  $_" }
    }
    if ($result -ne 0) {
        Write-Warning "The first export did not finish (task result $result). Check that the install run ran on $ResponderComputer, which shares $serialShare for this CA's computer account. The task retries every $ExportEveryMinutes minutes."
    } else {
        Write-Host "The task '$taskName' exported the issued serial numbers and runs every $ExportEveryMinutes minutes."
    }
    Write-Host 'This script did not restart the computer.'
    return
}

# Install run, on the responder.
if ($null -ne (Get-CaSetting 'Active')) {
    throw 'Refusing to continue. A certification authority is configured on this computer. The design keeps the Online Responder on its own server. Nothing was changed.'
}

if (-not (Test-Path -LiteralPath $CaCertificate)) {
    throw "Refusing to continue. $CaCertificate was not found. Copy the CA certificate from the PKI web server first. Nothing was changed."
}
$caCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2((Resolve-Path -LiteralPath $CaCertificate).ProviderPath)

foreach ($url in @($CrlUrl) + @($DeltaCrlUrl)) {
    $parsed = $null
    if (-not [Uri]::TryCreate($url, [UriKind]::Absolute, [ref]$parsed) -or $parsed.Scheme -notin @('http', 'ldap')) {
        throw "Refusing to continue. '$url' is not an http:// or ldap:// CRL URL. Nothing was changed."
    }
}

$caName = $CaConfig.Split('\')[1]
$identifier = $caName

# The CA's computer account writes the serial numbers it issued into a folder here.
$caComputer = $CaConfig.Split('\')[0].Split('.')[0]
$caAccount = "$env:USERDOMAIN\$caComputer`$"
try {
    $caSid = (New-Object System.Security.Principal.NTAccount($caAccount)).Translate([System.Security.Principal.SecurityIdentifier])
} catch {
    throw "Refusing to continue. The CA's computer account $caAccount was not found. Check -CaConfig. Nothing was changed."
}
$serialRoot = Join-Path $env:SystemDrive 'OcspIssuedSerials'
$serialDir = Join-Path $serialRoot (Get-SerialFolderName $identifier)

Write-Host "LAB ONLY. This installs the Online Responder on $($computer.Name) and adds a revocation configuration"
Write-Host "named '$identifier' for $CaConfig ($($caCert.Subject)), reading CRLs from:"
@($CrlUrl) + @($DeltaCrlUrl) | ForEach-Object { Write-Host "  $_" }
Write-Host "It shares $serialDir as $serialShare for $caAccount to write issued serial numbers into,"
Write-Host 'turns on Online Responder auditing, and restarts the Online Responder service.'
Write-Host 'If the configuration already exists, it adds the serial number folder and auditing to it.'
Write-Host 'PKI Foundry for AD CS is not running this script.'
$confirm = Read-Host 'Type CONFIRM to continue'
if ($confirm.Trim() -ine 'CONFIRM') {
    throw 'Confirmation did not match. Nothing was changed.'
}

$installed = Get-WindowsFeature -Name ADCS-Online-Cert
if (-not $installed.Installed) {
    $feature = Install-WindowsFeature -Name ADCS-Online-Cert -IncludeManagementTools
    if ([string]$feature.RestartNeeded -eq 'Yes') {
        throw 'The Online Responder role needs a reboot before it can be configured. Reboot this lab machine yourself, then run this script again. This script did not restart the computer.'
    }
    Import-Module ADCSDeployment
    Install-AdcsOnlineResponder -Force | Out-Null
} else {
    Write-Host 'The Online Responder role service is already installed. Adding the revocation configuration only.'
}

# The serial number folder. The Online Responder service runs as NETWORK SERVICE and only reads it; the CA writes its own folder.
$inherit = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
if (-not (Test-Path -LiteralPath $serialRoot)) {
    New-Item -ItemType Directory -Path $serialRoot | Out-Null
    $acl = Get-Acl -LiteralPath $serialRoot
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($rule in @($acl.Access)) { [void]$acl.RemoveAccessRule($rule) }
    foreach ($pair in @(@('S-1-5-18', 'FullControl'), @('S-1-5-32-544', 'FullControl'), @('S-1-5-20', 'ReadAndExecute'))) {
        $sid = New-Object System.Security.Principal.SecurityIdentifier($pair[0])
        $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($sid, $pair[1], $inherit, 'None', 'Allow')))
    }
    Set-Acl -LiteralPath $serialRoot -AclObject $acl
}
New-Item -ItemType Directory -Force -Path $serialDir | Out-Null
$acl = Get-Acl -LiteralPath $serialDir
$acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($caSid, 'Modify', $inherit, 'None', 'Allow')))
Set-Acl -LiteralPath $serialDir -AclObject $acl
if ($null -eq (Get-SmbShare -Name $serialShare -ErrorAction SilentlyContinue)) {
    New-SmbShare -Name $serialShare -Path $serialRoot -FullAccess 'BUILTIN\Administrators' -ChangeAccess $caAccount -Description 'Issued serial numbers for the Online Responder (PKI Foundry lab).' | Out-Null
} else {
    Grant-SmbShareAccess -Name $serialShare -AccountName $caAccount -AccessRight Change -Force | Out-Null
}

# Sets one property in an OCSP property collection, replacing the value it had.
function Set-OcspProperty($Collection, [string] $Name, $Value) {
    try { [void]$Collection.DeleteProperty($Name) } catch { }
    [void]$Collection.CreateProperty($Name, $Value)
}

$admin = New-Object -ComObject 'CertAdm.OCSPAdmin'
$admin.GetConfiguration($computer.Name, $true)
$existingConfig = $null
foreach ($existing in $admin.OCSPCAConfigurationCollection) {
    if ($existing.Identifier -eq $identifier) { $existingConfig = $existing }
}

# Online Responder auditing: service start and stop (1), configuration changes (2), security changes (4), and requests (8).
# The events go to the Security log under Certification Services. Request auditing is busy on a production responder.
try {
    Set-OcspProperty $admin.OCSPServiceProperties 'AuditFilter' 15
} catch {
    Write-Warning "Could not set the Online Responder audit filter: $($_.Exception.Message) Set it in Online Responder Management, Responder Properties, Audit."
}
& auditpol.exe /set "/subcategory:$certServicesAudit" /success:enable /failure:enable | Out-Null
if ($LASTEXITCODE -ne 0) {
    Write-Warning 'auditpol could not turn on Certification Services auditing. Turn it on in the audit policy that applies to this server.'
}

if ($null -ne $existingConfig) {
    $existingProperties = New-Object -ComObject 'CertAdm.OCSPPropertyCollection'
    $existingProperties.InitializeFromProperties($existingConfig.ProviderProperties)
    Set-OcspProperty $existingProperties 'IssuedSerialNumbersDirectories' ([string[]]@($serialDir))
    $existingConfig.ProviderProperties = $existingProperties.GetAllProperties()
    $admin.SetConfiguration($computer.Name, $true)
    Restart-Service -Name OcspSvc
    Write-Host ''
    Write-Host "The revocation configuration '$identifier' already existed. It now reads issued serial numbers from $serialDir,"
    Write-Host 'and Online Responder auditing is on. The Online Responder service was restarted.'
    Write-Host "Next, on $caComputer`: .\New-LabOnlineResponder.ps1 -Lab -ExportSerials -ResponderComputer $($computer.Name)"
    Write-Host 'Until that export runs, the responder does not answer good for certificates from this CA. This script did not restart the computer.'
    return
}

# Signing flags, from certadm.h:
#   OCSP_SF_SILENT 0x001, OCSP_SF_ALLOW_SIGNINGCERT_AUTORENEWAL 0x004, OCSP_SF_AUTODISCOVER_SIGNINGCERT 0x010,
#   OCSP_SF_RESPONDER_ID_NAME 0x080, OCSP_SF_ALLOW_SIGNINGCERT_AUTOENROLLMENT 0x200.
# Together they match the console's "Automatically select a signing certificate" with "Auto-Enroll for an OCSP signing certificate".
$signingFlags = 0x001 -bor 0x004 -bor 0x010 -bor 0x080 -bor 0x200

$config = $admin.OCSPCAConfigurationCollection.CreateCAConfiguration($identifier, $caCert.RawData)
$config.HashAlgorithm = $HashAlgorithm
$config.SigningFlags = $signingFlags
$config.SigningCertificateTemplate = $template
$config.CAConfig = $CaConfig
$config.ReminderDuration = 90
# The Microsoft revocation provider that reads CRLs.
$config.ProviderCLSID = '{4956d17f-88fd-4198-b287-1e6e65883b19}'

$properties = New-Object -ComObject 'CertAdm.OCSPPropertyCollection'
[void]$properties.CreateProperty('BaseCrlUrls', [string[]]$CrlUrl)
if (@($DeltaCrlUrl).Count -gt 0) {
    [void]$properties.CreateProperty('DeltaCrlUrls', [string[]]$DeltaCrlUrl)
}
[void]$properties.CreateProperty('RevocationErrorCode', 0)
# Minutes between CRL refreshes, in milliseconds.
[void]$properties.CreateProperty('RefreshTimeOut', 15 * 60 * 1000)
# Answer good only for serial numbers the CA wrote here (Microsoft KB 2960124).
[void]$properties.CreateProperty('IssuedSerialNumbersDirectories', [string[]]@($serialDir))
$config.ProviderProperties = $properties.GetAllProperties()

$admin.SetConfiguration($computer.Name, $true)
Restart-Service -Name OcspSvc

Write-Host ''
Write-Host "The Online Responder has a revocation configuration for $CaConfig (template: $template, hash: $HashAlgorithm)."
Write-Host "It reads issued serial numbers from $serialDir, and Online Responder auditing is on."
Write-Host "Next, on $caComputer`: .\New-LabOnlineResponder.ps1 -Lab -ExportSerials -ResponderComputer $($computer.Name)"
Write-Host 'Until that export runs, the responder does not answer good for certificates from this CA.'
Write-Host 'Its signing certificate is enrolled in the background. Open the Online Responder Management console and check that the configuration shows Working.'
Write-Host 'Then run certutil -url on a certificate issued after Set-LabCaPublishing.ps1 -OcspUrl, and choose OCSP (from AIA).'
Write-Host 'This script did not restart the computer.'
