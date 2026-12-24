using System.Text.Json.Nodes;
using PkiFoundryAdcs.Domain;

internal sealed class KeyReadinessTests
{
    private readonly LabProject project;
    private readonly string path;
    private readonly string fixture;
    private readonly DateTimeOffset now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private readonly TimeSpan age = TimeSpan.FromDays(2);
    private const string First = "34771c60-c85d-4d4d-9778-eda880d0e16f";
    private const string Second = "b0cf43c1-f04c-4dd1-94df-ecf75652dd13";

    public KeyReadinessTests(JourneyCatalog catalog, string fixture)
    {
        this.fixture = fixture;
        project = ProjectStore.Create("Readiness", now);
        path = Path.Combine(Path.GetTempPath(), "foundry-tests", project.Id, "project.json");
        void Set(string key, string value) => project.Answers.Add(new Answer { QuestionId = key, Value = value, AnsweredAt = now });
        Set(LabPresets.Question, LabPresets.Hardened);
        Set("hierarchy-intent", "ad-2");
        Set(DesignAnswers.QuestionAlgorithm, "rsa");
        Set("ca-key-size-rsa", "RSA-4096");
        Set(LabCa.QuestionRootValidity, "9");
        Set("ca-key-size-ecc", "ECDSA-P521");
        Set(LabHierarchies.QuestionParallel, "ecc");
        var provider = new CaProvider("ksp", LabKeyStorage.TpmName, KeyDevice.VirtualTpm);
        HardenedLab.Apply(project, catalog, new(new(), [], provider, provider), now);
    }

    private JsonNode Report(string host, int minutes = 0, string? guest = null)
    {
        var doc = JsonNode.Parse(fixture)!;
        doc["moduleVersion"] = "6";
        doc["observedAt"] = now.AddMinutes(minutes);
        doc["synthetic"] = false;
        doc["intendedRole"] = guest == null ? "root-ca" : "lab-host";
        doc["collector"]!["computerName"] = host;
        var server = doc["server"]!;
        server["computerName"] = host;
        server["keyProviders"] = new JsonArray(new JsonObject
            { ["name"] = LabKeyStorage.TpmName, ["api"] = "ksp", ["version"] = "1.2.3" });
        server["tpm"] = new JsonObject { ["available"] = true, ["rsaMaxBits"] = 2048, ["eccCurves"] = new JsonArray("nistP384") };
        server["capabilities"] = guest == null
            ? new JsonObject { ["platform"] = "hyperV", ["confidence"] = "hint", ["machineInstance"] = First,
                ["providerProbe"] = "complete", ["yubicoUsb"] = "absent", ["tpmProbe"] = "present" }
            : new JsonObject { ["platform"] = "hyperV", ["confidence"] = "service", ["guestName"] = guest,
                ["usbPassthrough"] = "unsupported", ["connector"] = "running", ["yubicoUsb"] = "present" };
        return doc;
    }

    private IReadOnlyList<string> Import(JsonNode doc) =>
        ObservationStore.Keep(project, doc.ToJsonString(), path, ObservationStore.ReadinessModule, now);

    private void Keep(JsonNode doc)
    {
        var errors = Import(doc);
        Check.True(errors.Count == 0, string.Join(" ", errors));
    }

