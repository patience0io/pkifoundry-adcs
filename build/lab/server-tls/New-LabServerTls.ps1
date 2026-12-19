<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. It builds the Server TLS use case in an isolated lab:
Remote Desktop certificates that every domain computer enrolls for automatically, and an IIS site on
the member server with a certificate for a name you choose, issued only after a CA manager approves it.

1. Run the templates step first with -RdpTemplate and -WebApprovalTemplate, and publish the CRL.
2. Save this file in D:\PkiFoundry on each computer named below. Compare the file hash with the one
   PKI Foundry for AD CS shows:

   Get-FileHash D:\PkiFoundry\New-LabServerTls.ps1 -Algorithm SHA256

3. Run each mode in an elevated Windows PowerShell session, in this order. PKI Foundry for AD CS shows the
   full lines for your design.

   On the domain controller, the Remote Desktop policy and the web name:
     .\New-LabServerTls.ps1 -Lab -Policy -RdpTemplate "P0 Lab - Remote Desktop" -WebName web.corp.local -WebHost LAB-MEM01.corp.local
   On the member server, install IIS and request the web certificate. The request waits:
     .\New-LabServerTls.ps1 -Lab -Request -WebName web.corp.local -TemplateName "P0 Lab - Web Server Approval" -CAConfig "LAB-ISSCA01.corp.local\P0 Lab Issuing CA"
   On the issuing CA, as a CA manager, approve the request ID the last step printed:
     .\New-LabServerTls.ps1 -Lab -Approve -RequestId 12
   On the member server, retrieve the certificate and bind it to the site:
     .\New-LabServerTls.ps1 -Lab -Bind -WebName web.corp.local -CAConfig "LAB-ISSCA01.corp.local\P0 Lab Issuing CA" -RequestId 12
   On any domain computer, see which certificate Remote Desktop uses:
     .\New-LabServerTls.ps1 -Lab -CheckRdp -RdpTemplate "P0 Lab - Remote Desktop"

4. From LAB-CL01, open https://web.corp.local/web/ in Edge, and connect to LAB-MEM01.corp.local with
   Remote Desktop. Neither shows a certificate warning when the chain and the CRL are in place.
#>
#Requires -Version 5.1
#Requires -RunAsAdministrator
<#
.SYNOPSIS
  Remote Desktop certificates and an approved IIS certificate for a lab name. Lab only.

