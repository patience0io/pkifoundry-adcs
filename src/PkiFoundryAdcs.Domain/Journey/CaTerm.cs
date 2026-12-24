namespace PkiFoundryAdcs.Domain;

public sealed record CertificateDates(DateOnly NotBefore, DateOnly NotAfter);

/// <summary>The root sets both its own term and the maximum term it grants its issuer.</summary>
public sealed record CaTerm(int RootYears, int? IssuingYears)
{
    public static readonly DateOnly Rsa2048Limit = new(2030, 12, 31);

    public static CaTerm For(LabProject project, CaTarget target)
    {
        var issuer = HardenedLab.ModuleFor(project, target with { Tier = CaTier.Issuing });
        var overrides = CaPreflight.Applies(project) ? project.Hardened?.Design.Overrides : null;
        var answers = DesignAnswers.Latest(project.Answers);
        int? YearsFor(CaTier tier) => overrides?.SingleOrDefault(o => o.Target == (target with { Tier = tier }))?.ValidityYears
            ?? LabCaChoices.Years(answers, target with { Tier = tier });
        return new(YearsFor(CaTier.Root) ?? LabCa.RootValidityYears(project),
            issuer != null && LabCa.Machine(LabInventory.Plan(project), issuer) != null
                ? YearsFor(CaTier.Issuing) ?? LabCa.IssuingValidityYears(project) : null);
    }

    public static CaTerm ForModule(LabProject project, string module) =>
        HardenedLab.Target(project, module) is { } target
            ? For(project, target)
            : new(LabCa.RootValidityYears(project), LabCa.IssuingValidityYears(project));

    // Foundry bounds newly planned CA certificates by the signing transition in NIST IR 8547, Table 2.
    // Hardened keeps its earlier local deadline for RSA-2048.
    public static DateOnly? Cutoff(string algorithm, bool hardened = true) =>
        hardened && algorithm == "RSA-2048" ? Rsa2048Limit :
        algorithm.StartsWith("RSA-", StringComparison.Ordinal) || algorithm.StartsWith("ECDSA-", StringComparison.Ordinal)
            ? new DateOnly(2035, 12, 31) : null;

    public static int MaxRootYears(string algorithm, DateOnly start, bool hardened = true) =>
        Cutoff(algorithm, hardened) is { } limit ? Math.Max(0, limit.Year - start.Year) : 30;

    public static CaTerm Suggested(string algorithm, DateOnly start, bool hasIssuer, bool hardened = true)
    {
        var root = Math.Min(hardened && algorithm == "RSA-2048" ? 3 : LabCa.DefaultRootValidityYears,
            MaxRootYears(algorithm, start, hardened));
        // Leave an impossible route visible for review when no full two-tier term fits.
        root = Math.Max(hasIssuer ? 2 : 1, root);
        return new(root, hasIssuer ? Math.Min(LabCa.DefaultIssuingValidityYears, (root + 1) / 2) : null);
    }

    public string? TermProblem(string algorithm, DateOnly start, bool hardened = true)
    {
        if (RootYears is < 1 or > 30 || IssuingYears is < 1 or > 20 || IssuingYears >= RootYears)
            return "Choose a shorter issuing term than the root.";
        return Cutoff(algorithm, hardened) is { } limit && start.AddYears(RootYears) > limit
            ? $"{algorithm} must expire by {limit:yyyy-MM-dd}." : null;
    }

    public static string? ParentProblem(DateOnly rootExpiry, DateOnly issuerExpiry) =>
        issuerExpiry > rootExpiry
            ? $"The issuer would outlive the root ({rootExpiry:yyyy-MM-dd}). Shorten the issuer lifetime or review root renewal."
            : null;

    public bool LimitLeafValidity => (IssuingYears ?? RootYears) <= 2;

    public int Years(CaTier tier) => tier == CaTier.Root ? RootYears : IssuingYears ?? RootYears;

    public static string? OptionReason(IReadOnlyDictionary<string, string> answers, string id, string value, DateOnly today)
    {
        if (id is not (LabCa.QuestionRootValidity or LabCa.QuestionIssuingValidity)
            || !int.TryParse(value, out var years)) return null;
        if (id == LabCa.QuestionIssuingValidity && years >= LabCa.RootValidityYears(answers))
            return "Choose a shorter issuing term than the root.";
        if (LabDesigner.Architecture(answers) == LabPresets.Hardened &&
            LabHierarchies.All(answers).Any(h => h.KeyAlgorithm == "RSA-2048") && today.AddYears(years) > Rsa2048Limit)
            return "Hardened RSA-2048 must expire by 2030-12-31. Shorten the term or change key.";
        return null;
    }

    public IEnumerable<PolicyCheck> Checks(CaPolicyInput ca, DateOnly today)
    {
        var expiry = ca.ObservedExpiry ?? (ca.InstalledOn ?? today).AddYears(Years(ca.Tier));
        if (IssuingYears != null)
            yield return new("Issuing term shorter than root term", IssuingYears < RootYears, CheckStage.Design);
        if (Cutoff(ca.Algorithm) is { } limit)
            yield return new($"{ca.Algorithm} certificate expires by {limit:yyyy-MM-dd}", expiry <= limit, CheckStage.Design);
        if (ca.LastSignature is { } last)
        {
            yield return new("Last signature within CA lifetime", last <= expiry && last >= (ca.InstalledOn ?? today), CheckStage.Design);
            yield return new("Signing window still open", last >= today, CheckStage.BeforeInstall);
        }
    }

    public IEnumerable<PolicyCheck> Observed(CaConfiguration c, CertificateDates? dates, DateOnly today)
    {
        if (dates == null)
        {
            yield return new("Review installed certificate dates", null, CheckStage.AfterInstall);
            yield break;
        }
        var end = dates.NotAfter;
        yield return new("Certificate currently valid", dates.NotBefore <= today && today <= end, CheckStage.AfterInstall);
        yield return new("Actual validity within approved term",
            dates.NotBefore.Year <= 9999 - Years(c.Identity.Target.Tier)
                && end <= dates.NotBefore.AddYears(Years(c.Identity.Target.Tier)), CheckStage.AfterInstall);
        yield return new("Final signature including CRLs within installed validity",
            c.LastSignature is { } last ? last >= dates.NotBefore && last <= end : null, CheckStage.AfterInstall);
        if (Cutoff(c.Identity.Algorithm) is { } limit)
            yield return new($"Installed {c.Identity.Algorithm} expires by {limit:yyyy-MM-dd}", end <= limit, CheckStage.AfterInstall);
    }

    public string Describe(CaConfiguration c, DateOnly start)
    {
        var years = Years(c.Identity.Target.Tier);
        var expiry = start.AddYears(years);
        return $"{years} yr · projected expiry {expiry:yyyy-MM-dd} · last signature {c.LastSignature:yyyy-MM-dd} · protect through {c.ProtectionThrough:yyyy-MM-dd}"
            + (Cutoff(c.Identity.Algorithm) is { } limit ? $" · {c.Identity.Algorithm} cutoff {limit:yyyy-MM-dd}" : "")
            + " · Reassess strength and remaining parent validity before renewal."
            + (LimitLeafValidity && c.Identity.Target.Family != "pqc"
                ? " New workload templates capped at 365 days. Review existing templates separately." : "")
            + (c.Identity.Target.Tier == CaTier.Issuing || IssuingYears == null
                ? " Check leaf templates. A request beyond remaining CA validity can be shortened." : "");
    }
}