    public void Provisioning()
    {
        var answers = new Dictionary<string, string>(DesignAnswers.Latest(project.Answers))
        {
            [LabKeyStorage.Question] = LabKeyStorage.Custom,
            [LabKeyStorage.QuestionName] = LabKeyStorage.TpmName,
            [LabFirewall.QuestionPosture] = LabFirewall.DenyInboundOutbound,
            [LabFirewall.QuestionMode] = LabFirewall.Auto,
            [JourneyPlanner.QuestionForest] = JourneyPlanner.ForestNew,
            [DesignAnswers.QuestionTestMachines] = "both",
            [LabDesigner.QuestionVirtualSmartCard] = "yes"
        };
        foreach (var family in new[] { "rsa", "ecc" })
        foreach (var hosting in new[] { LabEnvironment.HostingHyperV, LabEnvironment.HostingVmware })
        {
            answers[LabEnvironment.QuestionHosting] = hosting;
            var usb = hosting == LabEnvironment.HostingVmware;
            var root = new CaProvider("ksp", "Offline KSP", KeyDevice.PhysicalHsm, "offline") { Setup = new(usb) };
            var issuer = new CaProvider("ksp", "Network KSP", KeyDevice.PhysicalHsm, "online") { Setup = new(Connector: "10.23.1.10:1234") };
            var design = HardenedDesigner.Default with { Overrides =
                [new(new(family, CaTier.Root), root), new(new(family, CaTier.Issuing), issuer)] };
            var lab = HardenedDesigner.Preview(project, answers, design);
            var plan = LabInventory.Plan(lab);
            var h = LabHierarchies.All(answers).Single(p => p.Family == family);
            var holders = plan.ToBuild.Where(m => m.KeyProvider != null).ToList();
            Check.True(holders.Count == 4 && holders.Count(m => m.NeedsTpm) == 2
                && holders.Where(m => !m.NeedsTpm).All(m => m.Key == h.RootKey || m.Key == h.IssuingKey), "only assigned vTPMs");
            Check.Equal(2, plan.ToBuild.Count(m => m.NeedsTpm && m.KeyProvider == null), "retain member and client TPM");
            var names = LabVmware.HardwareKeyHolders(answers, plan);
            Check.True(usb ? names.Single().Key == h.RootKey : names.Count == 0, "only attached USB devices");
            var prerequisites = LabReadiness.Evaluate(answers, plan);
            Check.True(holders.Where(m => !m.NeedsTpm).All(m => prerequisites.Checks.Any(c =>
                c.Title.StartsWith(m.Name) && c.Detail.Contains(m.KeyProvider!.Name))), "named HSM prerequisites");
            Check.True(holders.Where(m => m.NeedsTpm).All(m => prerequisites.VirtualTpm?.Machines.Contains(m.Name) == true
                && !prerequisites.Checks.Any(c => c.Title.StartsWith(m.Name))), "vTPMs listed only in setup");
            Check.Equal(usb ? 4 : 2, prerequisites.VirtualTpm!.Machines.Count, "VMware also needs manual client and member setup");
            var prep = LabEnvironment.Advisories(answers, plan);
            var guide = LabExercises.For("lab-ksp", lab, plan)!;
            foreach (var holder in holders)
            {
                var guidance = HardenedDesigner.Guidance(holder.KeyProvider!);
                Check.True(!prep.Any(a => a.Contains(guidance)), "no provider setup during preparation for " + holder.Name);
                Check.Equal(1, guide.Lines.Count(l => l.Label.Contains(holder.Name) && l.Label.Contains(guidance)),
                    "one provider setup at Key storage for " + holder.Name);
            }
            var rules = LabExercises.For("lab-network-ports", lab, plan)!.Lines.Select(l => l.Command!).Single(c => c.Contains("@10.23.1.10"));
            var spec = rules.Split('"').Single(s => s.Contains("TCP:1234@10.23.1.10"));
            Check.Equal(holders.Single(m => m.Key == h.IssuingKey).Name, spec.Split('|')[3], "issuer only");
            var vms = usb ? LabVmware.Commands(answers, plan)! : LabCommands.Vms(plan)!;
            var tpm = usb ? string.Join(", ", vms.Lines.Where(l => l.AutomationId.StartsWith("VmwareTpmNote-", StringComparison.Ordinal)).Select(l => l.Label))
                : vms.Lines.First().Command!.Split("-TpmVmName ").Last();
            Check.True(holders.All(m => tpm.Contains(m.Name) == m.NeedsTpm), "per-machine provisioning");
            ProjectStore.Save(path, lab, now);
            Check.True(ProjectStore.Load(path).IsSuccess, "setup roundtrip");
        }
        Check.True(HardenedDesigner.Endpoint("10.0.0.1:0") == null && HardenedDesigner.Endpoint("https://foo") == null
            && HardenedDesigner.Endpoint("10.0.0.1:443|x") == null, "reject malformed endpoints");
    }

