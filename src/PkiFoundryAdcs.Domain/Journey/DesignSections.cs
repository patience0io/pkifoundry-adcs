namespace PkiFoundryAdcs.Domain;

/// <summary>
/// The design page asks its questions in sections. A lab design starts with a short acknowledgment,
/// then the CA, because that choice steers the operating system, the directory, the machines and the network.
/// Each section says what is missing from the saved answers, so a person finishes one before moving to the next.
/// The design step's gate is every section's check together.
/// </summary>
public static class DesignSections
{
    /// <summary>The acknowledgment before any lab design: responsibility for scripts, and isolation from production.</summary>
    public const string Disclaimer = "disclaimer";

    public const string Ca = "ca";

    /// <summary>Windows Server version and install option.</summary>
    public const string Os = "os";

    /// <summary>The lab's directory: where AD comes from, DNS, the forest layout and the domain names. Not needed for a standalone CA.</summary>
    public const string Directory = "directory";

    /// <summary>How the VMs are built, and whether the lab includes a client or a member server.</summary>
    public const string Machines = "machines";

    /// <summary>The address space, the uplink, and the firewall posture. Last, because it follows the roles and the VM build.</summary>
    public const string Network = "network";

    /// <summary>The isolation confirmation alone. It is also the gate of the lab-boundary step.</summary>
    public const string Boundary = "boundary";

    public const string QuestionIsolated = "lab-isolated";

    /// <summary>The sections the design page shows, in order.</summary>
    public static readonly IReadOnlyList<string> All = [Disclaimer, Ca, Os, Directory, Machines, Network];

    /// <summary>True when a section does not apply to this design, such as the directory for a standalone CA.</summary>
    public static bool NotNeeded(LabProject project, string section) =>
        section == Directory && DirectorySkipped(DesignAnswers.Latest(project.Answers));

    /// <summary>
    /// A standalone hierarchy has no domain to design, and neither does an explicit "no AD" choice.
    /// </summary>
    public static bool DirectorySkipped(IReadOnlyDictionary<string, string> answers)
    {
        if (answers.TryGetValue(DesignAnswers.QuestionHierarchy, out var hierarchy) && hierarchy is "standalone-1" or "standalone-2" or LabRootCeremony.Hierarchy)
            return true;
        return answers.TryGetValue(JourneyPlanner.QuestionForest, out var forest) && forest == JourneyPlanner.ForestNone;
    }

    /// <summary>
    /// Keeps the directory choice consistent with the hierarchy. Standalone clears AD. An AD hierarchy restores a new
    /// forest only when the lab had none. Moving between AD hierarchies leaves a forest the person already chose.
    /// AD-integrated DNS cannot survive a standalone hierarchy, so it becomes external DNS.
    /// </summary>
    public static void AlignDirectory(IDictionary<string, string> answers, string hierarchy)
    {
        answers.TryGetValue(JourneyPlanner.QuestionForest, out var forest);
        if (hierarchy is "standalone-1" or "standalone-2" or LabRootCeremony.Hierarchy)
        {
            if (forest != JourneyPlanner.ForestNone)
                answers[JourneyPlanner.QuestionForest] = JourneyPlanner.ForestNone;
            if (answers.TryGetValue(DesignAnswers.QuestionDns, out var dns) && dns == "ad-dns")
                answers[DesignAnswers.QuestionDns] = "external";
        }
        else if ((hierarchy is "ad-1" or "ad-2" or "ad-3") && forest == JourneyPlanner.ForestNone)
            answers[JourneyPlanner.QuestionForest] = JourneyPlanner.ForestNew;
    }

    /// <summary>
    /// True when an advanced question's answer is one the lab would not choose itself: not empty, not the suggestion
    /// (a CA name or a URL that follows the domain), and not the default for these answers. Its More options then opens,
    /// so a setting that differs from the lab default is never folded away.
    /// </summary>
    public static bool Changed(Question question, IReadOnlyDictionary<string, string> answers, string? suggestion)
    {
        if (!answers.TryGetValue(question.Id, out var value) || string.IsNullOrWhiteSpace(value) || value == suggestion)
            return false;
        var fallback = CatalogInterpreter.Default(question, answers);
        return fallback is null ? suggestion is not null || question.Type == QuestionType.Text : value != fallback;
    }

    public static string Title(string section) => section switch
    {
        Disclaimer => "Before you build",
        Ca => "CA design",
        Os => "Operating system",
        Directory => "Directory",
        Machines => "Machines",
        Network => "Network",
        _ => section
    };

