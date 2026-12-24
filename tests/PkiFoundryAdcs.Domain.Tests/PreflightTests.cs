using System.IO.Compression;
using System.Text.Json.Nodes;
using PkiFoundryAdcs.Domain;

internal sealed class PreflightTests
{
    private readonly JourneyCatalog catalog;
    private readonly string root;
    private readonly string file;
    private readonly DateTimeOffset now = DateTimeOffset.UtcNow.AddMinutes(-5);
    private readonly LabProject lab;
    private readonly LabInventoryPlan plan;
    private readonly string[] modules;

    public PreflightTests(JourneyCatalog catalog, string root, string? uiFolder = null)
    {
        this.catalog = catalog;
        this.root = root;
        lab = ProjectStore.Create("Preflight", now);
        file = Path.Combine(uiFolder ?? Path.Combine(Path.GetTempPath(), "foundry-tests"), lab.Id, "project.json");
        lab.Name = "Simulated preflight test";
        void Set(string id, string value) => lab.Answers.Add(new Answer { QuestionId = id, Value = value, AnsweredAt = now });
        Set(LabPresets.Question, LabPresets.Hardened);
        Set(LabDesigner.QuestionChoices, uiFolder is null ? "none" : LabDesigner.KeyCeremony + "=on");
        if (uiFolder != null) Set(LabDesigner.QuestionCeremony, "yes");
        Set(DesignAnswers.QuestionHierarchy, "ad-2");
        Set(DesignAnswers.QuestionAlgorithm, "rsa");
        Set("ca-key-size-rsa", "RSA-4096");
        Set(LabCa.QuestionRootValidity, "8");
        Set("ca-key-size-ecc", "ECDSA-P384");
        Set("ca-key-size-pqc", "ML-DSA-65");
        Set(LabHierarchies.QuestionParallel, "ecc,pqc");
        Set(LabAdvisor.Question, LabAdvisor.DcCertificates + "," + LabAdvisor.ServerTls);
        Set(LabKeyStorage.Question, LabKeyStorage.Custom);
        Set(LabKeyStorage.QuestionName, "Test Hardware KSP");
        Set(LabCeremony.QuestionMode, LabCeremony.ModeWitnessed);
        var targets = LabHierarchies.All(lab).SelectMany(h => new[] { new CaTarget(h.Family, CaTier.Root),
            new CaTarget(h.Family, CaTier.Issuing) }).ToArray();
        var date = DateOnly.FromDateTime(now.UtcDateTime).AddYears(5);
        var design = new HardenedDesign(new(), targets.Select(t => new CaOverride(t,
            new CaProvider("ksp", "Test Hardware KSP", KeyDevice.PhysicalHsm, t.Family + t.Tier)
            { Setup = new(Recovery: RecoveryMethod.Restore, Authentication: ProviderAuthentication.ProtectedStore,
                RestoreSupported: true) }, LastSignature: date, ProtectionThrough: date)).ToArray())
        {
            Scope = new(HardenedDesigner.ScopeKey(DesignAnswers.Latest(lab.Answers)), "Windows 11", "", true)
        };
        HardenedLab.Apply(lab, catalog, design, now);
        plan = LabInventory.Plan(lab);
        modules = targets.Select(t => HardenedLab.ModuleFor(lab, t)!).ToArray();
    }

