<#
HOW TO USE
PKI Foundry for AD CS does not run this file. You do. This is a strictly READ-ONLY assessment collector
for an existing Active Directory PKI environment. It makes zero changes to AD, AD CS, IIS, or
local configuration and writes only the JSON summary file at -OutputPath.

Recommended: create and work from C:\Temp\PkiFoundry so scripts and JSON outputs stay together
and never land in C:\Windows\System32:

  New-Item -ItemType Directory -Force -Path C:\Temp\PkiFoundry | Out-Null
  Set-Location C:\Temp\PkiFoundry

Targeted assessment scopes (append -Detailed or -Verbose for step-by-step console diagnostics):

  1) Forest-wide AD CA, Trust Store & Published Template Crypto-Floor Inventory (domain-joined machine):
     .\Get-PkiPostureAssessment.ps1 -Scope AdInventory -OutputPath .\ad-pki-inventory.json -Detailed
     (Multi-forest? Add -ForestDnsName <target.forest.fqdn>)

  2) Offline Standalone Root CA SubCA Ledger Audit (run on Standalone Root CA):
     .\Get-PkiPostureAssessment.ps1 -Scope RootAudit -OutputPath .\root-subca-ledger.json -Detailed

  3) On-network revocation reachability (probes discovered HTTP CDP/AIA/OCSP + optional certutil -verify):
     .\Get-PkiPostureAssessment.ps1 -Scope RevocationVerify -NetworkContext OnNetwork -OutputPath .\rev-onnet.json -Detailed

  4) Off-network revocation reachability (run from an external/non-domain machine with your HTTP URLs):
     .\Get-PkiPostureAssessment.ps1 -Scope RevocationVerify -NetworkContext OffNetwork -RevocationUrls "http://pki.example.com/pki/ca.crl" -OutputPath .\rev-offnet.json -Detailed

  5) Per-CA local host security controls + issued leaf certificate sampling (run on each active Issuing CA):
     .\Get-PkiPostureAssessment.ps1 -Scope LocalCa -OutputPath ".\ca-$env:COMPUTERNAME.json" -Detailed

  Or collect AD + Local CA in one pass (-Scope All, the default):
     .\Get-PkiPostureAssessment.ps1 -OutputPath .\pki-assessment.json -Detailed

Then import one or more JSON files into PKI Foundry for AD CS -> Assess an Existing PKI.
This script downloads nothing to disk, makes no changes, and does not restart the computer.
#>
#Requires -Version 5.1
<#
.SYNOPSIS
  Read-only AD CS PKI posture, AD trust-store, template crypto-floor, Root SubCA ledger, revocation, and local CA collector.
