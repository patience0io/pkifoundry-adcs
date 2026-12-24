# Run the rehearsal scripts' request and check functions on this computer. No CA, no key store, no administrator rights.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$lab = Join-Path $PSScriptRoot '..\..\build\lab'
function Read-Functions([string] $Path) {
    $errors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile((Resolve-Path $Path), [ref]$null, [ref]$errors)
    if ($errors.Count) { throw $errors[0] }
    $ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst]}, $true) | ForEach-Object { $_.Extent.Text }
}
foreach ($text in (Read-Functions (Join-Path $lab 'root-ceremony\New-LabSampleRequest.ps1')) + (Read-Functions (Join-Path $lab 'root-ceremony\Publish-LabRootCrl.ps1'))) {
    . ([scriptblock]::Create($text))
}
function Assert([bool] $Condition, [string] $Message) { if (-not $Condition) { throw $Message } }

# Every size the script offers makes a request certutil accepts as a CA request with path length 0.
$file = Join-Path ([IO.Path]::GetTempPath()) ('foundry-sample-' + [Guid]::NewGuid().ToString('n') + '.req')
$script = [IO.File]::ReadAllText((Resolve-Path (Join-Path $lab 'root-ceremony\New-LabSampleRequest.ps1')))
$sizes = [regex]::Match($script, "ValidateSet\(([^)]+)\)").Groups[1].Value -split ',' | ForEach-Object { $_.Trim().Trim("'") }
Assert ($sizes.Count -eq 5) 'The key sizes were not found.'
try {
    foreach ($size in $sizes) {
        [IO.File]::WriteAllBytes($file, (New-SampleRequest 'Lab Rehearsal Issuing CA' $size))
        $dump = certutil.exe -dump $file | Out-String
        foreach ($want in 'Subject Type=CA', 'Path Length Constraint=0', 'CN=Lab Rehearsal Issuing CA', 'SubCA', 'Signature matches Public Key') {
            Assert ($dump.Contains($want)) "$size request lacks: $want"
        }
    }
} finally {
    if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
}

# The check accepts what a root should issue and names what is wrong with anything else.
$sha = [Security.Cryptography.HashAlgorithmName]::SHA384
$x = 'System.Security.Cryptography.X509Certificates.'
$rootKey = New-Object Security.Cryptography.ECDsaCng 384
$childKey = New-Object Security.Cryptography.ECDsaCng 384
$otherKey = New-Object Security.Cryptography.ECDsaCng 384
$now = [DateTimeOffset]::UtcNow
$rootRequest = New-Object ($x + 'CertificateRequest') (New-Object ($x + 'X500DistinguishedName') 'CN=Test Root'), $rootKey, $sha
$rootRequest.CertificateExtensions.Add((New-Object ($x + 'X509BasicConstraintsExtension') $true, $false, 0, $true))
$root = $rootRequest.CreateSelfSigned($now.AddDays(-1), $now.AddYears(2))
function New-Child($Key, [bool] $IsCa, [bool] $HasLength, [int] $Length) {
    $request = New-Object ($x + 'CertificateRequest') (New-Object ($x + 'X500DistinguishedName') 'CN=Sample'), $Key, $sha
    $request.CertificateExtensions.Add((New-Object ($x + 'X509BasicConstraintsExtension') $IsCa, $HasLength, $Length, $true))
    return $request.Create($root, $now, $now.AddYears(1), [byte[]](1, 2, 3, 4))
}
$sample = New-Object ($x + 'CertificateRequest') (New-Object ($x + 'X500DistinguishedName') 'CN=Sample'), $childKey, $sha
$bytes = $sample.CreateSigningRequest()
Assert ((Get-SampleProblems $bytes (New-Child $childKey $true $true 0) 'Test Root').Count -eq 0) 'A correct certificate was refused.'
foreach ($case in @(
        @{ Certificate = (New-Child $otherKey $true $true 0); Ca = 'Test Root'; Want = '*public key*' },
        @{ Certificate = (New-Child $childKey $true $true 0); Ca = 'Another CA'; Want = '*issuer*' },
        @{ Certificate = (New-Child $childKey $false $false 0); Ca = 'Test Root'; Want = '*not a CA certificate*' },
        @{ Certificate = (New-Child $childKey $true $false 0); Ca = 'Test Root'; Want = '*path length 0*' },
        @{ Certificate = (New-Child $childKey $true $true 1); Ca = 'Test Root'; Want = '*path length 0*' })) {
    $problems = @(Get-SampleProblems $bytes $case.Certificate $case.Ca)
    Assert ($problems.Count -eq 1 -and $problems[0] -like $case.Want) ("Wrong answer for $($case.Want): " + ($problems -join ' '))
}

# The CRL check matches whole serial numbers only.
$crl = "  CRL Entries: 1`r`n    Serial Number: 6100000002a1`r`n   Revocation Date: 1/1/2027"
Assert (Test-CrlLists $crl '6100000002A1') 'A listed serial was not found.'
Assert (Test-CrlLists $crl '006100000002A1') 'Leading zeros changed the answer.'
Assert (-not (Test-CrlLists $crl '00000002A1')) 'Part of a serial matched.'
Assert (-not (Test-CrlLists 'CRL Entries: 0' '61')) 'An empty CRL matched.'
Write-Host 'OK root ceremony scripts'
