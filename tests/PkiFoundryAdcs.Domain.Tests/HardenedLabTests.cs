using System.Text.Json;
using System.Text.Json.Nodes;
using PkiFoundryAdcs.Domain;

internal static class HardenedLabTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly CaTarget Root = new("rsa", CaTier.Root);
    private static readonly CaProvider Hardware = new("ksp", "SafeNet Key Storage Provider", KeyDevice.PhysicalHsm, "device-A");
    private static readonly CaProvider Virtual = new("ksp", LabKeyStorage.TpmName, KeyDevice.VirtualTpm, "vtpm-B");
    private static readonly HardenedDesign Design = new(new HardenedPolicy(HardenedProfile.Fips)
        { Root = new(2), PermitFipsRebuild = true }, [new(Root, Hardware, "vm-A")], Virtual, Virtual);

    private static LabProject Project()
    {
        var p = ProjectStore.Create("Parallel lab", Now);
        void Set(string id, string value) => p.Answers.Add(new Answer { QuestionId = id, Value = value, AnsweredAt = Now });
        Set(LabPresets.Question, LabPresets.Hardened);
        Set(LabCeremony.QuestionMode, LabCeremony.ModeWitnessed);
        Set("hierarchy-intent", "ad-2");
        Set(DesignAnswers.QuestionAlgorithm, "rsa");
        Set("ca-key-size-rsa", "RSA-3072");
        Set("ca-key-size-ecc", "ECDSA-P384");
        Set(LabHierarchies.QuestionParallel, "ecc");
        Set(LabKeyStorage.Question, LabKeyStorage.Custom);
        Set(LabKeyStorage.QuestionName, LabKeyStorage.TpmName);
        return p;
    }

    private static void Mark(LabProject p, string module, string cert = "A1") =>
        LabCa.MarkInstalled(p, module, LabCa.Machine(LabInventory.Plan(p), module)!, LabCa.KeyAlgorithm(p, module)!,
            Now, certificateId: cert, publicKeyId: "key-" + cert);

    private static void Record(LabProject p, string module) => p.ModuleProgress.Add(new ModuleProgress
    {
        ModuleId = module, Mark = ModuleMark.Satisfied, At = Now, Hardened = HardenedLab.Snapshot(p, Now)
    });

    private static string FilePath() => Path.Combine(Path.GetTempPath(), "foundry-tests", Guid.NewGuid().ToString("N"), "project.json");

    private static LabProject RoundTrip(LabProject p)
    {
        var path = FilePath();
        ProjectStore.Save(path, p, Now);
        var load = ProjectStore.Load(path);
        Check.True(load.IsSuccess, string.Join(" ", load.Errors));
        return load.Value!;
    }

    public static void Migration(JourneyCatalog catalog)
    {
        var p = Project();
        Mark(p, LabCa.Root);
        Record(p, LabCa.Root);
        var original = JsonSerializer.Serialize(p, JsonSettings.Strict);
        var preview = HardenedLab.Preview(p);
        Check.True(preview.Count == 4 && preview.All(c => c.Provider?.Name == LabKeyStorage.TpmName), "legacy fallback for both tiers");
        Check.Equal(JsonSerializer.Serialize(p, JsonSettings.Strict), original, "preview does not mutate a legacy project");
        p = RoundTrip(p);
        Check.True(p.Hardened == null && LabCa.Installed(p, LabCa.Root) != null, "no automatic migration");
        var reopened = HardenedLab.Apply(p, catalog, new(new(), []), Now);
        Check.True(reopened.Contains(LabCa.Root) && LabCa.Installed(p, LabCa.Root) == null && LabCa.Latest(p, LabCa.Root) != null,
            "historical algorithm-only mark is preserved but cannot establish custody");
        Check.True(preview.SequenceEqual(HardenedLab.Preview(p)), "migration preserves inherited choices");
        HardenedLab.Apply(p, catalog, Design, Now);
        p = RoundTrip(p);
        Check.Equal(p.Hardened!.Design.Policy.Effective(CaTier.Root).MinimumLevel, 2, "tier policy");
        Check.Equal(HardenedLab.Identity(p, LabCa.Root)!.Provider, Hardware, "override");
        Check.Equal(HardenedLab.Identity(p, LabCa.Root2)!.Provider, Virtual, "tier default");
        Check.True(LabCa.InstallLine(p, LabInventory.Plan(p), LabCa.Root) == null
            && LabCa.RequestLine(p) == null, "provider assignments alone cannot release installation");
        p.Answers.Single(a => a.QuestionId == DesignAnswers.QuestionAlgorithm).Value = "ecc";
        p.Answers.Single(a => a.QuestionId == LabHierarchies.QuestionParallel).Value = "rsa";
        Check.Equal(HardenedLab.Identity(p, LabCa.Root2)!.Provider, Hardware, "override follows family after reorder");
        Check.Equal(HardenedLab.Identity(p, LabCa.Root)!.Provider, Virtual, "new primary keeps its own provider");
    }

    public static void Identity(JourneyCatalog catalog)
    {
        foreach (var change in new[] {
            new CaOverride(Root, Hardware with { Name = "Other KSP" }, "vm-A"),
            new CaOverride(Root, Hardware with { DeviceId = "device-B" }, "vm-A"),
            new CaOverride(Root, Hardware, "replacement") })
        {
            var p = Project();
            HardenedLab.Apply(p, catalog, Design, Now);
            foreach (var id in new[] { LabCa.Root, LabCa.Enterprise, LabCa.Root2 })
            {
                Mark(p, id);
                Record(p, id);
            }
            var reopened = HardenedLab.Apply(p, catalog, Design with { Overrides = [change] }, Now.AddHours(1));
            Check.True(reopened.Contains(LabCa.Root) && reopened.Contains(LabCa.Enterprise)
                && !reopened.Contains(LabCa.Root2), "only the changed hierarchy and dependents reopen");
            Check.True(LabCa.Installed(p, LabCa.Root) == null && LabCa.Installed(p, LabCa.Root2) != null, "installation identity");
            p = RoundTrip(p);
            Check.Equal(p.ModuleProgress[0].Hardened!.Design.Overrides.Single().Provider, Hardware, "snapshot preserved");
        }
    }

    private static LabProject Reviewed(JourneyCatalog catalog)
    {
        var p = Project();
        HardenedLab.Apply(p, catalog, Design, Now);
        Mark(p, LabCa.Root);
        p.Ceremonies.Add(new Ceremony { Id = "sheet", ModuleId = LabCa.Root, Kind = "root-key" });
        var config = HardenedLab.Configuration(p, LabCa.Root)!;
        var json = JsonSerializer.Serialize(new { schemaVersion = "pki-assessment.v1", localCaInspected = true,
            localCaIsRoot = true, collectedFromHost = config.Identity.Host, localCaThumbprint = "A1",
            kspProvider = Hardware.Name, kspMode = "custom" });
        var assessment = HardenedLab.Assessment(p, LabCa.Root, json, Now, "assessment-1");
        Check.True(assessment.IsSuccess && !HardenedLab.Assessment(p, LabCa.Root2, json, Now, "assessment-1").IsSuccess,
            "assessment must match the intended host and tier");
        var lab = p.Hardened!;
        lab.Evidence.Add(assessment.Value!);
        lab.Evidence.Add(new(CaEvidence.Version, "doc", p.Id, config, HardenedControl.Recovery,
            EvidenceSource.Document, Now, "Reviewed rebuild plan", "artifact-123"));
        lab.Reviews.Add(new("approval", ["doc"], "Operator", Now, ControlState.AcceptedException, Now.AddDays(1),
            CeremonyId: "sheet", Reason: "Root rebuild", Witness: "Witness") { DependentSteps = ["lab-ca-publishing"] });
        Record(p, LabCa.Root);
        Record(p, "lab-ca-publishing");
        Record(p, "lab-ca-publishing-2");
        return RoundTrip(p);
    }

    public static void Evidence(JourneyCatalog catalog)
    {
        var p = Reviewed(catalog);
        var lab = p.Hardened!;
        var review = lab.Reviews.Single();
        Check.True(review.Witness == "Witness" && review.CeremonyId == "sheet" && lab.Evidence[0].ReportedProvider == Hardware.Name,
            "approvals and assessment facts survive reload");
        Check.True(HardenedLab.IsCurrent(p, review, Now), "review applies to the installed key");
        var expired = HardenedLab.Refresh(p, catalog, Now.AddDays(1));
        Check.True(expired.SequenceEqual(["lab-ca-publishing"]) && LabCa.Installed(p, LabCa.Root) != null,
            "review expiry affects only dependent conclusions");
        Mark(p, LabCa.Root, "B2");
        Check.True(!HardenedLab.IsCurrent(p, review, Now), "renewal invalidates the old key review");
        p = RoundTrip(p);
        Check.True(p.Hardened!.PriorInstalls.Single().CertificateId == "A1" && LabCa.Installed(p, LabCa.Root)!.PublicKeyId == "key-B2",
            "renewal history");
        p = Reviewed(catalog);
        lab = p.Hardened!;
        lab.Evidence.Add(lab.Evidence[1] with { Id = "new", Supersedes = "doc" });
        Check.True(!HardenedLab.IsCurrent(p, lab.Reviews.Single(), Now) && RoundTrip(p).Hardened!.Evidence.Count == 3,
            "supersession retires the review without deleting the original");
    }

    public static void Strict(JourneyCatalog catalog)
    {
        var p = Reviewed(catalog);
        var path = FilePath();
        ProjectStore.Save(path, p, Now);
        var json = File.ReadAllText(path);
        void Reject(Action<JsonNode> edit)
        {
            var copy = JsonNode.Parse(json)!;
            edit(copy["hardened"]!);
            File.WriteAllText(path, copy.ToJsonString());
            Check.True(!ProjectStore.Load(path).IsSuccess, "invalid Hardened extension rejected");
        }
        Reject(n => n["schemaVersion"] = "future");
        Reject(n => n["evidence"]![0]!["schemaVersion"] = "future");
        Reject(n => n["evidence"]![0]!["projectId"] = "other");
        Reject(n => n["evidence"]![0]!["artifactRef"] = "../outside");
        Reject(n => n["evidence"]![0]!["password"] = "fixture");
        Reject(n => n["design"]!["policy"]!["unexpected"] = true);
        Reject(n => n["design"]!["policy"]!["profile"] = 100);
        Reject(n => n["reviews"]![0]!["witness"] = "operator");
        Reject(n => n["reviews"]![0]!["witness"] = null);
        Reject(n => n["evidence"]![0]!["configuration"]!["installationId"] = "other-installation");
        Reject(n => n["reviews"]![0]!["evidenceIds"]![0] = "unknown");
        Reject(n => n["design"]!["overrides"]!.AsArray().Add(n["design"]!["overrides"]![0]!.DeepClone()));
    }

    public static void Observation(JourneyCatalog catalog)
    {
        var p = Reviewed(catalog);
        var digest = new string('a', 64);
        var lab = p.Hardened!;
        var config = HardenedLab.Configuration(p, LabCa.Root)!;
        p.Observations.Add(new Observation
        {
            ModuleId = ObservationStore.ReadinessModule, SchemaVersion = ServerReadinessDocument.Version,
            Host = config.Identity.Host, Role = "root-ca", RelativePath = "artifacts/readiness.json",
            ObservedAt = Now, Sha256 = digest
        });
        lab.Evidence.Add(new(CaEvidence.Version, "readiness", p.Id, config, HardenedControl.Custody,
            EvidenceSource.Observation, Now, "Readiness", "readiness-1", ObservationHash: digest));
        lab.Reviews.Add(new("readiness-review", ["readiness"], "Reviewer", Now, ControlState.Pending,
            RecheckTrigger: "Replace observation"));
        var review = lab.Reviews.Last();
        Check.True(HardenedLab.IsCurrent(p, review, Now), "matched host and observation digest");
        p.Observations.Single().Synthetic = true;
        Check.True(!HardenedLab.IsCurrent(p, review, Now), "synthetic data cannot substitute for real observation");
        p.Observations.Single().Synthetic = false;
        p.Observations.Single().SupersededAt = Now;
        p = RoundTrip(p);
        Check.True(!HardenedLab.IsCurrent(p, p.Hardened!.Reviews.Last(), Now)
            && HardenedLab.IsCurrent(p, p.Hardened.Reviews.First(), Now), "replaced observation retires only its dependent review");
        var prior = p.Hardened.Reviews.First();
        Mark(p, LabCa.Root);
        Check.True(!HardenedLab.IsCurrent(p, prior, Now), "a new installation event cannot inherit prior approvals");
    }
}