.DESCRIPTION
  PKI Foundry for AD CS copies this file into the lab's folder so you can read it before you run it.
  PKI Foundry for AD CS does not start it.

  -Policy creates the Group Policy "PKI - Remote Desktop Certificate", linked to the domain. It sets
  Computer Configuration, Administrative Templates, Windows Components, Remote Desktop Services,
  Remote Desktop Session Host, Security, "Server authentication certificate template", which writes
  CertTemplateName under HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services. Remote Desktop
  then picks a certificate from that template, and requests one when it has none. With -WebName and
  -WebHost it also adds a DNS alias for the site when this domain controller hosts the zone.

  -Request installs IIS (Web-Server) on this computer, writes a small site under C:\inetpub\LabWeb,
  and submits a request for -WebName to the approval template. The key is created in the computer's
  store with the Microsoft Software Key Storage Provider and cannot be exported. The subject and the
  DNS names come from the request, which is why a CA manager must approve it.

  -Approve runs certutil -resubmit for one request ID on this CA, after showing who asked and for what.

  -Bind retrieves the issued certificate, installs it in the computer's store, and creates the IIS site
  "Lab Web" with an HTTPS binding for -WebName that requires Server Name Indication.

  -CheckRdp refreshes Group Policy and auto-enrollment, then shows the certificate Remote Desktop uses
  (Win32_TSGeneralSetting SSLCertificateSHA1Hash) and the template it came from. It changes nothing else.
  This script does not restart a service or the computer.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [Alias('ConfirmIntent')]
    [switch] $Lab,

    [Parameter(Mandatory = $true, ParameterSetName = 'Policy')]
    [switch] $Policy,

    [Parameter(Mandatory = $true, ParameterSetName = 'Request')]
    [switch] $Request,

    [Parameter(Mandatory = $true, ParameterSetName = 'Approve')]
    [switch] $Approve,

    [Parameter(Mandatory = $true, ParameterSetName = 'Bind')]
    [switch] $Bind,

    [Parameter(Mandatory = $true, ParameterSetName = 'CheckRdp')]
    [switch] $CheckRdp,

    [Parameter(Mandatory = $true, ParameterSetName = 'Policy')]
    [Parameter(ParameterSetName = 'CheckRdp')]
    [ValidateLength(1, 64)]
    [string] $RdpTemplate,

    [Parameter(ParameterSetName = 'Policy')]
    [Parameter(Mandatory = $true, ParameterSetName = 'Request')]
    [Parameter(Mandatory = $true, ParameterSetName = 'Bind')]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9.-]*[A-Za-z0-9]$')]
    [string] $WebName,

    [Parameter(ParameterSetName = 'Policy')]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9.-]*[A-Za-z0-9]$')]
    [string] $WebHost,

    [Parameter(Mandatory = $true, ParameterSetName = 'Request')]
    [ValidateLength(1, 64)]
    [string] $TemplateName,

    [Parameter(Mandatory = $true, ParameterSetName = 'Request')]
    [Parameter(Mandatory = $true, ParameterSetName = 'Bind')]
    [string] $CAConfig,

    [Parameter(Mandatory = $true, ParameterSetName = 'Approve')]
    [Parameter(Mandatory = $true, ParameterSetName = 'Bind')]
    [ValidateRange(1, 2147483647)]
    [int] $RequestId,

    [string] $SiteName = 'Lab Web',

    [string] $SitePath = 'C:\inetpub\LabWeb',

    [string] $GpoName = 'PKI - Remote Desktop Certificate',

    [string] $WorkDir = ''
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$baseDir = if ([string]::IsNullOrWhiteSpace($WorkDir)) { (Get-Location).ProviderPath } else { $WorkDir.TrimEnd('\') }
$folder = Join-Path $baseDir 'server-tls'
$siteName = $SiteName
$sitePath = $SitePath
$gpoName = $GpoName

function Refuse([string] $Why) {
    throw "Refusing to continue. $Why Nothing was changed."
}

function Confirm-Typed([string] $Prompt, [string] $Expected) {
    $typed = Read-Host 'Type CONFIRM to continue'
    if ($typed.Trim() -ine 'CONFIRM') {
        throw 'Confirmation did not match. Nothing was changed.'
    }
}

if (-not $Lab) {
    Refuse 'Read this script, then pass -Lab if this computer is in an isolated lab.'
}

$computer = Get-CimInstance -ClassName Win32_ComputerSystem
Write-Host 'LAB ONLY. PKI Foundry for AD CS is not running this script.'

if ($PSCmdlet.ParameterSetName -eq 'Policy') {
    if ($computer.DomainRole -lt 4) {
        Refuse 'Run -Policy on a lab domain controller.'
    }
    Import-Module GroupPolicy
    Import-Module ActiveDirectory
    $domain = Get-ADDomain
    Write-Host "This creates the Group Policy '$gpoName' for $($domain.DNSRoot): Remote Desktop uses certificates from '$RdpTemplate'."
    Confirm-Typed 'Type the template name again to continue' $RdpTemplate
    if ($null -eq (Get-GPO -Name $gpoName -ErrorAction SilentlyContinue)) {
        New-GPO -Name $gpoName -Comment 'Lab only. Remote Desktop server authentication certificates from the lab template.' | Out-Null
    }
    Set-GPRegistryValue -Name $gpoName -Key 'HKLM\SOFTWARE\Policies\Microsoft\Windows NT\Terminal Services' -ValueName 'CertTemplateName' -Type String -Value $RdpTemplate | Out-Null
    $links = @((Get-GPInheritance -Target $domain.DistinguishedName).GpoLinks | ForEach-Object { $_.DisplayName })
    if ($links -notcontains $gpoName) {
        New-GPLink -Name $gpoName -Target $domain.DistinguishedName -LinkEnabled Yes | Out-Null
    }
    Write-Host "Linked '$gpoName' to $($domain.DNSRoot)."

    if (-not [string]::IsNullOrWhiteSpace($WebName) -and -not [string]::IsNullOrWhiteSpace($WebHost)) {
        $zone = [string]$domain.DNSRoot
        $suffix = '.' + $zone
        if (-not $WebName.EndsWith($suffix, [StringComparison]::OrdinalIgnoreCase)) {
            Write-Host "$WebName is not in $zone. Add its DNS record yourself, pointing at $WebHost."
        }
        elseif ($null -eq (Get-Command Add-DnsServerResourceRecordCName -ErrorAction SilentlyContinue) -or
            $null -eq (Get-DnsServerZone -Name $zone -ErrorAction SilentlyContinue)) {
            Write-Host "This domain controller does not host the $zone zone. Add a CNAME $WebName pointing at $WebHost on your DNS server."
        }
        else {
            $label = $WebName.Substring(0, $WebName.Length - $suffix.Length)
            if ($null -eq (Get-DnsServerResourceRecord -ZoneName $zone -Name $label -ErrorAction SilentlyContinue)) {
                Add-DnsServerResourceRecordCName -ZoneName $zone -Name $label -HostNameAlias $WebHost
                Write-Host "Added the DNS alias $WebName for $WebHost."
            }
            else {
                Write-Host "$WebName already has a DNS record. It was not changed."
            }
        }
    }
    Write-Host 'Domain computers apply the policy at their next refresh. Run -CheckRdp on one to see it.'
    return
}

if ($PSCmdlet.ParameterSetName -eq 'Approve') {
    if ($null -eq (Get-Service -Name CertSvc -ErrorAction SilentlyContinue)) {
        Refuse 'Run -Approve on the lab enterprise CA.'
    }
    Write-Host "Request $RequestId on this CA:"
    & certutil.exe -view -restrict "RequestId=$RequestId" -out 'RequestID,RequesterName,CommonName,DispositionMessage,CertificateTemplate' | Write-Host
    Write-Host 'Approving issues the certificate with the names in the request. Check them before you approve.'
    Confirm-Typed 'Type the request ID again to approve it' ([string]$RequestId)
    & certutil.exe -resubmit $RequestId
    if ($LASTEXITCODE -ne 0) {
        throw "certutil could not approve request $RequestId (exit $LASTEXITCODE). You need Issue and Manage Certificates on this CA."
    }
    Write-Host "Approved request $RequestId. Retrieve it on the computer that asked, with -Bind."
    return
}

if ($PSCmdlet.ParameterSetName -eq 'CheckRdp') {
    if (-not $computer.PartOfDomain) {
        Refuse "$($computer.Name) is not domain-joined."
    }
    & gpupdate.exe /target:computer /force | Out-Null
    & certutil.exe -pulse | Out-Null
    Start-Sleep -Seconds 10
    $setting = Get-CimInstance -Namespace root\cimv2\TerminalServices -ClassName Win32_TSGeneralSetting -Filter "TerminalName='RDP-tcp'"
    $hash = [string]$setting.SSLCertificateSHA1Hash
    $certificate = Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Thumbprint -eq $hash }
    if ($null -eq $certificate) {
        $certificate = Get-ChildItem 'Cert:\LocalMachine\Remote Desktop' -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $hash }
    }
    if ($null -eq $certificate) {
        Write-Warning "Remote Desktop uses certificate $hash, which is not in the computer's Personal store."
        return
    }
    $template = $certificate.Extensions | Where-Object { $_.Oid.Value -eq '1.3.6.1.4.1.311.21.7' } | ForEach-Object { $_.Format($false) }
    Write-Host "Remote Desktop uses: $($certificate.Subject), issued by $($certificate.Issuer), valid until $($certificate.NotAfter)."
    Write-Host "Template: $template"
    if ($certificate.Issuer -eq $certificate.Subject) {
        Write-Warning 'That is the self-signed certificate. The policy may not have applied yet, or the enrollment is still pending. Run this again in a few minutes.'
    }
    elseif (-not [string]::IsNullOrWhiteSpace($RdpTemplate) -and ([string]$template) -notmatch [regex]::Escape($RdpTemplate)) {
        Write-Warning "It does not come from '$RdpTemplate'. A certificate you selected by hand takes precedence over the policy."
    }
    else {
        Write-Host "Connect from your client machine with this server's DNS name ($($computer.Name).$($computer.Domain)). The connection shows no certificate warning."
    }
    return
}

