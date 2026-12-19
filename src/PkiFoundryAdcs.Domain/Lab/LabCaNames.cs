namespace PkiFoundryAdcs.Domain;

/// <summary>
/// The CA common names the lab scripts install. Until a person types their own, the name follows the organization
/// and the key, such as "Contoso Internal Root CA - RSA 4096". With neither, it stays the script example.
/// </summary>
public static class LabCaNames
{
    public const string QuestionRoot = "ca-root-name";

    public const string QuestionIssuing = "ca-issuing-name";

    /// <summary>The second hierarchy's names, when the person types their own.</summary>
    public const string QuestionRoot2 = "ca-root-name-2";

    public const string QuestionIssuing2 = "ca-issuing-name-2";

    public static string Root(LabProject project) =>
        Chosen(DesignAnswers.Latest(project.Answers), project.Organization, QuestionRoot, issuing: false);

    public static string Issuing(LabProject project) =>
        Chosen(DesignAnswers.Latest(project.Answers), project.Organization, QuestionIssuing, issuing: true);

    /// <summary>A hierarchy's root name. It follows that hierarchy's key, so two hierarchies never share a name.</summary>
    public static string Root(LabProject project, int hierarchy) => Name(project, hierarchy, issuing: false);

    public static string Issuing(LabProject project, int hierarchy) => Name(project, hierarchy, issuing: true);

    private static string Name(LabProject project, int hierarchy, bool issuing)
    {
        if (hierarchy == 1)
            return issuing ? Issuing(project) : Root(project);
        var family = LabHierarchies.ByNumber(project, hierarchy)?.Family ?? "pqc";
        var question = (issuing ? "ca-issuing-name-" : "ca-root-name-") + hierarchy;
        return Chosen(LabHierarchies.AsFamily(DesignAnswers.Latest(project.Answers), family), project.Organization, question, issuing, hierarchy);
    }

    /// <summary>A typed name wins. The suggestion is used when the box still shows it, so the command matches the page.</summary>
    public static string Chosen(IReadOnlyDictionary<string, string> answers, string? organization, string questionId, bool issuing, int hierarchy = 1)
    {
        var suggested = Suggest(answers, organization, issuing, hierarchy);
        if (!answers.TryGetValue(questionId, out var typed) || string.IsNullOrWhiteSpace(typed)
            || string.Equals(typed.Trim(), suggested, StringComparison.OrdinalIgnoreCase))
            return suggested;
        var cleaned = Clean(typed);
        return cleaned.Length == 0 ? suggested : cleaned;
    }

    /// <summary>The name to show when the person has not typed one. It is not saved, so it keeps following.</summary>
    public static string Suggest(IReadOnlyDictionary<string, string> answers, string? organization, bool issuing, int hierarchy = 1)
    {
        // Without an organization, the second hierarchy's generic name says which it is.
        var generic = (issuing ? LabCommands.IssuingCaName : LabCommands.RootCaName) + (hierarchy == 1 ? "" : " " + hierarchy);
        var rawAlg = DesignAnswers.LabKeyAlgorithm(answers);
        if (!issuing && rawAlg is not null && rawAlg.StartsWith("ML-DSA-", StringComparison.Ordinal)
            && (LabHierarchies.IsTwoTier(answers) || hierarchy > 1))
        {
            rawAlg = rawAlg == "ML-DSA-44" ? "ML-DSA-65" : "ML-DSA-87";
        }

        var key = KeyPhrase(rawAlg);
        if (string.IsNullOrWhiteSpace(organization) || key is null)
            return generic;

        var role = issuing ? "Internal Issuing CA" : "Internal Root CA";
        var name = organization.Trim() + " " + role + " - " + key;
        return name.Length <= 64 ? name : generic;
    }

    /// <summary>Drops a quote or a line break, which would break the command, and keeps a CA common name within 64 characters.</summary>
    private static string Clean(string name)
    {
        var spaced = name.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');
        var kept = new string(spaced.Where(character => character >= ' ' && character != '"').ToArray()).Trim();
        while (kept.Contains("  ", StringComparison.Ordinal))
            kept = kept.Replace("  ", " ", StringComparison.Ordinal);
        return kept.Length <= 64 ? kept : kept[..64].Trim();
    }

    /// <summary>RSA-3072 becomes "RSA 3072", ECDSA-P256 becomes "ECDSA P-256", and ML-DSA-65 stays as it is.</summary>
    private static string? KeyPhrase(string? algorithm)
    {
        if (string.IsNullOrWhiteSpace(algorithm))
            return null;
        if (algorithm.StartsWith("RSA-", StringComparison.Ordinal))
            return "RSA " + algorithm["RSA-".Length..];
        if (algorithm.StartsWith("ECDSA-", StringComparison.Ordinal))
        {
            var curve = algorithm["ECDSA-".Length..];
            if (curve.StartsWith('P') && (curve.Length < 2 || curve[1] != '-'))
                curve = "P-" + curve[1..];
            return "ECDSA " + curve;
        }

        return algorithm;
    }
}
