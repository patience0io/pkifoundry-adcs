namespace PkiFoundryAdcs.Domain;

/// <summary>
/// One CA hierarchy in a lab: an offline root and an enterprise issuing CA that share one key family.
/// Hierarchy 1 is the primary, from algorithm-intent. Each other selected family is another hierarchy.
/// </summary>
public sealed record LabHierarchy(int Number, string Family, string KeyAlgorithm)
{
    public string RootKey => Number == 1 ? LabNames.RootCa : "root-ca-" + Number;

    public string IssuingKey => Number == 1 ? LabNames.IssuingCa : "issuing-ca-" + Number;

    public string Suffix => Number == 1 ? "" : "-" + Number;

    public bool IsPrimary => Number == 1;

    public bool IsMlDsa => Family == "pqc";

    public bool IsClassical => Family is "rsa" or "ecc";

    /// <summary>
    /// Root CA key algorithm for a two-tier hierarchy. Follows Microsoft's Pure ML-DSA pilot
    /// (ML-DSA-87 offline root -> ML-DSA-65 issuing CA -> ML-DSA-65 OCSP -> ML-DSA-44 leaf).
    /// </summary>
    public string RootKeyAlgorithm => IsMlDsa
        ? (KeyAlgorithm == "ML-DSA-44" ? "ML-DSA-65" : "ML-DSA-87")
        : KeyAlgorithm;

    /// <summary>Issuing CA key algorithm (ML-DSA-65 by default for the Pure ML-DSA pilot).</summary>
    public string IssuingKeyAlgorithm => KeyAlgorithm;

    /// <summary>OCSP Response Signing key algorithm for this hierarchy (ML-DSA-65 by default for ML-DSA).</summary>
    public string OcspKeyAlgorithm => IsMlDsa
        ? (KeyAlgorithm == "ML-DSA-44" ? "ML-DSA-44" : "ML-DSA-65")
        : "RSA-2048";

    /// <summary>End-entity / leaf subject key algorithm for this hierarchy (ML-DSA-44 for the Pure ML-DSA pilot).</summary>
    public string LeafKeyAlgorithm => IsMlDsa ? "ML-DSA-44" : "RSA-2048";

    /// <summary>Short chain description for UI matrices, e.g. "ML-DSA-87 -> ML-DSA-65" or "ECDSA-P384".</summary>
    public string ChainLabel => IsMlDsa && RootKeyAlgorithm != IssuingKeyAlgorithm
        ? RootKeyAlgorithm + " → " + IssuingKeyAlgorithm
        : KeyAlgorithm;

    public string FamilyTitle => LabDesigner.CryptoFamilies.FirstOrDefault(item => item.Id == Family)?.Title ?? Family;

    /// <summary>"ML-DSA hierarchy", for a heading or a lane.</summary>
    public string Title => FamilyTitle + " hierarchy";

    public string RootHost => "LAB-ROOTCA0" + Number;

    public string IssuingHost => "LAB-ISSCA0" + Number;
}

/// <summary>
/// The hierarchies a lab builds. The primary comes from the key family. Extra families come from
/// lab-parallel-hierarchies, in catalog order, so a given set always numbers the same machines.
/// A lab saved with lab-second-hierarchy still builds the ML-DSA pair. Opening it does not rewrite the file.
/// </summary>
public static class LabHierarchies
{
    public const string QuestionParallel = "lab-parallel-hierarchies";

    /// <summary>On, with no extra family chosen yet. Absent or empty means one hierarchy.</summary>
    public const string Pending = "-";

    /// <summary>Catalog order: pqc, then ecc, then rsa. The primary is skipped.</summary>
    public static readonly string[] FamilyOrder = ["pqc", "ecc", "rsa"];

    public static bool IsTwoTier(IReadOnlyDictionary<string, string> answers)
    {
        var forest = answers.TryGetValue(JourneyPlanner.QuestionForest, out var mode) ? mode : null;
        var hierarchy = answers.TryGetValue(DesignAnswers.QuestionHierarchy, out var chosen) ? chosen : null;
        return JourneyPlanner.EffectiveHierarchy(hierarchy, forest) == "ad-2";
    }

    /// <summary>Why parallel hierarchies are not offered, or null when this design can have them.</summary>
    public static string? ParallelBlocked(IReadOnlyDictionary<string, string> answers) => IsTwoTier(answers)
        ? null
        : "Parallel hierarchies need an offline root and an enterprise issuing CA. Single-tier and a one-tier enterprise root stay one algorithm.";

    public static LabHierarchy? First(IReadOnlyDictionary<string, string> answers)
    {
        var family = LabDesigner.Crypto(answers);
        var key = DesignAnswers.LabKeyAlgorithm(answers);
        return family is null || key is null ? null : new LabHierarchy(1, family, key);
    }

    public static LabHierarchy? First(LabProject project) => First(DesignAnswers.Latest(project.Answers));

    public static bool HasParallelAnswer(IReadOnlyDictionary<string, string> answers) =>
        answers.ContainsKey(QuestionParallel);

    /// <summary>The parallel control is on: the person turned it on, or a saved lab still has the old ML-DSA pair.</summary>
    public static bool ControlOn(IReadOnlyDictionary<string, string> answers)
    {
        if (!IsTwoTier(answers))
            return false;
        if (HasParallelAnswer(answers))
            return answers[QuestionParallel] != "";
        return LegacyMlDsa(answers);
    }

