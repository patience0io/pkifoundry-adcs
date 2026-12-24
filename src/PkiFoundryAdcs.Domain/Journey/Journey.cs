namespace PkiFoundryAdcs.Domain;

public enum ModuleMark
{
    Open,
    Satisfied,

    /// <summary>The person stated that it was there already. Later steps open, but nothing was recorded (LabInPlace).</summary>
    InPlace
}

public enum ModuleAvailability
{
    Waiting,
    Active,
    Recorded,

    /// <summary>Stated as in place by the person. Not recorded, and not checked by Foundry.</summary>
    InPlace
}

public sealed record JourneyModule
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    public required string Summary { get; init; }

    public IReadOnlyList<string> Requires { get; init; } = [];

    public required string Work { get; init; }

    public string? Script { get; init; }

    /// <summary>
    /// Hierarchy family, or several families separated by commas.
    /// ad-1, ad-2, ad-3, standalone-1, standalone-2, standalone-root. Empty means the step is always in the journey.
    /// </summary>
    public string? Shape { get; init; }

    /// <summary>Optional AD build-out id. Empty means the step is not optional.</summary>
    public string? Option { get; init; }

    /// <summary>new means the step is only for a forest this project builds.</summary>
    public string? Forest { get; init; }

    /// <summary>A lab VM build answer, such as hyperv. Empty means the step does not depend on how the VMs are built.</summary>
    public string? VmBuild { get; init; }

    /// <summary>
    /// Lab revocation answers, separated by commas, such as crl,crl-ocsp. Empty means the step does not depend on revocation.
    /// </summary>
    public string? Revocation { get; init; }

    /// <summary>child means the step is only for a new forest with a child domain. Empty means any layout.</summary>
    public string? Layout { get; init; }

    /// <summary>
    /// The idea the step teaches, in two or three sentences, such as why the root stays offline. Shown at the top of
    /// the step, for everyone. Product text, not guide prose.
    /// </summary>
    public string? Concept { get; init; }

    /// <summary>
    /// A lab-designer capability id. Empty means the step does not depend on a capability. The step is shown only
    /// when that capability is on and the design can have it.
    /// </summary>
    public string? Capability { get; init; }

    /// <summary>Design, build, test or document: where the step sits on the phase band. A step without one builds.</summary>
    public string? Phase { get; init; }
}

public sealed class JourneyCatalog
{
    public required string Id { get; init; }

    public required string Version { get; init; }

    public required IReadOnlyList<JourneyModule> Modules { get; init; }
}

public sealed class ModuleProgress
{
    public required string ModuleId { get; set; }

    public ModuleMark Mark { get; set; }

    public DateTimeOffset At { get; set; }

    /// <summary>Why a step was reopened. Empty for a human record.</summary>
    public string? Reason { get; set; }

    /// <summary>What the operator wrote for the record. Empty when they wrote nothing. It is not evidence.</summary>
    public string? Note { get; set; }

    /// <summary>SHA-256 of each script kept for this step when it was recorded. A later copy does not change this list.</summary>
    public List<string> ScriptHashes { get; set; } = [];

    /// <summary>The design answers as they were when this step was recorded. A later edit does not change this copy.</summary>
    public List<Answer> Design { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HardenedSnapshot? Hardened { get; init; }

    /// <summary>Snapshot of the witnessed ratification in effect when this step was recorded, if any.</summary>
    public StepRatification? Ratification { get; set; }
}

public sealed class ScriptArtifact
{
    public required string ModuleId { get; set; }

    public required string RelativePath { get; set; }

    public required DateTimeOffset CopiedAt { get; set; }

    /// <summary>SHA-256 of the copied file, upper-case hex. Compare it with Get-FileHash on the server.</summary>
    public string? Sha256 { get; set; }

    /// <summary>When a newer copy replaced this file. Null while this is the copy to use.</summary>
    public DateTimeOffset? SupersededAt { get; set; }
}

/// <summary>Design answers that later steps depend on.</summary>
public static class DesignAnswers
{
    public const string QuestionHierarchy = "hierarchy-intent";
    public const string QuestionAlgorithm = "algorithm-intent";

    public const string QuestionOsVersion = "lab-os-version";
    public const string QuestionOsInstall = "lab-os-install";
    public const string QuestionDns = "lab-dns";
    public const string QuestionRevocation = "lab-revocation";
    public const string QuestionVmBuild = "lab-vm-build";
    public const string QuestionTestMachines = "lab-test-machines";
    public const string QuestionNetwork = "lab-network";
    public const string QuestionUplink = "lab-uplink";

