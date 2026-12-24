namespace PkiFoundryAdcs.Domain;

/// <summary>What a person wants to come away with. It decides where the guide starts, not what they may change.</summary>
public sealed record LabGoal(string Id, string Title, string For, string Smallest, string Keeps);

/// <summary>
/// The three goals (ADR 036). A goal is read from the design, so it can't disagree with it: a ceremony on its own is the
/// ceremony goal, a rehearsal of an intended design is the production goal, and everything else is trying something.
/// </summary>
public static class LabGoals
{
    public const string TryOne = "try";
    public const string Ceremony = "ceremony";
    public const string Production = "production";

    public static readonly IReadOnlyList<LabGoal> All =
    [
        new(TryOne, "Try one thing", "Learn something, or answer one question. The complete lab is the largest version.",
            "One server, no domain", "The lab record, your notes and the commands you ran"),
        new(Ceremony, "Rehearse a root key ceremony", "Practice the people and the procedure, alone or with your team.",
            "One offline machine, no domain", "The ceremony record, measured times, the issues you found and the printed forms"),
        new(Production, "Prepare for production", "Test the design you intend to build, before you build the real one.",
            "One root and one issuing CA", "A preparation pack: your intended design beside what you rehearsed, a ceremony kit and what is still open")
    ];

    public static LabGoal ById(string id) => All.Single(goal => goal.Id == id);

    public static string Of(IReadOnlyDictionary<string, string> answers) =>
        LabRootCeremony.IsOn(answers) ? Ceremony
            : answers.GetValueOrDefault(LabSetup.Intent) == LabSetup.Rehearsal ? Production
            : TryOne;

    /// <summary>The ready-made labs a goal can start from, smallest first.</summary>
    public static IReadOnlyList<LabScenario> StartsFor(string goal) => (goal switch
    {
        TryOne => new[] { LabScenarios.FirstCa, LabScenarios.Directory, LabScenarios.IntegratedPqc, LabScenarios.PostQuantum, LabScenarios.Enterprise },
        Production => new[] { LabScenarios.Enterprise, LabScenarios.Hardened, LabScenarios.HardenedPqc },
        _ => []
    }).Select(id => LabScenarios.ById(id)!).ToList();

    /// <summary>
    /// Moves a design to a goal. The design stays where the goal can use it, so a person can compare goals without losing
    /// their choices. What they have always stays.
    /// </summary>
    /// <param name="fresh">A new lab's design, for a goal the current one doesn't suit.</param>
    public static Dictionary<string, string> Choose(Catalog catalog, IReadOnlyDictionary<string, string> fresh, IReadOnlyDictionary<string, string> current, string goal)
    {
        var from = Of(current);
        if (goal == Ceremony)
            return from == Ceremony ? new(current, StringComparer.Ordinal) : Start(catalog, fresh, current, LabScenarios.RootCeremony);
        if (goal == TryOne && from == Ceremony)
            return Start(catalog, fresh, current, LabScenarios.FirstCa);

        var result = goal == Production && LabDesigner.Architecture(current) is LabPresets.Ceremony or LabPresets.SingleTier
            // RSA has the widest support. ML-DSA is a starting point for learning, so nobody gets it here without choosing it.
            ? LabHave.Carry(catalog, LabDesigner.ChooseCrypto(catalog, LabDesigner.ChooseArchitecture(catalog, fresh, LabPresets.Standard), "rsa"), current)
            : new Dictionary<string, string>(current, StringComparer.Ordinal);
        result[LabSetup.Intent] = goal == Production ? LabSetup.Rehearsal : LabSetup.Experiment;
        return result;
    }

    /// <summary>Starts from a ready-made lab and keeps what the person said they have, and the goal they picked it under.</summary>
    public static Dictionary<string, string> Start(Catalog catalog, IReadOnlyDictionary<string, string> fresh, IReadOnlyDictionary<string, string> current, string scenario, string? goal = null)
    {
        var result = LabHave.Carry(catalog, LabScenarios.Apply(catalog, fresh, scenario), current);
        if (goal is TryOne or Production)
            result[LabSetup.Intent] = goal == Production ? LabSetup.Rehearsal : LabSetup.Experiment;
        return result;
    }
}
