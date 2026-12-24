namespace PkiFoundryAdcs.Domain;

/// <summary>
/// Operator-recorded witnessed ratification for one build or test step. Records who performed the step, who
/// independently observed and ratified it, and when. Foundry does not verify identities or watch the build.
/// Never holds passwords, secret components, or private keys.
/// </summary>
public sealed class StepRatification
{
    public required string ModuleId { get; set; }

    public required string OperatorName { get; set; }

    public required string WitnessName { get; set; }

    /// <summary>witness, auditor, security-officer, or custodian.</summary>
    public string WitnessRole { get; set; } = LabCeremony.RoleWitness;

    public string? Note { get; set; }

    /// <summary>In a ceremony with a charter quorum: everyone present when the step was witnessed, in roster order.</summary>
    public List<string> Present { get; set; } = [];

    /// <summary>True when ratified in explicit solo lab drill mode (same person performing and self-attesting for learning only).</summary>
    public bool SoloDrill { get; set; }

    public DateTimeOffset RatifiedAt { get; set; }
}

/// <summary>
/// Opt-in witnessed ratification for build and test steps.
/// Active when the design turns on Witnessed build-step ratification (lab-step-ratification = yes) or uses a
/// witnessed, dual-control, split-knowledge, or quorum key ceremony (unless explicitly turned off).
/// Ordinary quick/Standard/Single-tier labs remain friction-free while still permitting optional per-step ratification.
/// </summary>
public static class LabRatification
{
    public const string Question = "lab-step-ratification";

    public static readonly IReadOnlyList<(string Id, string Label)> WitnessRoles =
    [
        (LabCeremony.RoleWitness, "Witness"),
        (LabCeremony.RoleAuditor, "Auditor"),
        (LabCeremony.RoleSecurityOfficer, "Security officer"),
        (LabCeremony.RoleCustodian, "Custodian")
    ];

    /// <summary>Steps in the Design phase never require build ratification so the operator can configure ratification itself.</summary>
    public static bool AppliesToStep(string moduleId) =>
        moduleId is not ("lab-boundary" or "design-choices");

    /// <summary>
    /// True when this design requires witnessed ratification before recording each build or test step.
    /// Activated by lab-step-ratification=yes, or automatically by a multi-person key ceremony mode
    /// (witnessed, dual-control, split-knowledge, quorum) unless explicitly disabled by lab-step-ratification=no.
    /// </summary>
    public static bool IsRequired(IReadOnlyDictionary<string, string> answers)
    {
        if (answers.TryGetValue(Question, out var explicitValue) && !string.IsNullOrWhiteSpace(explicitValue))
            return string.Equals(explicitValue, "yes", StringComparison.OrdinalIgnoreCase);

        if (LabDesigner.Has(LabDesigner.KeyCeremony, answers))
            return !string.Equals(LabCeremony.DesignMode(answers), LabCeremony.ModeSingleOperator, StringComparison.OrdinalIgnoreCase);

        return false;
    }

    public static bool IsRequired(LabProject? project) =>
        project is not null && IsRequired(DesignAnswers.Latest(project.Answers));

    /// <summary>Why witnessed ratification is required for this project, or null when optional.</summary>
    public static string? RequirementReason(LabProject? project)
    {
        if (project is null)
            return null;
        var answers = DesignAnswers.Latest(project.Answers);
        if (!IsRequired(answers))
            return null;
        if (LabDesigner.Has(LabDesigner.KeyCeremony, answers))
        {
            var mode = LabCeremony.ModeInfo(LabCeremony.DesignMode(answers));
            return "Required by your design (" + mode.ShortTitle + " ceremony / witnessed step ratification). An independent witness must ratify each build and test step before it can be recorded.";
        }

        return "Required by your design (Witnessed build-step ratification is enabled). An independent witness must ratify each build and test step before it can be recorded.";
    }

    /// <summary>
    /// Current valid ratification for a step, or null when never ratified or when the step was reopened
    /// after the ratification was recorded.
    /// </summary>
    public static StepRatification? Current(LabProject project, string moduleId)
    {
        var latest = project.StepRatifications.LastOrDefault(item => item.ModuleId == moduleId);
        if (latest is null)
            return null;
        var lastReopen = project.ModuleProgress.LastOrDefault(item => item.ModuleId == moduleId && item.Mark == ModuleMark.Open);
        if (lastReopen is not null && latest.RatifiedAt < lastReopen.At)
            return null;
        return latest;
    }

