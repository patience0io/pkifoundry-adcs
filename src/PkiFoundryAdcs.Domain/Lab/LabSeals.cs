using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PkiFoundryAdcs.Domain;

/// <summary>
/// The witnessed ceremony's charter: what the ceremony is for, where and when it runs, and which participants agreed
/// to it. The participants and their roles are the project's roster. Never holds passwords or secret components.
/// </summary>
public sealed class CeremonyCharter
{
    public string? Purpose { get; set; }

    public string? Location { get; set; }

    /// <summary>The planned start, as the operator typed it.</summary>
    public string? PlannedStart { get; set; }

    /// <summary>
    /// True when every participant signs seals with their own password-protected key (LabSigning). The charter seal
    /// records each key's certificate thumbprint.
    /// </summary>
    public bool RequireSigningKeys { get; set; }

    /// <summary>
    /// How many participants must be present to seal a step, break a seal, or close the ceremony (LabQuorum). Null for
    /// a charter saved before the quorum existed, which keeps the earlier rules.
    /// </summary>
    public int? Quorum { get; set; }

    /// <summary>True when an auditor must be present for key generation, key signing, and the close.</summary>
    public bool AuditorAtKeySteps { get; set; }

    /// <summary>The preset the roster started from (lab, standard or hardened), or null.</summary>
    public string? Preset { get; set; }

    /// <summary>The names of the participants who agreed to the charter and their role in it.</summary>
    public List<string> AgreedBy { get; set; } = [];

    public DateTimeOffset SavedAt { get; set; }
}

/// <summary>
/// The ceremony's closeout: what the operator confirmed was put away, when it ended, any exceptions, and which
/// participants attested to the close. Never holds passwords or secret components.
/// </summary>
public sealed class CeremonyCloseout
{
    public List<string> CompletedChecks { get; set; } = [];

    /// <summary>The end, as the operator typed it.</summary>
    public string? Ended { get; set; }

    /// <summary>Why a step was not sealed, or anything else that did not go to plan.</summary>
    public string? Exceptions { get; set; }

    public List<string> AttestedBy { get; set; } = [];

    public DateTimeOffset SavedAt { get; set; }

    /// <summary>How many notes the lab had when the closeout was sealed. Null until then.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? NotesCount { get; set; }

    /// <summary>The SHA-256 of those notes (LabNotes).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? NotesSha256 { get; set; }
}

/// <summary>
/// One entry in the ceremony's seal log: a step witnessed and sealed, or a seal broken. Entries are only appended.
/// Each entry's SHA-256 covers its own fields and the previous entry's hash, so the log is a hash chain, and each seal
/// also carries a hash of the step's recorded content. The chain is tamper-evident: it shows an edit made outside
/// Foundry. When the charter turns on signing keys, each entry is also signed by the people it needs (LabSigning);
/// otherwise the printed closeout, with its final hash signed by the participants, is what pins it.
/// </summary>
public sealed class StepSeal
{
    public int Number { get; set; }

    /// <summary>seal or break.</summary>
    public required string Kind { get; set; }

    public required string ModuleId { get; set; }

    public string OperatorName { get; set; } = "";

    public string WitnessName { get; set; } = "";

    public string WitnessRole { get; set; } = LabCeremony.RoleWitness;

    /// <summary>For a break: every participant who agreed to it.</summary>
    public List<string> AgreedBy { get; set; } = [];

    /// <summary>
    /// For a seal under the charter's quorum: everyone present, in roster order. They all sign or confirm it. Empty for a
    /// charter seal (everyone signs it) and for seals made before the quorum existed.
    /// </summary>
    public List<string> Present { get; set; } = [];

    /// <summary>For a break: why the seal was broken.</summary>
    public string? Reason { get; set; }

    /// <summary>For a break: the steps it reopened.</summary>
    public List<string> Reopened { get; set; } = [];

    public bool SoloDrill { get; set; }

    public DateTimeOffset At { get; set; }

    /// <summary>For a charter seal of a signing ceremony: each participant's name and certificate thumbprint, as Name|THUMBPRINT.</summary>
    public List<string> Keys { get; set; } = [];

    /// <summary>The SHA-256 of what the step recorded. For a break, of the sealed content it broke.</summary>
    public string ContentSha256 { get; set; } = "";

    public string PreviousSha256 { get; set; } = "";

    public string Sha256 { get; set; } = "";

    /// <summary>The participants' signatures over this entry (LabSigning). Not part of its hash: they sign it.</summary>
    public List<SealSignature> Signatures { get; set; } = [];
}

/// <summary>What a seal undoes when its participants do not all sign: the project as it was before the step was witnessed.</summary>
public sealed record SealCheckpoint(int Progress, int Seals, List<StepRatification> Ratifications, DateTimeOffset UpdatedAt);

/// <summary>The result of checking the seal log's hash chain and each sealed step's content.</summary>
public sealed record SealVerification(bool Ok, string Summary, int? FirstBad, string HeadSha256);

/// <summary>One line of the closeout readiness list: something Foundry checks from the project.</summary>
public sealed record CloseoutCheck(string Id, string Text, bool Ok, string Detail);

/// <summary>
/// Witnessed ceremony seals (ADR 031). On when the design uses a witnessed, dual-control, split-knowledge or quorum key
/// ceremony. The Ceremony charter step comes first and every later step waits for it. Recording a step then seals it:
/// the step's page turns read-only, and a design change that would reopen a sealed step is refused. Changing a sealed
/// step means breaking its seal, which needs a reason and the agreement of an operator and a different witness, and
/// reopens the step and every recorded step that depends on it. The Close the ceremony step concludes it.
/// </summary>
public static class LabSeals
{
    public const string Charter = "lab-ceremony-charter";
    public const string Closeout = "lab-ceremony-closeout";

    public const string KindSeal = "seal";
    public const string KindBreak = "break";

    public const string BrokenReasonPrefix = "Seal broken: ";

    public const int MinBreakReason = 15;
    public const int MaxBreakReason = 400;

    private static readonly string Genesis = new('0', 64);

    /// <summary>The scope answer (LabRatification.Question) of a ceremony that witnesses only its key steps.</summary>
    public const string KeySteps = "key-steps";

