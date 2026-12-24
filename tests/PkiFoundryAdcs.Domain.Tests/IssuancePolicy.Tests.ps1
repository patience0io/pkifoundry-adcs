# Run only the two read-only validation functions against simulated Windows data.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$lab = Join-Path $PSScriptRoot '..\..\build\lab'
function Read-Check([string] $Path, [string] $Name) {
    $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile((Resolve-Path $Path), [ref]$null, [ref]$errors)
    if ($errors.Count) { throw $errors[0] }
    $node = $ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $Name}, $true)
    return $node.Extent.Text
}
$approval = Join-Path $lab 'root-ca\Approve-LabSubordinateRequest.ps1'
$completion = Join-Path $lab 'enterprise-subordinate-ca\New-LabEnterpriseSubordinateCa.ps1'
$check = Read-Check $approval 'Test-LabIssuedTerm'
if ($check -cne (Read-Check $completion 'Test-LabIssuedTerm')) { throw 'Certificate checks differ.' }
. ([scriptblock]::Create($check))
. ([scriptblock]::Create((Read-Check $approval 'Get-LabSigningParent')))

function Assert-Rejected([scriptblock] $Action, [string] $Reason) {
    try { & $Action | Out-Null }
    catch {
        if ($_.Exception.Message -notlike "*$Reason*") { throw }
        return
    }
    throw "Expected rejection for $Reason"
}

$ParentHost = $env:COMPUTERNAME
$ParentName = 'Test Root'
$ParentThumbprint = 'A' * 40
$PlannedYears = 3
$today = [DateTime]::UtcNow.Date
$ExpiryLimit = $today.AddYears(3).ToString('yyyy-MM-dd')
$LastSignature = $today.AddYears(2).ToString('yyyy-MM-dd')
$settings = [pscustomobject]@{ ValidityPeriod = 'Years'; ValidityPeriodUnits = 3; CACertHash = @($ParentThumbprint) }
$root = [pscustomobject]@{
    Thumbprint = $ParentThumbprint; Subject = 'CN=Test Root'; Issuer = 'CN=Test Root'; HasPrivateKey = $true
    NotBefore = $today.AddYears(-1); NotAfter = $today.AddYears(5)
}
$child = [pscustomobject]@{ Issuer = $root.Subject; NotBefore = $today; NotAfter = $today.AddYears(3) }
$root | Add-Member ScriptMethod GetNameInfo { 'Test Root' }
$child | Add-Member ScriptMethod GetNameInfo { 'Test Issuer' }
function Get-ItemPropertyValue { $ParentName }
function Get-ItemProperty { $settings }
function Get-Item { $root }
function Join-Path { 'Simulated CA' }

if ((Get-LabSigningParent).Thumbprint -ne $ParentThumbprint) { throw 'Unexpected root.' }
Test-LabIssuedTerm $root $child 'Test Issuer'
$settings.ValidityPeriodUnits = 5
Assert-Rejected { Get-LabSigningParent } 'issuance policy'
$settings.ValidityPeriodUnits = 3
$settings.ValidityPeriod = 'Months'
Assert-Rejected { Get-LabSigningParent } 'issuance policy'
$settings.ValidityPeriod = 'Years'
$root.NotAfter = $today.AddYears(2)
Assert-Rejected { Get-LabSigningParent } 'remaining root lifetime'
$root.NotAfter = $today.AddYears(5)
$ExpiryLimit = $today.AddYears(3).AddDays(-1).ToString('yyyy-MM-dd')
Assert-Rejected { Get-LabSigningParent } 'Issuing now exceeds'
Assert-Rejected { Test-LabIssuedTerm $root $child 'Test Issuer' } 'transition date'
$ExpiryLimit = ''
$child.NotAfter = $today.AddYears(4)
Assert-Rejected { Test-LabIssuedTerm $root $child 'Test Issuer' } 'reviewed lifetime'
$child.NotAfter = $today.AddYears(1)
Assert-Rejected { Test-LabIssuedTerm $root $child 'Test Issuer' } 'signing schedule'
$settings.CACertHash = @('B' * 40)
Assert-Rejected { Get-LabSigningParent } 'planned parent'
Write-Host 'PASS simulated signing policy and issued certificate dates'
