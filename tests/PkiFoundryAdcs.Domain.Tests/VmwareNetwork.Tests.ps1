# Test network and disk decisions against simulated Workstation output and temporary files.
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$scriptPath = Join-Path $PSScriptRoot '..\..\build\lab\vmware-vms\New-LabVmwareVms.ps1'
$errors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile((Resolve-Path $scriptPath), [ref]$null, [ref]$errors)
if ($errors.Count) { throw $errors[0] }
foreach ($functionName in 'Test-LabVmnet','Confirm-LabVmCreation','Assert-LabVmNetwork',
    'New-LabTemplateClone','Open-LabVmTab','Read-Vmx','Set-VmxValue','Set-LabVmValues','Assert-LabVmMac','Assert-LabVmDisk','Confirm-LabVmConfiguration') {
    $node = $ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq $functionName}, $true)
    . ([scriptblock]::Create($node.Extent.Text))
}
function Assert-Rejected([scriptblock] $Action, [string] $Reason) {
    try { & $Action | Out-Null }
    catch {
        if ($_.Exception.Message -notlike "*$Reason*") { throw }
        return
    }
    throw "Expected rejection for $Reason"
}

# Keep Workstation and vmrun out of this test. Capture the real helper arguments instead.
& {
    $seen = @{ Tabs = 0; Exe = $true }
    function Test-Path { param($LiteralPath, $PathType) return $seen.Exe }
    function Invoke-CloneFixture {
        $seen.Args = $args
        Set-Variable -Scope 1 -Name LASTEXITCODE -Value 0
    }
    function Write-Host { param($Object) $seen.Message = $Object }
    function Start-Process {
        param($FilePath, [string[]] $ArgumentList, $ErrorAction)
        $seen.Tabs++
        $seen.App = $FilePath
        $seen.Open = $ArgumentList
    }
    $folder = Join-Path $PSScriptRoot 'VMware test'
    $vmx = Join-Path $folder 'Root CA.vmx'
    $exe = Join-Path $folder 'vmrun.exe'
    $clone = @{ Vmrun='Invoke-CloneFixture'; TemplatePath='Test OS.vmx'; TemplateSnapshot='Sysprep 1'; Vmx=$vmx; Linked=@('DC') }
    foreach ($name in 'root','ISSUER','DC') {
        $expectedMode = if ($name -eq 'DC') { 'linked' } else { 'full' }
        $mode = New-LabTemplateClone @clone -Name $name
        if ($mode -ne $expectedMode -or ($seen.Args -join '|') -ne "-T|ws|clone|Test OS.vmx|$vmx|$expectedMode|-snapshot=Sysprep 1|-cloneName=$name") {
            throw "Unexpected clone arguments for $name"
        }
    }
    Open-LabVmTab -Vmrun $exe -Path $vmx 6>$null
    if ($seen.App -ne (Join-Path $folder 'vmware.exe') -or ($seen.Open -join ' ') -cne ('-t "{0}"' -f $vmx)) {
        throw 'Expected only a tab request with a quoted VMX path'
    }
    $seen.Exe = $false
    $seen.Message = ''
    Open-LabVmTab -Vmrun $exe -Path $vmx 3>$null
    if ($seen.Tabs -ne 1 -or !$seen.Message.Contains("File > Open and select $vmx")) { throw 'Manual open fallback missing' }
    $guard = $ast.EndBlock.Statements | Where-Object { $_.Extent.Text.StartsWith('if ($Start -and $VtpmVmName.Count)') }
    $Start = $true
    $VtpmVmName = @('ROOT')
    Assert-Rejected ([scriptblock]::Create($guard.Extent.Text)) 'Do not combine'
}

