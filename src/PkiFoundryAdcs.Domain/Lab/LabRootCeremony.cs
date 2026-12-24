namespace PkiFoundryAdcs.Domain;

/// <summary>How long one key step took, from what Foundry logged. Either end can be missing.</summary>
/// <param name="Started">When the step's guide was first opened. The charter and the closeout have no guide, so no start.</param>
/// <param name="Ended">When the step was recorded, which seals it.</param>
public sealed record CeremonyTime(string ModuleId, DateTimeOffset? Started, DateTimeOffset? Ended)
{
    public TimeSpan? Took => Started is { } from && Ended is { } to && to >= from ? to - from : null;
}

/// <summary>
/// The rehearsal of a root key ceremony on its own: one offline standalone root on one machine, from charter to
/// closeout. The root signs a sample subordinate request and a CRL, so every use of its key is practiced, and the key
/// is destroyed at the close. One person can run it as a dry run. A team runs the same steps under seal.
/// </summary>
public static class LabRootCeremony
{
    /// <summary>The hierarchy answer: one offline root and no CA under it.</summary>
    public const string Hierarchy = "standalone-root";

    public const string SignStep = "lab-root-sign-sample";
    public const string CrlStep = "lab-root-crl";

    public const string RequestScript = "New-LabSampleRequest.ps1";
    public const string CrlScript = "Publish-LabRootCrl.ps1";

    public static readonly (string Id, string Text) DestroyCheck =
        ("rehearsal-keys", "The rehearsal root is destroyed: its virtual machine or disk, its checkpoints and every key backup. Its certificate is in no trusted root store outside this lab.");

    public static bool IsOn(IReadOnlyDictionary<string, string> answers) =>
        answers.GetValueOrDefault(DesignAnswers.QuestionHierarchy) == Hierarchy;

    public static bool IsOn(LabProject project) => IsOn(DesignAnswers.Latest(project.Answers));

    /// <summary>The name in the sample request. The word Rehearsal keeps it apart from any real issuing CA.</summary>
    public static string SampleName(LabProject project)
    {
        var organization = new string((project.Organization ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '.').ToArray()).Trim();
        const string suffix = "Rehearsal Issuing CA";
        return organization.Length == 0 ? "Lab " + suffix : (organization.Length > 40 ? organization[..40].Trim() : organization) + " " + suffix;
    }

    /// <summary>The sample's key follows the root's family. An ML-DSA root signs a classical sample.</summary>
    public static string SampleKey(LabProject project) =>
        LabCa.KeyAlgorithm(project, LabCa.Root) switch
        {
            { } key when key.StartsWith("ECDSA-", StringComparison.Ordinal) || key is "RSA-3072" or "RSA-4096" => key,
            { } key when key.StartsWith("RSA-", StringComparison.Ordinal) => "RSA-3072",
            _ => "ECDSA-P384"
        };

    public static string Request(LabProject project) => LabWorkspace.Folder(project) + "\\sample-issuing.req";
    public static string Certificate(LabProject project) => LabWorkspace.Folder(project) + "\\sample-issuing.cer";
    public static string Crl(LabProject project) => LabWorkspace.Folder(project) + "\\sample-root.crl";

    public static LabCommandSet? SignCommands(LabProject project, LabInventoryPlan plan)
    {
        if (LabCa.Machine(plan, LabCa.Root) is not { } root)
            return null;
        var name = SampleName(project);
        return new(
            "At the console of " + root.Name + ". There is no issuing CA in a rehearsal, so a sample request stands in for one. The witness compares its hash and reads the name aloud before the root signs.",
            [
                Line(project, root.Name + " · write the sample request", "Ceremony-request",
                    ".\\" + RequestScript + " -Lab -CommonName \"" + name + "\" -KeyAlgorithm " + SampleKey(project) + " -RequestFile " + LabHost.PathArg(Request(project)),
                    "It asks for CONFIRM, then prints the request's SHA-256. Its private key is never saved.", root.Name),
                Line(project, root.Name + " · sign it with the root", "Ceremony-sign",
                    ".\\" + LabCa.ApproveScriptName + " -Lab -RequestFile " + LabHost.PathArg(Request(project)) + " -CertificateFile " + LabHost.PathArg(Certificate(project)),
                    "It shows the request and issues it only when you type " + name + ".", root.Name),
                Line(project, root.Name + " · check the certificate (reads only)", "Ceremony-sign-check",
                    ".\\" + RequestScript + " -Lab -Check -RequestFile " + LabHost.PathArg(Request(project)) + " -CertificateFile " + LabHost.PathArg(Certificate(project)),
                    "It should end with OK. If it says STOP, do not record the step. Report an issue in Notes.", root.Name)
            ],
            "New-LabSampleRequest.ps1 -Lab");
    }