    /// <summary>Returns the best default Operator, Witness, and Witness Role from the project's participants roster, prior ratifications, or ceremonies.</summary>
    public static (string Operator, string Witness, string Role) SuggestedSigners(LabProject project)
    {
        var lastRatification = project.StepRatifications.LastOrDefault();
        if (lastRatification is not null
            && (!LabQuorum.IsSet(project)
                || (LabQuorum.Person(project, lastRatification.OperatorName)?.Role == LabCeremony.RoleOperator
                    && LabQuorum.IsIndependent(LabQuorum.Person(project, lastRatification.WitnessName)?.Role))))
            return (lastRatification.OperatorName, lastRatification.WitnessName, lastRatification.WitnessRole);

        if (project.Participants.Count > 0)
        {
            var op = project.Participants.FirstOrDefault(p => string.Equals(p.Role, LabCeremony.RoleOperator, StringComparison.OrdinalIgnoreCase))?.Name
                ?? project.Participants.First().Name;
            var wit = project.Participants.FirstOrDefault(p =>
                    !string.Equals(p.Name, op, StringComparison.OrdinalIgnoreCase) && LabQuorum.IsIndependent(p.Role))
                ?? project.Participants.FirstOrDefault(p =>
                    !string.Equals(p.Name, op, StringComparison.OrdinalIgnoreCase) && p.Role == LabCeremony.RoleCustodian)
                ?? project.Participants.FirstOrDefault(p => !string.Equals(p.Name, op, StringComparison.OrdinalIgnoreCase))
                ?? (project.AllowSoloRatificationDrill ? project.Participants.First() : null);
            var role = wit is not null && WitnessRoles.Any(r => r.Id == wit.Role) ? wit.Role : LabCeremony.RoleWitness;
            return (op, wit?.Name ?? "", role);
        }

        var ceremony = project.Ceremonies.LastOrDefault();
        if (ceremony is not null)
        {
            var op = ceremony.People.FirstOrDefault(p => p.Role == LabCeremony.RoleOperator)?.Name ?? "";
            var wit = ceremony.People.FirstOrDefault(p => p.Role is LabCeremony.RoleWitness or LabCeremony.RoleAuditor or LabCeremony.RoleSecurityOfficer);
            return (op, wit?.Name ?? "", wit?.Role ?? LabCeremony.RoleWitness);
        }

        return ("", "", LabCeremony.RoleWitness);
    }

    /// <summary>Validates and saves the project's reusable ceremony &amp; build participant roster.</summary>
    public static IReadOnlyList<string> SaveParticipants(
        LabProject project,
        IEnumerable<CeremonyPerson> people,
        bool allowSoloDrill,
        DateTimeOffset now)
    {
        var errors = new List<string>();
        var cleaned = new List<CeremonyPerson>();
        foreach (var person in people)
        {
            var name = (person.Name ?? "").Trim();
            if (name.Length == 0)
                continue;
            if (name.Length > 100)
                errors.Add("Participant names must be 100 characters or fewer.");
            var affiliation = string.IsNullOrWhiteSpace(person.Affiliation) ? null : person.Affiliation.Trim();
            if (affiliation is { Length: > 100 })
                errors.Add("Participant affiliation must be 100 characters or fewer.");
            if (LabCeremony.LooksLikeSecretMaterial(name) || (affiliation is not null && LabCeremony.LooksLikeSecretMaterial(affiliation)))
                errors.Add("Participant fields cannot contain passwords, secrets, or private key material.");
            var role = LabCeremony.Roles.Contains(person.Role) ? person.Role : LabCeremony.RoleWitness;
            // A participant keeps the signing key they created, under the same name.
            var key = project.Participants.FirstOrDefault(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))?.SigningCertificate;
            cleaned.Add(new CeremonyPerson { Name = name, Role = role, Affiliation = affiliation, SigningCertificate = key });
        }

        if (errors.Count > 0)
            return errors.Distinct(StringComparer.Ordinal).ToList();