$expected = @{Name='VMnet10'; Listed=$true; ExpectedIP='10.10.10.0'; ExpectedMask='255.255.255.0'}
$row = '10 vmnet10 hostOnly false 10.10.10.0 255.255.255.0'
$other = @('Total host networks: 2','1 vmnet1 hostOnly true 192.168.1.0 255.255.255.0','8 vmnet8 nat true 192.168.8.0 255.255.255.0')
if (!(Test-LabVmnet @expected -Networks ($other + $row) -NatConfig @('device = VMnet8', '# device = VMnet10'))) { throw 'Matching network failed' }
if (Test-LabVmnet @expected -Networks $other -NatConfig 'device = VMnet8') { throw 'Absence cannot prove isolation' }
if (Test-LabVmnet @expected -Networks '10 vmnet10 hostOnly') { throw 'Partial row should require a manual check' }
if (Test-LabVmnet -Name VMnet10 -Networks @() -Listed $false) { throw 'Failed command should require a manual check' }
Assert-Rejected { Test-LabVmnet @expected -Networks $other -NatConfig 'device = VMnet10' } 'NAT device'
Assert-Rejected { Test-LabVmnet @expected -Networks $row -NatConfig ' device = "\Device\VMnet10" ' } 'NAT device'
Assert-Rejected { Test-LabVmnet @expected -Networks ($row -replace 'hostOnly','bridged') } 'non-host-only'
Assert-Rejected { Test-LabVmnet @expected -Networks ($row -replace 'hostOnly','nat') } 'non-host-only'
Assert-Rejected { Test-LabVmnet @expected -Networks ($row -replace 'false','true') } 'DHCP'
Assert-Rejected { Test-LabVmnet @expected -Networks ($row.Replace('10.10.10.0','192.168.254.0')) } 'planned subnet'
Assert-Rejected { Test-LabVmnet @expected -Networks ($row.Replace('255.255.255.0','255.255.0.0')) } 'planned subnet'
foreach ($net in 'VMnet0','VMnet1','VMnet8','VMnet20') {
    Assert-Rejected { Test-LabVmnet -Name $net -Networks $other -Listed $true } 'dedicated'
}