# Request and Bind run on the member server that hosts the site.
if (-not $computer.PartOfDomain) {
    Refuse "$($computer.Name) is not domain-joined."
}
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$fqdn = "$($computer.Name).$($computer.Domain)"

if ($PSCmdlet.ParameterSetName -eq 'Request') {
    Write-Host "This installs IIS on $($computer.Name) and requests a certificate for $WebName and $fqdn from '$TemplateName'."
    Confirm-Typed 'Type the web name again to continue' $WebName
    $feature = Get-WindowsFeature -Name Web-Server
    if (-not $feature.Installed) {
        Install-WindowsFeature -Name Web-Server -IncludeManagementTools | Out-Null
        Write-Host 'Installed IIS.'
    }
    New-Item -ItemType Directory -Path (Join-Path $sitePath 'web') -Force | Out-Null
    $page = "<!DOCTYPE html><html><head><title>Lab Web</title></head><body><h1>Lab Web</h1><p>Served over HTTPS by $($computer.Name) as $WebName.</p><p>Open the padlock to see the certificate and the lab chain behind it.</p></body></html>"
    Set-Content -Path (Join-Path $sitePath 'web\index.html') -Value $page -Encoding ASCII
    Set-Content -Path (Join-Path $sitePath 'index.html') -Value '<!DOCTYPE html><html><body><a href="/web/">Lab Web</a></body></html>' -Encoding ASCII

    $inf = Join-Path $folder 'web.inf'
    # Read the template's CNG algorithm & minimum key size from AD (fallback to template name hint) so ECDSA-P384, RSA, and ML-DSA templates generate matching keys.
    $alg = 'RSA'
    $minKey = 2048
    try {
        Add-Type -AssemblyName System.DirectoryServices
        $configNc = [string]([ADSI]'LDAP://RootDSE').configurationNamingContext
        $tplPath = "LDAP://CN=$TemplateName,CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"
        if ([System.DirectoryServices.DirectoryEntry]::Exists($tplPath)) {
            $tplEntry = New-Object System.DirectoryServices.DirectoryEntry($tplPath)
            try {
                if ($tplEntry.Properties.Contains('msPKI-Minimal-Key-Size') -and $tplEntry.Properties['msPKI-Minimal-Key-Size'].Count -gt 0) {
                    $minKey = [int]$tplEntry.Properties['msPKI-Minimal-Key-Size'][0]
                }
                if ($tplEntry.Properties.Contains('msPKI-RA-Application-Policies') -and $tplEntry.Properties['msPKI-RA-Application-Policies'].Count -gt 0) {
                    $raPol = [string]$tplEntry.Properties['msPKI-RA-Application-Policies'][0]
                    $m = [regex]::Match($raPol, 'msPKI-Asymmetric-Algorithm`PZPWSTR`([^`]+)`')
                    if ($m.Success) { $alg = $m.Groups[1].Value }
                }
            } finally { $tplEntry.Close() }
        }
    } catch { }
    if ($alg -eq 'RSA') {
        if ($TemplateName -match 'ECDSA[-_]?P256')     { $alg = 'ECDSA_P256'; $minKey = 256 }
        elseif ($TemplateName -match 'ECDSA[-_]?P384') { $alg = 'ECDSA_P384'; $minKey = 384 }
        elseif ($TemplateName -match 'ECDSA[-_]?P521') { $alg = 'ECDSA_P521'; $minKey = 521 }
        elseif ($TemplateName -match 'ML-DSA[-:]?44')  { $alg = 'ML-DSA:44';  $minKey = 10496 }
        elseif ($TemplateName -match 'ML-DSA[-:]?65')  { $alg = 'ML-DSA:65';  $minKey = 15616 }
        elseif ($TemplateName -match 'ML-DSA[-:]?87')  { $alg = 'ML-DSA:87';  $minKey = 20736 }
    }

    $reqLines = New-Object 'System.Collections.Generic.List[string]'
    $reqLines.Add('[Version]')
    $reqLines.Add('Signature="$Windows NT$"')
    $reqLines.Add('')
    $reqLines.Add('[NewRequest]')
    $reqLines.Add("Subject = ""CN=$WebName""")
    $reqLines.Add("KeyAlgorithm = $alg")
    if ($alg -like 'ML-DSA:*') {
        $reqLines.Add('KeyUsage = 0x80')
    } else {
        $keyLen = switch ($alg) {
            'ECDSA_P256' { 256 }
            'ECDSA_P384' { 384 }
            'ECDSA_P521' { 521 }
            default      { if ($minKey -ge 2048) { $minKey } else { 2048 } }
        }
        $hashAlg = switch ($alg) {
            'ECDSA_P384' { 'sha384' }
            'ECDSA_P521' { 'sha512' }
            default      { 'sha256' }
        }
        $reqLines.Add("KeyLength = $keyLen")
        $reqLines.Add("HashAlgorithm = $hashAlg")
        if ($alg -like 'ECDSA_*') {
            $reqLines.Add('KeyUsage = 0x80')
        }
    }
    $reqLines.Add('ProviderName = "Microsoft Software Key Storage Provider"')
    $reqLines.Add('MachineKeySet = TRUE')
    $reqLines.Add('Exportable = FALSE')
    $reqLines.Add('RequestType = PKCS10')
    $reqLines.Add('')
    $reqLines.Add('[Extensions]')
    $reqLines.Add('2.5.29.17 = "{text}"')
    $reqLines.Add("_continue_ = ""dns=$WebName&""")
    $reqLines.Add("_continue_ = ""dns=$fqdn""")
    $reqLines.Add('')
    $reqLines.Add('[RequestAttributes]')
    $reqLines.Add("CertificateTemplate = ""$TemplateName""")
    Set-Content -Path $inf -Value ($reqLines.ToArray()) -Encoding ASCII
    $req = Join-Path $folder 'web.req'
    $newOut = & certreq.exe -new -q -f $inf $req 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw "certreq could not create the request for '$TemplateName' ($alg, exit $LASTEXITCODE). $newOut"
    }
    $answer = & certreq.exe -submit -q -config $CAConfig $req (Join-Path $folder 'web.cer') 2>&1 | Out-String
    Write-Host $answer
    if ($answer -notmatch 'RequestId:\s*"?(\d+)') {
        throw 'certreq did not report a request ID. Check the template name and that this computer can reach the CA.'
    }
    $id = $Matches[1]
    Set-Content -Path (Join-Path $folder 'request-id.txt') -Value $id -Encoding ASCII
    Write-Host "Request $id is waiting for a CA manager. On the CA, run -Approve -RequestId $id, then -Bind -RequestId $id here."
    return
}

