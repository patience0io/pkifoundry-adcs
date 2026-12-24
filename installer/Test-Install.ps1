#Requires -Version 7
# Compile an isolated variant. No elevation, shortcuts, registry entry or post-install launch.
param([string]$Output = (Join-Path $PSScriptRoot '..\out'))
$ErrorActionPreference = 'Stop'
$Output = (Resolve-Path $Output).Path
$fixture = Join-Path $Output ('FoundryTest-' + [guid]::NewGuid().ToString('N'))
$app = "$fixture\App"
$package = "$fixture\package"
New-Item -ItemType Directory $package | Out-Null
$lab = "$fixture\labs\example"
New-Item -ItemType Directory $lab | Out-Null
Set-Content "$lab\project.json" 'preserve this lab'
function Invoke-TestProcess([string] $file, [string] $options, [int] $expected = 0) {
    $process = Start-Process -FilePath $file -ArgumentList $options -WindowStyle Hidden -Wait -PassThru
    if ($process.ExitCode -ne $expected) { throw "$file returned $($process.ExitCode), expected $expected. See $fixture" }
}
function Assert-SetupLog([string] $name, [string] $expected) {
    if (!(Select-String -LiteralPath "$fixture\$name.log" -Pattern $expected -SimpleMatch -Quiet)) {
        throw "Expected '$expected' in $fixture\$name.log"
    }
}
function Install-TestVersion([string]$version, [string] $tasks = '') {
    & "$PSScriptRoot\Compile.ps1" -Output $fixture -TestVersion $version -TestRoot $app
    Invoke-TestProcess "$fixture\PkiFoundryAdcs-$version-Setup.exe" "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=""$fixture\$version.log"" $tasks"
    if (!(Test-Path "$app\$version\PkiFoundryAdcs.exe") -or !(Select-String -LiteralPath "$app\versions.ini" -SimpleMatch -Pattern "Current=$version" -Quiet)) {
        throw "Failed to activate $version"
    }
}

# Use the actual payload for installation and tamper testing. The later releases are small fixtures.
Copy-Item "$Output\package\*" $package -Recurse
Install-TestVersion '1.0.0'
Assert-SetupLog '1.0.0' 'repair=0 retention=0'
$binary = "$app\1.0.0\PkiFoundryAdcs.exe"
Invoke-TestProcess $binary '--verify-package'
foreach ($resource in 'build\lab\ad-baseline\New-LabTier0Baseline.ps1','content\catalogs\lab-design.json','Report\LabRecord.html') {
    $target = Join-Path "$app\1.0.0" $resource
    $original = [IO.File]::ReadAllBytes($target)
    try {
        Add-Content $target 'changed'
        Invoke-TestProcess $binary '--verify-package' 3
    } finally { [IO.File]::WriteAllBytes($target,$original) }
}
Invoke-TestProcess $binary '--verify-package'
Write-Output 'PASS offline package and script, catalog and report tamper rejection'
$setup = "$fixture\PkiFoundryAdcs-1.0.0-Setup.exe"
$silent = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
# These switches exist only in the isolated test build. Never elevate or touch a real registration.
foreach ($mode in 'Machine','ElevatedUser') {
    Invoke-TestProcess $setup "$silent /TestScope=$mode /LOG=""$fixture\$mode.log""" 1
    Assert-SetupLog $mode 'already installed for the current user'
}
Rename-Item -LiteralPath "$app\versions.ini" -NewName 'machine.ini'
Invoke-TestProcess $setup "$silent /LOG=""$fixture\conflict.log""" 1
Assert-SetupLog 'conflict' 'already installed for all users'
Rename-Item -LiteralPath "$app\machine.ini" -NewName 'versions.ini'
Rename-Item -LiteralPath $binary -NewName 'missing.exe'
Invoke-TestProcess $setup "$silent /LOG=""$fixture\repair.log"""
Assert-SetupLog 'repair' 'repair=1 retention=0'
Invoke-TestProcess $binary '--verify-package'
Write-Output 'PASS scope conflicts, elevated current-user refusal and same-version repair without a rollback task'
Set-Content "$app\1.0.0\unrelated.txt" 'not managed by setup'
Rename-Item -LiteralPath $package -NewName 'full-payload'
New-Item -ItemType Directory $package | Out-Null
Copy-Item "$Output\package\PkiFoundryAdcs.exe" $package
Install-TestVersion '1.1.0'
Assert-SetupLog '1.1.0' 'repair=0 retention=1'
if (!(Test-Path $binary)) { throw 'Previous release missing.' }
Install-TestVersion '1.2.0'
if ((Test-Path $binary) -or !(Test-Path "$app\1.1.0\PkiFoundryAdcs.exe") -or !(Test-Path "$app\1.0.0\unrelated.txt")) {
    throw 'Incorrect previous release retention.'
}
Invoke-TestProcess "$fixture\PkiFoundryAdcs-1.1.0-Setup.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART' 7
Invoke-TestProcess "$fixture\PkiFoundryAdcs-1.2.0-Setup.exe" "$silent /LOG=""$fixture\retain.log"""
Assert-SetupLog 'retain' 'repair=1 retention=1'
if (!(Test-Path "$app\1.1.0\PkiFoundryAdcs.exe")) { throw 'Repair dropped the previous release.' }
Install-TestVersion '1.2.0' '/TASKS=""'
if (Test-Path "$app\1.1.0\PkiFoundryAdcs.exe") { throw 'Retention opt-out failed.' }
# Maintenance delegates to the uninstaller and then stops Setup during initialization.
Invoke-TestProcess "$fixture\PkiFoundryAdcs-1.2.0-Setup.exe" "$silent /TestChoice=Uninstall /LOG=""$fixture\remove.log""" 1
Assert-SetupLog 'remove' 'repair=1 retention=0'
Assert-SetupLog 'remove' 'Foundry uninstaller returned 0'
if ((Test-Path "$app\1.2.0\PkiFoundryAdcs.exe") -or (Test-Path "$app\versions.ini") -or
    !(Test-Path "$app\1.0.0\unrelated.txt") -or (Get-Content "$lab\project.json") -ne 'preserve this lab') { throw 'Uninstall failed.' }
Write-Output 'PASS upgrade, rollback retention, downgrade refusal, repair, opt-out and data-preserving uninstall'
