namespace PkiFoundryAdcs.Domain;

/// <summary>One offline guide run. Only the observation and a matching completed installation event travel back.</summary>
public sealed record RootEvidenceHandoff(string Folder, string Machine, string CaName, string? PreflightId)
{
    public const string Collector = "Get-LabCaKeyEvidence.ps1";
    private readonly string _id = Guid.NewGuid().ToString("N")[..12];
    public string Observation => $"ca-key-{Machine}-{_id}.json";
    public string Installation => $"ca-root-{Machine}-{_id}.json";
    public string[] Files => PreflightId == null ? [Observation] : [Observation, Installation];
    public string ReturnFolder => Path.Combine(Folder, "from-" + Machine, _id);
    public string LocalFolder => Path.Combine(Folder, "evidence-" + _id);

    public string Collect()
    {
        var run = $$"""
            {{LabHost.Location(Folder)}}
            if ($env:COMPUTERNAME -ne {{LabHost.Quote(Machine)}}) { throw 'Run on the intended offline root.' }
            $final = {{LabHost.Quote(LocalFolder)}}
            if (Test-Path -LiteralPath $final) { throw 'Evidence already collected for this handoff. Review it before repeating.' }
            $dir = $final + '.' + [guid]::NewGuid().ToString('N') + '.partial'
            New-Item -ItemType Directory -Path $dir -ErrorAction Stop | Out-Null
            $observation = Join-Path $dir {{LabHost.Quote(Observation)}}
            .\Get-LabCaKeyEvidence.ps1 -OutputPath $observation
            $obs = Get-Content -LiteralPath $observation -Encoding UTF8 -Raw | ConvertFrom-Json
            if ($obs.schemaVersion -ne 'discovery.ca-key-evidence.v1' -or $obs.synthetic -or $obs.host -ne $env:COMPUTERNAME -or
                $obs.ca.tier -ne 'root' -or $obs.ca.name -ne {{LabHost.Quote(CaName)}}) { throw 'Unexpected root observation.' }
            """;
        if (PreflightId != null)
            run += "\r\n" + $$"""
                $events = @(Get-ChildItem -LiteralPath {{LabHost.Quote(Folder)}} -File -Filter 'ca-root-*.json' | Where-Object {
                    if ($_.Name -notlike '*.started.json') {
                        $record = Get-Content -LiteralPath $_.FullName -Encoding UTF8 -Raw | ConvertFrom-Json
                        $record.schemaVersion -eq 'ca-key-event.v1' -and $record.stage -eq 'root' -and $record.completedAt -and
                            $record.preflightId -eq {{LabHost.Quote(PreflightId)}} -and $record.host -eq $obs.host -and
                            $record.caName -eq $obs.ca.name -and $record.certificateId -eq $obs.ca.thumbprint -and
                            $record.publicKeyId -ceq $obs.certificate.publicKeyId
                    }
                })
                if ($events.Count -ne 1) { throw 'Expected one completed installation event matching this release, certificate and public key. Retain the files for review.' }
                Copy-Item -LiteralPath $events[0].FullName -Destination (Join-Path $dir {{LabHost.Quote(Installation)}}) -ErrorAction Stop
                """;
        return run + "\r\nMove-Item -LiteralPath $dir -Destination $final -ErrorAction Stop"
            + "\r\nGet-ChildItem -LiteralPath $final -File | Get-FileHash -Algorithm SHA256 | Format-List Path, Hash";
    }

    public string Export() =>
        "if (Test-Path -LiteralPath " + LabHost.Quote(LocalFolder) + ") { " + LabTransfer.CloseInVmFrom(LocalFolder, Files)
        + " } else { Write-Host 'Evidence collection skipped.'; " + LabTransfer.CloseInVmFrom(Folder, []) + " }";
}