    /// <summary>
    /// True when the ceremony covers only the key steps: the charter, creating the root key, signing with it, the key
    /// backup and the closeout. Labs from before this choice, and labs that chose it, witness every step.
    /// </summary>
    public static bool KeyStepsOnly(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(LabRatification.Question, out var scope) && scope == KeySteps;

    public static bool IsKeyStep(string moduleId) => moduleId is Charter or Closeout || LabCeremony.KindFor(moduleId) is not null;

    /// <summary>
    /// Steps outside the ceremony: the lab boundary, which is acknowledged before it starts, and in a key-steps
    /// ceremony every step that does not create, use or copy a CA key. They are recorded as in any lab.
    /// </summary>
    public static bool Exempt(IReadOnlyDictionary<string, string> answers, string moduleId) =>
        moduleId is "lab-boundary" || (KeyStepsOnly(answers) && !IsKeyStep(moduleId));

    public static bool Exempt(LabProject project, string moduleId) => Exempt(DesignAnswers.Latest(project.Answers), moduleId);

    /// <summary>True when recording this step means witnessing and sealing it.</summary>
    public static bool Covers(LabProject? project, string moduleId) =>
        project is not null && IsOn(project) && !Exempt(project, moduleId);

    /// <summary>True when the design runs a multi-person key ceremony, unless witnessed ratification was turned off.</summary>
    public static bool IsOn(IReadOnlyDictionary<string, string> answers)
    {
        if (!LabDesigner.Has(LabDesigner.KeyCeremony, answers))
            return false;
        if (answers.TryGetValue(LabRatification.Question, out var explicitValue)
            && string.Equals(explicitValue, "no", StringComparison.OrdinalIgnoreCase))
            return false;
        return !string.Equals(LabCeremony.DesignMode(answers), LabCeremony.ModeSingleOperator, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsOn(LabProject? project) =>
        project is not null && IsOn(DesignAnswers.Latest(project.Answers));

    /// <summary>The seal now in force on a step: it is recorded and sealed after its latest record. Null otherwise.</summary>
    public static StepSeal? Current(LabProject project, string moduleId)
    {
        var latest = JourneyPlanner.LatestProgress(project, moduleId);
        if (latest is not { Mark: ModuleMark.Satisfied })
            return null;
        var seal = project.Seals.LastOrDefault(item => item.ModuleId == moduleId);
        return seal is { Kind: KindSeal } && seal.At >= latest.At ? seal : null;
    }

    public static bool IsSealed(LabProject project, string moduleId) => Current(project, moduleId) is not null;

    /// <summary>True once the Close the ceremony step is sealed: every step the ceremony covers is then read-only.</summary>
    public static bool Concluded(LabProject project) => IsOn(project) && IsSealed(project, Closeout);

    /// <summary>The latest break of a step that has not been sealed again, or null.</summary>
    public static StepSeal? OpenBreak(LabProject project, string moduleId)
    {
        var last = project.Seals.LastOrDefault(item => item.ModuleId == moduleId || item.Reopened.Contains(moduleId, StringComparer.Ordinal));
        if (last is not { Kind: KindBreak })
            return null;
        return IsSealed(project, moduleId) ? null : last;
    }

    /// <summary>Why a step cannot be recorded in a ceremony now, or nothing. JourneyPlanner checks it through StepGates.</summary>
    public static IReadOnlyList<string> Gate(LabProject project, string moduleId)
    {
        if (!Covers(project, moduleId))
            return [];
        var errors = OrderGate(project, moduleId).ToList();
        if (LabRatification.Current(project, moduleId) is not { } ratification)
        {
            if (!LabRatification.AppliesToStep(moduleId) || !LabRatification.IsRequired(project))
                errors.Add("This is a witnessed ceremony: the operator and an independent witness from the charter witness this step before it is sealed.");
        }
        else if (project.Participants.Count > 0)
        {
            foreach (var name in new[] { ratification.OperatorName, ratification.WitnessName })
            {
                if (!project.Participants.Any(person => string.Equals(person.Name, name, StringComparison.OrdinalIgnoreCase)))
                    errors.Add(name + " is not a participant in the ceremony charter. Choose the operator and witness from the charter.");
            }

            errors.AddRange(LabQuorum.Check(project, moduleId, KindSeal, ratification.OperatorName, ratification.WitnessName, ratification.Present));
        }

        return errors.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// The ceremony's order, before anyone witnesses the step: the charter comes first, and nothing is recorded after the
    /// ceremony concludes. The Witness and seal dialog checks it with the step's own gate before it asks for a witness.
    /// </summary>
    public static IReadOnlyList<string> OrderGate(LabProject project, string moduleId)
    {
        if (!Covers(project, moduleId))
            return [];
        var errors = new List<string>();
        if (Concluded(project) && moduleId != Closeout)
            errors.Add("The ceremony is concluded. Break the seal on Close the ceremony before you record anything else.");
        if (moduleId == Charter)
            errors.AddRange(CharterMissing(project));
        else if (!IsSealed(project, Charter))
            errors.Add("Seal the Ceremony charter first: it names the participants and opens the ceremony.");
        return errors;
    }

    /// <summary>What must be true before a step is witnessed: its own checks and the ceremony's order. Not the witness.</summary>
    public static IReadOnlyList<string> ReadyToWitness(JourneyCatalog catalog, LabProject project, string moduleId)
    {
        var errors = StepGates.Check(project, moduleId, witness: false).ToList();
        if (moduleId == Closeout)
            errors.AddRange(CloseoutMissing(catalog, project));
        var planned = JourneyPlanner.Plan(catalog, project).FirstOrDefault(item => item.Module.Id == moduleId);
        if (planned is null)
            errors.Insert(0, "That step is not part of this journey.");
        else if (planned.Availability == ModuleAvailability.Waiting)
            errors.Insert(0, "That step is waiting on " + JourneyPlanner.WaitingTitles(catalog, DesignAnswers.Latest(project.Answers), planned.WaitingOn) + ".");
        else if (planned.Availability == ModuleAvailability.Recorded)
            errors.Insert(0, "That step is already recorded.");
        return errors.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>What the charter still needs before it can be sealed.</summary>
    public static IReadOnlyList<string> CharterMissing(LabProject project)
    {
        var errors = new List<string>();
        var people = project.Participants;
        if (people.Count < 2 && !(project.AllowSoloRatificationDrill && people.Count == 1))
            errors.Add("Name at least two participants: an operator and an independent witness. To practice alone, turn on Solo lab drill.");
        if (project.Charter is not { } charter || string.IsNullOrWhiteSpace(charter.Purpose))
        {
            errors.Add("Write what the ceremony is for in the charter.");
            return errors;
        }

        var missing = people
            .Where(person => !charter.AgreedBy.Contains(person.Name, StringComparer.OrdinalIgnoreCase))
            .Select(person => person.Name)
            .ToList();
        if (missing.Count > 0)
            errors.Add("Every participant agrees to the charter before it is sealed. Not yet: " + string.Join(", ", missing) + ".");
        if (charter.RequireSigningKeys)
        {
            var unkeyed = people.Where(person => LabSigning.Thumbprint(person.SigningCertificate) is null).Select(person => person.Name).ToList();
            if (unkeyed.Count > 0)
                errors.Add("Every participant creates a signing key before the charter is sealed. Not yet: " + string.Join(", ", unkeyed) + ".");
            // A key that does not meet the profile, or has expired, cannot sign the charter.
            var stale = people
                .Where(person => LabSigning.Thumbprint(person.SigningCertificate) is not null && LabSigning.CertificateProblem(person.SigningCertificate) is not null)
                .Select(person => person.Name)
                .ToList();
            if (stale.Count > 0)
                errors.Add("Replace these keys, which do not meet the ceremony key profile: " + string.Join(", ", stale) + ".");
        }

        errors.AddRange(LabQuorum.CharterProblems(project));
        return errors;
    }

    /// <summary>Saves the charter's text and agreements. The roster is saved on its own card.</summary>
    public static IReadOnlyList<string> SaveCharter(
        LabProject project,
        string? purpose,
        string? location,
        string? plannedStart,
        IEnumerable<string> agreedBy,
        DateTimeOffset now,
        bool requireSigningKeys = false,
        int? quorum = null,
        bool auditorAtKeySteps = false,
        string? preset = null)
    {
        var errors = new List<string>();
        string? Clean(string? text, string what, int max)
        {
            var trimmed = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
            if (trimmed is { } value && value.Length > max)
                errors.Add(what + " must be " + max + " characters or fewer.");
            if (trimmed is not null && LabCeremony.LooksLikeSecretMaterial(trimmed))
                errors.Add(what + " cannot contain passwords, secrets, or private key material.");
            return trimmed;
        }

        var cleanPurpose = Clean(purpose, "The purpose", 600);
        var cleanLocation = Clean(location, "The location", 200);
        var cleanStart = Clean(plannedStart, "The planned start", 60);
        if (quorum is < 1 or > 15)
            errors.Add("The quorum is between 2 and 15 people.");
        if (errors.Count > 0)
            return errors;

        var agreed = agreedBy
            .Select(name => name.Trim())
            .Where(name => project.Participants.Any(person => string.Equals(person.Name, name, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        project.Charter = new CeremonyCharter
        {
            Purpose = cleanPurpose,
            Location = cleanLocation,
            PlannedStart = cleanStart,
            AgreedBy = agreed,
            RequireSigningKeys = requireSigningKeys,
            Quorum = quorum,
            AuditorAtKeySteps = quorum is not null && auditorAtKeySteps,
            Preset = quorum is not null ? LabQuorum.Preset(preset)?.Id : null,
            SavedAt = now
        };
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>Appends a seal for a step just recorded. JourneyPlanner.Record calls it in a ceremony.</summary>
    public static StepSeal Seal(LabProject project, string moduleId, DateTimeOffset now)
    {
        var ratification = LabRatification.Current(project, moduleId);
        // Notes are outside every other seal. The closeout seals the thread as it stands.
        if (moduleId == Closeout)
            LabNotes.FixThread(project);
        var seal = new StepSeal
        {
            Number = project.Seals.Count + 1,
            Kind = KindSeal,
            ModuleId = moduleId,
            OperatorName = ratification?.OperatorName ?? "",
            WitnessName = ratification?.WitnessName ?? "",
            WitnessRole = ratification?.WitnessRole ?? LabCeremony.RoleWitness,
            SoloDrill = ratification?.SoloDrill ?? false,
            Present = moduleId == Charter ? [] : ratification?.Present.ToList() ?? [],
            At = now,
            ContentSha256 = ContentDigest(project, moduleId),
            PreviousSha256 = project.Seals.LastOrDefault()?.Sha256 ?? Genesis
        };
        // A signing ceremony's charter seal fixes each participant's key: every later signature is checked against it.
        if (moduleId == Charter && project.Charter?.RequireSigningKeys == true)
        {
            seal.Keys = project.Participants
                .Select(person => (person.Name, Thumbprint: LabSigning.Thumbprint(person.SigningCertificate)))
                .Where(item => item.Thumbprint is not null)
                .Select(item => item.Name + "|" + item.Thumbprint)
                .ToList();
        }

        seal.Sha256 = EntryDigest(seal);
        project.Seals.Add(seal);
        project.UpdatedAt = now;
        return seal;
    }

    /// <summary>Where the project stood before a step was witnessed, so an unsigned seal can be undone.</summary>
    public static SealCheckpoint Checkpoint(LabProject project) =>
        new(project.ModuleProgress.Count, project.Seals.Count, project.StepRatifications.ToList(), project.UpdatedAt);

    /// <summary>Undoes everything after the checkpoint: the witness, the record, and the seal.</summary>
    public static void Restore(LabProject project, SealCheckpoint checkpoint)
    {
        if (project.ModuleProgress.Count > checkpoint.Progress)
            project.ModuleProgress.RemoveRange(checkpoint.Progress, project.ModuleProgress.Count - checkpoint.Progress);
        if (project.Seals.Count > checkpoint.Seals)
            project.Seals.RemoveRange(checkpoint.Seals, project.Seals.Count - checkpoint.Seals);
        project.StepRatifications = checkpoint.Ratifications.ToList();
        project.UpdatedAt = checkpoint.UpdatedAt;
    }

    /// <summary>
    /// Witnesses a step and records it, which seals it, without saving. In a signing ceremony the participants sign the
    /// new seal next (LabSigning.Missing); when they do not, Restore undoes it. Returns the seal, or what is wrong, in
    /// which case nothing changed.
    /// </summary>
    public static (StepSeal? Seal, SealCheckpoint Checkpoint, IReadOnlyList<string> Errors) PrepareSeal(
        JourneyCatalog catalog,
        LabProject project,
        string moduleId,
        string? operatorName,
        string? witnessName,
        string? witnessRole,
        bool witnessConfirmed,
        string? witnessNote,
        string? recordNote,
        DateTimeOffset now,
        IEnumerable<string>? present = null)
    {
        var checkpoint = Checkpoint(project);
        if (!Covers(project, moduleId))
            return (null, checkpoint, ["This step is not part of a witnessed ceremony, so it is recorded without a seal."]);
        var errors = ReadyToWitness(catalog, project, moduleId);
        if (errors.Count > 0)
            return (null, checkpoint, errors);
        var presentList = present?.ToList();
        errors = LabQuorum.Check(project, moduleId, KindSeal, operatorName, witnessName, presentList);
        if (errors.Count > 0)
            return (null, checkpoint, errors);
        errors = LabRatification.Ratify(project, moduleId, operatorName, witnessName, witnessRole, witnessConfirmed, witnessNote, now, present: presentList);
        if (errors.Count == 0)
            errors = JourneyPlanner.Record(catalog, project, moduleId, now, recordNote);
        var seal = errors.Count == 0 && project.Seals.Count > checkpoint.Seals ? Current(project, moduleId) : null;
        if (errors.Count == 0 && seal is null)
            errors = ["The step was not sealed."];
        if (errors.Count > 0)
        {
            Restore(project, checkpoint);
            return (null, checkpoint, errors);
        }

        return (seal, checkpoint, []);
    }

    /// <summary>The steps a break of this step reopens: the step and every recorded step that depends on it.</summary>
    public static IReadOnlyList<string> BreakReopens(JourneyCatalog catalog, LabProject project, string moduleId)
    {
        var recorded = JourneyPlanner.RecordedIds(project);
        var ids = new List<string> { moduleId };
        if (moduleId is not (Charter or Closeout))
        {
            var dependents = JourneyPlanner.Dependents(catalog, moduleId);
            ids.AddRange(JourneyPlanner.LabStepOrder.Where(id => dependents.Contains(id) && recorded.Contains(id)));
            ids.AddRange(dependents.Where(id => recorded.Contains(id) && !ids.Contains(id)).OrderBy(id => id, StringComparer.Ordinal));
        }

        // A concluded ceremony reopens its closeout too: it no longer describes the lab.
        if (moduleId != Closeout && IsSealed(project, Closeout))
            ids.Add(Closeout);
        return ids.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Breaks the seal on a step. The reason and the agreement of an operator and a different witness from the charter
    /// are required. The step and its recorded dependents reopen, with the reason. Returns what is wrong, or nothing.
    /// </summary>
    public static IReadOnlyList<string> Break(
        JourneyCatalog catalog,
        LabProject project,
        string moduleId,
        string? reason,
        string? operatorName,
        string? witnessName,
        IEnumerable<string> agreedBy,
        DateTimeOffset now,
        SealSigner? signer = null)
    {
        var (entry, errors) = PrepareBreak(catalog, project, moduleId, reason, operatorName, witnessName, agreedBy, now);
        if (entry is null)
            return errors;
        if (signer is not null)
        {
            var signing = LabSigning.Sign(project, entry, signer);
            if (signing.Count > 0)
                return signing;
        }

        return CommitBreak(project, entry, now);
    }

    /// <summary>
    /// Checks a break and writes its seal log entry without adding it, so the participants who agree can sign it first.
    /// Returns the entry, or what is wrong.
    /// </summary>
    public static (StepSeal? Entry, IReadOnlyList<string> Errors) PrepareBreak(
        JourneyCatalog catalog,
        LabProject project,
        string moduleId,
        string? reason,
        string? operatorName,
        string? witnessName,
        IEnumerable<string> agreedBy,
        DateTimeOffset now)
    {
        var errors = new List<string>();
        var seal = Current(project, moduleId);
        if (seal is null)
            errors.Add("That step is not sealed.");
        var why = (reason ?? "").Trim();
        if (why.Length < MinBreakReason)
            errors.Add("Write why the seal is broken, in at least " + MinBreakReason + " characters. The reason stays in the seal log and the report.");
        if (why.Length > MaxBreakReason)
            errors.Add("The reason must be " + MaxBreakReason + " characters or fewer.");
        var op = (operatorName ?? "").Trim();
        var wit = (witnessName ?? "").Trim();
        if (op.Length == 0 || wit.Length == 0)
            errors.Add("Choose the operator and the witness who agree to break the seal.");
        var solo = project.AllowSoloRatificationDrill;
        if (op.Length > 0 && string.Equals(op, wit, StringComparison.OrdinalIgnoreCase) && !solo)
            errors.Add("The witness must be a different person from the operator.");
        foreach (var name in new[] { op, wit }.Where(name => name.Length > 0))
        {
            if (!project.Participants.Any(person => string.Equals(person.Name, name, StringComparison.OrdinalIgnoreCase)))
                errors.Add(name + " is not a participant in the ceremony charter.");
        }

        if (LabCeremony.LooksLikeSecretMaterial(why))
            errors.Add("The reason cannot contain passwords, secrets, or private key material.");
        if (errors.Count > 0)
            return (null, errors.Distinct(StringComparer.Ordinal).ToList());

        var agreed = new[] { op, wit }
            .Concat(agreedBy.Select(name => name.Trim()))
            .Where(name => project.Participants.Any(person => string.Equals(person.Name, name, StringComparison.OrdinalIgnoreCase)))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (LabQuorum.IsSet(project))
        {
            var quorum = LabQuorum.Check(project, moduleId, KindBreak, op, wit, agreed);
            if (quorum.Count > 0)
                return (null, quorum);
            agreed = LabQuorum.PresentNames(project, op, wit, agreed);
        }

        var needed = BreakAgreementsNeeded(project);
        if (agreed.Count < needed)
            return (null, ["This ceremony needs " + needed + " participants to agree to break a seal. " + agreed.Count + " agreed."]);
        var reopens = BreakReopens(catalog, project, moduleId);
        var entry = new StepSeal
        {
            Number = project.Seals.Count + 1,
            Kind = KindBreak,
            ModuleId = moduleId,
            OperatorName = op,
            WitnessName = wit,
            AgreedBy = agreed,
            Reason = why,
            Reopened = reopens.ToList(),
            SoloDrill = string.Equals(op, wit, StringComparison.OrdinalIgnoreCase),
            At = now,
            ContentSha256 = seal!.ContentSha256,
            PreviousSha256 = project.Seals.LastOrDefault()?.Sha256 ?? Genesis
        };
        entry.Sha256 = EntryDigest(entry);
        return (entry, []);
    }

    /// <summary>
    /// Adds a prepared break to the seal log and reopens its steps. In a signing ceremony everyone who agreed has signed
    /// it first. Refused when the log moved on since the break was prepared.
    /// </summary>
    public static IReadOnlyList<string> CommitBreak(LabProject project, StepSeal entry, DateTimeOffset now)
    {
        if (entry.Number != project.Seals.Count + 1
            || !string.Equals(entry.PreviousSha256, project.Seals.LastOrDefault()?.Sha256 ?? Genesis, StringComparison.OrdinalIgnoreCase)
            || Current(project, entry.ModuleId) is null)
            return ["The seal log changed while the break was prepared. Start the break again."];
        var unsigned = LabSigning.Missing(project, entry);
        if (unsigned.Count > 0)
            return ["Everyone who agrees signs the break with their key. Not yet: " + string.Join(", ", unsigned) + "."];
        project.Seals.Add(entry);
        JourneyPlanner.Reopen(project, entry.Reopened, BrokenReasonPrefix + entry.Reason, now);
        foreach (var id in entry.Reopened)
            LabRatification.Revoke(project, id, now);
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>How many participants agree to break a seal: the charter's quorum, or one in a solo lab drill.</summary>
    public static int BreakAgreementsNeeded(LabProject project) => LabQuorum.Needed(project);

    /// <summary>
    /// Applies answer changes in a ceremony. When they would reopen a sealed step, every change is undone and the sealed
    /// steps are returned: their seals must be broken first. Otherwise the reopened steps are returned as usual.
    /// </summary>
    public static (IReadOnlyList<string> Reopened, IReadOnlyList<string> BlockedBySeal) ReopenForChangedAnswers(
        JourneyCatalog catalog,
        LabProject project,
        IReadOnlyList<Answer> before,
        DateTimeOffset now)
    {
        if (!IsOn(project) && !IsOn(DesignAnswers.Latest(before)))
            return (JourneyPlanner.ReopenForChangedAnswers(catalog, project, before, now), []);

        var sealedBefore = JourneyPlanner.RecordedIds(project).Where(id => IsSealed(project, id)).ToList();
        var progressCount = project.ModuleProgress.Count;
        var reopened = JourneyPlanner.ReopenForChangedAnswers(catalog, project, before, now);
        var blocked = reopened.Where(sealedBefore.Contains).Distinct(StringComparer.Ordinal).ToList();
        // The charter says which steps are witnessed, so its scope holds while it is sealed.
        var (old, current) = (DesignAnswers.Latest(before), DesignAnswers.Latest(project.Answers));
        if (IsSealed(project, Charter) && !blocked.Contains(Charter) && (IsOn(old) != IsOn(current) || KeyStepsOnly(old) != KeyStepsOnly(current)))
            blocked.Insert(0, Charter);
        if (blocked.Count == 0)
            return (reopened, []);

        project.ModuleProgress.RemoveRange(progressCount, project.ModuleProgress.Count - progressCount);
        project.Answers = before.ToList();
        return ([], blocked);
    }

    /// <summary>Checks every entry's hash and link, and that each sealed step still holds what was sealed.</summary>
    public static SealVerification Verify(LabProject project)
    {
        var previous = Genesis;
        var keysInForce = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var signatures = 0;
        var names = project.Participants.Select(person => person.Name).ToList();
        for (var index = 0; index < project.Seals.Count; index++)
        {
            var entry = project.Seals[index];
            if (entry.Number != index + 1)
                return new(false, "Seal log entry " + (index + 1) + " is numbered " + entry.Number + ": an entry was removed or reordered.", index + 1, previous);
            if (!string.Equals(entry.PreviousSha256, previous, StringComparison.OrdinalIgnoreCase))
                return new(false, "Seal #" + entry.Number + " does not follow seal #" + index + ": the chain was changed outside Foundry.", entry.Number, previous);
            if (!string.Equals(EntryDigest(entry), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                return new(false, "Seal #" + entry.Number + " was edited after it was written: its hash does not match.", entry.Number, previous);
            var charterSeal = entry is { ModuleId: Charter, Kind: KindSeal };
            var keys = charterSeal ? LabSigning.Parse(entry.Keys) : keysInForce;
            if (LabSigning.Check(entry, keys, names) is { } unsigned)
                return new(false, unsigned + " A signature was removed or changed outside Foundry.", entry.Number, previous);
            if (keys.Count > 0)
                signatures += entry.Signatures.Count;
            if (charterSeal)
                keysInForce = keys;
            previous = entry.Sha256;
        }

        foreach (var id in project.Seals.Select(item => item.ModuleId).Distinct(StringComparer.Ordinal))
        {
            if (Current(project, id) is { } seal && !string.Equals(ContentDigest(project, id), seal.ContentSha256, StringComparison.OrdinalIgnoreCase))
                return new(false, "What " + id + " recorded changed after seal #" + seal.Number + ".", seal.Number, previous);
        }

        if (Current(project, Closeout) is { } close && LabNotes.CloseoutProblem(project) is { } changed)
            return new(false, changed, close.Number, previous);

        var summary = project.Seals.Count == 0
            ? "No seals yet."
            : project.Seals.Count + " seal log " + (project.Seals.Count == 1 ? "entry verifies" : "entries verify")
                + (signatures > 0 ? ", with " + signatures + " participant signature" + (signatures == 1 ? "" : "s") : "")
                + ". Final hash " + previous + ".";
        return new(true, summary, null, previous);
    }

    /// <summary>The SHA-256 of a step's recorded state: its record, its witness, its ceremony sheet, and the charter or closeout.</summary>
    public static string ContentDigest(LabProject project, string moduleId)
    {
        var text = new StringBuilder();
        void Line(string key, string? value) => text.Append(key).Append('=').Append(Escape(value)).Append('\n');
        Line("module", moduleId);
        if (JourneyPlanner.LatestProgress(project, moduleId) is { Mark: ModuleMark.Satisfied } progress)
        {
            Line("recorded", Ticks(progress.At));
            Line("note", progress.Note);
            if (progress.Hardened is { } hardened)
                Line("hardened", System.Text.Json.JsonSerializer.Serialize(hardened, JsonSettings.Strict));
            foreach (var hash in progress.ScriptHashes)
                Line("script", hash);
            foreach (var answer in progress.Design.OrderBy(item => item.QuestionId, StringComparer.Ordinal).ThenBy(item => Ticks(item.AnsweredAt), StringComparer.Ordinal))
                Line("answer:" + answer.QuestionId, answer.Value);
            if (progress.Ratification is { } ratification)
            {
                Line("operator", ratification.OperatorName);
                Line("witness", ratification.WitnessName);
                Line("role", ratification.WitnessRole);
                Line("ratified", Ticks(ratification.RatifiedAt));
                Line("ratification-note", ratification.Note);
            }
        }

        foreach (var ceremony in project.Ceremonies.Where(item => item.ModuleId == moduleId).OrderBy(item => item.Kind, StringComparer.Ordinal))
            Line("ceremony:" + ceremony.Kind, System.Text.Json.JsonSerializer.Serialize(ceremony));

        if (moduleId == Charter)
        {
            foreach (var person in project.Participants)
                Line("participant", person.Name + "|" + person.Role + "|" + person.Affiliation + "|" + LabSigning.Thumbprint(person.SigningCertificate));
            Line("solo", project.AllowSoloRatificationDrill ? "yes" : "no");
            Line("signing-keys", project.Charter?.RequireSigningKeys == true ? "yes" : "no");
            // A solo drill has no quorum.
            if (project.Charter?.Quorum is { } quorum)
            {
                Line("quorum", quorum.ToString(CultureInfo.InvariantCulture));
                Line("auditor-at-key-steps", project.Charter.AuditorAtKeySteps ? "yes" : "no");
                Line("preset", project.Charter.Preset);
            }
            if (project.Charter is { } charter)
            {
                Line("purpose", charter.Purpose);
                Line("location", charter.Location);
                Line("planned-start", charter.PlannedStart);
                foreach (var name in charter.AgreedBy)
                    Line("agreed", name);
            }
        }

        if (moduleId == Closeout && project.Closeout is { } closeout)
        {
            foreach (var check in closeout.CompletedChecks.OrderBy(item => item, StringComparer.Ordinal))
                Line("check", check);
            Line("ended", closeout.Ended);
            Line("exceptions", closeout.Exceptions);
            foreach (var name in closeout.AttestedBy)
                Line("attested", name);
            // Set just before the closeout is sealed.
            if (closeout.NotesCount is { } notes)
            {
                Line("notes", notes.ToString(CultureInfo.InvariantCulture));
                Line("notes-sha256", closeout.NotesSha256);
            }
        }

        return Sha256(text.ToString());
    }

    /// <summary>The SHA-256 of one seal log entry: its fields and the previous entry's hash.</summary>
    public static string EntryDigest(StepSeal entry)
    {
        var text = new StringBuilder();
        void Line(string key, string? value) => text.Append(key).Append('=').Append(Escape(value)).Append('\n');
        Line("number", entry.Number.ToString(CultureInfo.InvariantCulture));
        Line("kind", entry.Kind);
        Line("module", entry.ModuleId);
        Line("operator", entry.OperatorName);
        Line("witness", entry.WitnessName);
        Line("role", entry.WitnessRole);
        foreach (var name in entry.AgreedBy)
            Line("agreed", name);
        foreach (var name in entry.Present)
            Line("present", name);
        Line("reason", entry.Reason);
        foreach (var id in entry.Reopened)
            Line("reopened", id);
        foreach (var key in entry.Keys)
            Line("key", key);
        Line("solo", entry.SoloDrill ? "yes" : "no");
        Line("at", Ticks(entry.At));
        Line("content", entry.ContentSha256.ToUpperInvariant());
        Line("previous", entry.PreviousSha256.ToUpperInvariant());
        return Sha256(text.ToString());
    }

    /// <summary>A short form of a hash for the screen, such as 3F9A…C21B.</summary>
    public static string Short(string sha256) =>
        sha256.Length < 12 ? sha256 : sha256[..4] + "\u2026" + sha256[^4..];

    /// <summary>One line for the report and the journal.</summary>
    public static string Describe(StepSeal entry, Func<string, string>? title = null)
    {
        var step = title?.Invoke(entry.ModuleId) ?? entry.ModuleId;
        var when = entry.At.ToUniversalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";
        return entry.Kind == KindBreak
            ? "Seal #" + entry.Number + " BROKEN on " + step + " at " + when + ", agreed by " + string.Join(", ", entry.AgreedBy) + ": " + entry.Reason
                + (entry.Reopened.Count > 1 ? " Reopened " + (entry.Reopened.Count - 1) + " dependent step" + (entry.Reopened.Count == 2 ? "" : "s") + "." : "")
                + (entry.Signatures.Count > 0 ? " Signed by " + string.Join(", ", entry.Signatures.Select(item => item.Name)) + "." : "")
            : "Seal #" + entry.Number + " on " + step + " at " + when + (entry.SoloDrill ? ", solo dry run by " + entry.OperatorName + ", not witnessed"
                    : ", witnessed by " + entry.WitnessName + " (" + LabCeremony.RoleLabel(entry.WitnessRole) + ") for operator " + entry.OperatorName)
                + ". Content " + Short(entry.ContentSha256) + "."
                + (entry.Present.Count > 0 ? " Present: " + string.Join(", ", entry.Present) + "." : "")
                + (entry.Signatures.Count > 0 ? " Signed by " + string.Join(", ", entry.Signatures.Select(item => item.Name)) + "." : "");
    }

    /// <summary>What every record and printed form of a dry run by one person says.</summary>
    public const string SoloNotice = "SOLO DRY RUN. One person took every role, so nothing here was independently witnessed. It is practice, not evidence.";

    /// <summary>The put-away list for this lab. A rehearsal root is destroyed instead of stored: its key must never be used again.</summary>
    public static IReadOnlyList<(string Id, string Text)> OperatorChecks(LabProject project) =>
        LabRootCeremony.IsOn(project)
            ? CloseoutOperatorChecks.Where(check => check.Id != "root-offline").Append(LabRootCeremony.DestroyCheck).ToList()
            : CloseoutOperatorChecks;

    /// <summary>What the operator confirms at closeout. Foundry cannot see any of it.</summary>
    public static readonly IReadOnlyList<(string Id, string Text)> CloseoutOperatorChecks =
    [
        ("root-offline", "The offline root CA is shut down, and its disk or media is sealed and stored."),
        ("transfer-media", "The transfer disk or USB drive is wiped, or sealed and logged, and out of the room."),
        ("tokens-returned", "Every HSM card, smart card, and token is back with its custodian or sealed in its envelope."),
        ("no-loose-secrets", "No password, PIN, or key component is left on paper, a whiteboard, or a screen outside its envelope."),
        ("evidence-collected", "Transcripts, ceremony sheets, and photos of the seals are collected for the record."),
        ("room-cleared", "The ceremony room is cleared and locked, and access is signed out.")
    ];

    private const string IssuesCheck = "issues";

    /// <summary>What Foundry checks from the project at closeout. Anything not OK needs an exception written down.</summary>
    public static IReadOnlyList<CloseoutCheck> CloseoutChecks(JourneyCatalog catalog, LabProject project) =>
        CloseoutChecks(project, JourneyPlanner.Plan(catalog, project));

    public static IReadOnlyList<CloseoutCheck> CloseoutChecks(LabProject project, IReadOnlyList<PlannedModule> journey)
    {
        var checks = new List<CloseoutCheck>();
        var plan = journey
            .Where(item => item.Module.Work is "record" or "script" && !Exempt(project, item.Module.Id) && item.Module.Id != Closeout)
            .ToList();
        var unsealed = plan.Where(item => !IsSealed(project, item.Module.Id))
            .Select(item => item.Module.Title + (item.Availability == ModuleAvailability.InPlace ? " (in place, not witnessed)" : "")).ToList();
        checks.Add(new("all-sealed", KeyStepsOnly(DesignAnswers.Latest(project.Answers)) ? "Every key step is witnessed and sealed" : "Every step is witnessed and sealed", unsealed.Count == 0,
            unsealed.Count == 0 ? plan.Count + " steps sealed." : "Not sealed: " + string.Join(", ", unsealed) + "."));

        var verification = Verify(project);
        checks.Add(new("chain", "The seal log verifies", verification.Ok, verification.Summary));

        var breaks = project.Seals.Where(item => item.Kind == KindBreak).ToList();
        checks.Add(new("breaks", "Seal breaks reviewed", breaks.Count == 0,
            breaks.Count == 0 ? "No seal was broken." : breaks.Count + " seal break" + (breaks.Count == 1 ? "" : "s") + ": " + string.Join(" ", breaks.Select(item => "#" + item.Number + " " + item.Reason))));

        var sheets = plan.Where(item => LabCeremony.KindFor(item.Module.Id) is not null).ToList();
        var missingSheets = sheets.Where(item => LabCeremony.For(project, item.Module.Id) is null).Select(item => item.Module.Title).ToList();
        checks.Add(new("sheets", "Every ceremony sheet is recorded", missingSheets.Count == 0,
            missingSheets.Count == 0 ? (sheets.Count == 0 ? "This design has no ceremony sheet." : sheets.Count + " sheet" + (sheets.Count == 1 ? "" : "s") + " recorded.") : "Missing: " + string.Join(", ", missingSheets) + "."));

        var envelopes = project.Ceremonies.SelectMany(item => item.Envelopes).ToList();
        var looseEnvelopes = envelopes.Where(item => string.IsNullOrWhiteSpace(item.SealId) || string.IsNullOrWhiteSpace(item.StorageLocation)).Select(item => item.EnvelopeId).ToList();
        checks.Add(new("envelopes", "Every envelope has a seal ID and a storage place", looseEnvelopes.Count == 0,
            envelopes.Count == 0 ? "No envelopes were recorded." : looseEnvelopes.Count == 0 ? envelopes.Count + " envelope" + (envelopes.Count == 1 ? "" : "s") + " sealed and stored." : "Missing a seal ID or a place: " + string.Join(", ", looseEnvelopes) + "."));

        var recovery = project.Ceremonies.Any(item => !string.IsNullOrWhiteSpace(item.Recovery?.Procedure));
        var needsRecovery = project.Ceremonies.Any(item => item.ProtectionMode is LabCeremony.ModeSplitKnowledge or LabCeremony.ModeQuorum or LabCeremony.ModeDualControl);
        checks.Add(new("recovery", "A recovery procedure is written down", recovery || !needsRecovery,
            recovery ? "Recorded on a ceremony sheet." : needsRecovery ? "No ceremony sheet has a recovery procedure." : "Not needed for this protection mode."));

        // An issue reported after the close is not part of what was closed.
        var issues = project.Notes.Where(note => note is { Issue: true, IsRemoved: false } && !LabNotes.IsAfterCloseout(project, note)).ToList();
        if (issues.Count > 0)
        {
            var open = issues.Count(note => note.IsOpenIssue);
            var accepted = issues.Count(note => note.Accepted);
            checks.Add(new(IssuesCheck, "Every issue is resolved or accepted", open == 0,
                open > 0 ? open + (open == 1 ? " issue is" : " issues are") + " still open."
                    : issues.Count + (issues.Count == 1 ? " issue" : " issues") + " closed" + (accepted > 0 ? ", " + accepted + " of them accepted as an exception" : "") + "."));
        }

        return checks;
    }

    /// <summary>The ceremony section of the Markdown report and the HTML record, as plain lines. Empty outside a ceremony.</summary>
    public static IReadOnlyList<string> ReportLines(LabProject project, IReadOnlyList<PlannedModule> journey)
    {
        if (!IsOn(project) && project.Seals.Count == 0)
            return [];
        string Title(string id) => journey.FirstOrDefault(step => step.Module.Id == id)?.Module.Title ?? id;
        var lines = new List<string>();
        var verification = Verify(project);
        lines.Add(Concluded(project)
            ? "Ceremony concluded" + (project.Closeout?.Ended is { Length: > 0 } ended ? " at " + ended : "") + (KeyStepsOnly(DesignAnswers.Latest(project.Answers)) ? ". Its key steps are sealed read-only." : ". The lab is sealed read-only.")
            : project.Seals.Count == 0 ? "Witnessed ceremony, not opened yet: the charter is not sealed." : "Witnessed ceremony in progress, not concluded.");
        lines.Add((verification.Ok ? "The seal log verifies. " : "THE SEAL LOG DOES NOT VERIFY. ") + verification.Summary
            + (verification.Ok && project.Seals.Count > 0 ? "" : " Final hash " + verification.HeadSha256 + "."));
        lines.Add(project.Seals.Any(item => item.Keys.Count > 0)
            ? "The seal log is a SHA-256 hash chain, and each entry is signed with the password-protected keys the participants created for the charter. Foundry keeps only their public certificates. A key shows the same person signed throughout; names are what the participants typed, and Foundry does not check identities."
            : "The seal log is a SHA-256 hash chain. It shows an edit made outside Foundry, but it is not signed: the printed closeout form, signed by the participants with the final hash on it, pins the record. Names are what the participants typed; Foundry does not check identities.");
        if (KeyStepsOnly(DesignAnswers.Latest(project.Answers)))
            lines.Add("The ceremony covers the key steps: the charter, root key creation, signing with the root, CRL signing, the key backup and the close. Other steps were recorded without a witness.");
        if (project.AllowSoloRatificationDrill)
            lines.Add(SoloNotice);
        if (project.Charter is { } charter)
        {
            lines.Add("Charter: " + (charter.Purpose ?? "")
                + (charter.Location is { Length: > 0 } where ? " Location: " + where + "." : "")
                + (charter.PlannedStart is { Length: > 0 } start ? " Planned start: " + start + "." : "")
                + " Agreed by " + (charter.AgreedBy.Count == 0 ? "nobody yet" : string.Join(", ", charter.AgreedBy)) + ".");
        }

        if (project.Participants.Count > 0)
        {
            lines.Add("Participants: " + string.Join(", ", project.Participants.Select(person => person.Name + " (" + LabCeremony.RoleLabel(person.Role) + ")")) + (project.AllowSoloRatificationDrill ? " [solo lab drill: no separation of duties]" : "") + ".");
            if (project.Charter is not null)
                lines.Add(LabQuorum.Describe(project));
        }

        foreach (var entry in project.Seals)
            lines.Add(Describe(entry, Title));
        if (project.Closeout is { } closeout)
        {
            lines.Add("Closeout: " + closeout.CompletedChecks.Count + " of " + OperatorChecks(project).Count + " put-away items confirmed"
                + (closeout.Ended is { Length: > 0 } end ? ", ended " + end : "")
                + ", attested by " + (closeout.AttestedBy.Count == 0 ? "nobody yet" : string.Join(", ", closeout.AttestedBy)) + "."
                + (LabQuorum.IsSet(project) && closeout.AttestedBy.Count > 0 && project.Participants.Where(person => !closeout.AttestedBy.Contains(person.Name, StringComparer.OrdinalIgnoreCase)).Select(person => person.Name).ToList() is { Count: > 0 } absent
                    ? " Absent at the close: " + string.Join(", ", absent) + "."
                    : "")
                + (closeout.Exceptions is { Length: > 0 } exceptions ? " Exceptions: " + exceptions : ""));
            if (LabRootCeremony.Elapsed(project) is { } elapsed)
                lines.Add("From sealing the charter to the close: " + LabRootCeremony.Duration(elapsed) + ", breaks included.");
            foreach (var check in CloseoutChecks(project, journey))
                lines.Add((check.Ok ? "OK: " : "Exception: ") + check.Text + ". " + check.Detail);
        }

        return lines;
    }

    /// <summary>Saves the closeout as typed. Conclude ceremony records and seals it.</summary>
    public static IReadOnlyList<string> SaveCloseout(LabProject project, IEnumerable<string> completedChecks, string? ended, string? exceptions, IEnumerable<string> attestedBy, DateTimeOffset now)
    {
        var cleanEnded = string.IsNullOrWhiteSpace(ended) ? null : ended.Trim();
        var cleanExceptions = string.IsNullOrWhiteSpace(exceptions) ? null : exceptions.Trim();
        var errors = new List<string>();
        if (cleanEnded is { Length: > 60 })
            errors.Add("The end must be 60 characters or fewer.");
        if (cleanExceptions is { Length: > 1200 })
            errors.Add("The exceptions must be 1200 characters or fewer.");
        if ((cleanEnded is not null && LabCeremony.LooksLikeSecretMaterial(cleanEnded)) || (cleanExceptions is not null && LabCeremony.LooksLikeSecretMaterial(cleanExceptions)))
            errors.Add("The closeout cannot contain passwords, secrets, or private key material.");
        if (errors.Count > 0)
            return errors;

        project.Closeout = new CeremonyCloseout
        {
            CompletedChecks = completedChecks.Where(id => OperatorChecks(project).Any(check => check.Id == id)).Distinct(StringComparer.Ordinal).ToList(),
            Ended = cleanEnded,
            Exceptions = cleanExceptions,
            AttestedBy = attestedBy
                .Select(name => name.Trim())
                .Where(name => project.Participants.Any(person => string.Equals(person.Name, name, StringComparison.OrdinalIgnoreCase)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList(),
            SavedAt = now
        };
        project.UpdatedAt = now;
        return [];
    }

    /// <summary>What the closeout still needs before the ceremony can be concluded.</summary>
    public static IReadOnlyList<string> CloseoutMissing(JourneyCatalog catalog, LabProject project)
    {
        var errors = new List<string>();
        var closeout = project.Closeout;
        if (closeout is null)
            return ["Fill in the closeout and save it first."];
        var open = OperatorChecks(project).Where(check => !closeout.CompletedChecks.Contains(check.Id)).ToList();
        if (open.Count > 0)
            errors.Add("Confirm every closeout item. Not yet: " + string.Join(" ", open.Select(check => check.Text)));
        if (string.IsNullOrWhiteSpace(closeout.Ended))
            errors.Add("Write when the ceremony ended.");
        var checks = CloseoutChecks(catalog, project);
        if (checks.FirstOrDefault(check => check.Id == "chain") is { Ok: false } chain)
            errors.Add("The seal log does not verify: " + chain.Detail + " A ceremony cannot conclude on a broken chain.");
        if (checks.Any(check => check is { Id: IssuesCheck, Ok: false }))
            errors.Add("Resolve each open issue in Notes, or accept it as an exception and write why.");
        if (checks.Any(check => !check.Ok && check.Id is not ("chain" or IssuesCheck)) && string.IsNullOrWhiteSpace(closeout.Exceptions))
            errors.Add("Some checks are not OK. Write in Exceptions why, so the record explains it.");
        var missing = project.Participants
            .Where(person => !closeout.AttestedBy.Contains(person.Name, StringComparer.OrdinalIgnoreCase))
            .Select(person => person.Name)
            .ToList();
        if (LabQuorum.IsSet(project) && !project.AllowSoloRatificationDrill)
        {
            // Under a quorum, the people present at the close attest; whoever is not is named as absent in the report.
            var needed = LabQuorum.Needed(project);
            var attested = project.Participants.Count - missing.Count;
            if (attested < needed)
                errors.Add("The charter needs " + needed + " participants present to close the ceremony, and each of them attests. " + attested + (attested == 1 ? " has" : " have") + ".");
            var roles = project.Participants.Where(person => !missing.Contains(person.Name)).Select(person => person.Role).ToList();
            if (attested > 0 && !roles.Contains(LabCeremony.RoleOperator))
                errors.Add("An Operator attests to the close.");
            if (attested > 0 && !roles.Any(LabQuorum.IsIndependent))
                errors.Add("A Witness, Auditor or Security officer attests to the close.");
            if (project.Charter!.AuditorAtKeySteps && attested > 0 && !roles.Contains(LabCeremony.RoleAuditor))
                errors.Add("The charter says an auditor attends the close: an Auditor attests to it.");
        }
        else if (missing.Count > 0)
        {
            errors.Add("Every participant attests to the close. Not yet: " + string.Join(", ", missing) + ".");
        }

        return errors;
    }

    private static string Ticks(DateTimeOffset value) =>
        value.UtcTicks.ToString(CultureInfo.InvariantCulture);

    private static string Escape(string? value) =>
        value is null ? "\u2205" : value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal);

    private static string Sha256(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