    public void Designer()
    {
        var design = project.Hardened!.Design;
        var target = new CaTarget("rsa", CaTier.Root);
        var today = DateOnly.FromDateTime(now.DateTime);
        Keep(Report("LAB-ROOTCA01"));
        var facts = KeyReadiness.Evaluate(project, LabCa.Root, now, age);
        Check.True(HardenedDesigner.Problems(project, now).Any(p => p.Contains("LAB-ROOTCA01")), "reject confirmed mismatch");
        var initial = DesignAnswers.Latest(project.Answers);
        var approvedScope = new ClientScope(HardenedDesigner.ScopeKey(initial), "Windows 11", "", true);
        var preview = HardenedDesigner.Preview(project, initial, design with { Scope = approvedScope });
        Check.True(!HardenedDesigner.Problems(preview, now).Any(), "confirmed scope with pending discovery permits planning");
        Check.True(!HardenedDesigner.Problems(project, now).Any(p => p.Contains("scope")), "inferred compatibility needs no confirmation");
        Check.True(HardenedDesigner.Conflicts(design, target, design.Root, "RSA-3072", false, today, facts).Count > 0
            && HardenedDesigner.Conflicts(design, target, design.Root, "RSA-2048", false, today, facts).Count == 0, "candidate TPM sizes");
        var stale = KeyReadiness.Evaluate(project, LabCa.Root, now.AddDays(3), age);
        Check.True(HardenedDesigner.Conflicts(design, target, design.Root, "RSA-3072", false, today, stale).Count == 0, "unknown allows setup");
        var high = design with { Policy = new(HardenedProfile.HighAssurance) };
        Check.True(HardenedDesigner.Conflicts(high, target, high.Root, "RSA-4096", false, today).Count > 0
            && design.Root == high.Root, "profile conflict keeps selected provider");
        var hsm = new CaProvider("ksp", "Vendor", KeyDevice.PhysicalHsm) { Setup = new(true, Recovery: RecoveryMethod.Rebuild,
            Authentication: ProviderAuthentication.VendorPlaintext) };
        Check.True(HardenedDesigner.Conflicts(high, target, hsm, "RSA-4096", true, today).Count >= 3, "USB, recovery and authentication");
        var answers = new Dictionary<string, string>(DesignAnswers.Latest(project.Answers))
        {
            [DesignAnswers.QuestionAlgorithm] = "ecc", [LabHierarchies.QuestionParallel] = "rsa",
            [LabAdvisor.Question] = LabAdvisor.DcCertificates + "," + LabAdvisor.ServerTls
        };
        var scope = new ClientScope(HardenedDesigner.ScopeKey(answers), "Windows 11, Ubuntu LTS", "Legacy devices retired", true);
        var rows = HardenedDesigner.Paths(answers, scope, f => f != "rsa").ToList();
        Check.True(rows.Count(r => r.Operation.StartsWith("LDAPS") && r.Family == "rsa" && r.Result.DesignConflict) == 2
            && rows.Count(r => r.Operation.StartsWith("IIS") && r.Family == "ecc" && !r.Result.DesignConflict && r.Result.State == ControlState.Pending) == 2,
            "RSA conflict leaves ECC path independent");
        Check.Equal("rsa", LabHierarchies.Signing(answers)!.Family, "AD signing even with ECC primary");
        answers[LabAdvisor.Question] = LabAdvisor.ServerTls;
        Check.True(scope.Workloads != HardenedDesigner.ScopeKey(answers), "reconfirm on workload change");
        project.Hardened.Design = design with { Scope = scope };
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root, now, age).Tpm == null, "old scope cannot validate a new one");
    }

    public void HostAndGuest()
    {
        var check = Report("HOST01", guest: "LAB-ROOTCA01");
        var vm = check["server"]!["capabilities"]!;
        vm["hyperVModule"] = true;
        vm["vmms"] = "running";
        vm["vmId"] = First;
        vm["vmPresent"] = true;
        vm["virtualTpm"] = false;
        vm["automaticCheckpoints"] = true;
        vm["secureBoot"] = true;
        vm["networkAttached"] = true;
        var fake = Report("LAB-ROOTCA01");
        fake["server"]!["capabilities"]!["virtualTpm"] = true;
        Check.True(Import(fake).Count > 0, "guest cannot report host hardware");
        Keep(check);
        var auto = KeyReadiness.Evaluate(project, LabCa.Root, now, age);
        Check.True(auto.Host?.VmId == First && auto.HostBlockers.Any(s => s.Contains("virtual TPM"))
            && auto.HostBlockers.Any(s => s.Contains("Disconnect")) && auto.HostFindings.Any(s => s.Contains("checkpoints")),
            "named VM conflict and host guidance");
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root, now, age, "HOST02").Host == null, "wrong host");
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root, now.AddDays(4), age).Host == null, "expired host");
        var host = KeyReadiness.Evaluate(project, LabCa.Root, now, age, "HOST01");
        Check.True(host.Host is { UsbPassthrough: UsbCapability.Unsupported, Connector: ServiceProbe.Running }
            && host.Guest == null && host.ProviderRegistered == null, "host data cannot prove guest access");
        Check.True(StepGates.Check(project, ObservationStore.ReadinessModule).Count > 0, "host cannot satisfy server readiness");
        Keep(Report("LAB-ROOTCA02"));
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root, now, age).Guest == null, "same role is not identity");
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root2, now, age, "HOST01").Host == null, "host assignment belongs to first root");
        Keep(Report("LAB-ROOTCA01"));
        ProjectStore.Save(path, project, now);
        var loaded = ProjectStore.Load(path);
        Check.True(loaded.IsSuccess, string.Join(" ", loaded.Errors));
        var result = KeyReadiness.Evaluate(loaded.Value!, LabCa.Root, now, age, "HOST01");
        Check.True(result.ProviderRegistered == true && result.TpmSupportsKey == false
            && result.Host?.YubicoUsb == DeviceProbe.Present && result.Guest?.YubicoUsb == DeviceProbe.Absent,
            "host USB visibility and guest absence are independent");
        Check.Equal(loaded.Value!.Observations.Last().KeyReadiness!.Providers!.Single().Version, "1.2.3", "version retained");
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root2, now, age).TpmSupportsKey == false, "unsupported curve");
    }

    public void PartialAndLegacy()
    {
        var old = Report("LAB-ROOTCA01", -5);
        old["moduleVersion"] = "5";
        old["server"]!.AsObject().Remove("capabilities");
        old["server"]!["keyProviders"]![0]!.AsObject().Remove("version");
        Keep(old);
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root, now, age) is { TpmSupportsKey: false, ProviderRegistered: true },
            "v5 keeps registration and TPM facts");
        var incomplete = Report("LAB-ROOTCA01");
        incomplete["server"]!.AsObject().Remove("tpm");
        incomplete["server"]!["capabilities"]!.AsObject().Remove("machineInstance");
        Keep(incomplete);
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root, now, age).Issues.Any(s => s.Contains("earlier TPM mismatch",
            StringComparison.Ordinal)), "a partial check cannot clear a confirmed mismatch");
        var doc = Report("LAB-ROOTCA02");
        doc["status"] = "partial";
        doc["server"]!["keyProviders"] = new JsonArray();
        doc["server"]!["capabilities"]!["providerProbe"] = "failed";
        doc["server"]!["capabilities"]!["cardReader"] = "failed";
        doc["server"]!["tpm"]!.AsObject().Remove("eccCurves");
        Keep(doc);
        var partial = KeyReadiness.Evaluate(project, LabCa.Root2, now, age);
        Check.True(partial.ProviderRegistered == null && partial.TpmSupportsKey == null && partial.Guest?.CardReader == DeviceProbe.Failed,
            "failed and unreported fields are not absence");
        var absent = Report("LAB-ROOTCA02", 1);
        absent["server"]!["keyProviders"] = new JsonArray();
        Keep(absent);
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root2, now.AddMinutes(1), age).ProviderRegistered == false, "confirmed absent");
    }

    public void Rediscovery()
    {
        Keep(Report("LAB-ROOTCA01", -2));
        Keep(Report("LAB-ROOTCA02", -2));
        var replacement = Report("LAB-ROOTCA01", -1);
        replacement["server"]!["tpm"]!["rsaMaxBits"] = 4096;
        Keep(replacement);
        var result = KeyReadiness.Evaluate(project, LabCa.Root, now, age);
        Check.True(!result.RequiresReview && result.TpmSupportsKey == true, "only the resolved mismatch clears");
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root2, now, age).TpmSupportsKey == false, "second root stays blocked");
        Check.True(project.Observations.Count(o => !ObservationStore.IsCurrent(o)) == 1, "history retained");
        Check.True(Import(Report("LAB-ROOTCA01", -1)).Count != 0, "same-time conflict rejected");
        Check.True(Import(Report("LAB-ROOTCA01", -3)).Count != 0, "older report cannot replace a newer one");
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root, now.AddDays(2), age).Guest == null, "expired");
        var vm = Report("LAB-ROOTCA01");
        vm["server"]!["capabilities"]!["machineInstance"] = Second;
        Keep(vm);
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root, now, age).Guest == null, "same hostname, replacement VM");
        project.Answers.Add(new Answer { QuestionId = LabAdvisor.Question, Value = LabAdvisor.DcCertificates, AnsweredAt = now });
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root2, now, age).Guest == null, "changed workload requires review");
    }

    public void Metadata(string script)
    {
        foreach (var field in new[] { "password", "authKeysetPassword", "connectorUrl", "rawConfiguration" })
        {
            var doc = Report("LAB-ROOTCA01");
            doc["server"]!["capabilities"]![field] = "fixture";
            Check.True(Import(doc).Count > 0, "metadata rejected: " + field);
            Check.True(!script.Contains(field, StringComparison.OrdinalIgnoreCase) || field == "password", "collector omits " + field);
        }
        var invalid = Report("LAB-ROOTCA01");
        invalid["server"]!["keyProviders"]![0]!["version"] = "https://example.invalid/";
        Check.True(Import(invalid).Count > 0, "only numeric registration versions");
        Check.True(!script.Contains("GetValueNames", StringComparison.OrdinalIgnoreCase)
            && !script.Contains("Read-Host", StringComparison.OrdinalIgnoreCase)
            && !script.Contains("Invoke-WebRequest", StringComparison.OrdinalIgnoreCase)
            && script.Contains("GetValue('Version'", StringComparison.Ordinal), "local metadata only");
        var synthetic = Report("LAB-ROOTCA01");
        synthetic["synthetic"] = true;
        Keep(synthetic);
        Check.True(KeyReadiness.Evaluate(project, LabCa.Root, now, age).Guest == null, "fixture cannot verify live hardware");
    }
}
