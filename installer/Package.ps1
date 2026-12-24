#Requires -Version 7
param([string]$Output = (Join-Path $PSScriptRoot '..\out'))
$ErrorActionPreference = 'Stop'
$Output = (Resolve-Path $Output).Path
$version = ([xml](Get-Content "$PSScriptRoot\..\Directory.Build.props" -Raw)).Project.PropertyGroup.Version
$setup = "$Output\PkiFoundryAdcs-$version-Setup.exe"
$zip = "$Output\PkiFoundryAdcs-$version-Portable.zip"
if (!(Test-Path $setup)) { throw 'Compile the installer first.' }
[IO.Compression.ZipFile]::CreateFromDirectory("$Output\package", $zip)
$expanded = "$Output\portable-check"
if (Test-Path $expanded) { throw 'Use a fresh output directory for portable verification.' }
[IO.Compression.ZipFile]::ExtractToDirectory($zip, $expanded)
$process = Start-Process -FilePath "$expanded\PkiFoundryAdcs.exe" -ArgumentList '--verify-package' -Wait -PassThru -WindowStyle Hidden
if ($process.ExitCode) { throw "Portable integrity check failed ($($process.ExitCode))." }
Get-FileHash $zip,$setup -Algorithm SHA256 | ForEach-Object {
    $_.Hash.ToLowerInvariant() + "  " + (Split-Path $_.Path -Leaf)
} | Set-Content -Encoding ascii "$Output\SHA256SUMS.txt"
Write-Output "PASS portable archive and embedded manifest $version"