    /// <summary>The lab-only design questions. Changing one can change the inventory.</summary>
    public static readonly string[] LabQuestions =
    [
        QuestionOsVersion, QuestionOsInstall, QuestionDns, QuestionNetwork, QuestionRevocation, QuestionVmBuild, QuestionUplink, QuestionTestMachines,
        LabEnvironment.QuestionConnectivity, LabWorkspace.QuestionDataDisk, LabDisks.Question, LabWorkspace.QuestionWorkDir, LabWorkspace.QuestionHostPrefix,
        LabFirewall.QuestionMode, LabFirewall.QuestionPosture, LabFirewall.QuestionCaRpc, LabFirewall.QuestionDcRpc,
        LabFirewall.QuestionDcRange, LabFirewall.QuestionCaPort, LabKeyStorage.Question, LabKeyStorage.QuestionName,
        LabDesigner.QuestionHardening, LabDesigner.QuestionJumpServer, LabDesigner.QuestionStepRatification, LabDesigner.QuestionRoles, LabDesigner.QuestionBackup, LabDesigner.QuestionNdes, LabDesigner.QuestionCep,
        LabDesigner.QuestionBaseline, LabDesigner.QuestionCodeSigning, LabDesigner.QuestionVirtualSmartCard,
        LabDesigner.QuestionServerTls, LabDesigner.QuestionKeyArchival, LabDesigner.QuestionNps, LabDesigner.QuestionKdcCheck,
        LabDesigner.QuestionSecondHierarchy, LabHierarchies.QuestionParallel, LabCompatibility.Question, .. LabCaChoices.Questions
    ];

    /// <summary>
    /// An answer the lab file keeps. Catalog questions are kept, and so are the forest choice and the lab-only design
    /// answers. The extra hierarchies are one of those: they are not a catalog question, and dropping them leaves a
    /// two-tier lab with one root and one issuing CA.
    /// </summary>
    public static bool IsKept(string questionId, Catalog catalog) =>
        catalog.Questions.Any(question => question.Id == questionId)
        || questionId is JourneyPlanner.QuestionForest or LabHave.QuestionRunning or LabHave.QuestionJoined
        || LabQuestions.Contains(questionId);

    public static string? Algorithm(LabProject project) =>
        project.Answers.LastOrDefault(answer => answer.QuestionId == QuestionAlgorithm)?.Value;

    public static string? Value(LabProject project, string questionId) =>
        project.Answers.LastOrDefault(answer => answer.QuestionId == questionId)?.Value;

    /// <summary>The latest answer for each question, the way the design page reads them.</summary>
    public static IReadOnlyDictionary<string, string> Latest(IEnumerable<Answer> answers)
    {
        var latest = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var answer in answers)
            latest[answer.QuestionId] = answer.Value;
        return latest;
    }

    /// <summary>
    /// The -KeyAlgorithm argument the lab CA scripts take for the recorded algorithm.
    /// Null when the answer has no lab script.
    /// </summary>
    public static string? LabKeyAlgorithm(string? algorithm) => algorithm switch
    {
        "rsa" => "RSA-4096",
        "ecc" => "ECDSA-P384",
        "pqc" => "ML-DSA-65",
        _ => null
    };

    /// <summary>The size question for an algorithm family: ca-key-size-rsa, -ecc, or -pqc.</summary>
    public static string KeySizeQuestion(string family) => "ca-key-size-" + family;

    /// <summary>
    /// The -KeyAlgorithm argument for the recorded design: the family's chosen size, or its default when the size is
    /// unanswered. A size answer from another family, left behind by a change of family, is ignored.
    /// </summary>
    public static string? LabKeyAlgorithm(LabProject project) => LabKeyAlgorithm(Latest(project.Answers));

    /// <summary>The -KeyAlgorithm argument for a set of answers, such as the ones on the design page.</summary>
    public static string? LabKeyAlgorithm(IReadOnlyDictionary<string, string> answers)
    {
        var family = answers.TryGetValue(QuestionAlgorithm, out var chosen) ? chosen : null;
        if (LabKeyAlgorithm(family) is not { } fallback)
            return null;
        var size = answers.TryGetValue(KeySizeQuestion(family!), out var sized) ? sized : null;
        var prefix = fallback[..fallback.LastIndexOf('-')];
        return size is not null && size.StartsWith(prefix + "-", StringComparison.Ordinal) ? size : fallback;
    }
}

public sealed record PlannedModule(
    JourneyModule Module,
    ModuleAvailability Availability,
    IReadOnlyList<string> WaitingOn);

public static class JourneyPlanner
{
    public const string PhaseDesign = "design";
    public const string PhaseBuild = "build";
    public const string PhaseTest = "test";
    public const string PhaseDocument = "document";

    /// <summary>The phases, in the order a lab goes through them. The report is the document phase.</summary>
    public static readonly IReadOnlyList<string> Phases = [PhaseDesign, PhaseBuild, PhaseTest, PhaseDocument];

    public static string PhaseTitle(string phase) => phase switch
    {
        PhaseDesign => "Design",
        PhaseTest => "Test",
        PhaseDocument => "Document",
        _ => "Build"
    };

    public static string PhaseOf(JourneyModule module) =>
        module.Phase is PhaseDesign or PhaseTest or PhaseDocument ? module.Phase : PhaseBuild;