function Read-Host([string] $Prompt) { return $reply }
$reply = 'CONFIRM'
Confirm-LabVmCreation -ManualNetwork $false -Vmnet 'VMnet10'
Assert-Rejected { Confirm-LabVmCreation -ManualNetwork $true -Vmnet 'VMnet10' -WarningAction SilentlyContinue } 'Confirmation did not match'
$reply = 'CONFIRM VMnet10'
Confirm-LabVmCreation -ManualNetwork $true -Vmnet 'VMnet10'
$vmx = @{'ethernet0.present'='TRUE';'ethernet0.connectionType'='custom';'ethernet0.vnet'='VMnet10'}
Assert-LabVmNetwork -Name 'web' -Vmnet 'VMnet10' -Result $vmx -Offline $false
Assert-Rejected { Assert-LabVmNetwork -Name 'root' -Result $vmx -Offline $true } 'offline VM'
Assert-Rejected { Assert-LabVmNetwork -Name 'web' -Vmnet 'VMnet9' -Result $vmx -Offline $false } 'Unexpected network'
$vmx['ethernet1.present'] = 'TRUE'
Assert-Rejected { Assert-LabVmNetwork -Name 'web' -Vmnet 'VMnet10' -Result $vmx -Offline $false } 'Unexpected network'
Assert-LabVmNetwork -Name 'root' -Result @{'ethernet0.present'='FALSE'} -Offline $true
# Use the real VMX writer and reader. The simulated vmrun can rewrite the file at power-on.
$latin1 = [System.Text.Encoding]::GetEncoding(28591)
$planned = '00:50:56:3A:0A:0A'
$fixture = [System.IO.Path]::GetTempFileName()
$testDisk = $fixture + '.vmdk'
$state = @{ Starts = 0; Override = $false }
function Invoke-TestVmrun {
    if (($args -join ' ') -ne "-T ws start $fixture gui") { throw 'Unexpected vmrun arguments' }
    $state.Starts++
    if ($state.Override) {
        Set-VmxValue -Path $fixture -Values ([ordered]@{
            'ethernet0.addressType' = 'generated'
            'ethernet0.generatedAddress' = '00:0C:29:EF:F0:FA'
        }) -Remove 'ethernet0.address'
    }
    $script:LASTEXITCODE = 0
}
try {
    $verify = @{ Path=$fixture; Name='LAB-DC01'; Vmnet='VMnet10'; Offline=$false; Mac=$planned; Vmrun='Invoke-TestVmrun' }
    $network = [ordered]@{'ethernet0.present'='TRUE';'ethernet0.connectionType'='custom';'ethernet0.vnet'='VMnet10'}
    $inherited = @(
        'ethernet0.addressType = "generated"', 'Ethernet0.ADDRESSTYPE = "generated"',
        'ethernet0.generatedAddress = "00:0C:29:EF:F0:FA"', 'ethernet0.generatedAddressOffset = "0"',
        'ethernet0.address = "00:50:56:01:02:03"', 'uuid.bios = "preserve"'
    )
    [System.IO.File]::WriteAllLines($fixture, [string[]]$inherited, $latin1)
    Set-LabVmValues -Path $fixture -Values $network -Mac $planned
    $written = [System.IO.File]::ReadAllLines($fixture, $latin1)
    if (@($written -match '^ethernet0.addressType =').Count -ne 1 -or
        @($written -match '^ethernet0.address =').Count -ne 1 -or $written -match 'generatedAddress' -or
        $written[-1] -ne 'uuid.bios = "preserve"') { throw 'Stale or misplaced MAC entries' }
    Confirm-LabVmConfiguration @verify
    Set-VmxValue -Path $fixture -Values ([ordered]@{'ethernet0.address'=$planned}) -Remove 'ethernet0.addressType'
    Assert-Rejected { Confirm-LabVmConfiguration @verify -Start } 'type: missing'
    Set-VmxValue -Path $fixture -Values ([ordered]@{'ethernet0.addressType'='static';'ethernet0.address'='00:50:56:02:03:04'})
    Assert-Rejected { Confirm-LabVmConfiguration @verify -Start } '00:50:56:02:03:04'
    if ($state.Starts -ne 0) { throw 'Started before passing MAC checks' }

    Set-LabVmValues -Path $fixture -Values $network -Mac $planned.ToLowerInvariant()
    Confirm-LabVmConfiguration @verify -Start
    $state.Override = $true
    Assert-Rejected { Confirm-LabVmConfiguration @verify -Start } "after start*expected static MAC $planned*00:0C:29:EF:F0:FA"
    if ($state.Starts -ne 2 -or (Read-Vmx $fixture)['ethernet0.addressType'] -ne 'generated') { throw 'Unexpected startup or live repair' }

    # The ISO base has no fixed address. Leave automatic mode alone unless a MAC is requested.
    [System.IO.File]::WriteAllLines($fixture, [string[]]@('ethernet0.addressType = "generated"'), $latin1)
    Set-LabVmValues -Path $fixture -Values ([ordered]@{'ethernet0.present'='FALSE'})
    Confirm-LabVmConfiguration -Path $fixture -Name 'root' -Offline $true
    $root = @{ Path=$fixture; Name='LAB-ROOTCA01'; Offline=$true; NewVm=$true; Vmrun='Invoke-TestVmrun' }
    Assert-Rejected { Confirm-LabVmConfiguration @root } 'No virtual disk'
    Set-VmxValue -Path $fixture -Values ([ordered]@{
        'nvme0:0.fileName' = [IO.Path]::GetFileName($testDisk)
        'nvme0:0.present' = 'TRUE'
        'usb.present' = 'TRUE'
        'usb_xhci.present' = 'TRUE'
    })
    Assert-Rejected { Confirm-LabVmConfiguration @root } 'Missing or empty virtual disk'
    [IO.File]::WriteAllBytes($testDisk, [byte[]]@())
    Assert-Rejected { Confirm-LabVmConfiguration @root } 'Missing or empty virtual disk'
    [IO.File]::WriteAllText($testDisk, 'simulated descriptor')
    Confirm-LabVmConfiguration @root
    if ($state.Starts -ne 2) { throw 'Offline clone unexpectedly started' }
    if ((Read-Vmx $fixture)['ethernet0.addressType'] -ne 'generated') { throw 'Unexpected automatic MAC change' }
    Set-LabVmValues -Path $fixture -Values $network -Mac $planned
    Confirm-LabVmConfiguration @verify
}
finally {
    if (Test-Path -LiteralPath $testDisk) { Remove-Item -LiteralPath $testDisk }
    Remove-Item -LiteralPath $fixture
}
Write-Output 'PASS full and linked clones, powered-off tabs, manual fallback, vTPM start guard, USB controller, missing/empty VM disks, VMware network, manual confirmation, static MAC write, pre-start checks and simulated startup override'