    public static IReadOnlyList<string> Extras(IReadOnlyDictionary<string, string> answers)
    {
        if (!IsTwoTier(answers))
            return [];
        var primary = LabDesigner.Crypto(answers);
        if (HasParallelAnswer(answers))
            return Order(answers[QuestionParallel], primary);
        return LegacyMlDsa(answers) ? ["pqc"] : [];
    }

    public static IReadOnlyList<string> Order(string? text, string? primary)
    {
        var chosen = (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.Ordinal);
        return FamilyOrder.Where(id => id != primary && chosen.Contains(id)).ToList();
    }

    public static string Format(IEnumerable<string> families, string? primary)
    {
        var formatted = string.Join(",", Order(string.Join(",", families), primary));
        return formatted.Length == 0 ? Pending : formatted;
    }

    public static IReadOnlyList<LabHierarchy> All(IReadOnlyDictionary<string, string> answers)
    {
        if (First(answers) is not { } first)
            return [];
        var list = new List<LabHierarchy> { first };
        var number = 2;
        foreach (var family in Extras(answers))
        {
            list.Add(new LabHierarchy(number, family, KeyFor(answers, family)));
            number++;
        }

        return list;
    }

    public static IReadOnlyList<LabHierarchy> All(LabProject project) => All(DesignAnswers.Latest(project.Answers));

    public static LabHierarchy? ByNumber(IReadOnlyDictionary<string, string> answers, int number) =>
        All(answers).FirstOrDefault(item => item.Number == number);

    public static LabHierarchy? ByNumber(LabProject project, int number) =>
        ByNumber(DesignAnswers.Latest(project.Answers), number);

    /// <summary>Hierarchy 2 when the design has one. Kept so a caller can ask for the first extra.</summary>
    public static LabHierarchy? Second(IReadOnlyDictionary<string, string> answers) => ByNumber(answers, 2);

    public static LabHierarchy? Second(LabProject project) => Second(DesignAnswers.Latest(project.Answers));

    /// <summary>
    /// The hierarchy that publishes sign-in, smart card, KDC, S/MIME and NPS templates, and that OCSP, NDES and CEP use.
    /// Web and Remote Desktop use the ECDSA hierarchy when one exists. The first classical one, or the primary when every hierarchy is ML-DSA.
    /// </summary>
    public static LabHierarchy? Signing(IReadOnlyDictionary<string, string> answers) =>
        (LabDesigner.Architecture(answers) is LabPresets.Hardened or LabPresets.Standard && HardenedDesigner.RequiresRsa(HardenedDesigner.Workloads(answers))
            ? All(answers).FirstOrDefault(item => item.Family == "rsa") : null)
        ?? All(answers).FirstOrDefault(item => item.IsClassical) ?? All(answers).FirstOrDefault();

    public static LabHierarchy? Signing(LabProject project) => Signing(DesignAnswers.Latest(project.Answers));

    /// <summary>The ECDSA hierarchy, when the design has one. Web and Remote Desktop are published there.</summary>
    public static LabHierarchy? Ecdsa(LabProject project) =>
        All(project).FirstOrDefault(item => item.Family == "ecc");

    public static bool AnyMlDsa(IReadOnlyDictionary<string, string> answers) => All(answers).Any(item => item.IsMlDsa);

    /// <summary>The ML-DSA hierarchy when the design includes one.</summary>
    public static LabHierarchy? MlDsa(IReadOnlyDictionary<string, string> answers) =>
        All(answers).FirstOrDefault(item => item.IsMlDsa);

    public static LabHierarchy? MlDsa(LabProject project) => MlDsa(DesignAnswers.Latest(project.Answers));

    /// <summary>
    /// True when the lab builds a dedicated second Online Responder (OCSP02) for an ML-DSA hierarchy
    /// alongside a classical hierarchy. One responder could hold both revocation configurations, since each has its own
    /// signing certificate and hash setting; a separate one keeps the ML-DSA preview away from the classical responder.
    /// </summary>
    public static bool NeedsPqcOcsp(IReadOnlyDictionary<string, string> answers)
    {
        var forest = answers.TryGetValue(JourneyPlanner.QuestionForest, out var mode) ? mode : JourneyPlanner.ForestNew;
        if (forest == JourneyPlanner.ForestNone)
            return false;
        var revocation = answers.TryGetValue(DesignAnswers.QuestionRevocation, out var rev) ? rev : null;
        if (revocation != "crl-ocsp")
            return false;
        var all = All(answers);
        return all.Any(item => item.IsClassical) && all.Any(item => item.IsMlDsa);
    }

    public static bool NeedsPqcOcsp(LabProject project) => NeedsPqcOcsp(DesignAnswers.Latest(project.Answers));

    /// <summary>The same answers with one family selected, so that family's key size is read.</summary>
    public static Dictionary<string, string> AsFamily(IReadOnlyDictionary<string, string> answers, string family)
    {
        var copy = new Dictionary<string, string>(answers, StringComparer.Ordinal)
        {
            [DesignAnswers.QuestionAlgorithm] = family
        };
        return copy;
    }

    public static string KeyFor(IReadOnlyDictionary<string, string> answers, string family) =>
        DesignAnswers.LabKeyAlgorithm(AsFamily(answers, family)) ?? DesignAnswers.LabKeyAlgorithm(family)!;

    /// <summary>A saved lab whose capability added the ML-DSA pair, and whose primary key is still classical.</summary>
    private static bool LegacyMlDsa(IReadOnlyDictionary<string, string> answers) =>
        LabDesigner.Crypto(answers) is "rsa" or "ecc"
        && answers.TryGetValue(LabDesigner.QuestionSecondHierarchy, out var legacy)
        && legacy == "yes";
}