    /// <summary>
    /// The order the lab steps are walked in, one group after another (LabStepGroups): the shared foundation, each CA
    /// hierarchy, then the lab-wide steps and the tests. The report follows as the document phase. Each phase's steps
    /// still sit together, and no step comes before a step it requires.
    /// </summary>
    public static readonly IReadOnlyList<string> LabStepOrder =
    [
        LabSeals.Charter,
        "design-choices",
        "lab-vms",
        LabVmware.Module,
        "lab-server-readiness",
        LabHsm.Module,
        "lab-ksp",
        "lab-ad-ds-dns",
        "lab-child-domain",
        "lab-directory-check",
        LabJoin.Module,
        "lab-pki-jump",
        "lab-pki-web",

        "lab-root-ca",
        LabRootCeremony.SignStep,
        LabRootCeremony.CrlStep,
        "lab-policy-ca",
        "lab-standalone-issuing",
        "lab-enterprise-ca",
        "lab-ad-cs",
        "lab-certificate-templates",
        "lab-ca-publishing",
        "lab-root-ca-2",
        "lab-enterprise-ca-2",
        "lab-ca-publishing-2",
        "lab-templates-2",
        "lab-root-ca-3",
        "lab-enterprise-ca-3",
        "lab-ca-publishing-3",
        "lab-templates-3",

        "lab-ca-backup",
        "lab-online-responder",
        "lab-online-responder-pqc",
        "lab-crl-automation",
        "lab-auto-backup",
        "lab-pki-alerts",
        "lab-disaster-resiliency",

        "lab-ad-baseline",
        "lab-tier0-hardening",
        "lab-security-baseline",
        "lab-adcs-roles",
        "lab-hw-key-protection",
        "lab-network-ports",

        "lab-kdc-check",
        "lab-server-tls",
        "lab-virtual-smart-card",
        "lab-key-archival",
        "lab-ndes",
        "lab-cep-ces",
        "lab-nps",
        "lab-pqc-test",
        LabHsm.PqcModule,
        LabSeals.Closeout
    ];

    /// <summary>
    /// Maps a hierarchy answer to its family. An unanswered hierarchy plans as ad-1 only so the steps can be shown;
    /// the design step cannot be recorded until the hierarchy is answered, and every CA step waits on the design step.
    /// </summary>
    public static string HierarchyFamily(string? hierarchy) => hierarchy switch
    {
        "choose" or "ad-2" => "ad-2",
        "ad-3" => "ad-3",
        "standalone-1" => "standalone-1",
        "standalone-2" => "standalone-2",
        LabRootCeremony.Hierarchy => LabRootCeremony.Hierarchy,
        _ => "ad-1"
    };

    public static string? HierarchyAnswer(LabProject project) =>
        project.Answers.LastOrDefault(answer => answer.QuestionId == DesignAnswers.QuestionHierarchy)?.Value;

    /// <summary>
    /// No AD integration reads a one-tier design as a standalone root and a two-tier design as a standalone issuing CA.
    /// A three-tier design keeps the offline policy step.
    /// </summary>
    public static string EffectiveHierarchy(string? hierarchy, string? forestMode)
    {
        var family = HierarchyFamily(hierarchy);
        if (!string.Equals(forestMode, ForestNone, StringComparison.Ordinal))
            return family;
        return family switch
        {
            "ad-1" => "standalone-1",
            "ad-2" => "standalone-2",
            _ => family
        };
    }

    public static bool ShapeMatches(JourneyModule module, string? hierarchy)
    {
        if (string.IsNullOrEmpty(module.Shape))
            return true;

        var family = HierarchyFamily(hierarchy);
        foreach (var token in module.Shape.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (token == family)
                return true;
            if (token == "one-ca" && family == "ad-1")
                return true;
            if (token == "tiered" && family is "ad-2" or "ad-3")
                return true;
        }

        return false;
    }

    public const string QuestionForest = "lab-directory-mode";

    public const string ForestNew = "new";

    public const string ForestExisting = "existing";

    public const string ForestNone = "none";

    public const string ForestIntegrated = "integrated";

    public static string? DirectoryOption(LabProject project) =>
        project.Answers.LastOrDefault(answer => answer.QuestionId == DirectoryTarget.QuestionOption)?.Value;

    public static string? ForestMode(LabProject project) =>
        project.Answers.LastOrDefault(answer => answer.QuestionId == QuestionForest)?.Value;

    /// <summary>
    /// new is a forest this project builds. integrated is a CA joined to a directory.
    /// Unanswered matches both. Existing skips new. No AD integration skips both.
    /// </summary>
    public static bool ForestMatches(JourneyModule module, string? mode)
    {
        if (string.IsNullOrEmpty(module.Forest))
            return true;
        var building = !string.Equals(mode, ForestExisting, StringComparison.Ordinal)
            && !string.Equals(mode, ForestNone, StringComparison.Ordinal);
        var integrated = !string.Equals(mode, ForestNone, StringComparison.Ordinal);
        return module.Forest switch
        {
            ForestNew => building,
            ForestIntegrated => integrated,
            _ => false
        };
    }

    public static bool OptionMatches(JourneyModule module, string? option)
    {
        if (string.IsNullOrEmpty(module.Option))
            return true;
        return string.Equals(module.Option, option, StringComparison.Ordinal);
    }