    public static IReadOnlyList<string> Missing(LabProject project, string section)
    {
        var errors = new List<string>();
        var algorithm = DesignAnswers.Algorithm(project);
        switch (section)
        {
            case Disclaimer:
            case Boundary:
                if (DesignAnswers.Value(project, QuestionIsolated) != "yes")
                    errors.Add("Confirm that you are responsible for reviewing and running the code, and that you intend to build this lab isolated from production.");
                break;

            case Os:
                if (string.IsNullOrWhiteSpace(DesignAnswers.Value(project, DesignAnswers.QuestionOsVersion)))
                    errors.Add("Choose a Windows Server version before you record a lab design.");
                break;

            case Directory:
                if (!NotNeeded(project, section))
                {
                    var dns = DesignAnswers.Value(project, DesignAnswers.QuestionDns);
                    if (string.IsNullOrWhiteSpace(dns))
                        errors.Add("Choose how DNS is handled before you record a lab design.");
                    else if (dns == "ad-dns" && JourneyPlanner.ForestMode(project) == JourneyPlanner.ForestNone)
                        errors.Add("AD-integrated DNS needs Active Directory, and this lab has no AD integration. Choose a separate or existing DNS server.");
                    errors.AddRange(DirectoryTarget.Validate(project));
                }

                break;

            case Machines:
                var build = DesignAnswers.Value(project, DesignAnswers.QuestionVmBuild);
                if (string.IsNullOrWhiteSpace(build))
                    errors.Add("Choose how the VMs will be built before you record a lab design.");
                else if (!LabEnvironment.IsHosting(build))
                    errors.Add("Choose Hyper-V, VMware Workstation Pro or My own machines to record this design.");
                else if (build == LabEnvironment.HostingVmware)
                    errors.AddRange(LabVmware.Check(LabVmware.Settings(DesignAnswers.Latest(project.Answers), LabInventory.Plan(project)), LabInventory.Plan(project)));
                if (LabWorkspace.Validate(DesignAnswers.Value(project, LabWorkspace.QuestionWorkDir)) is { } dirError)
                    errors.Add(dirError);
                if (LabWorkspace.ValidateHostPrefix(DesignAnswers.Value(project, LabWorkspace.QuestionHostPrefix)) is { } prefixError)
                    errors.Add(prefixError);
                break;

            case Network:
                if (DesignAnswers.Value(project, LabFirewall.QuestionMode) == LabFirewall.Manual
                    && !string.IsNullOrWhiteSpace(DesignAnswers.Value(project, DesignAnswers.QuestionNetwork)))
                {
                    LabNetwork.Parse(DesignAnswers.Value(project, DesignAnswers.QuestionNetwork), out var networkError);
                    if (networkError is not null)
                        errors.Add(networkError);
                }

                errors.AddRange(LabFirewall.Problems(DesignAnswers.Latest(project.Answers)));
                break;

            case Ca:
                if (string.IsNullOrWhiteSpace(JourneyPlanner.HierarchyAnswer(project)))
                    errors.Add("Choose a hierarchy before you record the design. Foundry does not assume one.");

                if (string.IsNullOrWhiteSpace(algorithm) || algorithm == "undecided")
                    errors.Add("Choose a CA key algorithm in the lab design (ML-DSA, ECDSA or RSA) before you record the design.");
                else if (DesignAnswers.LabKeyAlgorithm(algorithm) is null)
                    errors.Add("A lab design needs RSA, ECDSA, or ML-DSA. The lab CA scripts do not cover '" + algorithm + "'.");

                if (algorithm == "pqc" && DesignAnswers.Value(project, DesignAnswers.QuestionOsVersion) == "2022")
                    errors.Add("ML-DSA needs Windows Server 2025. Choose 2025, or choose RSA or ECDSA.");
                if (string.IsNullOrWhiteSpace(DesignAnswers.Value(project, DesignAnswers.QuestionRevocation)))
                    errors.Add("Choose how revocation is published before you record a lab design.");
                var effectiveHierarchy = JourneyPlanner.EffectiveHierarchy(JourneyPlanner.HierarchyAnswer(project), JourneyPlanner.ForestMode(project));
                if (effectiveHierarchy is "ad-2" or "ad-3" or "standalone-2")
                {
                    foreach (var path in LabHierarchies.All(project))
                    {
                        var term = CaTerm.For(project, new(path.Family, CaTier.Root));
                        var issuingYears = term.IssuingYears ?? LabCa.IssuingValidityYears(project);
                        if (issuingYears >= term.RootYears)
                            errors.Add($"Issuing CA validity ({issuingYears} years) must be shorter than Root CA validity ({term.RootYears} years).");
                    }
                }
                var answers = DesignAnswers.Latest(project.Answers);
                if (LabCaChoices.Applies(answers))
                {
                    var plan = LabInventory.Plan(project);
                    foreach (var state in CaState.All(project, DateTimeOffset.UtcNow))
                    {
                        if (state.Problem != null) errors.Add($"{state.Identity.Host} · {state.Problem}");
                        var module = HardenedLab.ModuleFor(project, state.Identity.Target)!;
                        if (LabCa.TpmProblem(project, plan, module) is { } problem) errors.Add(problem);
                    }
                }
                errors.AddRange(LabUrls.Validate(project));
                errors.AddRange(LabDesigner.Problems(DesignAnswers.Latest(project.Answers)));
                errors.AddRange(HardenedDesigner.Problems(project, DateTimeOffset.Now));

                break;
        }

        return errors;
    }

    /// <summary>The first design section that still has something missing, or null when all are complete.</summary>
    public static string? FirstIncomplete(LabProject project) =>
        All.FirstOrDefault(section => Missing(project, section).Count > 0);

    /// <summary>A section can be opened once every section before it is complete.</summary>
    public static bool IsUnlocked(LabProject project, string section)
    {
        foreach (var earlier in All)
        {
            if (earlier == section)
                return true;
            if (Missing(project, earlier).Count > 0)
                return false;
        }

        return true;
    }
}
