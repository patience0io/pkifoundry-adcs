using PkiFoundryAdcs.Domain;
using System.Diagnostics;

static class ManualTransferTests
{
    private const string Work = @"D:\CA lab\Working files";

    public static void Dependencies()
    {
        const string root = "OFFLINE-LAB-ROOTCA01";
        const string helper = "Approve-Test.ps1";
        GuideSupport asset = new(helper, [35, 10], Work, ["SERVER-ISSUER"], root);
        string Package(GuideSupport dependency) => LabGuideExport.BuildPackage("Approval", "LAB-ROOTCA01", Work, null,
            [new(1, "Carry", [
                new(1, 1, GuideActions.Support("SERVER-ISSUER"), "Approval", "", Support: dependency),
                new(1, 2, new(root, "Approve-Request"), "Approve", LabHost.Location(Work) + @"; .\Approve-Test.ps1")
            ])]).Single(f => f.StepCode == "1.2").Content;
        var script = Package(asset);
        Check.True(script.Contains(LabHost.Quote(Path.Combine(Work, helper))) &&
            script.Contains(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(asset.Bytes))) &&
            script.IndexOf("Get-FileHash", StringComparison.Ordinal) < script.IndexOf(@".\Approve-Test.ps1", StringComparison.Ordinal),
            "receiver checks sender bytes before invoking the helper");
        foreach (var missing in new[] { asset with { ReceiveOn = null }, asset with { FileName = "Other.ps1" } })
        {
            try { Package(missing); throw new Exception("Accepted missing approval helper"); }
            catch (InvalidDataException e) when (e.Message.Contains(helper)) { }
        }
    }

    public static void Machines(LabProject project)
    {
        Check.True(LabCa.CeremonyStartFor(project).Contains("-NoClobber") &&
            LabCa.CeremonyEndFor(project).Contains("Get-FileHash -LiteralPath $env:FOUNDRY_ROOT_TRANSCRIPT"), "hash the active transcript only");
        if (OperatingSystem.IsWindows())
        {
            var dir = Directory.CreateTempSubdirectory("Foundry ceremony ");
            try
            {
                string Local(string script) => script.Replace(LabHost.Quote(LabWorkspace.CeremonyFolder(project)), LabHost.Quote(dir.FullName));
                WindowsShell($$"""
                    & { {{Local(LabCa.CeremonyStartFor(project))}} }
                    $path = $env:FOUNDRY_ROOT_TRANSCRIPT
                    Write-Host 'Simulated ceremony check'
                    & { {{Local(LabCa.CeremonyEndFor(project))}} }
                    if ($env:FOUNDRY_ROOT_TRANSCRIPT -or !(Test-Path -LiteralPath $path)) { throw 'Transcript was not closed' }
                    """);
            }
            finally { dir.Delete(recursive: true); }
        }
        var plan = LabInventory.Plan(project);
        var root = LabCa.Machine(plan, LabCa.Root2)!;
        var first = LabCa.Machine(plan, LabCa.Enterprise)!;
        var issuer = LabCa.Machine(plan, LabCa.Enterprise2)!;
        var ndes = first with { Key = LabNames.Ndes, ReadinessRole = null };
        Check.True(GuideActions.VerifyTargets("lab-ndes", [first, ndes]).SequenceEqual([ndes]), "NDES verification");
        Check.True(GuideActions.VerifyTargets("lab-auto-backup", [ndes, first, issuer]).SequenceEqual([first, issuer]), "both backups");
        Check.True(GuideActions.VerifyTargets("lab-crl-automation", [ndes, first, issuer]).SequenceEqual([first, issuer]), "both CRLs");
        var folder = LabGuideExport.NewHandoffFolder(Work, issuer.Name);
        var gather = LabCa.GatherLine(project, issuer, 2, folder);
        var files = LabCa.ResponseFiles(project, root, 2);
        Check.True(files.Length == 3 && files.All(f => gather.Contains(f)) && files[1].StartsWith(root.Name + "_")
            && !gather.Contains('*') && gather.Contains("Test-Path -LiteralPath $carry") && gather.Contains(LabHost.Quote(folder)),
            "only the active hierarchy's three response files, fresh folder");
    }

    public static void Media()
    {
        var open = LabTransfer.OpenInVmTo(Work, ["One.ps1"]);
        var close = LabTransfer.CloseInVmFrom(Work, ["One.json"]);
        foreach (var script in new[] { open, close })
            Check.True(script.Contains("$vol.Count -ne 1") && script.Contains("$media[0].IsBoot")
                && !script.Contains("Where-Object IsOffline") && script.Contains("ReparsePoint"), "guard transfer volume");
        Check.True(close.IndexOf("Missing transfer file", StringComparison.Ordinal) < close.IndexOf("Remove-Item", StringComparison.Ordinal),
            "validate before clearing media");
        var detach = LabTransfer.UsbDetach("LAB-ROOTCA01");
        Check.True(detach.Contains("$saved.UniqueId") && detach.Contains("$h.Count -ne 1") && detach.Contains("$h[0] | Remove-VMHardDiskDrive"), "only recorded USB");
        Check.True(LabWorkspace.GuestDataDiskInitCommand(Work).Contains("$raw.Count -ne 1"), "ambiguous data disks");
        var patch = LabEnvironment.GuestPatchCommands(Work, preferOffline: true);
        Check.True(!patch.Contains("Windows Update") && !patch.Contains("$choice") && patch.Contains("Add-WindowsPackage"), "offline only");
        var fragment = string.Join("\n", LabEnvironment.GuestPatchCheckCommand(false, true).Split('\n')
            .Where(line => line.Contains("$pqcFound =") || line.Contains("$pqcLabel =") || line.Contains("$hasMlDsa =")));
        WindowsShell($$"""
            $expected = 0
            foreach ($kspTest in @('', 'ML-DSA', "ML-DSA`nML-KEM")) {
                {{fragment}}
                if ($pqcFound.Count -ne $expected -or !$pqcLabel) { throw 'Provider count' }
                $expected++
            }
            """);
    }

    public static void Ceremony()
    {
        var dir = Directory.CreateTempSubdirectory("Foundry evidence ");
        try
        {
            var machine = Environment.MachineName;
            var standard = new RootEvidenceHandoff(dir.FullName, machine, "Test CA", null);
            Check.True(standard.Files.Length == 1 && !standard.Collect().Contains("ca-key-event"), "ordinary offline root");
            var capture = new RootEvidenceHandoff(dir.FullName, machine, "Test CA", "release");
            Check.True(capture.Files.Length == 2 && capture.Files.All(f => capture.Export().Contains(f))
                && !capture.Export().Contains("Transcript"), "only the JSON pair travels");
            if (!OperatingSystem.IsWindows()) return;
            // Substitute inert, local fixture data for the privileged AD CS collector.
            var collect = capture.Collect().Replace(@".\Get-LabCaKeyEvidence.ps1 -OutputPath $observation", """
                @{schemaVersion='discovery.ca-key-evidence.v1'; synthetic=$false; host=$env:COMPUTERNAME
                  ca=@{tier='root'; name='Test CA'; thumbprint='cert'}; certificate=@{publicKeyId='key'}
                } | ConvertTo-Json | Set-Content -LiteralPath $observation -Encoding UTF8
                """);
            Check.True(!collect.Contains(".ps1"), "fixture must not invoke the live collector");
            WindowsShell($$"""
                {{LabHost.Location(dir.FullName)}}
                $event = @{schemaVersion='ca-key-event.v1'; stage='root'; completedAt='2026-01-01'; host=$env:COMPUTERNAME
                    caName='Test CA'; preflightId='release'; certificateId='cert'; publicKeyId='key'}
                $event | ConvertTo-Json | Set-Content ca-root-test.started.json
                $event.publicKeyId='other'
                $event | ConvertTo-Json | Set-Content ca-root-wrong.json
                $event.publicKeyId='key'
                function Collect-TestFiles {
                    {{collect}}
                }
                function Expect-Rejection {
                    try { Collect-TestFiles; throw 'Unexpected success' }
                    catch { if ($_.Exception.Message -notlike 'Expected one completed*') { throw } }
                    if (Test-Path -LiteralPath {{LabHost.Quote(capture.LocalFolder)}}) { throw 'Partial evidence released' }
                }
                Expect-Rejection
                $event | ConvertTo-Json | Set-Content ca-root-good.json
                $event | ConvertTo-Json | Set-Content ca-root-duplicate.json
                Expect-Rejection
                $event.preflightId='old'
                $event | ConvertTo-Json | Set-Content ca-root-duplicate.json
                Collect-TestFiles
                """);
            Check.True(Directory.GetFiles(capture.LocalFolder).Length == 2 &&
                capture.Files.All(f => File.Exists(Path.Combine(capture.LocalFolder, f))), "complete observation and event");
        }
        finally { dir.Delete(recursive: true); }
    }

    private static void WindowsShell(string fragment)
    {
        if (!OperatingSystem.IsWindows()) return;
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
            ArgumentList = { "-NoProfile", "-NonInteractive", "-Command",
                "$ErrorActionPreference='Stop'; Set-StrictMode -Version 2.0; & ([scriptblock]::Create($env:FOUNDRY_TEST_FRAGMENT)) | Out-Null" }
        };
        start.Environment["FOUNDRY_TEST_FRAGMENT"] = fragment;
        using var process = Process.Start(start)!;
        var errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        Check.True(process.ExitCode == 0, errors);
    }
}