    public static bool VmBuildMatches(JourneyModule module, string? vmBuild) =>
        string.IsNullOrEmpty(module.VmBuild) || string.Equals(module.VmBuild, vmBuild, StringComparison.Ordinal);

    public static bool RevocationMatches(JourneyModule module, string? revocation) =>
        string.IsNullOrEmpty(module.Revocation)
        || (revocation is { Length: > 0 }
            && module.Revocation.Split(',', StringSplitOptions.TrimEntries).Contains(revocation, StringComparer.Ordinal));

    public static bool CapabilityMatches(JourneyModule module, LabProject project) =>
        string.IsNullOrEmpty(module.Capability) || LabDesigner.Has(module.Capability, project);

    /// <summary>Steps whose script exists only for one design choice, with no catalog field of their own.</summary>
    public static bool Shown(JourneyModule module, IReadOnlyDictionary<string, string> answers) => module.Id switch
    {
        "lab-network-ports" => LabFirewall.NeedsScript(answers),
        "lab-ksp" => LabDesigner.Architecture(answers) == LabPresets.Hardened
            || (LabCaChoices.HasProviders(answers)
                ? LabInventory.Plan(answers).Machines.Any(m => m.KeyProvider is { Device: not KeyDevice.Software })
                : LabKeyStorage.IsCustom(answers) || LabKeyStorage.Api(answers) == LabKeyStorage.CspApi),
        "lab-hw-key-protection" => LabDesigner.Architecture(answers) != LabPresets.Hardened
            && LabKeyStorage.Choice(answers) == LabKeyStorage.QuasiHardware && LabHierarchies.All(answers).Any(item => item.IsClassical),
        "lab-online-responder-pqc" => LabHierarchies.NeedsPqcOcsp(answers),
        "lab-pqc-test" => LabHierarchies.All(answers).Any(item => item.Number > 1 && item.IsMlDsa),
        LabHsm.PqcModule => LabHsm.ShowsPqc(answers),
        LabSeals.Charter or LabSeals.Closeout => LabSeals.IsOn(answers),
        _ when LabCa.Hierarchy(module.Id) > 1 && (LabCa.IsRoot(module.Id) || LabCa.IsEnterprise(module.Id) || LabCa.IsPublishing(module.Id) || LabCa.IsTemplates(module.Id))
            => LabHierarchies.ByNumber(answers, LabCa.Hierarchy(module.Id)) is not null,
        _ => true
    };

    public static bool Applies(JourneyModule module, LabProject project) =>
        ShapeMatches(module, EffectiveHierarchy(HierarchyAnswer(project), ForestMode(project)))
        && OptionMatches(module, DirectoryOption(project))
        && ForestMatches(module, ForestMode(project))
        && VmBuildMatches(module, DesignAnswers.Value(project, DesignAnswers.QuestionVmBuild))
        && RevocationMatches(module, DesignAnswers.Value(project, DesignAnswers.QuestionRevocation))
        && (string.IsNullOrEmpty(module.Layout) || (module.Layout == "child" && DirectoryTarget.HasChild(project)))
        && CapabilityMatches(module, project)
        && Shown(module, DesignAnswers.Latest(project.Answers));

