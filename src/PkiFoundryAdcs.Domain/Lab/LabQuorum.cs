namespace PkiFoundryAdcs.Domain;

/// <summary>A starting roster for a witnessed ceremony: the roles to fill, the quorum, and whether an auditor attends key steps.</summary>
public sealed record CharterPreset(string Id, string Label, string Summary, IReadOnlyList<string> Roles, int Quorum, bool AuditorAtKeySteps);

/// <summary>
/// The charter's attendance quorum (ADR 031): how many participants must be present to seal a step, break a seal, or
/// close the ceremony, and which roles must be among them. Each person has one role, fixed on the charter. Present
/// people sign, or confirm, each entry, so the seal log shows who was in the room for every step.
///
/// A solo drill's charter has no quorum. Without one, the operator and one witness seal a step, and everyone attests
/// the close.
/// </summary>
public static class LabQuorum
{
    public const string PresetLab = "lab";
    public const string PresetStandard = "standard";
    public const string PresetHardened = "hardened";

    public static readonly IReadOnlyList<CharterPreset> Presets =
    [
        new(PresetLab, "Lab (2 people)", "An operator and a witness. Both are present for every step.",
            [LabCeremony.RoleOperator, LabCeremony.RoleWitness], 2, false),
        new(PresetStandard, "Standard (3 people)", "An operator, a witness and a security officer. Any two are present, always including the operator and someone independent.",
            [LabCeremony.RoleOperator, LabCeremony.RoleWitness, LabCeremony.RoleSecurityOfficer], 2, false),
        new(PresetHardened, "Hardened (5 people)", "An operator, a witness, an auditor, a security officer and a custodian. Any three are present, always including the operator and someone independent, and the auditor attends key generation, key signing and the close.",
            [LabCeremony.RoleOperator, LabCeremony.RoleWitness, LabCeremony.RoleAuditor, LabCeremony.RoleSecurityOfficer, LabCeremony.RoleCustodian], 3, true)
    ];

    /// <summary>Roles independent of the operator: one of them witnesses each step.</summary>
    public static readonly IReadOnlyList<string> IndependentRoles =
    [
        LabCeremony.RoleWitness,
        LabCeremony.RoleAuditor,
        LabCeremony.RoleSecurityOfficer
    ];

    public static CharterPreset? Preset(string? id) => Presets.FirstOrDefault(item => item.Id == id);

    /// <summary>A simple majority of the roster, and never fewer than two: 2 of 2 or 3, 3 of 4 or 5.</summary>
    public static int DefaultQuorum(int participants) =>
        participants <= 2 ? 2 : Math.Max(2, participants / 2 + 1);

    /// <summary>True when the charter sets an attendance quorum.</summary>
    public static bool IsSet(LabProject project) => project.Charter?.Quorum is not null;

    /// <summary>How many must be present: the charter's quorum, or one in a solo lab drill.</summary>
    public static int Needed(LabProject project) =>
        project.AllowSoloRatificationDrill ? 1 : project.Charter?.Quorum ?? 2;