        project.Participants = cleaned;
        project.AllowSoloRatificationDrill = allowSoloDrill;
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>Validates and saves a witnessed step ratification onto the project. Returns validation errors or empty.</summary>
    public static IReadOnlyList<string> Ratify(
        LabProject project,
        string moduleId,
        string? operatorName,
        string? witnessName,
        string? witnessRole,
        bool witnessConfirmed,
        string? note,
        DateTimeOffset now,
        bool? allowSoloDrill = null,
        IEnumerable<string>? present = null)
    {
        var errors = new List<string>();
        var op = (operatorName ?? "").Trim();
        var wit = (witnessName ?? "").Trim();
        var cleanNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        var soloAllowed = allowSoloDrill ?? project.AllowSoloRatificationDrill;
        var samePerson = op.Length > 0 && wit.Length > 0 && string.Equals(op, wit, StringComparison.OrdinalIgnoreCase);

        if (op.Length == 0)
            errors.Add("Enter the operator's name who performed this step.");
        if (wit.Length == 0)
            errors.Add("Enter the independent witness's name who observed and is ratifying this step.");
        if (samePerson && !soloAllowed)
            errors.Add("The witness must be a different person from the operator (separation of duties). If you are practicing this lab solo, enable 'Solo lab drill' in Ceremony & build participants.");
        if (!witnessConfirmed)
            errors.Add("Check the witness attestation box to confirm the witness observed this step's results.");
        if (op.Length > 100 || wit.Length > 100)
            errors.Add("Operator and witness names must be 100 characters or fewer.");
        if (cleanNote is { Length: > 300 })
            errors.Add("Ratification note must be 300 characters or fewer.");

        if (LabCeremony.LooksLikeSecretMaterial(op) || LabCeremony.LooksLikeSecretMaterial(wit)
            || (cleanNote is not null && LabCeremony.LooksLikeSecretMaterial(cleanNote)))
            errors.Add("Ratification fields cannot contain passwords, secrets, or private key material.");

        if (errors.Count > 0)
            return errors;

        // Under the charter's quorum the witness's role is the one the roster gives them.
        var rosterRole = LabQuorum.IsSet(project) ? LabQuorum.Person(project, wit)?.Role : null;
        var role = rosterRole is not null && WitnessRoles.Any(r => r.Id == rosterRole)
            ? rosterRole
            : WitnessRoles.Any(r => r.Id == witnessRole) ? witnessRole! : LabCeremony.RoleWitness;
        project.StepRatifications.RemoveAll(item => item.ModuleId == moduleId);
        project.StepRatifications.Add(new StepRatification
        {
            ModuleId = moduleId,
            OperatorName = op,
            WitnessName = wit,
            WitnessRole = role,
            Note = cleanNote,
            SoloDrill = samePerson && soloAllowed,
            Present = LabQuorum.IsSet(project) ? LabQuorum.PresentNames(project, op, wit, present) : [],
            RatifiedAt = now
        });
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>Clears an unrecorded step's ratification so it can be re-ratified.</summary>
    public static void Revoke(LabProject project, string moduleId, DateTimeOffset now)
    {
        if (project.StepRatifications.RemoveAll(item => item.ModuleId == moduleId) > 0)
            project.UpdatedAt = now;
    }

    /// <summary>Gate check enforced by StepGates before recording any build or test step.</summary>
    public static IReadOnlyList<string> Gate(LabProject project, string moduleId)
    {
        if (!AppliesToStep(moduleId) || !IsRequired(project))
            return [];
        if (Current(project, moduleId) is not null)
            return [];
        return ["Witnessed ratification is required before recording this step. Enter distinct Operator and Witness names, check the witness attestation, and click Ratify step."];
    }

    /// <summary>One-line human summary for reports and journal entries.</summary>
    public static string Describe(StepRatification r) =>
        (r.SoloDrill ? "[Solo lab drill — no separation of duties] " : "")
        + "Ratified by " + r.WitnessName + " (" + LabCeremony.RoleLabel(r.WitnessRole) + ") for operator " + r.OperatorName
        + " at " + r.RatifiedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture) + " UTC"
        + (r.Note is { Length: > 0 } note ? " — " + note : "");
}
