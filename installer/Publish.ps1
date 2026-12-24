#Requires -Version 7
# Stage before script signing. Publish only after signing, so hashes cover the Authenticode blocks too.
param([Parameter(Mandatory)][ValidateSet('Stage','Publish','Collect')][string] $Phase,
    [switch] $Official,
    [string] $Output = (Join-Path $PSScriptRoot '..\out'))
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = [IO.Path]::GetFullPath($Output)
$assets = "$out\assets"
$package = "$out\package"
$app = "$out\app-signing"
$project = "$root\src\PkiFoundryAdcs.Desktop"
function New-EmptyFolder([string] $path) {
    if (Test-Path -LiteralPath $path) { throw "Use a clean output folder. Already exists: $path" }
    New-Item -Path $path -ItemType Directory | Out-Null
}
if ($Phase -eq 'Stage') {
    New-EmptyFolder $assets
    foreach ($item in 'content','discovery','build','schemas','LICENSE','NOTICE.md','TRADEMARKS.md') {
        Copy-Item -LiteralPath "$root\$item" -Destination $assets -Recurse
    }
    New-EmptyFolder "$assets\Report"
    Copy-Item "$project\Report\LabRecord.html" "$assets\Report"
    New-EmptyFolder "$assets\fixtures\discovery"
    foreach ($name in 'server-readiness','lab-directory-check') {
        Copy-Item "$root\fixtures\discovery\$name.synthetic.json" "$assets\fixtures\discovery"
    }
    return
}
$owned = 'PkiFoundryAdcs.exe','PkiFoundryAdcs.dll','PkiFoundryAdcs.Domain.dll'
if ($Phase -eq 'Publish') {
    New-EmptyFolder $package
    New-EmptyFolder $app
    $manifest = [ordered]@{}
    foreach ($file in Get-ChildItem $assets -File -Recurse | Sort-Object FullName) {
        $name = [IO.Path]::GetRelativePath($assets,$file.FullName).Replace('\','/')
        $manifest[$name] = (Get-FileHash -LiteralPath $file.FullName).Hash
    }
    if (!$manifest.Contains('Report/LabRecord.html') -or !$manifest.Contains('content/catalogs/lab-design.json')) { throw 'Incomplete assets.' }
    $manifest | ConvertTo-Json | Set-Content "$out\resources.json" -Encoding utf8NoBOM
    # Runtime packs only. The source tree still builds without a NuGet feed.
    dotnet publish "$project\PkiFoundryAdcs.Desktop.csproj" -c Release -r win-x64 --self-contained true -o $package -p:PublishSingleFile=false -p:PublishTrimmed=false -p:DebugType=embedded "-p:FoundryAssets=$assets" "-p:FoundryOfficial=$($Official.IsPresent)" -p:BaseOutputPath=bin/Installer/ --source https://api.nuget.org/v3/index.json
    if ($LASTEXITCODE) { throw 'Self-contained publish failed.' }
    # Include the license files from exactly the framework packs selected by the SDK.
    $packs = (Get-Content "$package\PkiFoundryAdcs.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
    $cache = (Get-Content "$project\obj\project.assets.json" -Raw | ConvertFrom-Json -AsHashtable).packageFolders.Keys
    foreach ($pack in $packs) {
        $relative = "$($pack.name).Runtime.win-x64\$($pack.version)"
        $source = $cache | ForEach-Object { Join-Path $_ $relative } | Where-Object { Test-Path $_ } | Select-Object -First 1
        if (!$source) { throw "Missing runtime pack $relative." }
        $licenses = "$package\licenses\$($pack.name)"
        New-EmptyFolder $licenses
        Get-ChildItem -LiteralPath $source -File | Where-Object Name -Match '^(LICENSE(\.txt)?|THIRD-PARTY-NOTICES\.txt)$' | Copy-Item -Destination $licenses
        if (!(Get-ChildItem $licenses -Filter 'LICENSE*')) { throw "Missing license for $relative." }
    }
    foreach ($file in $owned) { Move-Item "$package\$file" $app }
    return
}
foreach ($file in $owned) { Copy-Item "$app\$file" $package -Force }
foreach ($file in 'coreclr.dll','PresentationFramework.dll','hostfxr.dll','System.Private.CoreLib.dll') {
    if (!(Test-Path "$package\$file")) { throw "Missing desktop runtime file $file" }
}
$manifest = Get-Content "$out\resources.json" -Raw | ConvertFrom-Json -AsHashtable
foreach ($name in $manifest.Keys) {
    if ((Get-FileHash -LiteralPath "$package\$name").Hash -ne $manifest[$name]) { throw "Changed content: $name" }
}
