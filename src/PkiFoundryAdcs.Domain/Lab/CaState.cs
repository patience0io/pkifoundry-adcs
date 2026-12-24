namespace PkiFoundryAdcs.Domain;

/// One active CA at a specific instant. A recording is an operator statement, not proof of key custody.
public sealed record CaState(CaIdentity Identity, bool Offline, CaInstall? Install, CaTerm Term,
    DateOnly Start, DateOnly Expiry, bool Observed, string Status, string? Problem)
{
    public bool Classical => CaTerm.Cutoff(Identity.Algorithm, false) != null;
    public string Summary => $"{Identity.Host} · {Identity.Target.Tier} CA · {Identity.Algorithm} · "
        + (Identity.Provider is { } p ? $"{p.Device} · {p.Api.ToUpperInvariant()} · {p.Name}" : "Provider pending")
        + $" · {Term.Years(Identity.Target.Tier)} yr · {(Observed ? "Observed" : "Projected")} expiry {Expiry:yyyy-MM-dd} · {Status}"
        + (Problem == null ? "" : " · " + Problem);

    public static CaState[] All(LabProject project, DateTimeOffset at) =>
        HardenedLab.Preview(project).Select(c => Read(project, c, at)).ToArray();

    public static CaState Read(LabProject project, CaIdentity ca, DateTimeOffset at, bool reviewKeys = true)
    {
        var module = HardenedLab.ModuleFor(project, ca.Target)!;
        var machine = LabCa.Machine(LabInventory.Plan(project), module)!;
        var term = CaTerm.For(project, ca.Target);
        var mark = LabCa.Installed(project, module);
        var today = DateOnly.FromDateTime(at.UtcDateTime);
        var years = term.Years(ca.Target.Tier);
        var start = DateOnly.FromDateTime((mark?.InstalledAt ?? at).UtcDateTime);
        var status = mark != null ? "Recorded" : LabCa.StaleReason(project, module) is { } reason
            ? "Stale · " + reason : "Planned";
        string? problem = null;
        DateOnly? observed = null;
        if (mark?.Identity != null && project.Hardened is { } lab && HardenedLab.Configuration(project, module) is { } config)
        {
            var evidence = lab.Evidence.Where(e => e.Configuration == config && e.CollectedAt >= mark.InstalledAt
                && e.CollectedAt <= at && !lab.Evidence.Any(next => next.Supersedes == e.Id)).ToArray();
            var document = evidence.LastOrDefault(e => e.Validity != null && e.Method == "reviewed-checks.v1"
                && lab.Reviews.Any(r => r.EvidenceIds.Contains(e.Id) && HardenedLab.IsCurrent(project, r, at)));
            if (document?.Validity is { } dates)
            {
                start = dates.NotBefore;
                observed = dates.NotAfter;
            }
            var observation = evidence.LastOrDefault(e => e.KeyFacts != null && e.Control == HardenedControl.Custody);
            if (observation?.KeyFacts is { } facts)
            {
                // Expiry is immutable for this certificate even when device evidence needs refreshing.
                var end = DateOnly.FromDateTime(facts.CertificateExpiry.UtcDateTime);
                if (observed != null && observed != end) problem = "Conflicting certificate dates";
                observed = end;
                if (!CaKeyEvidence.Current(project, module, observation, at)) status = "Recorded · Stale evidence";
                else if (reviewKeys)
                {
                    var ready = CaPreflight.MatchingReview(project, module, config, mark, at).Record != null;
                    var checks = new[] { HardenedControl.Custody, HardenedControl.Generation, HardenedControl.Export }
                        .Select(control => CaKeyEvidence.Evaluate(project, module, config, control, at, ready).Met).ToArray();
                    if (checks.Contains(false)) status = "Conflicting key evidence";
                    else if (checks.All(v => v == true)) status = "Verified key protection";
                }
            }
        }
        var expiry = observed ?? start.AddYears(years);
        if (start > today || expiry < today) problem ??= "Outside certificate validity";
        if (expiry > start.AddYears(years)) problem ??= "Observed lifetime exceeds plan";
        if (CaTerm.Cutoff(ca.Algorithm, CaPreflight.Applies(project)) is { } cutoff && expiry > cutoff)
            problem ??= $"{ca.Algorithm} must expire by {cutoff:yyyy-MM-dd}.";
        if (ca.Target.Tier == CaTier.Root && term.IssuingYears != null && mark != null
            && LabCa.RecordedTerm(project, mark) is { } original && original.IssuingYears != term.IssuingYears) status += " · Recheck issuance policy at signing";
        if (term.IssuingYears >= term.RootYears) problem ??= "Choose an issuing lifetime shorter than the root.";
        if (problem == null && ca.Target.Tier == CaTier.Issuing
            && HardenedLab.Identity(project, LabCa.RootOf(module)) is { } parent)
        {
            var root = Read(project, parent, at, reviewKeys: false);
            if (root.Install != null) problem = CaTerm.ParentProblem(root.Expiry, expiry);
        }
        return new(ca, machine.Offline, mark, term, start, expiry, observed.HasValue, status, problem);
    }
}