    public static IReadOnlySet<string> RecordedIds(LabProject project)
    {
        var latest = new Dictionary<string, ModuleMark>(StringComparer.Ordinal);
        foreach (var entry in project.ModuleProgress)
            latest[entry.ModuleId] = entry.Mark;

        return latest
            .Where(pair => pair.Value == ModuleMark.Satisfied)
            .Select(pair => pair.Key)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>The steps later steps can build on: recorded, or stated as in place.</summary>
    public static IReadOnlySet<string> SettledIds(LabProject project) => project.ModuleProgress
        .GroupBy(entry => entry.ModuleId, StringComparer.Ordinal)
        .Where(group => group.Last().Mark is ModuleMark.Satisfied or ModuleMark.InPlace)
        .Select(group => group.Key)
        .ToHashSet(StringComparer.Ordinal);

    public static IReadOnlyList<PlannedModule> Plan(JourneyCatalog catalog, LabProject project)
    {
        var answers = DesignAnswers.Latest(project.Answers);
        var applicable = catalog.Modules.Where(module => Applies(module, project))
            .Select(module => module with { Title = LabStepGroups.StepTitle(module, answers) }).ToList();
        var applicableIds = applicable.Select(module => module.Id).ToHashSet(StringComparer.Ordinal);
        var recorded = RecordedIds(project);
        var settled = SettledIds(project);
        // In a witnessed ceremony every step waits for the sealed charter, which opens the ceremony. The design is the
        // exception: it is where the ceremony is chosen, so it stays open, and StepGates refuses to seal it first.
        var charterGate = applicableIds.Contains(LabSeals.Charter) && !recorded.Contains(LabSeals.Charter);
        var planned = new List<PlannedModule>(applicable.Count);
        foreach (var module in applicable)
        {
            if (recorded.Contains(module.Id))
            {
                planned.Add(new PlannedModule(module, ModuleAvailability.Recorded, []));
                continue;
            }

            if (settled.Contains(module.Id))
            {
                planned.Add(new PlannedModule(module, ModuleAvailability.InPlace, []));
                continue;
            }

            var waiting = module.Requires
                .Where(id => applicableIds.Contains(id) && !settled.Contains(id))
                .ToList();
            if (charterGate && module.Id is not (LabSeals.Charter or "design-choices") && !LabSeals.Exempt(project, module.Id))
                waiting.Insert(0, LabSeals.Charter);
            planned.Add(waiting.Count == 0
                ? new PlannedModule(module, ModuleAvailability.Active, [])
                : new PlannedModule(module, ModuleAvailability.Waiting, waiting));
        }

        return planned;
    }

    public static IReadOnlyList<string> Record(JourneyCatalog catalog, LabProject project, string moduleId, DateTimeOffset now, string? note = null)
    {
        var planned = Plan(catalog, project).FirstOrDefault(item => item.Module.Id == moduleId);
        if (planned is null)
            return ["That step is not part of this journey."];

        if (planned.Availability == ModuleAvailability.Waiting)
            return ["That step is waiting on " + WaitingTitles(catalog, DesignAnswers.Latest(project.Answers), planned.WaitingOn) + "."];

        if (planned.Module.Work is not ("record" or "script"))
            return ["That step stays open. This version does not mark it complete."];

        if (planned.Availability == ModuleAvailability.Recorded)
            return [];

        if (CaPreflight.Problem(project, moduleId, now) is { } blocked)
            return [blocked];
        var gate = StepGates.Check(project, moduleId);
        if (moduleId == LabSeals.Closeout && LabSeals.IsOn(project))
            gate = gate.Concat(LabSeals.CloseoutMissing(catalog, project)).ToList();
        if (gate.Count > 0)
            return gate;

        var written = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (written is { Length: > 400 })
            written = written[..400];
        var currentRatification = LabRatification.Current(project, moduleId);
        project.ModuleProgress.Add(new ModuleProgress
        {
            ModuleId = moduleId,
            Mark = ModuleMark.Satisfied,
            Hardened = HardenedLab.Snapshot(project, now),
            At = now,
            Note = written,
            Ratification = currentRatification is null ? null : new StepRatification
            {
                ModuleId = currentRatification.ModuleId,
                OperatorName = currentRatification.OperatorName,
                WitnessName = currentRatification.WitnessName,
                WitnessRole = currentRatification.WitnessRole,
                Note = currentRatification.Note,
                Present = currentRatification.Present.ToList(),
                SoloDrill = currentRatification.SoloDrill,
                RatifiedAt = currentRatification.RatifiedAt
            },
            ScriptHashes = project.ScriptArtifacts
                .Where(item => item.ModuleId == moduleId && item.SupersededAt is null && item.Sha256 is { Length: > 0 })
                .Select(item => item.Sha256!)
                .ToList(),
            Design = project.Answers.Select(answer => new Answer
            {
                QuestionId = answer.QuestionId,
                Value = answer.Value,
                Provenance = answer.Provenance,
                AnsweredAt = answer.AnsweredAt
            }).ToList()
        });
        // In a witnessed ceremony, recording a step seals it.
        if (LabSeals.Covers(project, moduleId))
            LabSeals.Seal(project, moduleId, now);
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>The latest progress entry for a step, or null when it was never recorded.</summary>
    public static ModuleProgress? LatestProgress(LabProject project, string moduleId) =>
        project.ModuleProgress.LastOrDefault(entry => entry.ModuleId == moduleId);

    /// <summary>
    /// Appends an Open mark for each recorded step in the list. A reopened step must be
    /// recorded again, by a person, before the steps that depend on it become active.
    /// </summary>
    public static IReadOnlyList<string> Reopen(LabProject project, IEnumerable<string> moduleIds, string reason, DateTimeOffset now)
    {
        var recorded = SettledIds(project);
        var reopened = new List<string>();
        foreach (var id in moduleIds.Distinct(StringComparer.Ordinal))
        {
            if (!recorded.Contains(id))
                continue;
            project.ModuleProgress.Add(new ModuleProgress
            {
                ModuleId = id,
                Mark = ModuleMark.Open,
                At = now,
                Reason = reason
            });
            reopened.Add(id);
        }

        if (reopened.Count > 0)
            project.UpdatedAt = now;
        return reopened;
    }

    // A replaced root or new machine observation can invalidate a recorded step without an answer edit.
    public static IReadOnlyList<string> ReopenStaleCas(JourneyCatalog catalog, LabProject project, DateTimeOffset now,
        string? clearedModule = null)
    {
        var changed = new HashSet<string>();
        foreach (var id in RecordedIds(project).Where(LabCa.IsCaStep))
        {
            if (id != clearedModule && LabCa.StaleReason(project, id) == null) continue;
            changed.Add(id);
            changed.UnionWith(Dependents(catalog, id));
        }
        return Reopen(project, changed.Where(id => !LabSeals.IsSealed(project, id)),
            "Review the current CA installation and its dependent steps.", now);
    }

    /// <summary>Every step that requires the given step, directly or through another step.</summary>
    public static IReadOnlySet<string> Dependents(JourneyCatalog catalog, string moduleId)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var module in catalog.Modules)
            {
                if (result.Contains(module.Id))
                    continue;
                if (module.Requires.Any(requirement => requirement == moduleId || result.Contains(requirement)))
                {
                    result.Add(module.Id);
                    changed = true;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// Compares the answers a person just saved with the answers before the save, and reopens
    /// recorded steps whose basis changed: the design step and the CA steps when the hierarchy
    /// or algorithm changed, the forest steps too when the directory choice changed, and the
    /// directory target and everything after it when the target changed.
    /// </summary>
    public static IReadOnlyList<string> ReopenForChangedAnswers(
        JourneyCatalog catalog,
        LabProject project,
        IReadOnlyList<Answer> before,
        DateTimeOffset now)
    {
        var reopened = new List<string>();
        var designChanged = Changed(DesignAnswers.QuestionHierarchy) || Changed(DesignAnswers.QuestionAlgorithm);
        var forestChanged = Changed(QuestionForest);
        if (designChanged || forestChanged)
        {
            var ids = new List<string> { "design-choices" };
            ids.AddRange(catalog.Modules.Where(module => !string.IsNullOrEmpty(module.Shape)).Select(module => module.Id));
            if (forestChanged)
                ids.AddRange(catalog.Modules.Where(module => !string.IsNullOrEmpty(module.Forest)).Select(module => module.Id));
            var reason = designChanged
                ? "The design changed after this step was recorded."
                : "The directory choice changed after this step was recorded.";
            reopened.AddRange(Reopen(project, ids, reason, now));
        }

        if (Changed(DesignSections.QuestionIsolated)
            && DesignAnswers.Value(project, DesignSections.QuestionIsolated) != "yes")
        {
            reopened.AddRange(Reopen(project, ["lab-boundary", "design-choices"], "The lab is no longer confirmed as isolated from production.", now));
        }

        if (Changed(ObservationStore.QuestionAssumed)
            && !ObservationStore.Assumed(project)
            && project.Observations.All(item => item.ModuleId != ObservationStore.ReadinessModule))
        {
            reopened.AddRange(Reopen(project, [ObservationStore.ReadinessModule], "Readiness collection is no longer skipped, and nothing has been imported.", now));
        }

        if (Changed(ObservationStore.QuestionCheckAssumed)
            && !ObservationStore.CheckAssumed(project)
            && project.Observations.All(item => item.ModuleId != ObservationStore.DirectoryCheckModule))
        {
            reopened.AddRange(Reopen(project, [ObservationStore.DirectoryCheckModule], "The directory check is no longer skipped, and nothing has been imported.", now));
        }

        var priorAnswers = DesignAnswers.Latest(before);
        var currentAnswers = DesignAnswers.Latest(project.Answers);
        if (LabCaChoices.Applies(priorAnswers) || LabCaChoices.Applies(currentAnswers) || Changed(LabEnvironment.QuestionHosting) ||
            LabHierarchies.FamilyOrder.Any(f => Changed(DesignAnswers.KeySizeQuestion(f))))
        {
            var prior = HardenedDesigner.Preview(project, priorAnswers, project.Hardened?.Design);
            var ids = new HashSet<string>();
            foreach (var ca in HardenedLab.Preview(project))
            {
                var module = HardenedLab.ModuleFor(project, ca.Target)!;
                var previous = HardenedLab.Identity(prior, module);
                var providerChanged = previous?.Provider != ca.Provider;
                var targetChangedForTpm = Changed(LabEnvironment.QuestionHosting) && ca.Provider?.Name == LabKeyStorage.TpmName
                    && LabCa.TpmProblem(prior, LabInventory.Plan(prior), module) != LabCa.TpmProblem(project, LabInventory.Plan(project), module);
                if (!providerChanged && !targetChangedForTpm && previous == ca && CaPreflight.Applies(prior) == CaPreflight.Applies(project)
                    && CaTerm.ForModule(prior, module) == CaTerm.ForModule(project, module)) continue;
                if (providerChanged || targetChangedForTpm) ids.Add("lab-ksp");
                ids.Add("design-choices");
                ids.Add(module);
                ids.UnionWith(Dependents(catalog, module));
            }
            reopened.AddRange(Reopen(project, ids, "Review the changed CA configuration.", now));
        }

        if (DesignAnswers.LabQuestions.Any(Changed))
        {
            var ids = new List<string> { "design-choices" };
            if (InventoryChanged())
                ids.AddRange(["lab-vms", LabVmware.Module, "lab-server-readiness"]);
            // Adding or dropping OCSP changes the AIA the CA was told to publish.
            if (Changed(DesignAnswers.QuestionRevocation))
                ids.AddRange(["lab-ca-publishing", "lab-ca-publishing-2", "lab-ca-publishing-3", "lab-online-responder-pqc"]);
            reopened.AddRange(Reopen(project, ids, "The lab design changed after this step was recorded.", now));
        }
        else if ((designChanged || forestChanged) && InventoryChanged())
        {
            reopened.AddRange(Reopen(project, ["lab-vms", LabVmware.Module, "lab-server-readiness"], "The design inventory changed after this step was recorded.", now));
        }

        // The VMware Workstation settings are host settings, as Hyper-V's are: they change the VM lines, not the design.
        if (LabVmware.HostQuestions.Any(Changed))
            reopened.AddRange(Reopen(project, [LabVmware.Module], "The VMware Workstation host settings changed after this step was recorded.", now));

        var targetChanged = Changed(DirectoryTarget.QuestionDomain)
            || Changed(DirectoryTarget.QuestionNetbios)
            || Changed(DirectoryTarget.QuestionLayout)
            || Changed(DirectoryTarget.QuestionForestRoot)
            || Changed(DirectoryTarget.QuestionForestNetbios);
        if (targetChanged)
        {
            // Recording the design writes the target file the forest scripts read, so the design, the forest and
            // everything after it reopen.
            var ids = new List<string> { "design-choices", "lab-ad-ds-dns" };
            ids.AddRange(Dependents(catalog, "lab-ad-ds-dns"));
            reopened.AddRange(Reopen(project, ids, "The directory target changed after this step was recorded.", now));
            // A child domain adds a domain controller, which still has to be built and read.
            if (InventoryChanged())
                reopened.AddRange(Reopen(project, ["lab-vms", LabVmware.Module, "lab-server-readiness"], "The design inventory changed after this step was recorded.", now));
        }

        // Only the baseline and the steps after it read the Tier 0 choice, so adding it later leaves the forest and the CAs.
        if (Changed(DirectoryTarget.QuestionOption) || Changed(DirectoryTarget.QuestionAdmin))
        {
            var ids = new List<string> { "design-choices", "lab-ad-baseline" };
            ids.AddRange(Dependents(catalog, "lab-ad-baseline"));
            reopened.AddRange(Reopen(project, ids, "The Tier 0 baseline changed after this step was recorded.", now));
        }

        if (Changed(LabUrls.QuestionHttp) || Changed(LabUrls.QuestionOcsp))
        {
            // The URLs go into the CAs' CDP and AIA, the web server's folder, and the responder.
            reopened.AddRange(Reopen(project,
                ["design-choices", LabCa.Root, "lab-pki-web", "lab-ca-publishing", "lab-ca-publishing-2", "lab-ca-publishing-3", "lab-online-responder", "lab-online-responder-pqc"],
                "The CRL or OCSP URL changed after this step was recorded.", now));
        }

        reopened.AddRange(HardenedLab.Refresh(project, catalog, now));
        return reopened;

        bool InventoryChanged()
        {
            static string Shape(LabInventoryPlan plan) => string.Join("|", plan.Machines.Select(machine =>
                machine.Name + ":" + machine.ReadinessRole + ":" + machine.Os + ":" + machine.Source + ":" + machine.Address + ":" + machine.Uplink + ":" + machine.NeedsTpm + ":" + machine.SharedDisk));
            return Shape(LabInventory.Plan(DesignAnswers.Latest(before), project.MachineNames, project.MachineAddresses, project.Hardened?.Design)) != Shape(LabInventory.Plan(project));
        }

        bool Changed(string questionId) => !string.Equals(
            before.LastOrDefault(answer => answer.QuestionId == questionId)?.Value,
            project.Answers.LastOrDefault(answer => answer.QuestionId == questionId)?.Value,
            StringComparison.Ordinal);
    }

    public static string WaitingTitles(JourneyCatalog catalog, IReadOnlyDictionary<string, string> answers, IReadOnlyList<string> moduleIds)
    {
        var titles = moduleIds.Select(id =>
        {
            var module = catalog.Modules.FirstOrDefault(item => item.Id == id);
            return module is null ? id : LabStepGroups.StepTitle(module, answers);
        });
        return string.Join(", ", titles);
    }
}

public static class JourneyCatalogRules
{
    private static readonly HashSet<string> Works = new(StringComparer.Ordinal)
    {
        "record",
        "script",
        "later"
    };

    public static IReadOnlyList<string> Validate(JourneyCatalog catalog)
    {
        var errors = new List<string>();
        var moduleIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var module in catalog.Modules)
        {
            if (!moduleIds.Add(module.Id))
                errors.Add("Duplicate module '" + module.Id + "'.");
            if (!Works.Contains(module.Work))
                errors.Add("Module '" + module.Id + "' has unknown work '" + module.Work + "'.");
            if (module.Work == "script" && string.IsNullOrWhiteSpace(module.Script))
                errors.Add("Module '" + module.Id + "' is missing its script.");
            if (module.Work != "script" && !string.IsNullOrWhiteSpace(module.Script))
                errors.Add("Module '" + module.Id + "' names a script it does not use.");
            if (!string.IsNullOrEmpty(module.Shape))
            {
                foreach (var token in module.Shape.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (token is not ("one-ca" or "tiered" or "ad-1" or "ad-2" or "ad-3" or "standalone-1" or "standalone-2" or LabRootCeremony.Hierarchy))
                        errors.Add("Module '" + module.Id + "' has unknown shape '" + token + "'.");
                }
            }
            if (module.Phase is not (null or JourneyPlanner.PhaseDesign or JourneyPlanner.PhaseBuild or JourneyPlanner.PhaseTest or JourneyPlanner.PhaseDocument))
                errors.Add("Module '" + module.Id + "' has unknown phase '" + module.Phase + "'.");
            if (module.Option is not (null or "" or DirectoryTarget.OptionTier0))
                errors.Add("Module '" + module.Id + "' has unknown option '" + module.Option + "'.");
            if (module.Forest is not (null or "" or JourneyPlanner.ForestNew or JourneyPlanner.ForestIntegrated))
                errors.Add("Module '" + module.Id + "' has unknown forest '" + module.Forest + "'.");
            if (!string.IsNullOrEmpty(module.VmBuild) && !LabEnvironment.IsVirtualized(module.VmBuild))
                errors.Add("Module '" + module.Id + "' has unknown VM build '" + module.VmBuild + "'.");
            if (!string.IsNullOrEmpty(module.Capability) && LabDesigner.Capabilities.All(item => item.Id != module.Capability))
                errors.Add("Module '" + module.Id + "' has unknown capability '" + module.Capability + "'.");
            if (!string.IsNullOrEmpty(module.Revocation))
            {
                foreach (var token in module.Revocation.Split(',', StringSplitOptions.TrimEntries))
                {
                    if (token is not ("crl" or "crl-ocsp" or "none"))
                        errors.Add("Module '" + module.Id + "' has unknown revocation '" + token + "'.");
                }
            }
            foreach (var requirement in module.Requires)
            {
                if (catalog.Modules.All(item => item.Id != requirement))
                    errors.Add("Module '" + module.Id + "' requires unknown step '" + requirement + "'.");
            }
        }

        if (HasCycle(catalog))
            errors.Add("Journey modules contain a dependency cycle.");

        return errors;
    }

    private static bool HasCycle(JourneyCatalog catalog)
    {
        var byId = catalog.Modules.ToDictionary(module => module.Id, StringComparer.Ordinal);
        var state = new Dictionary<string, int>(StringComparer.Ordinal);
        return catalog.Modules.Any(module => Visit(module.Id));

        bool Visit(string id)
        {
            if (!byId.ContainsKey(id))
                return false;
            if (state.TryGetValue(id, out var mark))
                return mark == 1;

            state[id] = 1;
            foreach (var requirement in byId[id].Requires)
            {
                if (Visit(requirement))
                    return true;
            }

            state[id] = 2;
            return false;
        }
    }
}

public static class ScriptCopy
{
    public static IReadOnlyList<string> CopyIntoProject(
        LabProject project,
        JourneyCatalog catalog,
        string moduleId,
        string contentRoot,
        string projectFilePath,
        DateTimeOffset now)
    {
        var planned = JourneyPlanner.Plan(catalog, project).FirstOrDefault(item => item.Module.Id == moduleId);
        if (planned is null)
            return ["That step is not part of this journey."];

        if (planned.Availability == ModuleAvailability.Waiting)
            return ["That step is waiting on " + JourneyPlanner.WaitingTitles(catalog, DesignAnswers.Latest(project.Answers), planned.WaitingOn) + "."];

        if (planned.Module.Work != "script" || string.IsNullOrWhiteSpace(planned.Module.Script))
            return ["That step has no script to copy."];
        if (CaPreflight.Problem(project, moduleId, now) is { } blocked)
            return [blocked];

        var source = Path.Combine(contentRoot, planned.Module.Script.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(source))
            return ["The script file is missing from this build."];

        var destinationDirectory = ProjectArtifacts.Folder(project, projectFilePath, moduleId);
        if (destinationDirectory is null)
            return ["The lab file has no folder."];

        var sourceDirectory = Path.GetDirectoryName(source);
        if (string.IsNullOrEmpty(sourceDirectory))
            return ["The script file has no folder."];

        var scripts = Directory.EnumerateFiles(sourceDirectory, "*.ps1")
            .Where(path => !LabCa.IsRoot(moduleId) || !Path.GetFileName(path).Equals(LabCa.ApproveScriptName, StringComparison.OrdinalIgnoreCase)
                || LabCa.Machine(LabInventory.Plan(project), LabCa.EnterpriseOf(moduleId)) != null
                    && CaPreflight.Problem(project, LabCa.EnterpriseOf(moduleId), now) == null)
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToList();
        Directory.CreateDirectory(destinationDirectory);
        foreach (var file in scripts)
        {
            ArtifactHistory.KeepBytes(project, projectFilePath, moduleId, Path.GetFileName(file), File.ReadAllBytes(file), now);
        }

        project.UpdatedAt = now;
        return [];
    }
}