    /// <summary>The roster's spelling of a name, or null when the person is not on the roster.</summary>
    public static CeremonyPerson? Person(LabProject project, string? name) =>
        project.Participants.FirstOrDefault(person => string.Equals(person.Name, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsIndependent(string? role) => role is not null && IndependentRoles.Contains(role);

    /// <summary>Steps that create or use a CA key: they take a key ceremony sheet.</summary>
    public static bool IsKeyStep(string moduleId) => LabCeremony.KindFor(moduleId) is not null;

    /// <summary>How many custodians a step needs: its sheet's M in an M-of-N quorum, otherwise none.</summary>
    public static int CustodiansNeeded(LabProject project, string moduleId) =>
        LabCeremony.For(project, moduleId) is { ProtectionMode: LabCeremony.ModeQuorum, QuorumRequired: { } m } ? m : 0;

    /// <summary>The custodians a quorum key ceremony needs on its roster: the largest M on its sheets, and at least two.</summary>
    public static int CustodiansOnRoster(LabProject project)
    {
        if (!string.Equals(LabCeremony.DesignMode(DesignAnswers.Latest(project.Answers)), LabCeremony.ModeQuorum, StringComparison.OrdinalIgnoreCase))
            return 0;
        var largest = project.Ceremonies
            .Where(item => item.ProtectionMode == LabCeremony.ModeQuorum)
            .Select(item => item.QuorumRequired ?? 0)
            .DefaultIfEmpty(0)
            .Max();
        return Math.Max(2, largest);
    }

    /// <summary>What the charter's quorum and roster still need. Nothing when the charter sets no quorum.</summary>
    public static IReadOnlyList<string> CharterProblems(LabProject project)
    {
        if (!IsSet(project) || project.AllowSoloRatificationDrill)
            return [];
        var errors = new List<string>();
        var people = project.Participants;
        var quorum = project.Charter!.Quorum!.Value;
        if (quorum < 2)
            errors.Add("The quorum is at least two people.");
        if (people.Count >= 2 && quorum > people.Count)
            errors.Add("The quorum is " + quorum + ", but the roster names only " + people.Count + ".");
        if (!people.Any(person => person.Role == LabCeremony.RoleOperator))
            errors.Add("Name an Operator on the roster: the operator runs each step.");
        if (!people.Any(person => IsIndependent(person.Role)))
            errors.Add("Name a Witness, Auditor or Security officer on the roster: someone independent of the operator witnesses each step.");
        if (project.Charter.AuditorAtKeySteps && !people.Any(person => person.Role == LabCeremony.RoleAuditor))
            errors.Add("The charter says an auditor attends the key steps: name an Auditor on the roster.");
        var custodians = CustodiansOnRoster(project);
        var named = people.Count(person => person.Role == LabCeremony.RoleCustodian);
        if (custodians > 0 && named < custodians)
            errors.Add("This is a quorum key ceremony: name at least " + custodians + " Custodians on the roster to hold its key shares. " + named + (named == 1 ? " is" : " are") + " named.");
        return errors;
    }

    /// <summary>
    /// The people present for an entry, in roster order: the ones ticked, plus the operator and the witness, who are
    /// always present. Names not on the roster are left out.
    /// </summary>
    public static List<string> PresentNames(LabProject project, string? operatorName, string? witnessName, IEnumerable<string>? present)
    {
        var wanted = (present ?? []).Append(operatorName ?? "").Append(witnessName ?? "")
            .Select(name => name.Trim())
            .Where(name => name.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return project.Participants.Where(person => wanted.Contains(person.Name)).Select(person => person.Name).ToList();
    }

    /// <summary>
    /// Why these people cannot seal the step, or break its seal, under the charter's quorum. Nothing when the charter
    /// sets no quorum, for the charter itself (everyone signs it), and in a solo lab drill.
    /// </summary>
    public static IReadOnlyList<string> Check(LabProject project, string moduleId, string kind, string? operatorName, string? witnessName, IEnumerable<string>? present)
    {
        if (!IsSet(project) || moduleId == LabSeals.Charter || project.AllowSoloRatificationDrill)
            return [];
        var errors = new List<string>();
        var unknown = (present ?? []).Select(name => name.Trim()).Where(name => name.Length > 0 && Person(project, name) is null).ToList();
        if (unknown.Count > 0)
            errors.Add(string.Join(", ", unknown) + (unknown.Count == 1 ? " is" : " are") + " not on the charter's roster.");
        var op = Person(project, operatorName);
        var wit = Person(project, witnessName);
        if (op is not null && op.Role != LabCeremony.RoleOperator)
            errors.Add(op.Name + " is a " + LabCeremony.RoleLabel(op.Role) + " on the charter. The operator is someone the charter names as an Operator.");
        if (wit is not null && !IsIndependent(wit.Role))
            errors.Add(wit.Name + " is a" + (wit.Role == LabCeremony.RoleOperator ? "n " : " ") + LabCeremony.RoleLabel(wit.Role) + " on the charter. The witness is a Witness, Auditor or Security officer, independent of the operator.");

        var here = PresentNames(project, operatorName, witnessName, present);
        var needed = Needed(project);
        var doing = kind == LabSeals.KindBreak ? "break a seal" : moduleId == LabSeals.Closeout ? "close the ceremony" : "seal a step";
        if (here.Count < needed)
        {
            var absent = project.Participants.Select(person => person.Name).Where(name => !here.Contains(name, StringComparer.OrdinalIgnoreCase)).ToList();
            errors.Add(kind == LabSeals.KindBreak
                ? "The charter needs " + needed + " of the " + project.Participants.Count + " participants to agree to break a seal. "
                    + here.Count + " agree" + (here.Count == 1 ? "s" : "") + (absent.Count > 0 ? "; not agreeing or not here: " + string.Join(", ", absent) : "") + "."
                : "The charter needs " + needed + " of the " + project.Participants.Count + " participants present to " + doing + ". "
                    + here.Count + (here.Count == 1 ? " is" : " are") + " marked present" + (absent.Count > 0 ? "; not here: " + string.Join(", ", absent) : "") + ".");
        }

        if (kind == LabSeals.KindSeal)
        {
            var roles = here.Select(name => Person(project, name)!.Role).ToList();
            var keyStep = IsKeyStep(moduleId) || moduleId == LabSeals.Closeout;
            if (keyStep && project.Charter!.AuditorAtKeySteps && !roles.Contains(LabCeremony.RoleAuditor))
                errors.Add("The charter says an auditor attends " + (moduleId == LabSeals.Closeout ? "the close" : "key generation and key signing") + ": an Auditor must be present for this step.");
            var custodians = CustodiansNeeded(project, moduleId);
            var custodiansHere = roles.Count(role => role == LabCeremony.RoleCustodian);
            if (custodians > 0 && custodiansHere < custodians)
                errors.Add("This step's key ceremony is " + custodians + "-of-N: " + custodians + " Custodians must be present. " + custodiansHere + (custodiansHere == 1 ? " is" : " are") + ".");
        }

        return errors;
    }

    /// <summary>Sets the charter's quorum and auditor rule from a preset. The roster's roles are set where it is edited.</summary>
    public static void ApplyPreset(LabProject project, string presetId, DateTimeOffset now)
    {
        if (Preset(presetId) is not { } preset)
            return;
        project.Charter ??= new CeremonyCharter { SavedAt = now };
        project.Charter.Quorum = Math.Min(preset.Quorum, Math.Max(2, project.Participants.Count));
        project.Charter.AuditorAtKeySteps = preset.AuditorAtKeySteps;
        project.Charter.Preset = preset.Id;
        project.UpdatedAt = now;
    }

    /// <summary>One line for the report: the quorum and its rules.</summary>
    public static string Describe(LabProject project)
    {
        if (!IsSet(project))
            return "Quorum: none set. The operator and one witness seal each step, and every participant attests the close.";
        var charter = project.Charter!;
        var preset = Preset(charter.Preset);
        return "Quorum: " + Needed(project) + " of " + project.Participants.Count + " present to seal a step, break a seal or close the ceremony, always including an Operator and a Witness, Auditor or Security officer"
            + (charter.AuditorAtKeySteps ? "; an Auditor attends key generation, key signing and the close" : "")
            + (CustodiansOnRoster(project) > 0 ? "; a quorum key step needs its M custodians" : "")
            + (preset is null ? "" : " (" + preset.Label + " preset)")
            + ".";
    }
}