    public static LabCommandSet? CrlCommands(LabProject project, LabInventoryPlan plan)
    {
        if (LabCa.Machine(plan, LabCa.Root) is not { } root)
            return null;
        return new(
            "At the console of " + root.Name + ". This is what brings an offline root out of storage a few times a year: revoke if needed, sign a CRL, carry it out. Here the root revokes the sample certificate, so the new CRL has something to show.",
            [
                Line(project, root.Name + " · revoke the sample and sign a CRL", "Ceremony-crl",
                    ".\\" + CrlScript + " -Lab -CertificateFile " + LabHost.PathArg(Certificate(project)) + " -CrlFile " + LabHost.PathArg(Crl(project)),
                    "It asks for CONFIRM, then prints the CRL's dates and SHA-256. It should end with OK.", root.Name)
            ],
            "Publish-LabRootCrl.ps1 -Lab");
    }

    private static LabCommandLine Line(LabProject project, string label, string id, string command, string note, string runOn) =>
        new(label, id, LabHost.Location(LabWorkspace.Folder(project)) + "; " + command, note, runOn);

    /// <summary>
    /// Sets the roster for a dry run by one person, who is both operator and witness. Every seal, record and printed
    /// form then says so. Refused once the charter is sealed: a team's ceremony cannot turn into one person's.
    /// </summary>
    public static IReadOnlyList<string> StartSolo(LabProject project, string? name, DateTimeOffset now)
    {
        if (LabSeals.IsSealed(project, LabSeals.Charter))
            return ["The charter is sealed, so its participants cannot change."];
        if (string.IsNullOrWhiteSpace(name))
            return ["Enter your name."];
        return LabRatification.SaveParticipants(project, [new CeremonyPerson { Name = name, Role = LabCeremony.RoleOperator }], allowSoloDrill: true, now);
    }

    /// <summary>
    /// When each planned key step started and ended. A start is the first time its guide was opened since the step was
    /// last reopened, so breaks count. A step done without its guide has no start.
    /// </summary>
    public static IReadOnlyList<CeremonyTime> Times(LabProject project, IReadOnlyList<PlannedModule> journey) =>
        journey.Where(item => LabSeals.IsKeyStep(item.Module.Id))
            .OrderBy(item => Order(item.Module.Id))
            .Select(item =>
            {
                var id = item.Module.Id;
                var ended = JourneyPlanner.LatestProgress(project, id) is { Mark: ModuleMark.Satisfied } record ? record.At : (DateTimeOffset?)null;
                var reopened = project.ModuleProgress.LastOrDefault(entry => entry.ModuleId == id && entry.Mark == ModuleMark.Open)?.At;
                var started = project.Activity
                    .Where(entry => entry.ModuleId == id && entry.Outcome == "opened" && (reopened is null || entry.At >= reopened) && (ended is null || entry.At <= ended))
                    .Select(entry => (DateTimeOffset?)entry.At)
                    .FirstOrDefault();
                return new CeremonyTime(id, started, ended);
            })
            .ToList();

    private static int Order(string moduleId)
    {
        for (var index = 0; index < JourneyPlanner.LabStepOrder.Count; index++)
        {
            if (JourneyPlanner.LabStepOrder[index] == moduleId)
                return index;
        }

        return int.MaxValue;
    }

    /// <summary>"1 h 5 min", "12 min", or "under a minute".</summary>
    public static string Duration(TimeSpan time)
    {
        var minutes = (int)Math.Round(time.TotalMinutes);
        return minutes < 1 ? "under a minute"
            : minutes < 60 ? minutes + " min"
            : minutes / 60 + " h" + (minutes % 60 == 0 ? "" : " " + minutes % 60 + " min");
    }

    /// <summary>From sealing the charter to closing the ceremony, breaks included. Null until both are sealed.</summary>
    public static TimeSpan? Elapsed(LabProject project) =>
        LabSeals.Current(project, LabSeals.Charter) is { } opened && LabSeals.Current(project, LabSeals.Closeout) is { } closed && closed.At >= opened.At
            ? closed.At - opened.At
            : null;
}
