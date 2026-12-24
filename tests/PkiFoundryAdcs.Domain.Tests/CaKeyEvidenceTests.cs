using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;

internal static class CaKeyEvidenceTests
{
    private static void Shape(JsonObject schema, JsonObject value)
    {
        var fields = schema["properties"]!.AsObject();
        Check.True(!schema["additionalProperties"]!.GetValue<bool>(), "closed observation");
        Check.True(value.Count == fields.Count, "only approved fields");
        foreach (var name in schema["required"]!.AsArray().Select(s => s!.GetValue<string>()))
        {
            Check.True(value.ContainsKey(name), "required " + name);
            if (fields[name]!["properties"] != null)
                Shape(fields[name]!.AsObject(), value[name]!.AsObject());
        }
    }

    public static void Fixtures(string root)
    {
        var schema = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "schemas", "discovery.ca-key-evidence.v1.json")))!.AsObject();
        foreach (var id in new[] { "rsa", "p384", "software", "mismatch", "unavailable", "mixed-flags", "unknown-policy" })
        {
            var path = Path.Combine(root, "fixtures", "discovery", $"ca-key-evidence.{id}.synthetic.json");
            var data = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
            Shape(schema, data);
            Check.True(data["synthetic"]!.GetValue<bool>() && data["schemaVersion"]!.ToString() == schema["$id"]!.ToString(), id);
            var key = data["key"]!;
            var mask = key["exportPolicy"]?.GetValue<uint>();
            var flags = data["export"]!;
            if (mask is uint bits)
            {
                int bit = 1;
                foreach (var field in new[] { "exportAllowed", "plaintextExport", "archiveAllowed", "plaintextArchive" })
                {
                    Check.True(flags[field]!.GetValue<bool>() == ((bits & bit) != 0), field);
                    bit *= 2;
                }
                Check.Equal(bits & ~15u, flags["unknownBits"]!.GetValue<uint>(), "unknown flags retained");
            }
            else Check.True(flags.AsObject().All(f => f.Value == null), "unknown is not zero");
            if (id == "software") Check.True(key["provider"]!.ToString().Contains("Software"), "contrary provider");
            if (id is "mismatch" or "unavailable")
                Check.True(key["association"]!.ToString() == id && key["provider"] == null, "no provider inference");
        }

        var script = File.ReadAllText(Path.Combine(root, "discovery", "ca-key-evidence", "Get-LabCaKeyEvidence.ps1"));
        foreach (var forbidden in new[] { "NCryptExportKey", "NCryptSetProperty", "NCryptSignHash", "Export-PfxCertificate",
            "ExportParameters(", "Get-Credential", "OwnerAuth", "Read-Host", "Invoke-WebRequest" })
            Check.True(!script.Contains(forbidden, StringComparison.OrdinalIgnoreCase), forbidden);
    }

    public static void Events(string root)
    {
        string Inspection(string folder, string script)
        {
            var source = File.ReadAllText(Path.Combine(root, "discovery", folder, script)).ReplaceLineEndings("\n");
            return source[source.IndexOf("# BEGIN shared CA inspection", StringComparison.Ordinal)
                ..source.IndexOf("# END shared CA inspection", StringComparison.Ordinal)];
        }
        Check.Equal(Inspection("ca-key-evidence", "Get-LabCaKeyEvidence.ps1"),
            Inspection("pki-assessment", "Get-PkiPostureAssessment.ps1"), "standalone inspection parity");
        var files = new[] {
            "build/lab/root-ca/New-LabRootCa.ps1",
            "build/lab/enterprise-root-ca/New-LabEnterpriseRootCa.ps1",
            "build/lab/enterprise-subordinate-ca/New-LabEnterpriseSubordinateCa.ps1",
            "build/lab/root-ca/Approve-LabSubordinateRequest.ps1",
        }.Select(p => File.ReadAllText(Path.Combine(root, p)).ReplaceLineEndings("\n")).ToArray();
        static string Helpers(string text) => text[text.IndexOf("# BEGIN standalone", StringComparison.Ordinal)..text.IndexOf("# END standalone", StringComparison.Ordinal)];
        Check.True(files.All(s => Helpers(s) == Helpers(files[0])), "standalone event helper parity");
        static void Before(string script, string guard, string action)
        {
            var index = script.IndexOf(guard, StringComparison.Ordinal);
            Check.True(index >= 0 && index < script.IndexOf(action, StringComparison.Ordinal), guard + " precedes " + action);
        }
        foreach (var script in files.Take(3))
        {
            Before(script, "Write-LabEvent (", "$installResult = Install-AdcsCertificationAuthority");
            Before(script, "Get-LabInstalledCertificate {", "$installedCert = Get-LabInstalledCertificate");
        }
        Before(files[2], "Confirm-LabRequest $OriginalRequest", "Invoke-Certutil @('-f', '-dspublish'");
        Before(files[3], "$approvedHash.Trim()", "$submitted = & certreq.exe");
        Before(files[3], "$signer = Get-LabSigningParent", "$submitted = & certreq.exe");
        Before(files[3], "Test-LabIssuedTerm $signer", "Complete-LabEvent $eventRecord");
        Before(files[2], "Test-LabIssuedTerm $root", "Invoke-Certutil @('-f', '-dspublish'");
        Before(files[0], "Root lifetime exceeds", "$installResult = Install-AdcsCertificationAuthority");
    }

    public static void Collector(string root)
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory("foundry-ca-observation-");
        try
        {
            using var rsa = RSA.Create(2048);
            using var ecc = ECDsa.Create(ECCurve.NamedCurves.nistP384);
            var keys = new[] {
                new CertificateRequest("CN=Test RSA", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1),
                new CertificateRequest("CN=Test ECC", ecc, HashAlgorithmName.SHA384)
            };
            foreach (var (request, i) in keys.Select((r, i) => (r, i)))
            {
                request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
                File.WriteAllBytes(Path.Combine(folder.FullName, i + ".req"), request.CreateSigningRequest());
                File.WriteAllText(Path.Combine(folder.FullName, i + ".pem"), request.CreateSigningRequestPem());
                using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(7));
                File.WriteAllBytes(Path.Combine(folder.FullName, i + ".cer"), cert.RawData);
                using var alternateRsa = RSA.Create(2048);
                using var alternateEc = ECDsa.Create(ECCurve.NamedCurves.nistP384);
                var alternate = i == 0
                    ? new CertificateRequest(request.SubjectName, alternateRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                    : new CertificateRequest(request.SubjectName, alternateEc, HashAlgorithmName.SHA384);
                using var other = alternate.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(7));
                File.WriteAllBytes(Path.Combine(folder.FullName, i + ".other.cer"), other.RawData);
            }

            // Test only temporary public certificates. Replace registry, store and device reads locally.
            var start = new ProcessStartInfo("powershell.exe")
            {
                WorkingDirectory = folder.FullName, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardError = true, RedirectStandardOutput = true
            };
            start.Environment["FOUNDRY_ISSUER"] = Path.Combine(root, "build/lab/enterprise-subordinate-ca/New-LabEnterpriseSubordinateCa.ps1");
            start.Environment["FOUNDRY_COLLECTOR"] = Path.Combine(root, "discovery", "ca-key-evidence", "Get-LabCaKeyEvidence.ps1");
            start.Environment["FOUNDRY_HOST_CHECK"] = Path.Combine(root, "discovery", "lab-server-readiness", "Get-LabServerReadiness.ps1");
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-Command");
            start.ArgumentList.Add("""
                $ErrorActionPreference = 'Stop'
                $body = [scriptblock]::Create([IO.File]::ReadAllText($env:FOUNDRY_COLLECTOR))
                function Get-CimInstance { throw 'No device' }
                function Get-ItemPropertyValue($LiteralPath, $Name) {
                    switch ($Name) {
                        'Active' { 'Test CA' }
                        'CAType' { 3 }
                        'CACertHash' { $hashes }
                        default { throw 'Unexpected registry read' }
                    }
                }
                function Get-Item($LiteralPath) {
                    if ($LiteralPath -ne "Cert:\LocalMachine\My\$thumb") { throw 'Unexpected store access' }
                    return [Security.Cryptography.X509Certificates.X509Certificate2]::new($path)
                }
                # Load only function definitions. Never run the installer.
                $installer = [scriptblock]::Create([IO.File]::ReadAllText($env:FOUNDRY_ISSUER))
                $installer.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and
                    $n.Name -in @('Get-LabDigest','Read-LabField','Get-LabPublicKeyId','Get-LabRequestEvidence',
                    'Write-LabEvent','New-LabEvent','Confirm-LabRequest','Complete-LabEvent','Get-LabInstalledCertificate')}, $false) |
                    ForEach-Object { . ([scriptblock]::Create($_.Extent.Text.Replace('$PSCommandPath','$env:FOUNDRY_ISSUER'))) }
                Set-StrictMode -Version 2.0
                $ExpectedIssuer = 'Test CA'
                $PreflightId = 'review'
                $ExpectedApi = 'ksp'
                $CACommonName = 'Test CA'
                foreach ($i in 0,1) {
                    $path = [IO.Path]::GetFullPath("$i.cer")
                    $thumb = [Security.Cryptography.X509Certificates.X509Certificate2]::new($path).Thumbprint
                    $hashes = @($thumb)
                    & $body -OutputPath "$i.json"
                    $ExpectedAlgorithm = @('RSA-2048','ECDSA-P384')[$i]
                    $req = [IO.Path]::GetFullPath("$i.req")
                    $facts = Get-LabRequestEvidence $req
                    if ((Get-LabRequestEvidence "$i.pem").keyId -ne $facts.keyId) { throw 'PEM mismatch' }
                    $generation = New-LabEvent request $CACommonName 'Test KSP'
                    Write-LabEvent "$i.started.json" $generation
                    $generation.requestSha256 = $facts.digest
                    $generation.publicKeyId = $facts.keyId
                    Complete-LabEvent $generation ($req + '.evidence.json') $null
                    $completion = New-LabEvent completion $CACommonName 'Test KSP'
                    $installed = Get-LabInstalledCertificate
                    $other = [Security.Cryptography.X509Certificates.X509Certificate2]::new([IO.Path]::GetFullPath("$i.other.cer"))
                    try { Confirm-LabRequest $req $other $completion; throw 'Accepted wrong certificate' }
                    catch { if ($_.Exception.Message -notlike 'Original request*') { throw } }
                    $rootEvent = New-LabEvent root 'Root' 'Test KSP'
                    Complete-LabEvent $rootEvent "$i.root.json" $other
                    $approval = New-LabEvent approval 'Root' 'Test KSP'
                    $approval.requestSha256 = $facts.digest
                    $approval.publicKeyId = $facts.keyId
                    try { Complete-LabEvent $approval "$i.approval.json" $other; throw 'Approved wrong key' }
                    catch { if ($_.Exception.Message -notlike 'Certificate public key differs*') { throw } }
                    Complete-LabEvent $approval "$i.approval.json" $installed
                    $completion.preflightId = 'stale'
                    try { Confirm-LabRequest $req $installed $completion; throw 'Accepted stale event' }
                    catch { if ($_.Exception.Message -notlike 'Original request*') { throw } }
                    $completion.preflightId = $PreflightId
                    Confirm-LabRequest $req $installed $completion
                    try { Complete-LabEvent $completion "$i.event.json" $other; throw 'Accepted wrong installed key' }
                    catch { if ($_.Exception.Message -notlike 'Certificate public key differs*') { throw } }
                    Complete-LabEvent $completion "$i.event.json" $installed
                    try { Write-LabEvent "$i.event.json" $generation; throw 'Overwrote event' }
                    catch { if ($_.Exception.GetBaseException() -isnot [IO.IOException]) { throw } }
                    [IO.File]::Copy("$i.pem",$req,$true)
                    try { Confirm-LabRequest $req $installed $completion; throw 'Accepted changed request bytes' }
                    catch { if ($_.Exception.Message -notlike 'Original request*') { throw } }
                    $other.Dispose()
                    $installed.Dispose()
                }
                $hashes = @($thumb,$thumb)
                try { & $body -OutputPath 'ambiguous.json'; throw 'Accepted multiple hashes' }
                catch { if ($_.Exception.Message -notlike 'Missing or multiple*') { throw } }
                $hashes = @($thumb)
                try { & $body -OutputPath '0.json'; throw 'Overwrote file' }
                catch { if ($_.Exception.GetBaseException() -isnot [IO.IOException]) { throw } }
                # Dot-source only the flag decoder, with no key interaction.
                $ast = $body.Ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-ExportFacts'}, $true)
                . ([scriptblock]::Create($ast.Extent.Text))
                foreach ($mask in 0..15) {
                    $decoded = Get-ExportFacts $mask
                    if ($decoded.exportAllowed -ne [bool]($mask -band 1) -or
                        $decoded.plaintextExport -ne [bool]($mask -band 2) -or
                        $decoded.archiveAllowed -ne [bool]($mask -band 4) -or
                        $decoded.plaintextArchive -ne [bool]($mask -band 8)) { throw 'Invalid flag decode' }
                }
                if ((Get-ExportFacts 31).unknownBits -ne 16) { throw 'Unknown flags lost' }
                # Exercise the actual host collector function with local stand-ins for every OS and Hyper-V probe.
                $readiness = [scriptblock]::Create([IO.File]::ReadAllText($env:FOUNDRY_HOST_CHECK))
                $readiness.Ast.FindAll({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and
                    $n.Name -in @('New-Map','Get-LabKeyCapabilities')}, $false) |
                    ForEach-Object { . ([scriptblock]::Create($_.Extent.Text)) }
                function Get-Command { 'simulated' }
                function Get-PnpDevice { throw 'no devices' }
                function Get-LabServiceState($name) { if ($name -eq 'vmms') { 'running' } else { 'absent' } }
                function Get-VM {
                    if ($denied) { throw 'denied' }
                    [pscustomobject]@{Name='Wrong'; VMId=[guid]::Empty}
                    [pscustomobject]@{Name='CA01'; VMId=$uuid; AutomaticCheckpointsEnabled=$false}
                }
                function Get-VMSecurity($VM) { if ($VM.VMId -ne $uuid) { throw 'wrong vm' }; @{TpmEnabled=$true} }
                function Get-VMFirmware($VM) { @{SecureBoot='Off'} }
                function Get-VMNetworkAdapter($VM) { @{SwitchName=''} }
                $uuid = [guid]::NewGuid()
                $denied = $false
                $IntendedRole = 'lab-host'
                $GuestName = 'ca01'
                $report = Get-LabKeyCapabilities $null
                if ($report.vmId -ne $uuid.ToString('D') -or !$report.virtualTpm -or $report.secureBoot -or
                    $report.networkAttached -or $report.automaticCheckpoints) { throw 'incorrect host facts' }
                $GuestName = 'Missing'
                if ((Get-LabKeyCapabilities $null).vmPresent -ne $false) { throw 'missing VM' }
                $denied = $true
                if ((Get-LabKeyCapabilities $null).Contains('vmPresent')) { throw 'ambiguous VM claim' }
                exit 0
                """);
            using var process = Process.Start(start)!;
            var errors = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEndAsync();
            if (!process.WaitForExit(60000))
            {
                process.Kill(true);
                throw new Exception("Collector timed out");
            }
            Check.True(process.ExitCode == 0, $"PowerShell exit {process.ExitCode} {errors.Result}{output.Result}");
            for (int i = 0; i < keys.Length; i++)
            {
                var data = JsonNode.Parse(File.ReadAllText(Path.Combine(folder.FullName, i + ".json")))!;
                var spki = keys[i].PublicKey.ExportSubjectPublicKeyInfo();
                var schema = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "schemas", "ca-key-event.v1.json")))!.AsObject();
                JsonObject ReadEvent(string suffix)
                {
                    var record = JsonNode.Parse(File.ReadAllText(Path.Combine(folder.FullName, i + suffix)))!.AsObject();
                    Shape(schema, record);
                    return record;
                }
                var begin = ReadEvent(".started.json");
                var request = ReadEvent(".req.evidence.json");
                var finish = ReadEvent(".event.json");
                var approval = ReadEvent(".approval.json");
                Check.True(ReadEvent(".root.json")["newKeyRequested"]!.GetValue<bool>() &&
                    approval["caName"]!.ToString() == "Root" && approval["subjectCaName"]!.ToString() == "Test CA" &&
                    approval["certificateId"]!.ToString() == finish["certificateId"]!.ToString(), "approval and installation certificate");
                Check.True(begin["completedAt"] == null && finish["completedAt"] != null &&
                    begin["eventId"]!.ToString() == request["eventId"]!.ToString() &&
                    request["eventId"]!.ToString() == finish["requestEventId"]!.ToString(), "generation linkage");
                Check.Equal(Convert.ToHexString(SHA256.HashData(spki)), finish["publicKeyId"]!.ToString(), "installed SPKI");
                var cert = data["certificate"]!;
                Check.Equal(Convert.ToHexString(SHA256.HashData(spki)), cert["publicKeyId"]!.ToString(), "DER SPKI");
                Check.Equal(i == 0 ? 2048 : 384, cert["lengthBits"]!.GetValue<int>(), "certificate size");
                Check.True(i == 0 ? cert["curve"] == null : cert["curve"]!.ToString() == "P-384", "curve");
                Check.True(data["key"]!["association"]!.ToString() == "unavailable" &&
                    data["key"]!["exportPolicy"] == null && data["device"]!["tpm"]!.ToString() == "unknown",
                    "public-only certificate and inaccessible device give no assurance");
            }
        }
        finally { folder.Delete(true); }
    }
}