#>
[CmdletBinding()]
param(
    [string] $OutputPath = 'C:\Temp\PkiFoundry\pki-assessment.json',
    [ValidateSet('All', 'AdInventory', 'RootAudit', 'RevocationVerify', 'LocalCa')]
    [string] $Scope = 'All',
    [ValidateSet('OnNetwork', 'OffNetwork')]
    [string] $NetworkContext = 'OnNetwork',
    [string] $ForestDnsName = '',
    [string] $SampleCertPath = '',
    [string[]] $RevocationUrls = @(),
    [switch] $Detailed
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

$defaultWorkDir = 'C:\Temp\PkiFoundry'

function Write-Detail([string] $Message) {
    if ($Detailed) {
        Write-Host "  [detail] $Message" -ForegroundColor DarkGray
    }
    Write-Verbose $Message
}

function Get-SafeCount($Collection) {
    if ($null -eq $Collection) { return 0 }
    if ($Collection -is [System.Collections.ICollection]) { return $Collection.Count }
    return (@($Collection)).Length
}

function Resolve-SafeOutputPath([string] $RequestedPath) {
    $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($RequestedPath)
    $sysRoot = [System.Environment]::GetFolderPath('Windows')
    if (-not [string]::IsNullOrWhiteSpace($sysRoot) -and $full.StartsWith($sysRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
        $fileName = Split-Path -Leaf $full
        if ([string]::IsNullOrWhiteSpace($fileName)) { $fileName = 'pki-assessment.json' }
        $redirected = Join-Path $defaultWorkDir $fileName
        Write-Warning "Current directory is inside '$sysRoot'. Redirecting output from '$full' to '$redirected' so system folders stay clean."
        return $redirected
    }
    return $full
}

$notes = New-Object 'System.Collections.Generic.List[string]'

# Detect hostname and domain membership safely (with fallback if CIM/WMI is restricted)
$hostName = $env:COMPUTERNAME
$partOfDomain = $false
$joinedDomain = ''
try {
    $computer = Get-CimInstance -ClassName Win32_ComputerSystem -ErrorAction Stop
    if ($null -ne $computer) {
        if (-not [string]::IsNullOrWhiteSpace($computer.Name)) { $hostName = [string]$computer.Name }
        $partOfDomain = [bool]$computer.PartOfDomain
        if ($partOfDomain -and -not [string]::IsNullOrWhiteSpace($computer.Domain)) {
            $joinedDomain = [string]$computer.Domain
        }
    }
}
catch {
    Write-Detail "Win32_ComputerSystem query unavailable ($($_.Exception.Message)); falling back to .NET DirectoryServices domain detection."
    try {
        $domObj = [System.DirectoryServices.ActiveDirectory.Domain]::GetComputerDomain()
        if ($null -ne $domObj) {
            $partOfDomain = $true
            $joinedDomain = [string]$domObj.Name
        }
    } catch {
        $partOfDomain = $false
    }
}

Write-Host "PKI Foundry for AD CS - Read-Only Assessment Collector" -ForegroundColor Cyan
Write-Host "Host: $hostName | Scope: $Scope | Network: $NetworkContext | Domain-joined: $partOfDomain$(if ($partOfDomain) { " ($joinedDomain)" } else { '' })"

# Guard: catch accidentally running AD-dependent scopes on an offline/workgroup machine (such as an Offline Root CA)
$caConfigRoot = 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration'
$hasLocalCertSvc = (Test-Path -LiteralPath $caConfigRoot)
if ($Scope -eq 'AdInventory' -and -not $partOfDomain -and [string]::IsNullOrWhiteSpace($ForestDnsName)) {
    $hint = if ($hasLocalCertSvc) {
        " This machine has local Certificate Services installed (likely an Offline Standalone Root CA). To audit unrevoked SubCA certificates on an Offline Root CA, run:`r`n  .\Get-PkiPostureAssessment.ps1 -Scope RootAudit -OutputPath $defaultWorkDir\root-subca-ledger.json -Detailed"
    } else {
        " Run -Scope AdInventory on a domain-joined workstation, jump server, or Domain Controller (or pass -ForestDnsName <forest.fqdn> if an LDAP path is reachable)."
    }
    throw "Cannot run -Scope AdInventory: '$hostName' is not joined to an Active Directory domain and no -ForestDnsName was specified.$hint"
}
if ($Scope -eq 'All' -and -not $partOfDomain -and [string]::IsNullOrWhiteSpace($ForestDnsName)) {
    if ($hasLocalCertSvc) {
        Write-Warning "'$hostName' is a workgroup machine with local CertSvc (looks like an Offline Standalone Root CA). Active Directory discovery cannot run here; inspect AD from a domain-joined machine (-Scope AdInventory), or run -Scope RootAudit here to audit issued SubCAs."
        $notes.Add("Warning: -Scope All was run on workgroup/offline host '$hostName'. AD discovery was skipped; run -Scope AdInventory on a domain-joined host and -Scope RootAudit on this Offline Root CA.")
    }
    else {
        throw "Cannot discover an Active Directory forest or local CA: '$hostName' is not domain-joined and has no local CertSvc. Run this script on a domain-joined machine (-Scope AdInventory), an Issuing CA (-Scope LocalCa), an Offline Root CA (-Scope RootAudit), or pass -Scope RevocationVerify -NetworkContext OffNetwork -RevocationUrls <urls>."
    }
}

$forestDns = ''
$discoveredForests = New-Object 'System.Collections.Generic.List[string]'
$hierarchy = $null
$keyAlgorithm = $null
$hasParallelMlDsa = $null
$rootValidityYears = $null
$issuingValidityYears = $null
$kspMode = $null
$kspProvider = ''
$localCaThumbprint = ''
$localCaIsRoot = $null
$hasHttpCdp = $null
$httpCdpUrl = ''
$hasOcsp = $null
$hasPqcOcsp = $null
$hasRedundantHttpRevocation = $null
$hasRedundantIssuingCa = $null
$hasRedundantOcsp = $null
$localCaInspected = $false
$localCaName = ''
$hasRoleSeparation = $null
$hasCaAuditing = $null
$hasStaticRpc = $null
$hasAutomatedDbBackup = $null
$hasCrlAutomation = $null
$hasPkiAlerting = $null
$onNetworkRevocationVerified = $null
$offNetworkRevocationVerified = $null
$meetsCnsa10Floor = $null

$discoveredIssuingCas = New-Object 'System.Collections.Generic.List[object]'
$adTrustEntries = New-Object 'System.Collections.Generic.List[object]'
$discoveredRevocationUrls = New-Object 'System.Collections.Generic.List[string]'
$revocationProbes = New-Object 'System.Collections.Generic.List[object]'
$flaggedTemplates = New-Object 'System.Collections.Generic.List[object]'
$publishedTemplateSecurity = New-Object 'System.Collections.Generic.List[object]'
$rootIssuedSubCas = New-Object 'System.Collections.Generic.List[object]'
$publishedTemplateTotal = 0
$leafSampleCount = 0
$leafWeakKeyCount = 0
$leafSha1Count = 0
$seenRevUrls = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)

function Get-RegValue([string] $Path, [string] $Name) {
    if (-not (Test-Path -LiteralPath $Path)) { return $null }
    $item = Get-ItemProperty -LiteralPath $Path -Name $Name -ErrorAction SilentlyContinue
    if ($null -eq $item) { return $null }
    $prop = $item.PSObject.Properties[$Name]
    if ($null -eq $prop) { return $null }
    return $prop.Value
}

function Get-AdPropValues([System.DirectoryServices.DirectoryEntry] $Entry, [string] $Name) {
    $result = New-Object 'System.Collections.Generic.List[object]'
    if ($null -eq $Entry) { return ,$result }
    try {
        if ($Entry.Properties.Contains($Name)) {
            $col = $Entry.Properties[$Name]
            if ($null -ne $col) {
                foreach ($v in $col) {
                    if ($null -ne $v) { $result.Add($v) }
                }
            }
        }
    } catch { }
    return ,$result
}

function Get-AdPropString([System.DirectoryServices.DirectoryEntry] $Entry, [string] $Name, [string] $Default = '') {
    $vals = Get-AdPropValues $Entry $Name
    if ($vals.Count -gt 0) { return [string]$vals[0] }
    return $Default
}

function Get-TemplateEnrollmentShape([System.DirectoryServices.DirectoryEntry] $Entry) {
    $nameFlag = 0
    $enrollFlag = 0
    $nameVals = Get-AdPropValues $Entry 'msPKI-Certificate-Name-Flag'
    if ($nameVals.Count -gt 0) { $nameFlag = [int]$nameVals[0] }
    $enrollVals = Get-AdPropValues $Entry 'msPKI-Enrollment-Flag'
    if ($enrollVals.Count -gt 0) { $enrollFlag = [int]$enrollVals[0] }
    $supplies = (($nameFlag -band 1) -eq 1)
    $approval = (($enrollFlag -band 2) -eq 2)
    $nonAdmin = $false
    try {
        $Entry.psbase.Options.SecurityMasks = [System.DirectoryServices.SecurityMasks]::Dacl
        $rules = @($Entry.psbase.ObjectSecurity.GetAccessRules($true, $true, [System.Security.Principal.SecurityIdentifier]))
        $enroll = [Guid]'0e10c968-78fb-11d2-90d4-00c04f79dc55'
        foreach ($rule in $rules) {
            if ([string]$rule.AccessControlType -ne 'Allow') { continue }
            if ($rule.ObjectType -ne $enroll) { continue }
            $sid = [string]$rule.IdentityReference
            if ($sid -match '-512$' -or $sid -match '-519$') { continue }
            $nonAdmin = $true
        }
    } catch { }
    return [pscustomobject]@{ Supplies = $supplies; Approval = $approval; NonAdmin = $nonAdmin }
}

function Get-AlgorithmLabel([System.Security.Cryptography.X509Certificates.X509Certificate2] $Cert) {
    $oid = [string]$Cert.PublicKey.Oid.Value
    switch ($oid) {
        '2.16.840.1.101.3.4.3.17' { return 'ML-DSA-44' }
        '2.16.840.1.101.3.4.3.18' { return 'ML-DSA-65' }
        '2.16.840.1.101.3.4.3.19' { return 'ML-DSA-87' }
        '1.2.840.10045.2.1' {
            $bits = 0
            try {
                $ecdsa = [System.Security.Cryptography.X509Certificates.ECDsaCertificateExtensions]::GetECDsaPublicKey($Cert)
                if ($null -ne $ecdsa) { $bits = $ecdsa.KeySize }
            } catch { }
            if ($bits -eq 0) {
                $paramText = $Cert.PublicKey.EncodedParameters.Format($false)
                if ($paramText -match '1\.3\.132\.0\.35|P-?521|secp521') { $bits = 521 }
                elseif ($paramText -match '1\.3\.132\.0\.34|P-?384|secp384') { $bits = 384 }
                else { $bits = 256 }
            }
            if ($bits -ge 521) { return 'ECDSA-P521' }
            if ($bits -ge 384) { return 'ECDSA-P384' }
            return 'ECDSA-P256'
        }
        default {
            $bits = 0
            try {
                $rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($Cert)
                if ($null -ne $rsa) { $bits = $rsa.KeySize }
            } catch { }
            if ($bits -eq 0) {
                try { $bits = $Cert.PublicKey.Key.KeySize } catch { $bits = 2048 }
            }
            if ($bits -ge 4096) { return 'RSA-4096' }
            if ($bits -ge 3072) { return 'RSA-3072' }
            if ($bits -ge 2048) { return 'RSA-2048' }
            return "RSA-$bits"
        }
    }
}

function Get-CertListFromEntry([System.DirectoryServices.DirectoryEntry] $Entry, [string] $AttrName = 'cACertificate') {
    $list = New-Object 'System.Collections.Generic.List[System.Security.Cryptography.X509Certificates.X509Certificate2]'
    $vals = Get-AdPropValues $Entry $AttrName
    foreach ($item in $vals) {
        if ($item -is [byte[]]) {
            try { $list.Add((New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(,[byte[]]$item))) } catch { }
        }
    }
    return ,$list
}

function Get-CnFromSubject([string] $Subject, [string] $Fallback) {
    if (-not [string]::IsNullOrWhiteSpace($Subject) -and $Subject -match 'CN=([^,]+)') {
        return $Matches[1].Trim()
    }
    return $Fallback
}

function New-TrustEntryObject(
    [string] $Store,
    [string] $FallbackName,
    [string] $DnsHostName,
    [System.Security.Cryptography.X509Certificates.X509Certificate2] $Cert,
    [int] $TemplateCount) {

    $alg = Get-AlgorithmLabel $Cert
    $sigAlg = [string]$Cert.SignatureAlgorithm.FriendlyName
    if ([string]::IsNullOrWhiteSpace($sigAlg)) { $sigAlg = [string]$Cert.SignatureAlgorithm.Value }
    $isSha1 = ($sigAlg -match 'sha1' -or $Cert.SignatureAlgorithm.Value -in @('1.2.840.113549.1.1.5', '1.2.840.10045.4.1', '1.3.14.3.2.29'))
    $isWeak = ($alg -match '^RSA-(512|1024|1536)$')
    $nowUtc = (Get-Date).ToUniversalTime()
    $isExpired = ($Cert.NotAfter.ToUniversalTime() -lt $nowUtc)
    $valYears = [math]::Max(1, [int][math]::Round(($Cert.NotAfter - $Cert.NotBefore).TotalDays / 365.25))
    $cn = Get-CnFromSubject $Cert.Subject $FallbackName

    return [ordered]@{
        store                  = $Store
        caName                 = $cn
        subject                = $Cert.Subject
        issuer                 = $Cert.Issuer
        dnsHostName            = $DnsHostName
        thumbprint             = $Cert.Thumbprint
        algorithm              = $alg
        signatureHash          = $sigAlg
        notBeforeUtc           = $Cert.NotBefore.ToUniversalTime().ToString('yyyy-MM-dd')
        notAfterUtc            = $Cert.NotAfter.ToUniversalTime().ToString('yyyy-MM-dd')
        validityYears          = $valYears
        isSelfSigned           = ($Cert.Subject -eq $Cert.Issuer)
        isExpired              = $isExpired
        isSha1                 = $isSha1
        isWeakKey              = $isWeak
        publishedTemplateCount = $TemplateCount
    }
}

function Add-RevocationUrl([string] $Url) {
    if ([string]::IsNullOrWhiteSpace($Url)) { return }
    $clean = $Url.Trim()
    if ($seenRevUrls.Add($clean)) {
        $discoveredRevocationUrls.Add($clean)
    }
}

function Get-CertRevocationUrls([System.Security.Cryptography.X509Certificates.X509Certificate2] $Cert) {
    $urls = New-Object 'System.Collections.Generic.List[string]'
    if ($null -eq $Cert) { return ,$urls }
    foreach ($ext in $Cert.Extensions) {
        if ($ext.Oid.Value -notin @('2.5.29.31', '1.3.6.1.5.5.7.1.1')) { continue }
        $lines = ($ext.Format($true)) -split "`r?`n"
        foreach ($line in $lines) {
            if ($line -match 'URL\s*=\s*(.+)$') {
                $raw = $Matches[1].Trim()
                # Windows Format($true) prints: "URL=http://host/has spaces.crl (http://host/has%20spaces.crl)"
                if ($raw -match '\(((?:https?|ldap)://[^)]+)\)\s*$') {
                    $raw = $Matches[1].Trim()
                }
                else {
                    $raw = $raw.TrimEnd(')', ',', ';', ' ')
                }
                if ($raw -match '^https?://') {
                    $raw = $raw -replace ' ', '%20'
                }
                if ($raw -match '^(https?|ldap)://') {
                    $urls.Add($raw)
                }
            }
        }
    }
    return ,$urls
}

function Test-HttpRevocationUrl([string] $Url, [string] $NetScope) {
    $proto = if ($Url -match 'ocsp') { 'OCSP' } else { 'HTTP' }
    Write-Detail "Probing [$NetScope/$proto] $Url"
    $req = $null
    $resp = $null
    $discoveredParentUrls = New-Object 'System.Collections.Generic.List[string]'
    try {
        $req = [System.Net.HttpWebRequest]::Create($Url)
        $req.Timeout = 5000
        $req.ReadWriteTimeout = 5000
        $req.AllowAutoRedirect = $false
        $req.Method = if ($proto -eq 'OCSP') { 'HEAD' } else { 'GET' }
        $resp = [System.Net.HttpWebResponse]$req.GetResponse()
        $code = [int]$resp.StatusCode
        $len = $resp.ContentLength

        # If this is an AIA certificate (.crt/.cer), read bytes in memory to also discover parent/Root HTTP CDP/AIA URLs
        if ($proto -eq 'HTTP' -and $code -ge 200 -and $code -lt 300 -and $Url -match '\.(crt|cer)(\?.*)?$') {
            try {
                $ms = New-Object System.IO.MemoryStream
                $stream = $resp.GetResponseStream()
                if ($null -ne $stream) {
                    $stream.CopyTo($ms)
                    $bytes = $ms.ToArray()
                    if ($bytes.Length -gt 0) {
                        if ($len -le 0) { $len = $bytes.Length }
                        $aiaCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2(,$bytes)
                        foreach ($pu in (Get-CertRevocationUrls $aiaCert)) {
                            if ($pu -match '^https?://') { $discoveredParentUrls.Add($pu) }
                        }
                    }
                }
            } catch { }
        }

        $hasSpaces = ($Url -match '%20|\s')
        $detail = "HTTP $code" + $(if ($len -gt 0) { " ($len bytes)" } else { '' }) + $(if ($hasSpaces) { ' [URL contains spaces/%20]' } else { '' })
        return [ordered]@{
            url        = $Url
            protocol   = $proto
            scope      = $NetScope
            reachable  = ($code -ge 200 -and $code -lt 400)
            httpStatus = $code
            detail     = $detail
            parentUrls = $discoveredParentUrls.ToArray()
        }
    }
    catch [System.Net.WebException] {
        $webEx = $_.Exception
        if ($null -ne $webEx.Response) {
            $httpResp = [System.Net.HttpWebResponse]$webEx.Response
            $code = [int]$httpResp.StatusCode
            $httpResp.Close()
            $ocspAlive = ($proto -eq 'OCSP' -and $code -in @(400, 405, 501))
            return [ordered]@{
                url        = $Url
                protocol   = $proto
                scope      = $NetScope
                reachable  = $ocspAlive
                httpStatus = $code
                detail     = if ($ocspAlive) { "HTTP $code (OCSP endpoint listening; expects signed POST/GET OCSP request)" } else { "HTTP $code ($($webEx.Message))" }
                parentUrls = @()
            }
        }
        return [ordered]@{
            url        = $Url
            protocol   = $proto
            scope      = $NetScope
            reachable  = $false
            httpStatus = 0
            detail     = $webEx.Message
            parentUrls = @()
        }
    }
    catch {
        return [ordered]@{
            url        = $Url
            protocol   = $proto
            scope      = $NetScope
            reachable  = $false
            httpStatus = 0
            detail     = $_.Exception.Message
            parentUrls = @()
        }
    }
    finally {
        if ($null -ne $resp) { try { $resp.Close() } catch { } }
    }
}

$runFullAd = ($Scope -in @('All', 'AdInventory')) -and ($NetworkContext -eq 'OnNetwork')
$runLightweightAdUrls = ($Scope -eq 'RevocationVerify') -and ($NetworkContext -eq 'OnNetwork') -and ($partOfDomain -or -not [string]::IsNullOrWhiteSpace($ForestDnsName))
$runRootAudit = ($Scope -eq 'RootAudit')
$runLocalCa = ($Scope -in @('All', 'LocalCa'))
$runRevVerify = ($Scope -eq 'RevocationVerify') -or (-not [string]::IsNullOrWhiteSpace($SampleCertPath)) -or ((Get-SafeCount $RevocationUrls) -gt 0)

# 1. Full Active Directory Public Key Services & Published Template Audit (-Scope AdInventory or All ONLY)
if ($runFullAd -and ($partOfDomain -or -not [string]::IsNullOrWhiteSpace($ForestDnsName))) {
    try {
        # Discover current forest and any trusted forests (multi-forest visibility)
        $targetForest = $ForestDnsName.Trim()
        if ($partOfDomain) {
            try {
                $forestObj = [System.DirectoryServices.ActiveDirectory.Forest]::GetCurrentForest()
                if ($null -ne $forestObj) {
                    $curForestName = [string]$forestObj.Name
                    if (-not [string]::IsNullOrWhiteSpace($curForestName)) {
                        $discoveredForests.Add($curForestName)
                        if ([string]::IsNullOrWhiteSpace($targetForest)) { $targetForest = $curForestName }
                    }
                    try {
                        foreach ($trust in $forestObj.GetAllTrustRelationships()) {
                            $tName = [string]$trust.TargetName
                            if (-not [string]::IsNullOrWhiteSpace($tName) -and -not $discoveredForests.Contains($tName)) {
                                $discoveredForests.Add($tName)
                            }
                        }
                    } catch { }
                }
            } catch {
                Write-Detail "GetCurrentForest fallback: $($_.Exception.Message)"
            }
        }

        if ($discoveredForests.Count -gt 1) {
            Write-Warning "Multiple AD forests discovered: $($discoveredForests -join ', '). Scanning '$targetForest'. To scan another forest, re-run with -ForestDnsName <forest.fqdn>."
            $notes.Add("Multiple forests visible ($($discoveredForests -join ', ')); scanned '$targetForest'. Re-run with -ForestDnsName <name> for additional forests.")
        }

        $ldapPrefix = if (-not [string]::IsNullOrWhiteSpace($ForestDnsName)) { "LDAP://$targetForest/" } else { 'LDAP://' }
        Write-Detail "Binding to ${ldapPrefix}RootDSE..."
        $rootDse = [ADSI]"${ldapPrefix}RootDSE"
        $configNc = [string]$rootDse.configurationNamingContext
        if ([string]::IsNullOrWhiteSpace($configNc)) {
            throw "RootDSE returned an empty configurationNamingContext for '${ldapPrefix}RootDSE'."
        }
        $forestDns = if (-not [string]::IsNullOrWhiteSpace($targetForest)) { $targetForest } else { $joinedDomain }
        Write-Detail "Connected to forest '$forestDns' (ConfigNC: $configNc)"

        $enrollPath = "${ldapPrefix}CN=Enrollment Services,CN=Public Key Services,CN=Services,$configNc"
        $rootCaPath = "${ldapPrefix}CN=Certification Authorities,CN=Public Key Services,CN=Services,$configNc"
        $ntAuthPath = "${ldapPrefix}CN=NTAuthCertificates,CN=Public Key Services,CN=Services,$configNc"
        $aiaPath    = "${ldapPrefix}CN=AIA,CN=Public Key Services,CN=Services,$configNc"
        $tplPath    = "${ldapPrefix}CN=Certificate Templates,CN=Public Key Services,CN=Services,$configNc"

        $publishedTemplateNames = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
        $issuingCas = New-Object 'System.Collections.Generic.List[object]'

        # 1a. Enrollment Services (Enterprise Issuing CAs)
        if ([System.DirectoryServices.DirectoryEntry]::Exists($enrollPath)) {
            Write-Detail "Scanning CN=Enrollment Services..."
            $enrollDe = New-Object System.DirectoryServices.DirectoryEntry($enrollPath)
            foreach ($child in $enrollDe.Children) {
                $cn = Get-AdPropString $child 'cn' 'Unknown CA'
                $dns = Get-AdPropString $child 'dNSHostName' ''
                $tplVals = Get-AdPropValues $child 'certificateTemplates'
                $tplCount = $tplVals.Count
                foreach ($tName in $tplVals) {
                    $ts = [string]$tName
                    if (-not [string]::IsNullOrWhiteSpace($ts)) {
                        $null = $publishedTemplateNames.Add($ts)
                    }
                }
                $certs = Get-CertListFromEntry $child 'cACertificate'
                $cert = if ($certs.Count -gt 0) { $certs[0] } else { $null }

                $issuingCas.Add([pscustomobject]@{ Name = $cn; Host = $dns; Cert = $cert; TemplateCount = $tplCount })
                $caAlg = if ($null -ne $cert) { Get-AlgorithmLabel $cert } else { 'Unknown' }
                $caVal = if ($null -ne $cert) { [math]::Max(1, [int][math]::Round(($cert.NotAfter - $cert.NotBefore).TotalDays / 365.25)) } else { 0 }
                $caSelf = if ($null -ne $cert) { ($cert.Subject -eq $cert.Issuer) } else { $false }
                Write-Detail "  Issuing CA: '$cn' (host: $dns, alg: $caAlg, validity: ${caVal}y, templates: $tplCount)"
                $discoveredIssuingCas.Add([ordered]@{
                    caName        = $cn
                    dnsHostName   = $dns
                    algorithm     = $caAlg
                    validityYears = $caVal
                    isSelfSigned  = $caSelf
                })
                if ($null -ne $cert) {
                    $adTrustEntries.Add((New-TrustEntryObject 'IssuingCa' $cn $dns $cert $tplCount))
                }
            }
        }

        # 1b. Certification Authorities (AD Trusted Roots)
        $rootCas = New-Object 'System.Collections.Generic.List[object]'
        if ([System.DirectoryServices.DirectoryEntry]::Exists($rootCaPath)) {
            Write-Detail "Scanning CN=Certification Authorities (Trusted Roots)..."
            $rootDe = New-Object System.DirectoryServices.DirectoryEntry($rootCaPath)
            foreach ($child in $rootDe.Children) {
                $cn = Get-AdPropString $child 'cn' 'Trusted Root'
                $certs = Get-CertListFromEntry $child 'cACertificate'
                foreach ($c in $certs) {
                    $rootCas.Add([pscustomobject]@{ Name = $cn; Cert = $c })
                    $entry = New-TrustEntryObject 'TrustedRoot' $cn '' $c 0
                    $adTrustEntries.Add($entry)
                    Write-Detail "  Trusted Root: '$($entry.caName)' ($($entry.algorithm) / $($entry.signatureHash), expires $($entry.notAfterUtc))"
                }
            }
        }

        # 1c. NTAuthCertificates
        $ntAuthCount = 0
        if ([System.DirectoryServices.DirectoryEntry]::Exists($ntAuthPath)) {
            Write-Detail "Scanning CN=NTAuthCertificates..."
            $ntDe = New-Object System.DirectoryServices.DirectoryEntry($ntAuthPath)
            $certs = Get-CertListFromEntry $ntDe 'cACertificate'
            foreach ($c in $certs) {
                $ntAuthCount++
                $entry = New-TrustEntryObject 'NTAuth' 'NTAuth Entry' '' $c 0
                $adTrustEntries.Add($entry)
                Write-Detail "  NTAuth: '$($entry.caName)' ($($entry.algorithm) / $($entry.signatureHash), expires $($entry.notAfterUtc))"
            }
        }

        # 1d. AD AIA
        $aiaCount = 0
        if ([System.DirectoryServices.DirectoryEntry]::Exists($aiaPath)) {
            Write-Detail "Scanning CN=AIA..."
            $aiaDe = New-Object System.DirectoryServices.DirectoryEntry($aiaPath)
            foreach ($child in $aiaDe.Children) {
                $cn = Get-AdPropString $child 'cn' 'AIA Entry'
                $certs = Get-CertListFromEntry $child 'cACertificate'
                foreach ($c in $certs) {
                    $aiaCount++
                    $adTrustEntries.Add((New-TrustEntryObject 'AIA' $cn '' $c 0))
                }
            }
        }

        # 1e. Published Certificate Template Crypto-Floor inspection
        $publishedTemplateTotal = $publishedTemplateNames.Count
        $weakTplCount = 0
        $belowCnsa1TplCount = 0
        if ($publishedTemplateTotal -gt 0 -and [System.DirectoryServices.DirectoryEntry]::Exists($tplPath)) {
            Write-Detail "Auditing $publishedTemplateTotal published certificate template(s)..."
            $tplDe = New-Object System.DirectoryServices.DirectoryEntry($tplPath)
            foreach ($child in $tplDe.Children) {
                $cn = Get-AdPropString $child 'cn' ''
                if ([string]::IsNullOrWhiteSpace($cn) -or -not $publishedTemplateNames.Contains($cn)) { continue }

                $display = Get-AdPropString $child 'displayName' $cn
                $minKey = 0
                $minKeyVals = Get-AdPropValues $child 'msPKI-Minimal-Key-Size'
                if ($minKeyVals.Count -gt 0) { $minKey = [int]$minKeyVals[0] }
                $schemaVer = 1
                $schemaVals = Get-AdPropValues $child 'msPKI-Template-Schema-Version'
                if ($schemaVals.Count -gt 0) { $schemaVer = [int]$schemaVals[0] }

                $raApp = ((Get-AdPropValues $child 'msPKI-RA-Application-Policies') | ForEach-Object { [string]$_ }) -join ';'
                $csps = ((Get-AdPropValues $child 'pKIDefaultCSPs') | ForEach-Object { [string]$_ }) -join ';'

                $isEcc = ($raApp -match 'ECDSA_P(256|384|521)|ECDH_P(256|384|521)')
                $isMlDsa = ($raApp -match 'ML-DSA')
                $algSummary = if ($isMlDsa) { 'ML-DSA' } elseif ($raApp -match 'ECDSA_P521|ECDH_P521') { 'ECDSA-P521' } elseif ($raApp -match 'ECDSA_P384|ECDH_P384') { 'ECDSA-P384' } elseif ($raApp -match 'ECDSA_P256|ECDH_P256') { 'ECDSA-P256' } else { "RSA-$minKey" }

                $issues = New-Object 'System.Collections.Generic.List[string]'
                $isHighRisk = $false
                if (-not $isEcc -and -not $isMlDsa) {
                    if ($minKey -gt 0 -and $minKey -lt 2048) {
                        $issues.Add("Weak key floor (RSA-$minKey < 2048)")
                        $weakTplCount++
                        $isHighRisk = $true
                    }
                    elseif ($minKey -lt 3072) {
                        $issues.Add("Below CNSA 1.0 (RSA-$minKey). NIST IR 8547 Table 2 deprecates RSA and ECDSA at 112 bits or more after 2030. RSA-2048 leaves are a compatibility limit.")
                        $belowCnsa1TplCount++
                    }
                }
                elseif ($algSummary -eq 'ECDSA-P256') {
                    $issues.Add('Below CNSA 1.0 (ECDSA P-256; CNSA 1.0 floor is P-384)')
                    $belowCnsa1TplCount++
                }

                if ($schemaVer -le 2 -and ($csps -match 'Microsoft Base|Microsoft Enhanced Cryptographic Provider v1\.0|Microsoft Strong Cryptographic Provider')) {
                    $issues.Add('Legacy v1/v2 CryptoAPI CSP (SHA-1/non-CNG risk)')
                    $weakTplCount++
                    $isHighRisk = $true
                }
                if ($raApp -match 'SHA1') {
                    $issues.Add('Explicit SHA-1 hash specified on template')
                    $weakTplCount++
                    $isHighRisk = $true
                }

                $shape = Get-TemplateEnrollmentShape $child
                $publishedTemplateSecurity.Add([ordered]@{
                    cn                     = $cn
                    enrolleeSuppliesSubject = [bool]$shape.Supplies
                    managerApproval        = [bool]$shape.Approval
                    nonAdminEnroll         = [bool]$shape.NonAdmin
                })
                if ($shape.Supplies -and -not $shape.Approval -and $shape.NonAdmin) {
                    $issues.Add('Enrollee supplies the subject, manager approval is off, and Enroll is granted outside Domain Admins and Enterprise Admins')
                    $isHighRisk = $true
                }

                if ($issues.Count -gt 0) {
                    $sev = if ($isHighRisk) { 'High' } else { 'Advisory' }
                    Write-Detail "  Flagged template [$sev]: '$display' ($algSummary) - $($issues -join '; ')"
                    $flaggedTemplates.Add([ordered]@{
                        name       = $display
                        cn         = $cn
                        minKeySize = $minKey
                        algorithm  = $algSummary
                        severity   = $sev
                        issue      = ($issues -join '; ')
                    })
                }
            }
        }

        $notes.Add("AD Public Key Services ($forestDns): $($issuingCas.Count) Enterprise Issuing CA(s), $($rootCas.Count) Trusted Root cert(s), $ntAuthCount NTAuth cert(s), $aiaCount AIA cert(s), $publishedTemplateTotal published template(s).")
        if ($flaggedTemplates.Count -gt 0) {
            $notes.Add("Template crypto-floor scan: $($flaggedTemplates.Count) of $publishedTemplateTotal published template(s) allow keys/hashes below CNSA 1.0 ($weakTplCount high-risk weak/SHA-1, $belowCnsa1TplCount RSA-2048/P-256).")
        }

        $sha1Entries = @($adTrustEntries | Where-Object { $_.isSha1 })
        if ($sha1Entries.Length -gt 0) {
            $names = (@($sha1Entries | ForEach-Object { "$($_.caName) [$($_.store)]" } | Select-Object -Unique)) -join ', '
            $notes.Add("Legacy SHA-1 warning: $($sha1Entries.Length) AD trust/CA certificate(s) still use SHA-1: $names.")
        }
        $expiredEntries = @($adTrustEntries | Where-Object { $_.isExpired })
        if ($expiredEntries.Length -gt 0) {
            $names = (@($expiredEntries | ForEach-Object { "$($_.caName) [$($_.store), expired $($_.notAfterUtc)]" } | Select-Object -Unique)) -join ', '
            $notes.Add("Expired AD trust/CA certificate(s) still published: $names.")
        }

        $hasHttpCdp = $false
        $hasOcsp = $false
        $hasPqcOcsp = $false
        $hasRedundantHttpRevocation = $false
        $hasRedundantIssuingCa = $false
        $hasRedundantOcsp = $false

        if ($issuingCas.Count -gt 0) {
            $nowUtc = (Get-Date).ToUniversalTime()
            $activeIssuing = @($issuingCas | Where-Object { $null -ne $_.Cert -and $_.Cert.NotAfter.ToUniversalTime() -ge $nowUtc })
            $inspectSet = if ($activeIssuing.Length -gt 0) { $activeIssuing } else { @($issuingCas | Where-Object { $null -ne $_.Cert }) }

            if ($inspectSet.Length -gt 0) {
                $firstIssuing = $inspectSet[0]
                $isSelfSigned = ($firstIssuing.Cert.Subject -eq $firstIssuing.Cert.Issuer)
                $hierarchy = if ($isSelfSigned) { 'ad-1' } else { 'ad-2' }
                $issuingValidityYears = [math]::Max(1, [int][math]::Round(($firstIssuing.Cert.NotAfter - $firstIssuing.Cert.NotBefore).TotalDays / 365.25))

                $algs = @($inspectSet | ForEach-Object { Get-AlgorithmLabel $_.Cert })
                $classical = @($algs | Where-Object { $_ -notlike 'ML-DSA*' })
                $mlDsa = @($algs | Where-Object { $_ -like 'ML-DSA*' })
                if ($classical.Length -gt 0) {
                    $keyAlgorithm = $classical[0]
                    $hasParallelMlDsa = ($mlDsa.Length -gt 0)
                }
                elseif ($mlDsa.Length -gt 0) {
                    $keyAlgorithm = $mlDsa[0]
                    $hasParallelMlDsa = $false
                }

                $allCasStrong = $true
                foreach ($a in $algs) {
                    if ($a -notin @('RSA-3072', 'RSA-4096', 'ECDSA-P384', 'ECDSA-P521', 'ML-DSA-44', 'ML-DSA-65', 'ML-DSA-87')) {
                        $allCasStrong = $false
                    }
                }
                $meetsCnsa10Floor = ($allCasStrong -and $sha1Entries.Length -eq 0 -and $weakTplCount -eq 0 -and $belowCnsa1TplCount -eq 0)

                $sameIssuerGroups = @($inspectSet | Group-Object { $_.Cert.Issuer } | Where-Object { (Get-SafeCount $_.Group) -ge 2 })
                if ($sameIssuerGroups.Length -gt 0) {
                    $hasRedundantIssuingCa = $true
                    $notes.Add("Detected $(Get-SafeCount $sameIssuerGroups[0].Group) active Issuing CAs under the same Root CA ($($sameIssuerGroups[0].Name)).")
                }
            }

            $httpHosts = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
            $ocspHosts = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
            foreach ($caObj in $inspectSet) {
                $caUrls = Get-CertRevocationUrls $caObj.Cert
                foreach ($url in $caUrls) {
                    Add-RevocationUrl $url
                    if ($url -match '^https?://') {
                        $uri = $null
                        if ([Uri]::TryCreate($url, [UriKind]::Absolute, [ref]$uri)) {
                            if ($url -match 'ocsp') {
                                $hasOcsp = $true
                                $null = $ocspHosts.Add($uri.Host)
                                if ($url -match 'pqc') { $hasPqcOcsp = $true }
                            }
                            else {
                                $hasHttpCdp = $true
                                if ([string]::IsNullOrWhiteSpace($httpCdpUrl)) { $httpCdpUrl = $url }
                                $null = $httpHosts.Add($uri.Host)
                            }
                        }
                    }
                }
            }

            foreach ($h in $httpHosts) {
                try {
                    $ips = @(Resolve-DnsName -Name $h -Type A -ErrorAction SilentlyContinue | Where-Object { $null -ne $_.PSObject.Properties['IPAddress'] } | Select-Object -ExpandProperty IPAddress)
                    if ($ips.Length -ge 2) { $hasRedundantHttpRevocation = $true }
                } catch { }
            }
            if ($httpHosts.Count -ge 2) { $hasRedundantHttpRevocation = $true }

            foreach ($oh in $ocspHosts) {
                try {
                    $ips = @(Resolve-DnsName -Name $oh -Type A -ErrorAction SilentlyContinue | Where-Object { $null -ne $_.PSObject.Properties['IPAddress'] } | Select-Object -ExpandProperty IPAddress)
                    if ($ips.Length -ge 2) { $hasRedundantOcsp = $true }
                } catch { }
            }
            if ($ocspHosts.Count -ge 2) { $hasRedundantOcsp = $true }
        }

        $nowUtcRoot = (Get-Date).ToUniversalTime()
        $activeRoots = @($rootCas | Where-Object { $null -ne $_.Cert -and $_.Cert.NotAfter.ToUniversalTime() -ge $nowUtcRoot })
        $rootSample = if ($activeRoots.Length -gt 0) { $activeRoots[0] } elseif ($rootCas.Count -gt 0) { $rootCas[0] } else { $null }
        if ($null -ne $rootSample -and $null -ne $rootSample.Cert) {
            $rootValidityYears = [math]::Max(1, [int][math]::Round(($rootSample.Cert.NotAfter - $rootSample.Cert.NotBefore).TotalDays / 365.25))
        }
    }
    catch {
        $lineNum = $_.InvocationInfo.ScriptLineNumber
        $errMsg = "AD Public Key Services inspection warning (line $lineNum): $($_.Exception.Message)"
        Write-Warning $errMsg
        $notes.Add($errMsg)
    }
}

# 1b. Lightweight AD URL-only discovery for -Scope RevocationVerify (OnNetwork):
# Reads ONLY CDP/AIA/OCSP URLs from CN=Enrollment Services CA certs - skips TrustedRoot, NTAuth, AIA, and Certificate Templates.
if ($runLightweightAdUrls -and (Get-SafeCount $RevocationUrls) -eq 0) {
    try {
        $targetForest = $ForestDnsName.Trim()
        $ldapPrefix = if (-not [string]::IsNullOrWhiteSpace($targetForest)) { "LDAP://$targetForest/" } else { 'LDAP://' }
        Write-Detail "RevocationVerify (OnNetwork): reading CDP/AIA/OCSP URLs from CN=Enrollment Services only..."
        $rootDse = [ADSI]"${ldapPrefix}RootDSE"
        $configNc = [string]$rootDse.configurationNamingContext
        $enrollPath = "${ldapPrefix}CN=Enrollment Services,CN=Public Key Services,CN=Services,$configNc"
        if ([System.DirectoryServices.DirectoryEntry]::Exists($enrollPath)) {
            $enrollDe = New-Object System.DirectoryServices.DirectoryEntry($enrollPath)
            foreach ($child in $enrollDe.Children) {
                $certs = Get-CertListFromEntry $child 'cACertificate'
                foreach ($cert in $certs) {
                    $caUrls = Get-CertRevocationUrls $cert
                    foreach ($url in $caUrls) {
                        if ($url -match '^https?://') {
                            Add-RevocationUrl $url
                            Write-Detail "  Discovered CA revocation URL: $url"
                        }
                    }
                }
            }
        }
    }
    catch {
        $errMsg = "RevocationVerify lightweight AD URL lookup warning (line $($_.InvocationInfo.ScriptLineNumber)): $($_.Exception.Message)"
        Write-Warning $errMsg
        $notes.Add($errMsg)
    }
}

function Get-KspClassification([string]$ProviderName) {
    if ([string]::IsNullOrWhiteSpace($ProviderName)) { return $null }
    $catalogs = @(
        (Join-Path $PSScriptRoot 'csp-ksp-providers.csv'),
        'C:\Temp\PkiFoundry\csp-ksp-providers.csv'
    )
    foreach ($catalog in $catalogs) {
        if (-not (Test-Path -LiteralPath $catalog)) { continue }
        foreach ($line in Get-Content -LiteralPath $catalog) {
            if ($line.StartsWith('providerName,')) { continue }
            $parts = $line.Split(',')
            if ($parts.Length -lt 4) { continue }
            if ($parts[0].Trim() -ne $ProviderName) { continue }
            switch ($parts[3].Trim()) {
                'HSM' { return 'custom' }
                'Smart Card' { return 'quasi-hardware' }
                'TPM' { return 'quasi-hardware' }
            }
        }
    }
    if ($ProviderName -match 'Platform Crypto Provider|Smart Card Key Storage Provider|Pluton') { return 'quasi-hardware' }
    if ($ProviderName -match 'Microsoft Software Key Storage Provider|Microsoft Strong|Microsoft Enhanced|Microsoft Base|Microsoft RSA SChannel') { return 'software' }
    return 'unrecognized'
}

# BEGIN shared CA inspection (standalone collector copies checked by tests)
function Get-SingleCaHash([string[]] $Hashes) {
    if ($Hashes.Count -ne 1) { throw 'Missing or multiple CA hash entries. Review CA renewal history separately.' }
    $value = $Hashes[0] -replace '\s', ''
    if ($value -notmatch '^[a-fA-F0-9]{40}$') { throw 'Invalid configured CA certificate hash.' }
    return $value.ToUpperInvariant()
}

function Get-CaRecord {
    $root = 'HKLM:\SYSTEM\CurrentControlSet\Services\CertSvc\Configuration'
    $active = [string](Get-ItemPropertyValue -LiteralPath $root -Name Active)
    if ($active -notmatch '^[^\\/\x00-\x1f]{1,128}$' -or $active -in @('.', '..')) {
        throw 'No unambiguous local CA configuration.'
    }
    $path = Join-Path $root $active
    $hash = Get-SingleCaHash @(Get-ItemPropertyValue -LiteralPath $path -Name CACertHash)
    $kind = [int](Get-ItemPropertyValue -LiteralPath $path -Name CAType)
    $tier = switch ($kind) {
        0 { 'root' }
        1 { 'issuing' }
        3 { 'root' }
        4 { 'issuing' }
        default { throw 'Unsupported CA type.' }
    }
    return [ordered]@{ name = $active; tier = $tier; thumbprint = $hash }
}

function Initialize-CaInspection {
    if ('Foundry.CaInspectionV1' -as [type]) { return }
    Add-Type -Language CSharp -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Foundry {
    public static class CaInspectionV1 {
        [DllImport("crypt32.dll", SetLastError=true)]
        static extern bool CryptAcquireCertificatePrivateKey(IntPtr certificate, uint flags, IntPtr reserved,
            out IntPtr key, out uint spec, out bool release);
        [DllImport("ncrypt.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int NCryptGetProperty(IntPtr handle, string property, [Out] byte[] data,
            int capacity, out int count, uint flags);
        [DllImport("ncrypt.dll")]
        static extern int NCryptFreeObject(IntPtr handle);

        static string Digest(byte[] bytes) {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "");
        }

        // Copy the exact encoded SubjectPublicKeyInfo, including algorithm parameters.
        // Windows PowerShell 5.1 lacks ExportSubjectPublicKeyInfo.
        static int ReadField(byte[] data, ref int pos, int tag, int limit) {
            if (pos + 2 > limit || data[pos++] != tag) throw new FormatException();
            int length = data[pos++];
            if (length >= 128) {
                int size = length & 127;
                if (size == 0 || size > 4 || size > limit - pos) throw new FormatException();
                length = 0;
                for (int i = 0; i < size; i++) length = checked(length * 256 + data[pos++]);
            }
            if (length > limit - pos) throw new FormatException();
            return pos + length;
        }

        public static string PublicKeyId(X509Certificate2 cert) {
            byte[] raw = cert.RawData;
            int p = 0;
            int outer = ReadField(raw, ref p, 48, raw.Length);
            int tbs = ReadField(raw, ref p, 48, outer);
            if (raw[p] == 160) p = ReadField(raw, ref p, 160, tbs);
            // Serial number, signature, issuer, validity, subject.
            foreach (int tag in new int[] { 2, 48, 48, 48, 48 }) p = ReadField(raw, ref p, tag, tbs);
            int first = p;
            int end = ReadField(raw, ref p, 48, tbs);
            var spki = new byte[end - first];
            Buffer.BlockCopy(raw, first, spki, 0, spki.Length);
            return Digest(spki);
        }

        static byte[] Property(IntPtr handle, string name) {
            byte[] bytes = new byte[4096];
            int count;
            if (handle == IntPtr.Zero || NCryptGetProperty(handle, name, bytes, bytes.Length,
                out count, 0x40) != 0 || count <= 0 || count > bytes.Length) return null;
            Array.Resize(ref bytes, count);
            return bytes;
        }

        static uint? Number(IntPtr h, string name) {
            var b = Property(h, name);
            return b != null && b.Length == 4 ? (uint?)BitConverter.ToUInt32(b, 0) : null;
        }

        static string Label(IntPtr h, string name) {
            var b = Property(h, name);
            if (b == null || b.Length % 2 != 0) return null;
            string text = Encoding.Unicode.GetString(b).TrimEnd('\0');
            if (text.Length == 0 || text.Length > 128) return null;
            foreach (char c in text) if (Char.IsControl(c)) return null;
            return text;
        }

        public static Dictionary<string,object> Inspect(X509Certificate2 cert) {
            var result = new Dictionary<string,object> {
                {"association","unavailable"}, {"provider",null}, {"algorithm",null},
                {"lengthBits",null}, {"machineKey",null}, {"implementationFlags",null},
                {"containerSha256",null}, {"exportPolicy",null}
            };
            IntPtr key;
            uint spec;
            bool release;
            // CNG only, silent, no healing, compare public key. Never request handle caching.
            if (!CryptAcquireCertificatePrivateKey(cert.Handle, 0x40000 | 0x40 | 8 | 4,
                IntPtr.Zero, out key, out spec, out release)) {
                uint error = unchecked((uint)Marshal.GetLastWin32Error());
                if (error == 0x80090015) result["association"] = "mismatch"; // NTE_BAD_PUBLIC_KEY
                if (error == 5 || error == 0x80090010) result["association"] = "denied";
                return result;
            }
            try {
                // Cached handles can bypass comparison. Never treat these as verified.
                if (!release || spec != UInt32.MaxValue || key == IntPtr.Zero) return result;
                result["association"] = "matched";
                var ptr = Property(key, "Provider Handle");
                if (ptr != null && ptr.Length == IntPtr.Size) {
                    IntPtr provider = IntPtr.Size == 8 ? new IntPtr(BitConverter.ToInt64(ptr,0))
                                                     : new IntPtr(BitConverter.ToInt32(ptr,0));
                    result["provider"] = Label(provider, "Name");
                    result["implementationFlags"] = Number(provider, "Impl Type");
                }
                result["algorithm"] = Label(key, "Algorithm Name");
                result["lengthBits"] = Number(key, "Length");
                uint? type = Number(key, "Key Type");
                if (type.HasValue) result["machineKey"] = (type.Value & 0x20) != 0;
                byte[] id = Property(key, "Unique Name");
                if (id != null) result["containerSha256"] = Digest(id);
                result["exportPolicy"] = Number(key, "Export Policy");
                return result;
            } finally {
                if (release) NCryptFreeObject(key);
                GC.KeepAlive(cert);
            }
        }
    }
}
'@
}

function Get-ExportFacts($Policy) {
    $facts = [ordered]@{ exportAllowed = $null; plaintextExport = $null; archiveAllowed = $null;
        plaintextArchive = $null; unknownBits = $null }
    if ($null -ne $Policy) {
        $facts.exportAllowed = ($Policy -band 1) -ne 0
        $facts.plaintextExport = ($Policy -band 2) -ne 0
        $facts.archiveAllowed = ($Policy -band 4) -ne 0
        $facts.plaintextArchive = ($Policy -band 8) -ne 0
        $facts.unknownBits = [long]$Policy -band 4294967280L
    }
    return $facts
}

function Get-DeviceFacts {
    $facts = [ordered]@{ machineInstance = $null; platformHint = 'unknown'; tpm = 'unknown';
        manufacturerId = $null; manufacturerVersion = $null }
    try {
        $uuid = [guid](Get-CimInstance Win32_ComputerSystemProduct -Property UUID).UUID
        if ($uuid -ne [guid]::Empty -and $uuid.ToString('N') -ne ('f' * 32)) { $facts.machineInstance = $uuid.ToString('D') }
    } catch { $facts.machineInstance = $null }
    try {
        $system = Get-CimInstance Win32_ComputerSystem -Property Manufacturer,Model
        if ($system.Manufacturer -like 'Microsoft*' -and $system.Model -eq 'Virtual Machine') { $facts.platformHint = 'hyperV' }
        elseif ($system.Manufacturer -like 'VMware*') { $facts.platformHint = 'vmware' }
    } catch { $facts.platformHint = 'unknown' }
    try {
        $tpm = Get-CimInstance -Namespace 'root\CIMV2\Security\MicrosoftTpm' -ClassName Win32_Tpm -Property ManufacturerId,ManufacturerVersion
        if ($null -eq $tpm) { $facts.tpm = 'absent' }
        else {
            $facts.tpm = 'present'
            $facts.manufacturerId = $tpm.ManufacturerId
            if ($tpm.ManufacturerVersion -match '^[0-9.]{1,64}$') { $facts.manufacturerVersion = $tpm.ManufacturerVersion }
        }
    } catch { $facts.tpm = 'unknown' }
    return $facts
}

function Get-CertificateFacts([System.Security.Cryptography.X509Certificates.X509Certificate2] $Certificate) {
    $curve = switch ([BitConverter]::ToString($Certificate.PublicKey.EncodedParameters.RawData)) {
        '06-08-2A-86-48-CE-3D-03-01-07' { 'P-256' }
        '06-05-2B-81-04-00-22' { 'P-384' }
        '06-05-2B-81-04-00-23' { 'P-521' }
        default { $null }
    }
    $bits = $null
    if ($Certificate.PublicKey.Oid.Value -eq '1.2.840.113549.1.1.1') {
        try { $bits = $Certificate.PublicKey.Key.KeySize } catch { $bits = $null }
    } elseif ($Certificate.PublicKey.Oid.Value -eq '1.2.840.10045.2.1' -and $curve) {
        $bits = [int]$curve.Substring(2)
    }
    return [ordered]@{
        serial = $Certificate.SerialNumber
        lengthBits = $bits
        publicKeyId = [Foundry.CaInspectionV1]::PublicKeyId($Certificate)
        publicKeyOid = $Certificate.PublicKey.Oid.Value
        curve = $curve
        signatureOid = $Certificate.SignatureAlgorithm.Value
        notBefore = $Certificate.NotBefore.ToUniversalTime().ToString('o')
        notAfter = $Certificate.NotAfter.ToUniversalTime().ToString('o')
    }
}

function Read-InstalledCaKey {
    if (-not [Environment]::Is64BitProcess) { throw 'Use a 64-bit PowerShell process.' }
    $ca = Get-CaRecord
    $cert = Get-Item -LiteralPath ('Cert:\LocalMachine\My\' + $ca.thumbprint)
    try {
        if ($cert.Thumbprint -ne $ca.thumbprint -or -not ($cert.Extensions | Where-Object {
            $_ -is [System.Security.Cryptography.X509Certificates.X509BasicConstraintsExtension] -and $_.CertificateAuthority
        })) { throw 'Configured certificate is missing or is not a CA certificate.' }
        Initialize-CaInspection
        $key = [Foundry.CaInspectionV1]::Inspect($cert)
        $document = [ordered]@{
            schemaVersion = 'discovery.ca-key-evidence.v1'
            moduleVersion = '1'
            synthetic = $false
            observedAt = [DateTimeOffset]::UtcNow.ToString('o')
            host = [Environment]::MachineName
            device = Get-DeviceFacts
            ca = $ca
            certificate = Get-CertificateFacts $cert
            key = $key
            export = Get-ExportFacts $key['exportPolicy']
        }
        $again = Get-CaRecord
        if ($ca.thumbprint -ne $again.thumbprint -or $ca.name -ne $again.name -or $ca.tier -ne $again.tier) {
            throw 'CA selection changed during collection. Repeat the observation.'
        }
        return $document
    } finally { $cert.Dispose() }
}
# END shared CA inspection

# 2. Offline Standalone Root CA Issued SubCA Ledger Audit (-Scope RootAudit)
if ($runRootAudit) {
    $activeRoot = [string](Get-RegValue $caConfigRoot 'Active')
    if ([string]::IsNullOrWhiteSpace($activeRoot)) {
        throw "RootAudit failed: No active CertSvc configuration found on '$hostName'. Run -Scope RootAudit directly on your Offline Standalone Root CA."
    }
    $rootType = Get-RegValue (Join-Path $caConfigRoot $activeRoot) 'CAType'
    if ($null -eq $rootType -or [int]$rootType -notin @(0, 3)) {
        throw 'RootAudit requires a root CA. Use LocalCa on an issuing CA.'
    }
    $localCaName = $activeRoot
    $localCaIsRoot = $true
    $localCaInspected = $true
    $rootCspKey = Join-Path (Join-Path $caConfigRoot $activeRoot) 'CSP'
    $rootProvider = [string](Get-RegValue $rootCspKey 'Provider')
    if (-not [string]::IsNullOrWhiteSpace($rootProvider)) {
        $kspProvider = $rootProvider
        $kspMode = Get-KspClassification $rootProvider
        Write-Detail "Root CA '$activeRoot' KSP/CSP: $rootProvider ($kspMode)"
        $notes.Add("Offline Root CA '$activeRoot' KSP/CSP: $rootProvider ($kspMode)")
    }
    $nowUtc = (Get-Date).ToUniversalTime()
    Write-Detail "Auditing active unrevoked certificates in Root CA '$activeRoot' database..."
    try {
        $csvLines = @(& certutil.exe -view -restrict 'Disposition=20' -out 'RequestID,CommonName,NotBefore,NotAfter,PublicKeyAlgorithm,PublicKeyLength,SerialNumber,CertificateHash' csv 2>$null)
        if ($LASTEXITCODE -eq 0 -and $csvLines.Length -gt 1) {
            $rows = @($csvLines | ConvertFrom-Csv)
            foreach ($r in $rows) {
                $notAfterStr = [string]$r.'Certificate Expiration Date'
                $notBeforeStr = [string]$r.'Certificate Effective Date'
                $isExp = $false
                $dt = [datetime]::MinValue
                if ([datetime]::TryParse($notAfterStr, [ref]$dt)) {
                    $isExp = ($dt.ToUniversalTime() -lt $nowUtc)
                }
                if ($isExp) { continue }

                $reqId = [string]$r.'Issued Request ID'
                $cnVal = [string]$r.'Issued Common Name'
                $pubAlg = [string]$r.'Public Key Algorithm'
                $pubLen = [string]$r.'Public Key Length'
                $serial = [string]$r.'Serial Number'
                $thumb = [string]$r.'Certificate Hash'
                Write-Detail "  Active unrevoked cert Req #$reqId : '$cnVal' ($pubAlg-$pubLen, expires $notAfterStr)"
                $rootIssuedSubCas.Add([ordered]@{
                    requestId    = $reqId
                    commonName   = $cnVal
                    notBefore    = $notBeforeStr
                    notAfter     = $notAfterStr
                    algorithm    = "$pubAlg-$pubLen"
                    serialNumber = $serial
                    thumbprint   = $thumb
                    issuerCaName = $activeRoot
                })
            }
            $notes.Add("Root CA '$activeRoot' issued-certificate ledger: $($rootIssuedSubCas.Count) active, unrevoked, non-expired certificate(s) minted by this Root CA. Cross-check every entry against your expected Subordinate/Issuing CAs.")
        }
        else {
            $notes.Add("Root CA '$activeRoot': certutil -view returned no active issued rows (exit $LASTEXITCODE).")
        }
    }
    catch {
        $errMsg = "RootAudit certutil -view warning (line $($_.InvocationInfo.ScriptLineNumber)): $($_.Exception.Message)"
        Write-Warning $errMsg
        $notes.Add($errMsg)
    }
}

# 3. Optional Revocation & Client Reachability Verification (On-Network or Off-Network)
if ($runRevVerify) {
    foreach ($u in @($RevocationUrls)) {
        Add-RevocationUrl ([string]$u)
    }

    $resolvedSampleCert = ''
    if (-not [string]::IsNullOrWhiteSpace($SampleCertPath)) {
        $resolvedSampleCert = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SampleCertPath)
    }

    # If a sample issued cert was provided, walk its full X.509 chain (Leaf -> Issuing CA -> Policy CA)
    # so HTTP CDP/AIA/OCSP URLs at EVERY tier of the chain are discovered and probed.
    if (-not [string]::IsNullOrWhiteSpace($resolvedSampleCert) -and (Test-Path -LiteralPath $resolvedSampleCert)) {
        try {
            Write-Detail "Loading sample certificate from '$resolvedSampleCert'..."
            $sampleCert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($resolvedSampleCert)
            $chainCerts = New-Object 'System.Collections.Generic.List[System.Security.Cryptography.X509Certificates.X509Certificate2]'
            $chainCerts.Add($sampleCert)
            try {
                $chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
                $chain.ChainPolicy.RevocationMode = [System.Security.Cryptography.X509Certificates.X509RevocationMode]::NoCheck
                $null = $chain.Build($sampleCert)
                foreach ($el in $chain.ChainElements) {
                    if ($null -ne $el.Certificate -and $el.Certificate.Thumbprint -ne $sampleCert.Thumbprint) {
                        $chainCerts.Add($el.Certificate)
                    }
                }
            } catch { }
            foreach ($cc in $chainCerts) {
                $tierUrls = Get-CertRevocationUrls $cc
                foreach ($su in $tierUrls) {
                    if ($su -match '^https?://') {
                        Add-RevocationUrl $su
                        Write-Detail "  Discovered chain URL from '$($cc.Subject)': $su"
                    }
                }
            }
        } catch {
            Write-Detail "Could not parse sample certificate chain extensions: $($_.Exception.Message)"
        }
    }

    # Probe all discovered HTTP/OCSP URLs (including parent CA URLs discovered in memory from fetched HTTP AIA .crt certs!)
    $probedSet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
    $allHttpOk = $false
    $probedHttpCount = 0
    for ($idx = 0; $idx -lt $discoveredRevocationUrls.Count; $idx++) {
        $url = [string]$discoveredRevocationUrls[$idx]
        if ($url -notmatch '^https?://') { continue }
        if (-not $probedSet.Add($url)) { continue }
        $probe = Test-HttpRevocationUrl $url $NetworkContext
        $probedHttpCount++
        if ($probedHttpCount -eq 1) { $allHttpOk = $true }
        if (-not $probe.reachable) { $allHttpOk = $false }
        foreach ($pu in @($probe.parentUrls)) {
            if (-not [string]::IsNullOrWhiteSpace([string]$pu)) {
                Add-RevocationUrl ([string]$pu)
                Write-Detail "  Followed AIA cert to parent revocation URL: $pu"
            }
        }
        $revocationProbes.Add([ordered]@{
            url        = $probe.url
            protocol   = $probe.protocol
            scope      = $probe.scope
            reachable  = $probe.reachable
            httpStatus = $probe.httpStatus
            detail     = $probe.detail
        })
    }

    $certutilPassed = $true
    if (-not [string]::IsNullOrWhiteSpace($resolvedSampleCert)) {
        if (Test-Path -LiteralPath $resolvedSampleCert) {
            Write-Detail "Running full-chain certutil -verify -urlfetch on '$resolvedSampleCert'..."
            $verifyLines = @(& certutil.exe -verify -urlfetch $resolvedSampleCert 2>&1 | ForEach-Object { [string]$_ })
            $verifyOut = $verifyLines -join "`r`n"
            $revOffline = ($verifyOut -match 'CRYPT_E_REVOCATION_OFFLINE|CERT_E_REVOCATION_FAILURE|0x80092013|0x80092012')
            $untrustedRoot = ($verifyOut -match 'CERT_E_UNTRUSTEDROOT')
            $chainError = ($verifyOut -match 'CERT_E_CHAINING|CERT_E_REVOKED|CERT_E_EXPIRED')

            $verifiedUrlCount = 0
            $failedHttpUrlCount = 0
            $failedLdapUrlCount = 0
            for ($li = 0; $li -lt $verifyLines.Length; $li++) {
                $vl = $verifyLines[$li]
                $nextLine = if ($li + 1 -lt $verifyLines.Length) { $verifyLines[$li + 1] } else { '' }
                if ($vl -match '^\s*Verified\s+"([^"]+)"') {
                    $verKind = $Matches[1]
                    $verUrl = if ($vl -match '((?:https?|ldap)://.+)$') { $Matches[1].Trim() } elseif ($nextLine -match '((?:https?|ldap)://.+)$') { $Matches[1].Trim() } else { '' }
                    $verifiedUrlCount++
                    Write-Detail "  [certutil Verified] $verKind : $verUrl"
                }
                elseif ($vl -match '^\s*Failed\s+"([^"]+)"') {
                    $failKind = $Matches[1]
                    $failUrl = if ($vl -match '((?:https?|ldap)://.+)$') { $Matches[1].Trim() } elseif ($nextLine -match '((?:https?|ldap)://.+)$') { $Matches[1].Trim() } else { $vl.Trim() }
                    $isLdap = ($failUrl -match '^ldap://')
                    Write-Detail "  [certutil Failed] $failKind : $failUrl"
                    if ($isLdap) { $failedLdapUrlCount++ } else { $failedHttpUrlCount++ }
                    # Off-network, ldap:// is expected to be unreachable on non-domain devices; record as informational instead of failing HTTP verification.
                    if ($isLdap -and $NetworkContext -eq 'OffNetwork') {
                        $notes.Add("Off-network info: LDAP URL unreachable as expected off-domain ($failUrl). Ensure http:// precedes ldap:// in CDP extensions to avoid client delays.")
                    }
                    else {
                        $revocationProbes.Add([ordered]@{
                            url        = $failUrl
                            protocol   = if ($isLdap) { 'LDAP' } elseif ($failUrl -match 'ocsp') { 'OCSP' } else { 'HTTP' }
                            scope      = $NetworkContext
                            reachable  = $false
                            httpStatus = 0
                            detail     = "certutil -verify -urlfetch reported Failed ($failKind) across the certificate chain."
                        })
                    }
                }
            }

            $expectedFailures = $failedHttpUrlCount + $(if ($NetworkContext -eq 'OnNetwork') { $failedLdapUrlCount } else { 0 })
            $httpOkOrNone = ($probedHttpCount -eq 0 -or $allHttpOk)
            if ($NetworkContext -eq 'OffNetwork' -and $untrustedRoot -and $httpOkOrNone -and $failedHttpUrlCount -eq 0 -and -not $revOffline -and -not $chainError) {
                $certutilPassed = $true
                $summaryDetail = "Off-network HTTP revocation reachable ($verifiedUrlCount Verified URL(s); untrusted private Root CA is expected on a non-domain test device)."
            }
            else {
                $certOk = ($LASTEXITCODE -eq 0 -and -not $revOffline -and -not $untrustedRoot -and -not $chainError)
                $certutilPassed = ($certOk -and $expectedFailures -eq 0)
                $summaryDetail = if ($certOk -and $expectedFailures -eq 0) {
                    "Full chain verified ($verifiedUrlCount Verified URL(s), 0 Failed URL(s))."
                } elseif ($certOk -and $expectedFailures -gt 0) {
                    "Chain validated via fallback, but $expectedFailures URL(s) failed ($verifiedUrlCount Verified) - review failed URLs above."
                } else {
                    "Full-chain verification failed ($verifiedUrlCount Verified, $expectedFailures Failed; revocation offline or chain error)."
                }
            }
            $revocationProbes.Add([ordered]@{
                url        = "certutil -verify -urlfetch $([System.IO.Path]::GetFileName($resolvedSampleCert))"
                protocol   = 'CERTUTIL'
                scope      = $NetworkContext
                reachable  = $certutilPassed
                httpStatus = if ($certutilPassed) { 200 } else { 500 }
                detail     = $summaryDetail
            })
            $notes.Add("certutil -verify -urlfetch ($NetworkContext) on $([System.IO.Path]::GetFileName($resolvedSampleCert)): $summaryDetail")
        }
        else {
            $notes.Add("Sample certificate not found at '$resolvedSampleCert'; skipped certutil -verify -urlfetch.")
        }
    }

    if ($revocationProbes.Count -gt 0) {
        $passed = (($probedHttpCount -eq 0 -or $allHttpOk) -and $certutilPassed)
        if ($NetworkContext -eq 'OffNetwork') { $offNetworkRevocationVerified = $passed }
        else { $onNetworkRevocationVerified = $passed }
        $notes.Add("Revocation reachability ($NetworkContext): $($revocationProbes.Count) check(s), overall $(if ($passed) { 'PASS' } else { 'FAILED - review probe details' }).")
    }
    else {
        $notes.Add("Revocation verify ($NetworkContext) found no HTTP/OCSP URLs to probe. Pass -RevocationUrls or -SampleCertPath.")
    }
}

# 4. Local Certification Authority inspection + active issued leaf certificate sampling (read-only)
if ($runLocalCa) {
    if (Test-Path -LiteralPath $caConfigRoot) {
        $active = [string](Get-RegValue $caConfigRoot 'Active')
        if (-not [string]::IsNullOrWhiteSpace($active)) {
            Write-Detail "Inspecting local CA '$active' registry, DCOM endpoints, and scheduled tasks..."
            $localCaInspected = $true
            $localCaName = $active
            $kspMode = $null
            $hasRoleSeparation = $false
            $hasCaAuditing = $false
            $hasStaticRpc = $false
            $hasAutomatedDbBackup = $false
            $hasCrlAutomation = $false
            $hasPkiAlerting = $false

            $caKey = Join-Path $caConfigRoot $active
            $caTypeVal = Get-RegValue $caKey 'CAType'
            if ($null -ne $caTypeVal) {
                $localCaIsRoot = ([int]$caTypeVal -in @(0, 3))
            }
            # Resolve the active certificate by configured hash after local collection.
            $roleSepVal = Get-RegValue $caKey 'RoleSeparationEnabled'
            if ($null -ne $roleSepVal -and [int]$roleSepVal -eq 1) { $hasRoleSeparation = $true }

            $auditFilterVal = Get-RegValue $caKey 'AuditFilter'
            if ($null -ne $auditFilterVal -and [int]$auditFilterVal -ge 127) { $hasCaAuditing = $true }

            $crlUrls = @(Get-RegValue $caKey 'CRLPublicationURLs')
            $firstHttpIdx = -1
            $firstLdapIdx = -1
            for ($i = 0; $i -lt $crlUrls.Length; $i++) {
                $u = [string]$crlUrls[$i]
                if ($u -match 'http://[^\s]+') {
                    $hasHttpCdp = $true
                    if ([string]::IsNullOrWhiteSpace($httpCdpUrl)) { $httpCdpUrl = $Matches[0] }
                    if ($firstHttpIdx -lt 0) { $firstHttpIdx = $i }
                }
                elseif ($u -match 'ldap:///') {
                    if ($firstLdapIdx -lt 0) { $firstLdapIdx = $i }
                }
            }
            if ($firstLdapIdx -ge 0 -and $firstHttpIdx -ge 0 -and $firstLdapIdx -lt $firstHttpIdx) {
                $notes.Add("CDP ordering warning on '$active': ldap:// appears before http:// in CRLPublicationURLs; off-network clients may experience LDAP timeout delays.")
            }

            $aiaUrls = @(Get-RegValue $caKey 'CACertPublicationURLs')
            foreach ($u in $aiaUrls) {
                if ($null -ne $u -and [string]$u -match '32:http://[^\s]+') { $hasOcsp = $true }
            }

            $cspKey = Join-Path $caKey 'CSP'
            $provider = [string](Get-RegValue $cspKey 'Provider')
            if (-not [string]::IsNullOrWhiteSpace($provider)) {
                $kspProvider = $provider
                $classified = Get-KspClassification $provider
                if ($null -ne $classified) { $kspMode = $classified }
                Write-Detail "Local CA '$active' KSP/CSP: $provider ($kspMode)"
                $notes.Add("Local CA '$active' KSP/CSP: $provider ($kspMode)")
            }

            $dcomKey = 'HKLM:\SOFTWARE\Classes\AppID\{D99E6E74-FC88-11D0-B498-00A0C90312F3}'
            $ep = Get-RegValue $dcomKey 'Endpoints'
            if ($null -ne $ep -and (@($ep) -join '') -match 'ncacn_ip_tcp') { $hasStaticRpc = $true }

            $tasks = @(Get-ScheduledTask -ErrorAction SilentlyContinue)
            if (@($tasks | Where-Object { $_.TaskName -match 'ADCS.*Backup|CA.*Backup' }).Length -gt 0) { $hasAutomatedDbBackup = $true }
            if (@($tasks | Where-Object { $_.TaskName -match 'ADCS.*CRL|CRL.*Sync|Robocopy.*CRL|Blob.*CRL|S3.*CRL' }).Length -gt 0) { $hasCrlAutomation = $true }
            if (@($tasks | Where-Object { $_.TaskName -match 'ADCS.*Alert|PKI.*Alert' }).Length -gt 0) { $hasPkiAlerting = $true }

            # Sample up to 50 recently issued active certificates from local CA DB to verify real leaf key sizes
            try {
                $csvLeaf = @(& certutil.exe -view -restrict 'Disposition=20' -out 'PublicKeyAlgorithm,PublicKeyLength,NotAfter' csv 2>$null | Select-Object -First 51)
                if ($LASTEXITCODE -eq 0 -and $csvLeaf.Length -gt 1) {
                    $leafRows = @($csvLeaf | ConvertFrom-Csv)
                    $nowUtc = (Get-Date).ToUniversalTime()
                    foreach ($lr in $leafRows) {
                        $dt = [datetime]::MinValue
                        if ([datetime]::TryParse([string]$lr.'Certificate Expiration Date', [ref]$dt) -and $dt.ToUniversalTime() -lt $nowUtc) { continue }
                        $leafSampleCount++
                        $len = 0
                        [void][int]::TryParse([string]$lr.'Public Key Length', [ref]$len)
                        $pAlg = [string]$lr.'Public Key Algorithm'
                        if ($pAlg -match '1\.2\.840\.113549\.1\.1\.1|RSA' -and $len -gt 0 -and $len -lt 2048) {
                            $leafWeakKeyCount++
                        }
                    }
                    if ($leafSampleCount -gt 0) {
                        $notes.Add("Sampled $leafSampleCount active issued leaf cert(s) on '$active': $leafWeakKeyCount weak-key (<2048 RSA) leaf cert(s) observed.")
                        if ($leafWeakKeyCount -gt 0) { $meetsCnsa10Floor = $false }
                    }
                }
            } catch {
                Write-Detail "Leaf sample skipped: $($_.Exception.Message)"
            }
        }
    }
    elseif ($Scope -eq 'LocalCa') {
        throw "LocalCa failed: CertSvc registry configuration was not found on '$hostName'. Run -Scope LocalCa directly on an online Issuing CA server."
    }
}

$keyObservation = $null
if ($localCaInspected) {
    try {
        $candidate = Read-InstalledCaKey
        if ($candidate.ca.name -ine $localCaName -or ($candidate.ca.tier -eq 'root') -ne $localCaIsRoot) {
            throw 'CA identity changed during inspection.'
        }
        $localCaThumbprint = $candidate.ca.thumbprint
        $keyObservation = $candidate
    } catch {
        $notes.Add('Key verification unavailable. Check permissions, 64-bit PowerShell, CA selection and renewal history. No certificate was inferred by name.')
    }
}
$payload = [ordered]@{
    schemaVersion                = 'pki-assessment.v1'
    collectedAtUtc               = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
    collectedFromHost            = $hostName
    collectionScope              = $Scope
    networkContext               = $NetworkContext
    forestDnsName                = $forestDns
    discoveredForests            = $discoveredForests.ToArray()
    localCaInspected             = $localCaInspected
    localCaName                  = $localCaName
    localCaThumbprint            = $localCaThumbprint
    localCaIsRoot                = $localCaIsRoot
    discoveredIssuingCas         = $discoveredIssuingCas.ToArray()
    adTrustEntries               = $adTrustEntries.ToArray()
    publishedTemplateTotal       = $publishedTemplateTotal
    flaggedTemplates             = $flaggedTemplates.ToArray()
    publishedTemplateSecurity    = $publishedTemplateSecurity.ToArray()
    rootIssuedSubCas             = $rootIssuedSubCas.ToArray()
    leafSampleCount              = $leafSampleCount
    leafWeakKeyCount             = $leafWeakKeyCount
    leafSha1Count                = $leafSha1Count
    meetsCnsa10Floor             = $meetsCnsa10Floor
    discoveredRevocationUrls     = $discoveredRevocationUrls.ToArray()
    revocationProbes             = $revocationProbes.ToArray()
    hierarchy                    = $hierarchy
    keyAlgorithm                 = $keyAlgorithm
    hasParallelMlDsa             = $hasParallelMlDsa
    rootValidityYears            = $rootValidityYears
    issuingValidityYears         = $issuingValidityYears
    kspMode                      = $kspMode
    kspProvider                  = $kspProvider
    hasHttpCdp                   = $hasHttpCdp
    httpCdpUrl                   = $httpCdpUrl
    hasOcsp                      = $hasOcsp
    hasPqcOcsp                   = $hasPqcOcsp
    hasRedundantHttpRevocation   = $hasRedundantHttpRevocation
    hasRedundantIssuingCa        = $hasRedundantIssuingCa
    hasRedundantOcsp             = $hasRedundantOcsp
    hasRoleSeparation            = $hasRoleSeparation
    hasCaAuditing                = $hasCaAuditing
    hasStaticRpc                 = $hasStaticRpc
    hasAutomatedDbBackup         = $hasAutomatedDbBackup
    hasCrlAutomation             = $hasCrlAutomation
    hasPkiAlerting               = $hasPkiAlerting
    onNetworkRevocationVerified  = $onNetworkRevocationVerified
    offNetworkRevocationVerified = $offNetworkRevocationVerified
    notes                        = $notes.ToArray()
}

$fullOut = Resolve-SafeOutputPath $OutputPath
$outDir = Split-Path -Parent $fullOut
if (-not [string]::IsNullOrWhiteSpace($outDir) -and -not (Test-Path -LiteralPath $outDir)) {
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
}
if ($localCaInspected -and $null -ne $localCaIsRoot) { $payload['keyObservation'] = $keyObservation }
$json = $payload | ConvertTo-Json -Depth 7
[System.IO.File]::WriteAllText($fullOut, $json + "`r`n", [System.Text.Encoding]::UTF8)

Write-Host ""
Write-Host "Assessment Summary ($Scope / $NetworkContext)" -ForegroundColor Green
Write-Host "  Output JSON        : $fullOut"
if ($runFullAd) {
    if (-not [string]::IsNullOrWhiteSpace($forestDns)) {
        Write-Host "  AD Forest          : $forestDns"
    }
    Write-Host "  AD Trust Entries   : $($adTrustEntries.Count) (Issuing CAs: $($discoveredIssuingCas.Count))"
    Write-Host "  Published Templates: $publishedTemplateTotal ($($flaggedTemplates.Count) flagged below CNSA 1.0)"
}
if ($runRootAudit) {
    Write-Host "  Root SubCA Ledger  : $($rootIssuedSubCas.Count) active unrevoked cert(s)"
}
if ($runRevVerify) {
    $reachOk = (@($revocationProbes | Where-Object { $_.reachable })).Length
    Write-Host "  Revocation Probes  : $reachOk / $($revocationProbes.Count) reachable ($NetworkContext)"
}
if ($runLocalCa) {
    Write-Host "  Local CA Inspected : $localCaInspected$(if ($localCaInspected) { " ($localCaName)" } else { '' })"
    if ($leafSampleCount -gt 0) {
        Write-Host "  Leaf Cert Sample   : $leafSampleCount active cert(s) ($leafWeakKeyCount weak <2048 RSA)"
    }
}
if ($notes.Count -gt 0) {
    Write-Host "  Notes:" -ForegroundColor Yellow
    foreach ($n in $notes) { Write-Host "    - $n" }
}
Write-Host "Import '$fullOut' into PKI Foundry for AD CS -> Assess an Existing PKI." -ForegroundColor Cyan