    private void Import(string module, bool synthetic = false, string? differentHost = null)
    {
        var machine = LabCa.Machine(plan, module)!;
        var name = differentHost ?? machine.Name;
        var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "fixtures", "discovery", "server-readiness.synthetic.json")))!;
        doc["moduleVersion"] = "6";
        doc["synthetic"] = synthetic;
        doc["observedAt"] = now.AddMinutes(synthetic ? -2 : -1);
        doc["intendedRole"] = machine.ReadinessRole;
        doc["collector"]!["computerName"] = name;
        var server = doc["server"]!;
        server["computerName"] = name;
        if (machine.Offline) server["ipv4"] = new JsonArray();
        server["keyProviders"] = new JsonArray(new JsonObject { ["name"] = HardenedLab.Identity(lab, module)!.Provider!.Name, ["api"] = "ksp" });
        server["capabilities"] = new JsonObject { ["providerProbe"] = "complete", ["machineInstance"] = InstanceFor(module) };
        if (HardenedLab.Identity(lab, module)!.Provider!.Device == KeyDevice.VirtualTpm)
            server["tpm"] = new JsonObject { ["available"] = true, ["rsaMaxBits"] = 2048, ["eccCurves"] = new JsonArray("nistP384") };
        var errors = ObservationStore.Keep(lab, doc.ToJsonString(), file, ObservationStore.ReadinessModule, now);
        Check.True(errors.Count == 0, string.Join(" ", errors));
    }

    private PreflightReview Review(string module, KeyTestMethod method = KeyTestMethod.Disposable) =>
        new(method, CaPreflight.Required(HardenedLab.Configuration(lab, module)!, method), "Operator", "test-log-01",
            "Witness", "Device has limited slots", "Reviewed vendor device diagnostics");

    private void Record(string module, PreflightReview review)
    {
        var error = CaPreflight.Record(lab, module, review, now);
        Check.True(error == null, error ?? "");
    }

    private void Released(string module)
    {
        var error = CaPreflight.Problem(lab, module, now);
        Check.True(error == null, error ?? "");
    }

    public void PrepareUi(Catalog design, string? keyFolder = null)
    {
        DesignDefaults.Apply(lab, design, now);
        lab.Hardened!.Design = lab.Hardened.Design with
        {
            Scope = new(HardenedDesigner.ScopeKey(DesignAnswers.Latest(lab.Answers)), "Windows 11", "", true)
        };
        foreach (var id in new[] { "lab-boundary", "design-choices", LabSeals.Charter, "lab-ksp", ObservationStore.ReadinessModule })
            lab.ModuleProgress.Add(new ModuleProgress { ModuleId = id, Mark = ModuleMark.Satisfied, At = now });
        Import(LabCa.Root);
        Record(LabCa.Root, Review(LabCa.Root));
        Released(LabCa.Root);
        if (keyFolder != null)
        {
            LabCa.MarkInstalled(lab, LabCa.Root, LabCa.Machine(plan, LabCa.Root)!, LabCa.KeyAlgorithm(lab, LabCa.Root)!, now,
                certificateId: new string('A', 40), publicKeyId: new string('B', 64));
            Directory.CreateDirectory(keyFolder);
            File.WriteAllText(Path.Combine(keyFolder, "observation.json"), ObservationFor(LabCa.Root).ToJsonString());
            File.WriteAllText(Path.Combine(keyFolder, "root.json"), EventsFor(LabCa.Root).Single());
            var mark = LabCa.Installed(lab, LabCa.Root)!;
            mark.CertificateId = mark.PublicKeyId = null;
        }
        ProjectStore.Save(file, lab, now);
    }

    public void Failures()
    {
        var module = LabCa.Root;
        var good = Review(module);
        Import(module, differentHost: "OTHER");
        Check.True(CaPreflight.Record(lab, module, good, now) != null, "reject role only");
        Import(module, synthetic: true);
        Check.True(CaPreflight.Record(lab, module, good, now) != null, "synthetic readiness cannot approve");
        Import(module);
        Record(module, Review(module, KeyTestMethod.Unavailable));
        Check.True(LabCa.InstallLine(lab, plan, module) == null, "no method blocks");
        var alternative = Review(module, KeyTestMethod.Alternative);
        Record(module, alternative with { Witness = null });
        Check.True(CaPreflight.Problem(lab, module) != null, "missing independent approval");
        Record(module, alternative with { Reason = null });
        Check.True(CaPreflight.Problem(lab, module) != null, "missing justification");
        Record(module, alternative);
        Released(module);
        Record(module, good with { Checks = good.Checks.Except([PreflightCheck.ServiceAccess]).ToList() });
        Check.True(CaPreflight.Problem(lab, module) != null, "operator test cannot prove service access");
        Record(module, good with { Checks = good.Checks.Except([PreflightCheck.Deleted]).ToList() });
        var failed = lab.Hardened!.Preflights.Last();
        Check.True(CaPreflight.Record(lab, module, alternative, now) != null, "cannot relabel cleanup failure");
        Record(module, good);
        Check.True(LabCa.InstallLine(lab, plan, module) == null, "retest without remediation cannot clear failure");
        Record(module, good with { Resolves = failed.Id, Reason = "Removed orphan and verified cleanup before retesting" });
        Released(module);
        lab.Answers.Add(new Answer { QuestionId = ObservationStore.QuestionAssumed, Value = "yes", AnsweredAt = now });
        Check.True(LabCa.InstallLine(lab, plan, module) == null, "assumed readiness blocks");
        lab.Answers.RemoveAt(lab.Answers.Count - 1);
        Check.True(CaPreflight.Problem(lab, module, now.AddDays(31)) != null, "expired review");
        LabCa.MarkInstalled(lab, module, LabCa.Machine(plan, module)!, "RSA-4096", now);
        Released(module);
        ProjectStore.Save(file, lab, now);
        var loaded = ProjectStore.Load(file);
        Check.True(loaded.IsSuccess, string.Join(" ", loaded.Errors));
        Check.True(CaPreflight.Problem(loaded.Value!, module) == null && LabCa.Installed(loaded.Value!, module) != null,
            "review linked to installation after reload");
    }

    public void IndependentTerms()
    {
        var start = DateOnly.FromDateTime(now.UtcDateTime);
        var rsa = new CaTarget("rsa", CaTier.Root);
        var ecc = new CaTarget("ecc", CaTier.Root);
        var sample = new DateOnly(2026, 12, 20);
        Check.Equal(new CaTerm(3, 2), CaTerm.Suggested("RSA-2048", sample, true), "short suggestion");
        Check.Equal(new CaTerm(2, 1), CaTerm.Suggested("RSA-2048", sample.AddYears(2), true), "approaching cutoff");
        Check.Equal(new CaTerm(9, 5), CaTerm.Suggested("ECDSA-P384", sample, true), "independent ECC");
        Check.Equal(new CaTerm(9, 5), CaTerm.Suggested("RSA-4096", sample, true), "2035 deadline");
        Check.Equal(new CaTerm(10, 5), CaTerm.Suggested("ML-DSA-65", sample, true), "PQ unaffected");
        Check.Equal(new CaTerm(2, 1), CaTerm.Suggested("RSA-3072", new(2033, 1, 1), true), "latest two-tier window");
        Check.True(new CaTerm(10, 5).TermProblem("RSA-4096", sample) != null, "reject classical 2036");
        var old = HardenedDesigner.Preview(lab, DesignAnswers.Latest(lab.Answers),
            HardenedDesigner.PlanTerms(lab.Hardened!.Design, "rsa", new(10, 5), sample));
        foreach (var profile in Enum.GetValues<HardenedProfile>())
        {
            var capped = HardenedDesigner.ChangeProfile(old, profile, sample);
            Check.Equal(9, capped.Overrides.Single(o => o.Target == rsa).ValidityYears!.Value, "profile caps RSA");
            Check.Equal(sample.AddYears(9), capped.Overrides.Single(o => o.Target == rsa).ProtectionThrough!.Value, "dates follow shortened term");
            Check.Equal(old.Hardened!.Design.Overrides.Single(o => o.Target == ecc), capped.Overrides.Single(o => o.Target == ecc), "keep valid ECC");
        }
        Check.True(new CaTerm(5, 3).TermProblem("RSA-2048", sample) != null
            && new CaTerm(3, 3).TermProblem("ECDSA-P384", sample) != null, "term limits");
        var high = new HardenedPolicy(HardenedProfile.HighAssurance).Effective(CaTier.Root);
        foreach (var device in Enum.GetValues<KeyDevice>())
            Check.True((HardenedDesigner.DeviceReason(high, rsa, device) == null) == (device == KeyDevice.PhysicalHsm), "high assurance " + device);
        Check.True(HardenedDesigner.DeviceReason(new(), rsa, KeyDevice.CloudHsm) != null &&
            HardenedDesigner.DeviceReason(new(), rsa, KeyDevice.Software) != null &&
            HardenedDesigner.DeviceReason(new(), rsa, KeyDevice.VirtualTpm) == null, "root options");
        Check.True(HardenedDesigner.AlgorithmReason(HardenedDesigner.Default, rsa, "RSA-2048", sample.AddYears(3), null, false) != null,
            "no viable two-tier lifetime");
        var limited = new CapabilityResult(true, false, null, null, [])
            { Tpm = new() { Available = true, RsaMaxBits = 2048, EccCurves = ["nistP384"] } };
        Check.True(HardenedDesigner.AlgorithmReason(HardenedDesigner.Default, rsa, "RSA-4096", sample, limited, true) != null &&
            HardenedDesigner.AlgorithmReason(HardenedDesigner.Default, rsa, "RSA-2048", sample, limited, true) == null &&
            HardenedDesigner.AlgorithmReason(HardenedDesigner.Default, ecc, "ECDSA-P384", sample, limited, true) == null &&
            HardenedDesigner.AlgorithmReason(HardenedDesigner.Default, ecc, "ECDSA-P521", sample, limited, true) != null &&
            HardenedDesigner.AlgorithmReason(HardenedDesigner.Default, rsa, "RSA-4096", sample, limited, false) == null,
            "only apply TPM size and curve limits to TPM devices");
        var previous = LabHierarchies.All(lab).Where(h => h.Family != "ecc").ToList();
        var expanded = HardenedDesigner.StartTerms(HardenedDesigner.Default, DesignAnswers.Latest(lab.Answers), start, previous);
        Check.True(expanded.Overrides.Count == 2 && expanded.Overrides.All(o => o.Target.Family == "ecc" &&
            o.ValidityYears > 0 && o.LastSignature < o.ProtectionThrough), "only a newly added hierarchy gets planned dates");
        var design = HardenedDesigner.PlanTerms(lab.Hardened!.Design, "rsa", new(3, 2), start);
        design = HardenedDesigner.PlanTerms(design, "ecc", new(7, 4), start);
        HardenedLab.Apply(lab, catalog, design, now);
        foreach (var id in modules.Where(m => HardenedLab.Target(lab, m)!.Family is "rsa" or "ecc"))
        {
            Import(id);
            Record(id, Review(id));
            Released(id);
            var line = LabCa.IsEnterprise(id) ? LabCa.RequestLine(lab, id) : LabCa.InstallLine(lab, plan, id);
            var isRsa = HardenedLab.Target(lab, id)!.Family == "rsa";
            var expected = LabCa.IsEnterprise(id) ? isRsa ? "-IssuingValidityYears 2" : "-IssuingValidityYears 4"
                : isRsa ? "-ValidityYears 3 -IssuedValidityYears 2" : "-ValidityYears 7 -IssuedValidityYears 4";
            Check.True(line!.Contains(expected), id + " · " + expected);
        }
        Check.True(LabExercises.For("lab-certificate-templates", lab, plan)!.Lines[0].Command!.Contains("-LimitLeafValidity")
            && !LabExercises.For("lab-templates-2", lab, plan)!.Lines[0].Command!.Contains("-LimitLeafValidity"), "independent leaf caps");
        ProjectStore.Save(file, lab, now);
        var saved = ProjectStore.Load(file).Value!;
        Check.Equal(new CaTerm(3, 2), CaTerm.For(saved, rsa), "short term round trip");
        Check.Equal(new CaTerm(7, 4), CaTerm.For(saved, ecc), "long term round trip");
        HardenedLab.Apply(lab, catalog, HardenedDesigner.PlanTerms(design, "rsa", new(4, 2), start), now);
        Check.True(CaPreflight.Problem(lab, LabCa.Root, now) != null, "recheck changed term");
        Released(HardenedLab.ModuleFor(lab, ecc)!);
    }

    public void Terms()
    {
        void Set(string id, string value) => lab.Answers.Add(new Answer { QuestionId = id, Value = value, AnsweredAt = now });
        Set(LabCa.QuestionRootValidity, "3");
        Set(LabCa.QuestionIssuingValidity, "2");
        var start = DateOnly.FromDateTime(now.UtcDateTime);
        var date = start.AddYears(1);
        var design = lab.Hardened!.Design;
        lab.Hardened.Design = design with { Overrides = design.Overrides.Select(o =>
            o with { LastSignature = date, ProtectionThrough = date }).ToArray() };
        foreach (var id in modules.Where(m => HardenedLab.Target(lab, m)!.Family is "rsa" or "ecc"))
        {
            Import(id);
            Record(id, Review(id));
            Released(id);
            var line = LabCa.IsEnterprise(id) ? LabCa.RequestLine(lab, id) : LabCa.InstallLine(lab, plan, id);
            Check.True(line!.Contains(LabCa.IsEnterprise(id) ? "-IssuingValidityYears 2" : "-ValidityYears 3 -IssuedValidityYears 2"), "shared short terms");
        }
        foreach (var id in new[] { "lab-certificate-templates", "lab-templates-" + LabHierarchies.All(lab).Single(h => h.Family == "ecc").Number })
            Check.True(LabExercises.For(id, lab, plan)!.Lines[0].Command!.Contains("-LimitLeafValidity"), "one year leaf cap");
        var rootScript = File.ReadAllText(Path.Combine(root, "build", "lab", "root-ca", "New-LabRootCa.ps1"));
        var issuerScript = File.ReadAllText(Path.Combine(root, "build", "lab", "enterprise-subordinate-ca", "New-LabEnterpriseSubordinateCa.ps1"));
        Check.True(rootScript.Contains("RenewalValidityPeriodUnits=$ValidityYears") &&
            issuerScript.Contains("RenewalValidityPeriodUnits=$IssuingValidityYears"), "renewal settings follow design");
        LabCa.MarkInstalled(lab, LabCa.Root, LabCa.Machine(plan, LabCa.Root)!, "RSA-4096", now,
            certificateId: "cert", publicKeyId: "public");
        RequirementRow Strength() => HardenedAssessment.Evaluate(lab, now).Rows.Single(r =>
            r.Result.Control == HardenedControl.Strength && r.Targets[0].Identity.Target == new CaTarget("rsa", CaTier.Root));
        Check.True(HardenedAssessment.Record(lab, Strength(), now, "Dates", "Operator", "Y",
            validity: new(start, start.AddYears(4))) == null, "record mismatch");
        Check.Equal(ControlState.Failed, Strength().Result.State, "actual overrun overrides manual pass");
        Check.True(HardenedAssessment.Record(lab, Strength(), now, "Dates2", "Operator", "Y",
            validity: new(start, start.AddYears(3))) == null, "corrected dates");
        Check.Equal(ControlState.Verified, Strength().Result.State, "approved term");
        ProjectStore.Save(file, lab, now);
        var reloaded = ProjectStore.Load(file).Value!;
        Check.Equal(Strength().Result.State, HardenedAssessment.Evaluate(reloaded, now).Rows.Single(r =>
            r.Binding == Strength().Binding).Result.State, "dated evidence round trip");
        var old = reloaded.Hardened!.Preflights.First();
        reloaded.Hardened.Preflights[0] = old with { Configuration = old.Configuration with
            { Term = null, PolicyVersion = "hardened-policy.v1" } };
        ProjectStore.Save(file, reloaded, now);
        var legacy = ProjectStore.Load(file).Value!;
        Check.True(legacy.Hardened!.Preflights.First().Configuration.Term == null &&
            CaPreflight.Problem(legacy, HardenedLab.ModuleFor(legacy, old.Configuration.Identity.Target)!, now) != null,
            "v1 approvals remain readable but require review");
        Set(LabCa.QuestionRootValidity, "4");
        Check.True(CaPreflight.Problem(lab, LabCa.Root, now) != null && Strength().Result.State == ControlState.Pending,
            "changed validity invalidates approval and score");
        Check.True(LabCa.Installed(lab, LabCa.Root) == null && LabCa.Latest(lab, LabCa.Root)?.CertificateId == "cert",
            "prior installation retained for review only");
        Set(LabCa.QuestionRootValidity, "3");
        Check.Equal(ControlState.Verified, Strength().Result.State, "restoring the original plan preserves the matching evidence");
    }

    private string InstanceFor(string module) => $"10000000-0000-4000-8000-{Array.IndexOf(modules, module) + 1:D12}";

    private void InstallForEvidence(string module)
    {
        Import(module);
        Record(module, Review(module, HardenedLab.Target(lab, module)!.Family == "pqc" ? KeyTestMethod.Alternative : KeyTestMethod.Disposable));
        Released(module);
        var digit = "ABCDEF"[Array.IndexOf(modules, module)];
        LabCa.MarkInstalled(lab, module, LabCa.Machine(plan, module)!, LabCa.KeyAlgorithm(lab, module)!, now,
            certificateId: new string(digit, 40), publicKeyId: new string(digit, 64));
    }

    // Simulated observations use the production wire contract in a temporary project.
    private JsonNode ObservationFor(string module, uint? mask = 0)
    {
        var c = HardenedLab.Configuration(lab, module)!;
        var ca = c.Identity;
        var doc = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "fixtures", "discovery", "ca-key-evidence.rsa.synthetic.json")))!;
        doc["synthetic"] = false;
        doc["observedAt"] = now;
        doc["host"] = ca.Host;
        doc["device"]!["machineInstance"] = InstanceFor(module);
        doc["ca"]!["name"] = LabCa.CaName(lab, module);
        doc["ca"]!["tier"] = ca.Target.Tier == CaTier.Root ? "root" : "issuing";
        doc["ca"]!["thumbprint"] = c.CertificateId;
        var cert = doc["certificate"]!;
        cert["notBefore"] = now;
        cert["notAfter"] = now.AddYears(Math.Min(5, c.Term!.Years(ca.Target.Tier)));
        cert["publicKeyId"] = c.PublicKeyId;
        cert["publicKeyOid"] = ca.Target.Family switch
        {
            "rsa" => "1.2.840.113549.1.1.1", "ecc" => "1.2.840.10045.2.1", _ => ca.Algorithm == "ML-DSA-87" ? "2.16.840.1.101.3.4.3.19" : "2.16.840.1.101.3.4.3.18"
        };
        int? bits = ca.Target.Family switch { "rsa" => int.Parse(ca.Algorithm[4..]), "ecc" => 384, _ => null };
        cert["curve"] = ca.Target.Family == "ecc" ? "P-384" : null;
        cert["lengthBits"] = bits;
        var key = doc["key"]!;
        key["provider"] = ca.Provider!.Name;
        key["lengthBits"] = bits;
        key["algorithm"] = ca.Target.Family == "rsa" ? "RSA" : ca.Algorithm.Replace('-', '_');
        key["exportPolicy"] = mask;
        var flags = doc["export"]!;
        var bit = 1;
        foreach (var name in new[] { "exportAllowed", "plaintextExport", "archiveAllowed", "plaintextArchive" })
        {
            flags[name] = mask == null ? null : (mask & bit) != 0;
            bit *= 2;
        }
        flags["unknownBits"] = mask & ~15u;
        return doc;
    }

    private string[] EventsFor(string module)
    {
        var c = HardenedLab.Configuration(lab, module)!;
        var requestId = Guid.NewGuid().ToString("N");
        string Event(string stage)
        {
            var owner = stage == "approval" ? LabCa.RootOf(module) : module;
            var ca = HardenedLab.Identity(lab, owner)!;
            return System.Text.Json.JsonSerializer.Serialize(new
            {
                schemaVersion = "ca-key-event.v1", eventId = stage == "request" ? requestId : Guid.NewGuid().ToString("N"),
                preflightId = LabCa.Installed(lab, owner)!.PreflightId, stage, startedAt = now, completedAt = now,
                host = ca.Host, machineInstance = InstanceFor(owner), caName = LabCa.CaName(lab, owner),
                subjectCaName = LabCa.CaName(lab, module), provider = ca.Provider!.Name, api = ca.Provider.Api,
                algorithm = ca.Algorithm, scriptSha256 = new string('F', 64), newKeyRequested = stage is "root" or "request",
                priorCaConfigured = stage is "approval" or "completion", requestSha256 = stage == "root" ? null : new string('E', 64),
                publicKeyId = c.PublicKeyId, certificateId = stage == "request" ? null : c.CertificateId,
                requestEventId = stage == "completion" ? requestId : null
            });
        }
        return LabCa.IsEnterprise(module) ? [Event("request"), Event("approval"), Event("completion")] : [Event("root")];
    }

    private CaEvidence LatestKey(string module, HardenedControl control) => lab.Hardened!.Evidence.Last(e =>
        e.KeyFacts != null && e.Control == control && e.Configuration.Identity.Target == HardenedLab.Target(lab, module));

    private void VerifyKey(string module, bool failed = false)
    {
        var error = CaKeyEvidence.Import(lab, module, ObservationFor(module).ToJsonString(), "local", now, EventsFor(module));
        Check.True(error == null, module + " " + error);
        foreach (var kind in new[] { HardenedControl.Custody, HardenedControl.Generation, HardenedControl.Export })
        {
            var proof = kind switch
            {
                HardenedControl.Custody => new KeyProof(KeyProofKind.Boundary, "boundary", true),
                HardenedControl.Export => new KeyProof(KeyProofKind.ExportHistory, "archive", true, HistoricalExportAndArchiveChecked: true),
                _ => new KeyProof(failed ? KeyProofKind.Contrary : KeyProofKind.ProviderCreation, "native-log", true, true)
            };
            error = CaKeyEvidence.Review(lab, LatestKey(module, kind).Id, now, "Operator", proof, "Witness");
            Check.True(error == null, module + " " + error);
        }
    }

    public void ProofProfile(HardenedProfile profile)
    {
        var design = lab.Hardened!.Design;
        lab.Hardened.Design = design with { Policy = new(profile) { Root = new(ProhibitWrappedExport: true) } };
        const string module = LabCa.Root;
        Import(module);
        Record(module, Review(module) with { Status = CmvpStatus.Active, Level = 3,
            Sunset = DateOnly.FromDateTime(now.UtcDateTime).AddYears(5) });
        Released(module);
        LabCa.MarkInstalled(lab, module, LabCa.Machine(plan, module)!, LabCa.KeyAlgorithm(lab, module)!, now,
            certificateId: new string('A', 40), publicKeyId: new string('B', 64));
        var error = CaKeyEvidence.Import(lab, module, ObservationFor(module, 4).ToJsonString(), "local", now, EventsFor(module));
        Check.True(error == null, error ?? "");
        var id = LatestKey(module, HardenedControl.Generation).Id;
        var proof = new KeyProof(KeyProofKind.ProviderCreation, "provider-record", true, true);
        Check.True(CaKeyEvidence.Review(lab, id, now, "Operator", proof, "Witness") != null, "require approved configuration");
        proof = proof with { ApprovedConfiguration = true };
        if (profile == HardenedProfile.HighAssurance)
        {
            Check.True(CaKeyEvidence.Review(lab, id, now, "Operator", proof, "Witness") != null, "require native evidence");
            proof = proof with { Kind = KeyProofKind.DeviceAudit };
        }
        Check.True(CaKeyEvidence.Review(lab, id, now, "Operator", proof, "Witness") == null, "generation proof");
        var rows = HardenedAssessment.Evaluate(lab, now).Rows.Where(r => r.Targets.Length == 1 &&
            r.Targets[0].Identity.Target == HardenedLab.Target(lab, module)).ToArray();
        var export = rows.Single(r => r.Result.Control == HardenedControl.Export).Result;
        Check.True(export.State == ControlState.Failed && export.Checks[0].Met == null && export.Checks[1].Met == false,
            "protected archival prohibited independently of plaintext");
        Check.True(rows.Single(r => r.Result.Control == HardenedControl.Generation).Result.State == ControlState.Verified &&
            rows.Single(r => r.Result.Control == HardenedControl.Fips).Result.State != ControlState.Verified,
            "generation proof never awards module compliance");
    }

    public void RootCheck()
    {
        const string module = LabCa.Root;
        InstallForEvidence(module);
        var mark = LabCa.Installed(lab, module)!;
        var observation = ObservationFor(module).ToJsonString();
        var completed = EventsFor(module).Single();
        var identifiers = (mark.CertificateId, mark.PublicKeyId);
        mark.CertificateId = mark.PublicKeyId = null;
        var bad = JsonNode.Parse(completed)!;
        bad["priorCaConfigured"] = true;
        var count = lab.Hardened!.Evidence.Count;
        Check.True(CaKeyEvidence.VerifyRoot(lab, module, observation, bad.ToJsonString(), now) != null
            && mark.CertificateId == null && mark.PublicKeyId == null && count == lab.Hardened.Evidence.Count,
            "reused key event rejected without filling identifiers");
        Check.True(CaKeyEvidence.VerifyRoot(lab, module, observation, completed, now, new("A", "a")) != null, "distinct witness");
        var error = CaKeyEvidence.VerifyRoot(lab, module, observation, completed, now, new("Operator", "Witness"));
        Check.True(error == null, error ?? "");
        Check.True(identifiers == (mark.CertificateId, mark.PublicKeyId) && lab.Hardened.Evidence.Count == count + 3, "root matched");
        ProjectStore.Save(file, lab, now);
        var saved = ProjectStore.Load(file);
        Check.True(saved.IsSuccess, string.Join(" ", saved.Errors));
        var row = HardenedAssessment.Evaluate(saved.Value!, now).Rows.Single(r => r.Result.Control == HardenedControl.Generation
            && r.Targets[0].Identity.Target == HardenedLab.Target(lab, module));
        Check.True(row.Evidence.Contains("Witnessed generation") && row.Result.State != ControlState.Verified,
            "witness history survives reload without technical credit");
    }

    public void AssessmentKeys()
    {
        InstallForEvidence(LabCa.Root);
        InstallForEvidence(LabCa.Enterprise);
        JsonObject Payload(string module, uint? mask = 0)
        {
            var key = ObservationFor(module, mask);
            key["key"]!["provider"] = LabKeyStorage.TpmName;
            key["key"]!["implementationFlags"] = 1;
            var root = LabCa.IsRoot(module);
            return new JsonObject
            {
                ["schemaVersion"] = "pki-assessment.v1", ["collectionScope"] = root ? "RootAudit" : "LocalCa",
                ["collectedFromHost"] = key["host"]!.ToString(), ["collectedAtUtc"] = now,
                ["localCaInspected"] = true, ["localCaIsRoot"] = root, ["localCaName"] = key["ca"]!["name"]!.ToString(),
                ["localCaThumbprint"] = key["ca"]!["thumbprint"]!.ToString(), ["kspProvider"] = LabKeyStorage.TpmName,
                ["keyObservation"] = key
            };
        }
        var profile = new PkiAssessmentProfile();
        void Merge(JsonObject doc)
        {
            var parsed = PkiAssessmentProfile.ImportJson(doc.ToJsonString(), profile);
            Check.True(parsed.IsSuccess, string.Join(" ", parsed.Errors));
        }
        var online = Payload(LabCa.Enterprise);
        var name = online["localCaName"]!.ToString();
        var host = online["collectedFromHost"]!.ToString();
        var old = new AdTrustEntry { CaName = name, DnsHostName = host, Thumbprint = new string('0', 40) };
        var current = new AdTrustEntry { CaName = name, DnsHostName = host, Thumbprint = online["localCaThumbprint"]!.ToString() };
        profile.AdTrustEntries.AddRange([old, current]);
        Merge(online);
        Merge(Payload(LabCa.Root));
        Check.True(!old.KspObserved && current.KspObserved && profile.KeyObservations.Count == 2
            && profile.LocalCaHostsInspected.Count == 1, "renewals and tiers stay separate");
        ScoreItem OnlineScore() => LabScorecard.EvaluateAssessment(profile).Pillars.SelectMany(p => p.Items)
            .Single(i => i.Title.StartsWith("Online CA keys", StringComparison.Ordinal));
        Check.Equal(5, OnlineScore().Earned, "TPM provider alone cannot prove generation");
        var bad = Payload(LabCa.Enterprise);
        bad["localCaThumbprint"] = old.Thumbprint;
        Check.True(!PkiAssessmentProfile.ImportJson(bad.ToJsonString(), profile).IsSuccess && OnlineScore().Earned == 5, "reject cross-certificate key");
        var denied = Payload(LabCa.Enterprise, null);
        var facts = denied["keyObservation"]!["key"]!.AsObject();
        foreach (var field in facts.ToArray()) facts[field.Key] = null;
        facts["association"] = "denied";
        Merge(denied);
        Check.True(profile.KeyProtection(false).Answer == AssessAnswer.Unsure &&
            profile.ComputeTelemetry().UnsureItems.Any(i => i.Title.StartsWith("Online issuing CA keys", StringComparison.Ordinal))
            && OnlineScore().Earned == 0 && LabScorecard.EvaluateAssessment(profile).PenaltyPoints == 0,
            "no hardware credit or software deduction for denied access");
        Merge(Payload(LabCa.Enterprise, 10));
        Check.True(profile.KeyObservations.Count == 2 && OnlineScore().Earned == 0 && profile.KeyProtection(false).Answer == AssessAnswer.No,
            "unsafe export blocks hardware credit");
        var score = LabScorecard.EvaluateAssessment(profile);
        foreach (var report in new[] { PkiAssessmentProfile.WriteHtmlReport(profile, score, now),
            PkiAssessmentProfile.WriteMarkdownReport(profile, score, now) })
            Check.True(report.Contains("CA key protection") && report.Contains("Plaintext export") && report.Contains("0x0000000A")
                && report.Contains(current.Thumbprint), "report inspection details");
        online["keyObservation"]!["key"]!["implementationFlags"] = 2;
        Merge(online);
        profile.KspMode = LabKeyStorage.Native;
        Check.True(LabScorecard.EvaluateAssessment(profile).PenaltyPoints > 0, "software finding survives a declaration");
        online["keyObservation"] = null;
        online["localCaThumbprint"] = "";
        Merge(online);
        Check.True(OnlineScore().Earned == 0 && profile.KeyObservations.Any(k => k.Association == "unavailable"), "ambiguous hash");
    }

    public void KeyCorrelation()
    {
        void Set(string id, string value) => lab.Answers.Add(new Answer { QuestionId = id, Value = value, AnsweredAt = now });
        Set("ca-key-size-rsa", "RSA-2048");
        Set(LabCa.QuestionRootValidity, "3");
        Set(LabCa.QuestionIssuingValidity, "2");
        var design = lab.Hardened!.Design;
        var until = DateOnly.FromDateTime(now.UtcDateTime).AddYears(1);
        lab.Hardened.Design = design with {
            Scope = new(HardenedDesigner.ScopeKey(DesignAnswers.Latest(lab.Answers)), "Windows 11", "", true),
            Overrides = design.Overrides.Select(o => o.Target.Family == "pqc" ? o :
            o with { Provider = HardenedDesigner.Virtual with { DeviceId = o.Provider!.DeviceId, Setup = o.Provider.Setup },
                LastSignature = until, ProtectionThrough = until }).ToArray() };
        foreach (var ca in modules.Where(m => HardenedLab.Target(lab, m)!.Family != "pqc"))
        {
            InstallForEvidence(ca);
            VerifyKey(ca);
        }
        var module = LabCa.Enterprise;
        var custody = HardenedControl.Custody;
        var generation = HardenedControl.Generation;
        var export = HardenedControl.Export;
        ControlState State(HardenedControl control, DateTimeOffset? at = null, string? target = null) =>
            HardenedAssessment.Evaluate(lab, at ?? now).Rows.Single(r => r.Result.Control == control
                && r.Targets[0].Identity.Target == HardenedLab.Target(lab, target ?? module)).Result.State;
        foreach (var control in new[] { custody, generation, export })
        {
            Check.Equal(ControlState.Verified, State(control), "RSA issuer verified");
            Check.Equal(ControlState.Verified, State(control, target: HardenedLab.ModuleFor(lab, new("ecc", CaTier.Issuing))), "ECC issuer verified");
            Check.Equal(ControlState.Pending, State(control, now.AddDays(31)), "stale observation");
        }
        KeyProofKind[] Options(HardenedControl control) => CaKeyEvidence.ReviewOptions(lab, module, control, now).Choices;
        Check.True(Options(custody).Length == 0, "completed reviews cannot be overwritten");
        var oldReview = lab.Hardened.Reviews.Single(r => r.EvidenceIds.Contains(LatestKey(module, custody).Id));
        var json = ObservationFor(module);
        string? Keep(JsonNode doc, params string[] events) => CaKeyEvidence.Import(lab, module, doc.ToJsonString(), "capture", now, events);
        var count = lab.Hardened.Evidence.Count;
        foreach (var change in new Action<JsonNode>[] {
            d => d["synthetic"] = true, d => d["host"] = "different", d => d["observedAt"] = now.AddSeconds(1),
            d => d["observedAt"] = now.AddSeconds(-1), d => d["key"]!["association"] = "mismatch",
            d => d["device"]!["machineInstance"] = Guid.NewGuid(), d => d["ca"]!["thumbprint"] = new string('0',40),
            d => d["certificate"]!["publicKeyId"] = new string('1',64), d => d["key"]!["lengthBits"] = 3072,
            d => d["key"]!["extra"] = "reject", d => d["export"]!["plaintextArchive"] = true })
        {
            var other = json.DeepClone();
            change(other);
            Check.True(Keep(other) != null, "reject unrelated or inconsistent key material");
        }
        var chain = EventsFor(module);
        foreach (var field in new[] { "requestSha256", "publicKeyId", "requestEventId", "preflightId", "machineInstance", "certificateId", "completedAt" })
        {
            var changed = JsonNode.Parse(chain[2])!;
            changed[field] = null;
            Check.True(Keep(json, chain[0], chain[1], changed.ToJsonString()) != null, "reject completion " + field);
        }
        Check.True(Keep(json, chain[0], EventsFor(LabCa.Root)[0], chain[2]) != null, "reject wrong approval");
        Check.True(count == lab.Hardened.Evidence.Count && State(generation) == ControlState.Verified, "rejection is atomic");
        void Accept(JsonNode doc)
        {
            var error = Keep(doc);
            Check.True(error == null, error ?? "");
        }
        Accept(json);
        Check.True(!HardenedLab.IsCurrent(lab, oldReview, now), "replacement retires review");
        Check.True(!Options(generation).Contains(KeyProofKind.ProviderCreation) && Options(generation).Contains(KeyProofKind.Attestation),
            "missing chain withholds provider-only route");
        string? ReviewKey(HardenedControl control, KeyProof proof, string? witness = "Witness", DateTimeOffset? expiry = null) =>
            CaKeyEvidence.Review(lab, LatestKey(module, control).Id, now, "Operator", proof, witness, expiry);
        var ceremony = new KeyProof(KeyProofKind.ProviderCreation, "provider-log", true, true);
        var attestation = ceremony with { Kind = KeyProofKind.Attestation, IssuerContinuityRef = "external-chain" };
        Check.True(ReviewKey(generation, attestation with { IssuerContinuityRef = null }) != null, "existing issuer requires independent CSR continuity");
        var history = new KeyProof(KeyProofKind.ExportHistory, "history", true, HistoricalExportAndArchiveChecked: true);
        Check.True(ReviewKey(generation, ceremony) != null && ReviewKey(generation, attestation, null) != null
            && ReviewKey(generation, attestation, "operator") != null, "chain or independent witness missing");
        Check.True(ReviewKey(generation, attestation) == null && State(generation) == ControlState.Verified, "independently validated attestation");
        Check.True(State(custody) == ControlState.Pending && State(export) == ControlState.Pending, "no credit across controls");
        Check.True(ReviewKey(export, history with { HistoricalExportAndArchiveChecked = false }) != null, "zero mask alone insufficient");
        Check.True(ReviewKey(custody, new(KeyProofKind.Boundary, "mapping", true), expiry: now.AddMinutes(1)) == null
            && State(custody, now.AddMinutes(1)) == ControlState.Pending, "review expires");
        var denied = ObservationFor(module, null);
        foreach (var field in denied["key"]!.AsObject().Select(pair => pair.Key).ToArray())
            denied["key"]![field] = field == "association" ? "denied" : null;
        Accept(denied);
        Check.True(new[] { custody, generation, export }.All(k => Options(k) is [KeyProofKind.Contrary]),
            "unavailable properties cannot enable credit");
        var pendingReport = HardenedAssessment.Evaluate(lab, now).Text;
        Check.True(pendingReport.Contains("export policy unavailable") && pendingReport.Contains("association denied"),
            "report preserves unknowns");
        Check.True(State(custody) == ControlState.Pending && State(generation) == ControlState.Pending
            && State(export) == ControlState.Pending, "inaccessible key gives no credit");
        var software = ObservationFor(module);
        software["key"]!["provider"] = "Microsoft Software Key Storage Provider";
        Accept(software);
        Check.Equal(ControlState.Failed, State(custody), "software contradicts custody");
        Check.Equal(ControlState.Pending, State(generation), "current custody does not establish historical origin");
        foreach (var mask in new uint?[] { null, 16, 2, 8, 18, 1, 4 })
        {
            Accept(ObservationFor(module, mask));
            var failed = (mask.GetValueOrDefault() & 10) != 0;
            Check.Equal(failed ? ControlState.Failed : ControlState.Pending, State(export), "export mask " + mask);
            Check.True(ReviewKey(export, history) != null, "cannot waive unknown bits, plaintext or protected transfer review");
            if (mask is 1 or 4)
                Check.True(ReviewKey(export, history with { ProtectedTransferReviewed = true }) == null && State(export) == ControlState.Verified, "allowed protected transfer");
        }
        VerifyKey(module);
        LabCa.Unmark(lab, LabCa.Root);
        Check.True(State(generation) != ControlState.Verified, "changed signing installation invalidates the chain");
    }

    public void Score()
    {
        HardenedAssessment Assess() => HardenedAssessment.Evaluate(lab, now);
        Check.Equal(PolicyOutcome.NotAssessed, HardenedAssessment.Evaluate(ProjectStore.Create("Empty", now), now).Summary.Outcome, "empty");
        var design = lab.Hardened!.Design;
        lab.Hardened.Design = design with { Overrides = design.Overrides.Select(o => o.Target == new CaTarget("rsa", CaTier.Root)
            ? o with { Provider = o.Provider! with { Setup = new(Recovery: RecoveryMethod.Rebuild,
                Authentication: ProviderAuthentication.VendorPlaintext, RestoreSupported: false) } } : o).ToArray() };
        foreach (var module in modules) InstallForEvidence(module);
        lab.Ceremonies.Add(new Ceremony { Id = "exercise1", Kind = "key-backup", ModuleId = LabCa.Root,
            ProtectionMode = LabCeremony.ModeWitnessed, RecordedAt = now, Recovery = new() { ExerciseStatus = "failed" } });
        var start = Assess();
        Check.Equal(0, start.Summary.Verified, "installation alone");
        Check.Equal(6, start.Rows.Count(r => r.Result.State == ControlState.NotApplicable), "optional FIPS");
        Check.Equal(9, start.Rows.Count(r => r.Result.Control == HardenedControl.Separation), "unique device relationships");
        Check.True(start.Rows.Any(r => r.Result.ExceptionApproved && r.Result.State == ControlState.Pending), "unexercised rebuild");
        foreach (var row in start.Rows.Where(r => r.Result.Exclusion == null))
        {
            if (row.Result.Control is HardenedControl.Custody or HardenedControl.Generation or HardenedControl.Export)
            {
                Check.True(HardenedAssessment.Record(lab, row, now, "Doc", "Operator", "Y", "Witness") != null, "no checklist credit");
                continue;
            }
            var pass = new string('Y', row.Required.Length);
            if (row.Result.ExceptionOnly)
                Check.True(HardenedAssessment.Record(lab, row, now, "Doc", "Operator", pass) != null, "missing independent witness");
            if (row.Result.ExceptionApproved)
            {
                Check.True(HardenedAssessment.Record(lab, row, now, "Exercise", "Operator", pass, ceremonyId: "exercise1") != null,
                    "failed ceremony cannot verify recovery");
                lab.Ceremonies.Last().Recovery!.ExerciseStatus = "passed";
            }
            var error = HardenedAssessment.Record(lab, row, now, "ApprovedDoc", "Operator", pass, "Witness", "Windows 11 DC01",
                ceremonyId: row.Result.ExceptionApproved ? "exercise1" : null,
                validity: row.Result.Control == HardenedControl.Strength
                    ? new(DateOnly.FromDateTime(now.UtcDateTime), DateOnly.FromDateTime(now.UtcDateTime).AddYears(5)) : null);
            Check.True(error == null, row.Label + " " + error);
        }
        foreach (var module in modules) VerifyKey(module);
        var good = Assess();
        Check.Equal(PolicyOutcome.MeetsWithExceptions, good.Summary.Outcome, good.Rows.FirstOrDefault(r => r.Result.State is ControlState.Failed or ControlState.Pending)?.Details ?? "qualified");
        Check.Equal(good.Summary.Applicable - 1, good.Summary.Verified, "rebuild earns preparedness only and plaintext earns zero");
        Check.True(good.Text.Contains("exercise1"), "review links ceremony");
        var saved = lab.Hardened.Evidence[0];
        lab.Hardened.Evidence[0] = saved with { Source = EvidenceSource.Synthetic };
        Check.True(Assess().Summary.Outcome == PolicyOutcome.Incomplete, "synthetic evidence cannot verify");
        lab.Hardened.Evidence[0] = saved;
        var snapshot = HardenedLab.Snapshot(lab, now);
        lab.ModuleProgress.Add(new ModuleProgress { ModuleId = "design-choices", At = now, Hardened = snapshot });
        var issuer = good.Rows.First(r => r.Result.Control == HardenedControl.Generation && r.Targets[0].Identity.Target.Tier == CaTier.Issuing);
        var issuerModule = HardenedLab.ModuleFor(lab, issuer.Targets[0].Identity.Target)!;
        VerifyKey(issuerModule, failed: true);
        Check.Equal(PolicyOutcome.Nonconforming, Assess().Summary.Outcome, "one issuer overrides otherwise qualified result");
        VerifyKey(issuerModule);
        var ldaps = good.Rows.Single(r => r.Scope.Contains("LDAPS bind"));
        Check.True(HardenedAssessment.Record(lab, ldaps, now, "Retest", "Operator", "YN", clientTest: "Windows 11 DC01") == null, "record TLS only");
        var failed = Assess();
        Check.Equal(PolicyOutcome.Nonconforming, failed.Summary.Outcome, "failed bind despite TLS");
        Check.True(failed.Rows.Single(r => r.Binding == ldaps.Binding).Result.Checks[^2].Met == true, "trust verified");
        ProjectStore.Save(file, lab, now);
        Check.Equal(failed.Summary, HardenedAssessment.Evaluate(ProjectStore.Load(file).Value!, now).Summary, "round trip");
        var journey = JourneyPlanner.Plan(catalog, lab);
        var html = LabRecordHtml.Write(File.ReadAllText(Path.Combine(root, "src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html")), lab, [], now, journey, root);
        var md = ReportWriter.Write(lab, [], now, journey);
        var assessed = LabScorecard.EvaluateAssessment(new PkiAssessmentProfile(), lab);
        Check.Equal(failed.Summary, assessed.Hardened!.Summary, "assessment parity");
        Check.True(md.Contains("requirements or evidence changed") && md.Contains("Meets selected policy with accepted exceptions"), "historic result");
        var bundle = Path.ChangeExtension(file, ".zip");
        LabRecordPackage.Export(file, bundle, File.ReadAllText(Path.Combine(root, "src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html")), catalog, [], root);
        using var archive = ZipFile.OpenRead(bundle);
        foreach (var name in new[] { "report.md", "report.html", "RUNBOOK.md" })
        {
            using var reader = new StreamReader(archive.GetEntry(name)!.Open());
            var text = reader.ReadToEnd();
            Check.True(text.Contains("Observation SHA-256") && text.Contains("Approval SHA-256") &&
                text.Contains("ProviderCreation native-log") && text.Contains("export mask 0x00000000") &&
                text.Contains("export and archival history reviewed") && text.Contains("Recheck by") &&
                !text.Contains("containerSha256"), name + " key evidence parity");
            Check.True(text.Contains("Retest") && text.Contains("Compatibility") && text.Contains($"{failed.Summary.Verified}/{failed.Summary.Applicable} verified"), "ZIP parity");
        }
        foreach (var output in new[] { html, md, LabScorecard.Evaluate(lab, journey).Hardened!.Text })
            Check.True(output.Contains("Compatibility") && output.Contains("Retest") && output.Contains("Nonconforming")
                && output.Contains($"{failed.Summary.Verified}/{failed.Summary.Applicable} verified"), "same totals and outcome");
        var clientChange = new Answer { QuestionId = LabCompatibility.Question, Value = "Modern Windows,Java", AnsweredAt = now };
        lab.Answers.Add(clientChange);
        var revised = Assess();
        Check.True(revised.Rows.Any(r => r.Scope.Contains("LDAPS bind") && r.Scope.Contains("Java"))
            && !revised.Rows.Any(r => r.Scope.Contains("ADWS") && r.Scope.Contains("Java")), "operation-specific assessment");
        Check.True(revised.Rows.Single(r => r.Scope == ldaps.Scope).Result.State == ControlState.Pending,
            "a revised client plan cannot reuse old results");
        Check.True(revised.Rows.Any(r => r.Result.Control == HardenedControl.Custody && r.Result.State == ControlState.Verified),
            "client planning doesn't invalidate installation evidence");
        lab.Answers.Remove(clientChange);
        LabCa.Installed(lab, LabCa.Root)!.PublicKeyId = "replaced";
        Check.Equal(ControlState.Pending, Assess().Rows.Single(r => r.Scope == ldaps.Scope).Result.State, "path binding changed");
    }

    public void Paths()
    {
        Check.Equal(6, modules.Length, "three hierarchies");
        foreach (var module in modules)
        {
            Import(module);
            var method = HardenedLab.Target(lab, module)!.Family == "pqc" ? KeyTestMethod.Alternative : KeyTestMethod.Disposable;
            Check.True(CaPreflight.Problem(lab, module) != null, "unreviewed CA blocked");
            if (LabCa.IsEnterprise(module))
            {
                Check.True(LabCa.RequestLine(lab, module) == null && LabCa.ApproveLineFor(lab, LabCa.Hierarchy(module)) == ""
                    && LabCa.InstallSubordinateLine(lab, LabCa.Machine(plan, LabCa.RootOf(module))!, module) == "", "all issuer actions withheld");
                Released(LabCa.RootOf(module));
            }
            Record(module, Review(module, method));
            Released(module);
            var command = LabCa.IsEnterprise(module) ? LabCa.RequestLine(lab, module) : LabCa.InstallLine(lab, plan, module);
            Check.True(command != null && command.Contains("-ExpectedHost " + LabCa.Machine(plan, module)!.Name)
                && command.Contains("Test Hardware KSP") && command.Contains("-PolicyUrl") == LabCa.IsEnterprise(module), "target and provider binding");
            string Binding(string id) => "-PreflightId " + lab.Hardened!.Preflights.Last(r =>
                r.Configuration.Identity.Target == HardenedLab.Target(lab, id)).Id;
            Check.True(command!.Contains(Binding(module)), "generation review");
            if (LabCa.IsEnterprise(module))
            {
                var h = LabCa.Hierarchy(module);
                var parent = LabCa.RootOf(module);
                var approval = LabCa.ApproveLineFor(lab, h);
                var completion = LabCa.InstallSubordinateLine(lab, LabCa.Machine(plan, parent)!, module);
                Check.True(approval.Contains(Binding(parent)) && approval.Contains("-ExpectedIssuer \"" + LabCa.CaName(lab, module) + "\""), "approval identity");
                Check.True(completion.Contains(Binding(module)) && completion.Contains("-OriginalRequest " + LabCa.RequestFileFor(lab, h)), "issuer continuity");
            }
        }
        var journey = JourneyPlanner.Plan(catalog, lab);
        var released = LabRunbook.Build(lab, journey, root);
        Check.True(released.Steps.Count(s => LabCa.IsCaStep(s.ModuleId) && s.Commands.Any(c => c.Command.Contains("-ExpectedHost"))) == 6, "released commands");
        Record(LabCa.Root3, Review(LabCa.Root3, KeyTestMethod.Unavailable));
        Check.True(StepGates.Check(lab, LabCa.Enterprise3).Any(s => s.Contains("blocked")), "third root blocks its issuer");
        Released(LabCa.Enterprise2);
        var book = LabRunbook.Build(lab, journey, root);
        var blocked = LabCa.Machine(plan, LabCa.Enterprise3)!.Name + " -ExpectedApi ksp -ExpectedAlgorithm";
        var allowed = LabCa.Machine(plan, LabCa.Enterprise2)!.Name + " -ExpectedApi ksp -ExpectedAlgorithm";
        var html = LabRecordHtml.Write(File.ReadAllText(Path.Combine(root, "src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html")),
            lab, [], DateTimeOffset.UtcNow, journey, root);
        var md = LabRunbook.WriteMarkdown(lab, released, LabScorecard.Evaluate(lab, journey), DateTimeOffset.UtcNow);
        foreach (var text in new[] { html, md })
            Check.True(text.Contains("CA installation blocked") && !text.Contains("-ExpectedHost " + blocked)
                && text.Contains("-ExpectedHost " + allowed), "current decision in exports, blocked=" + text.Contains("-ExpectedHost " + blocked) + ", allowed=" + text.Contains("-ExpectedHost " + allowed) + ", reason=" + text.Contains("CA installation blocked"));
        ProjectStore.Save(file, lab, DateTimeOffset.UtcNow);
        var zip = Path.ChangeExtension(file, ".zip");
        var template = File.ReadAllText(Path.Combine(root, "src", "PkiFoundryAdcs.Desktop", "Report", "LabRecord.html"));
        var refused = false;
        try { LabRecordPackage.Export(file, zip, template, catalog, [], root, released); }
        catch (InvalidOperationException) { refused = true; }
        Check.True(refused && !File.Exists(zip), "refuse a stale runbook before writing");
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(file)!, "previous-guide.ps1"), "stale");
        foreach (var folder in new[] { "history", "attachments", "artifacts" })
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(file)!, folder)).FullName, "routine.txt"), "RAW_VENDOR_MARKER");
        lab.Observations[0].Notes.Add("RAW_VENDOR_MARKER");
        ProjectStore.Save(file, lab, DateTimeOffset.UtcNow);
        LabRecordPackage.Export(file, zip, template, catalog, [], root, book);
        using var archive = ZipFile.OpenRead(zip);
        Check.True(archive.GetEntry("previous-guide.ps1") == null, "exclude earlier command exports");
        foreach (var entry in archive.Entries)
        {
            using var scan = new StreamReader(entry.Open());
            Check.True(!scan.ReadToEnd().Contains("RAW_VENDOR_MARKER") && !entry.FullName.EndsWith("project.json"), "no raw evidence");
        }
        using var reader = new StreamReader(archive.GetEntry("RUNBOOK.md")!.Open());
        Check.True(!reader.ReadToEnd().Contains("-ExpectedHost " + blocked), "blocked CA absent from ZIP commands");
    }
}