# Bind.
Write-Host "This retrieves request $RequestId and binds it to the IIS site '$siteName' for https://$WebName/."
Confirm-Typed 'Type the web name again to continue' $WebName
$cer = Join-Path $folder 'web.cer'
$answer = & certreq.exe -retrieve -q -f -config $CAConfig $RequestId $cer 2>&1 | Out-String
if ($LASTEXITCODE -ne 0 -or -not (Test-Path $cer)) {
    Write-Host $answer
    throw "Request $RequestId is not issued yet. Approve it on the CA first."
}
$acceptOut = & certreq.exe -accept -q -machine $cer 2>&1 | Out-String
if ($LASTEXITCODE -ne 0 -and ($acceptOut -match '0x800b0109|CERT_E_UNTRUSTEDROOT')) {
    Write-Host 'Refreshing Computer Group Policy so this server pulls the enterprise trusted root CA from Active Directory...'
    & gpupdate.exe /target:computer /force 2>&1 | Out-Null
    & certutil.exe -pulse 2>&1 | Out-Null
    $acceptOut = & certreq.exe -accept -q -machine $cer 2>&1 | Out-String
}
if ($LASTEXITCODE -ne 0) {
    throw "certreq could not install the certificate (exit $LASTEXITCODE). If this is CERT_E_UNTRUSTEDROOT, confirm the root CA was published to AD (certutil -dspublish -f <root.crt> RootCA) and run gpupdate /target:computer /force. $acceptOut"
}
$issued = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($cer)
$thumbprint = $issued.Thumbprint
if ($null -eq (Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.Thumbprint -eq $thumbprint -and $_.HasPrivateKey })) {
    throw 'The certificate is installed without its private key. Run -Request and -Bind on the same computer.'
}

Import-Module WebAdministration
if ($null -eq (Get-Website -Name $siteName -ErrorAction SilentlyContinue)) {
    New-Website -Name $siteName -PhysicalPath $sitePath -HostHeader $WebName -Port 443 -Ssl -SslFlags 1 | Out-Null
    Write-Host "Created the IIS site '$siteName' on HTTPS 443 for $WebName."
}
$binding = Get-WebBinding -Name $siteName -Protocol https -HostHeader $WebName
if ($null -eq $binding) {
    New-WebBinding -Name $siteName -Protocol https -Port 443 -HostHeader $WebName -SslFlags 1
    $binding = Get-WebBinding -Name $siteName -Protocol https -HostHeader $WebName
}
$binding.AddSslCertificate($thumbprint, 'My')
Write-Host "Bound $($issued.Subject) ($thumbprint) to https://$WebName/, valid until $($issued.NotAfter)."
Write-Host "From LAB-CL01, open https://$WebName/web/ in Edge. The padlock shows the lab chain and no warning."
