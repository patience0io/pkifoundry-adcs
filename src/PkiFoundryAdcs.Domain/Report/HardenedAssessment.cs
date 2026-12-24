using System.Text.Json;
using System.Net;

namespace PkiFoundryAdcs.Domain;

public sealed record ScoreHistory(string Version, DateTimeOffset At, int Verified, int Applicable,
    PolicyOutcome Outcome, int Rebuilds, int Plaintext, string Digest);

public sealed record RequirementRow(string Scope, string Binding, CaConfiguration[] Targets, ControlResult Result,
    string Evidence, bool Ready, PolicyCheck[] Required)
{
    public string Label => Result.Control + " · " + Scope + " · " + (Result.Exclusion ??
        (Result.State == ControlState.AcceptedException ? "Accepted exception" : Result.State.ToString()));
    public string Details => string.Join("\n", Result.Checks.Select(c =>
        $"{c.Stage} · {c.Requirement}: {(c.Met == true ? "met" : c.Met == false ? "failed" : "pending")}"))
        + "\n" + Evidence + (Result.ExceptionApproved ? "\nRestoration · Accepted exception (no restoration credit). Score covers rebuild preparedness only." : "")
        + (Result.ExceptionOnly ? "\nVendor plaintext · no authorization credit." : "")
        + (Result.State == ControlState.Failed ? "\nCorrect failed requirements and repeat review."
            : Result.State == ControlState.Pending ? "\nComplete pending checks and review matched evidence." : "");
}

public sealed class HardenedAssessment
{
    public List<RequirementRow> Rows { get; } = [];
    public PolicySummary Summary => PolicySummary.From(Rows.Select(r => r.Result));
    public ScoreHistory History { get; private set; } = null!;
    public string Heading { get; private set; } = "";
    public string Text => Heading + string.Join("", Rows.GroupBy(r => r.Result.Control == HardenedControl.Compatibility)
        .Select(g => "\n\n" + (g.Key ? "Compatibility" : "CA and device requirements") + "\n"
            + string.Join("\n\n", g.Select(r => r.Label + "\n" + r.Details))));
    public string Html => "<h2>Hardened policy alignment</h2><pre style='white-space:pre-wrap'>" + WebUtility.HtmlEncode(Text) + "</pre>";
    public string Markdown => "\n## Hardened policy alignment\n\n    " + Text.Replace("\r","").Replace("\n","\n    ") + "\n";

    private static string Outcome(PolicyOutcome state) => state switch
    {
        PolicyOutcome.MeetsWithExceptions => "Meets selected policy with accepted exceptions",
        PolicyOutcome.MeetsPolicy => "Meets selected policy",
        PolicyOutcome.NotAssessed => "Not assessed",
        _ => state.ToString()
    };

    private static string Counts(IEnumerable<RequirementRow> rows)
    {
        var items = rows.Select(r => r.Result).ToList();
        var score = PolicySummary.From(items);
        return $"{score.Verified}/{score.Applicable} verified · " + string.Join(" · ",
            Enum.GetValues<ControlState>().Where(s => s != ControlState.Verified).Select(s => $"{s} {items.Count(i => i.State == s)}"));
    }

    internal static string Name(string? value) => value != null && value.Length <= 64 &&
        value.All(c => char.IsLetterOrDigit(c) || " .-_".Contains(c)) ? value : "[local record]";

    public static HardenedAssessment Evaluate(LabProject project, DateTimeOffset now)
    {
        var report = new HardenedAssessment();
        var lab = project.Hardened;
        var rows = report.Rows;
        var answers = DesignAnswers.Latest(project.Answers);
        var scope = LabCompatibility.For(answers, lab?.Design.Scope).TestScope(answers, lab?.Design.Scope);
        var configs = HardenedLab.Preview(project).Select(i => HardenedLab.Configuration(project,
            HardenedLab.ModuleFor(project, i.Target)!)).OfType<CaConfiguration>().Distinct().ToArray();
        var eligible = new HashSet<CaConfiguration>();
        string Module(CaConfiguration c) => HardenedLab.ModuleFor(project, c.Identity.Target)!;
        string Target(CaConfiguration c) => $"{c.Identity.Target.Family} {c.Identity.Target.Tier} {Name(c.Identity.Host)} {c.Identity.Algorithm} {c.Identity.Provider?.Device}";

        void Add(string label, CaConfiguration[] targets, ControlResult rule, string info = "", string? client = null)
        {
            var binding = Hashing.TextSha256(JsonSerializer.Serialize(new { project.Id, label, client, targets, rule.Control,
                Checks = rule.Checks.Where(c => c.Stage == CheckStage.AfterInstall && c.Met == null).Select(c => c.Requirement),
                Scope = rule.Control == HardenedControl.Compatibility ? scope : null }));
            if (rows.Any(r => r.Binding == binding)) return;
            var ready = targets.Length > 0 && targets.All(c => eligible.Contains(c) &&
                !string.IsNullOrWhiteSpace(c.InstallationId) && !string.IsNullOrWhiteSpace(c.CertificateId)
                && !string.IsNullOrWhiteSpace(c.PublicKeyId)) && rule.Exclusion == null;
            var e = lab!.Evidence.LastOrDefault(x => x.Workload == binding && x.Control == rule.Control);
            var review = e == null ? null : lab.Reviews.LastOrDefault(r => r.EvidenceIds.Contains(e.Id));
            var checks = rule.Checks.ToArray();
            CertificateDates? validity = null;
            var pending = checks.Where(x => x.Stage == CheckStage.AfterInstall && x.Met == null).ToArray();
            if (CaKeyEvidence.Applies(rule.Control))
            {
                var (met, wrapped, detail) = CaKeyEvidence.Evaluate(project, Module(targets[0]), targets[0], rule.Control, now, ready);
                for (int i = 0; i < pending.Length; i++)
                    checks[Array.IndexOf(checks, pending[i])] = pending[i] with { Met = i == 0 ? met : wrapped };
                info += "\n" + detail;
                pending = [];
                ready = false; // These controls use the dedicated evidence review, never the generic checklist.
            }
            else if (ready && e is { Source: EvidenceSource.Document } && e.Configuration == targets[0]
                && review is { EvidenceIds.Count: 1 } && HardenedLab.IsCurrent(project, review, now)
                && targets.All(c => LabCa.Installed(project, Module(c))?.InstalledAt <= e.CollectedAt)
                && e.Method == "reviewed-checks.v1" && e.Findings is { } findings && findings.Length == pending.Length
                && findings.Length > 0 && findings.All(v => v is 'Y' or 'N')
                && review.Outcome == (findings.Contains('N') ? ControlState.Failed :
                    rule.ExceptionOnly ? ControlState.AcceptedException : ControlState.Verified))
            {
                validity = e.Validity;
                for (int i = 0; i < pending.Length; i++)
                    checks[Array.IndexOf(checks, pending[i])] = pending[i] with { Met = findings[i] == 'Y' };
                info += $"\nReviewed document {e.ArtifactRef} · {Name(review.Reviewer)} {review.ReviewedAt:u}"
                    + (review.CeremonyId == null ? "" : " · ceremony " + Name(review.CeremonyId))
                    + $" · collected {e.CollectedAt:u} · recheck after configuration, installation or evidence changes"
                    + (review.Witness == null ? "" : " · witness " + Name(review.Witness))
                    + (e.ClientTest == null ? "" : " · " + Name(e.ClientTest));
            }
            else if (rule.Exclusion == null)
                info += ready ? "\nCurrent documentary review required." : "\nCheck installation, certificate and public key IDs and preflight.";
            if (rule.Control == HardenedControl.Strength && targets[0].Term is { } term)
            {
                checks = [.. checks, .. term.Observed(targets[0], validity, DateOnly.FromDateTime(now.UtcDateTime))];
                if (validity != null)
                {
                    info += $"\nObserved certificate {validity.NotBefore:yyyy-MM-dd} through {validity.NotAfter:yyyy-MM-dd}";
                    var remaining = validity.NotAfter.DayNumber - DateOnly.FromDateTime(now.UtcDateTime).DayNumber;
                    if (remaining < 365 && (targets[0].Identity.Target.Tier == CaTier.Issuing || term.IssuingYears == null))
                        info += $"\nOnly {Math.Max(remaining, 0)} days remain. A one-year leaf cannot receive its full term.";
                }
            }
            rows.Add(new(label, binding, targets, rule with { Checks = checks }, info.Trim(), ready, pending));
        }

        foreach (var c in configs)
        {
            var id = Module(c);
            var ca = c.Identity;
            var setup = ca.Provider?.Setup;
            var mark = LabCa.Installed(project, id);
            var (record, at) = CaPreflight.MatchingReview(project, id, c, mark, now);
            CaPolicyInput input = new(ca.Target.Tier, ca.Algorithm, ca.Provider?.Device ?? KeyDevice.Unknown)
            {
                LastSignature = c.LastSignature, ProtectionThrough = c.ProtectionThrough,
                Recovery = new(setup?.Recovery ?? RecoveryMethod.Unknown, RestoreSupported: setup?.RestoreSupported),
                Authorization = new(setup?.Authentication ?? ProviderAuthentication.Unknown)
            };
            var info = "Preflight pending";
            if (record != null)
            {
                eligible.Add(c);
                var facts = mark == null || record.Configuration == c ? KeyReadiness.Evaluate(project, id, at, HardenedDesigner.DiscoveryAge, setup?.Host)
                    : KeyReadiness.ForInstallation(project, id, at, HardenedDesigner.DiscoveryAge, setup?.Host, record.Configuration);
                input = CaPreflight.Input(record, facts);
                var p = record.Review;
                info = $"Preflight {p.Method} {p.ArtifactRef} · {Name(p.Reviewer)} {record.ReviewedAt:u} · {c.CeremonyMode}"
                    + (p.Witness == null ? "" : " · witness " + Name(p.Witness));
            }
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var state = CaState.Read(project, ca, now, reviewKeys: false);
            DateOnly? installedOn = mark == null ? null : state.Start;
            var result = lab!.Design.Policy.Evaluate(input with { Term = c.Term, InstalledOn = installedOn, ObservedExpiry = state.Observed ? state.Expiry : null }, today);
            foreach (var rule in result.Controls)
            {
                var row = rule;
                if (rule.Control == HardenedControl.Strength && state.Problem != null)
                    row = rule with { Checks = [.. rule.Checks, new(state.Problem, false, CheckStage.Design)] };
                if (rule.Control == HardenedControl.Custody && CaPreflight.Unresolved(lab, ca) != null)
                    row = rule with { Checks = [.. rule.Checks, new("Resolve failed device test", false, CheckStage.BeforeInstall)] };
                var observed = rule.Control switch
                {
                    HardenedControl.Strength => state.Observed ? state.Summary : c.Term!.Describe(c, installedOn ?? today),
                    HardenedControl.Custody => $"Required {c.Requirements.Custody} · {Name(ca.Provider?.Name)} · device {Name(ca.Provider?.DeviceId)}",
                    HardenedControl.Generation => "Installed key reference " + Name(c.PublicKeyId),
                    HardenedControl.Authorization => $"Mechanism {setup?.Authentication}" + (row.ExceptionOnly ? " · residual risk of stored credential disclosure. Review rotation and disconnect." : ""),
                    HardenedControl.Recovery => $"Method {setup?.Recovery}" + (row.ExceptionApproved ? " · loss requires replacement and reissuance." : ""),
                    HardenedControl.Export => c.Requirements.ProhibitWrappedExport ? "Wrapped export prohibited" : "Wrapped export permitted by policy",
                    _ => ""
                };
                Add(Target(c), [c], row, observed + "\n" + info + (rule.Control == HardenedControl.Fips && result.NextReview != null
                    ? $" · CMVP {input.Module.Status} level {input.Module.Level} · review due {result.NextReview:yyyy-MM-dd}" : ""));
            }
        }
        foreach (var root in configs.Where(c => c.Identity.Target.Tier == CaTier.Root))
        foreach (var online in configs.Where(c => c.Identity.Target.Tier == CaTier.Issuing))
            Add(Target(root) + " / " + Target(online), [root, online],
                HardenedPolicy.Separation(root.Identity.Provider?.DeviceId, online.Identity.Provider?.DeviceId, null));

        if (configs.Length > 0)
        {
            foreach (var path in HardenedDesigner.Paths(answers, scope,
                f => configs.Where(c => c.Identity.Target.Family == f).All(eligible.Contains) ? true : null))
                Add($"{path.Family} {path.Workload} · {path.Operation} · {Name(path.Client)} · {path.Expected}",
                    configs.Where(c => c.Identity.Target.Family == path.Family).ToArray(), path.Result, client: path.Client);
            if (!string.IsNullOrWhiteSpace(scope.Exclusions))
                Add("Excluded clients · " + Name(scope.Exclusions), [], new(HardenedControl.Compatibility, [], Exclusion: "Outside declared scope"));
        }

        rows.Sort((a,b) => a.Result.State != b.Result.State ? a.Result.State.CompareTo(b.Result.State) : string.CompareOrdinal(a.Label,b.Label));
        var score = report.Summary;
        var h = report.History = new(HardenedLab.PolicyVersion, now, score.Verified, score.Applicable, score.Outcome,
            rows.Count(r => r.Result.ExceptionApproved), rows.Count(r => r.Result.State == ControlState.AcceptedException),
            Hashing.TextSha256(JsonSerializer.Serialize(rows)));
        var prior = project.ModuleProgress.Select(p => p.Hardened?.Score).OfType<ScoreHistory>()
            .Where(s => s.At <= now).MaxBy(s => s.At);
        report.Heading = $"Hardened · {Name(project.Name)} · {lab?.Design.Policy.Profile} · {h.Version} · {now:u}\n{Outcome(score.Outcome)} · {Counts(rows)}"
            + $"\nRestoration exceptions {h.Rebuilds} · plaintext exceptions {h.Plaintext}"
            + (prior == null ? "" : $"\nRecorded {prior.At:u} {prior.Version} · {prior.Verified}/{prior.Applicable} {Outcome(prior.Outcome)} · restoration exceptions {prior.Rebuilds} · plaintext {prior.Plaintext} · {(h.Digest == prior.Digest ? "unchanged" : "requirements or evidence changed")}")
            + "\n" + string.Join("\n", Enum.GetValues<HardenedControl>().Select(k => k + " · " + Counts(rows.Where(r => r.Result.Control == k))));
        return report;
    }

    public static string? Record(LabProject project, RequirementRow row, DateTimeOffset now,
        string artifact, string reviewer, string findings, string? witness = null, string? clientTest = null,
        DateTimeOffset? collectedAt = null, string? ceremonyId = null, CertificateDates? validity = null)
    {
        var lab = project.Hardened;
        if (CaKeyEvidence.Applies(row.Result.Control)) return "Use the dedicated CA key evidence review.";
        var current = Evaluate(project, now).Rows.SingleOrDefault(r => r.Binding == row.Binding);
        if (lab == null || current?.Ready != true || current.Evidence != row.Evidence)
            return "Refresh and check installed identities and preflight.";
        if (findings.Length != current.Required.Length
            || findings.Length == 0 || findings.Any(c => c is not ('Y' or 'N')))
            return "Review every applicable post-install check.";
        if (current.Result.Control != HardenedControl.Compatibility) clientTest = null;
        if (current.Result.Control == HardenedControl.Compatibility && (string.IsNullOrWhiteSpace(clientTest) || Name(clientTest) != clientTest))
            return "Supply a short client version and endpoint using letters, digits, spaces, dots or hyphens.";
        if (current.Result.Control == HardenedControl.Strength && (validity == null || validity.NotBefore >= validity.NotAfter))
            return "Enter the installed certificate start and expiry dates.";
        var collected = collectedAt ?? now;
        if (collected > now || current.Targets.Any(c =>
            LabCa.Installed(project, HardenedLab.ModuleFor(project, c.Identity.Target)!)?.InstalledAt > collected))
            return "Choose an evidence time after installation and no later than this review.";
        var module = HardenedLab.ModuleFor(project, current.Targets[0].Identity.Target);
        if (ceremonyId != null)
        {
            var ceremony = project.Ceremonies.SingleOrDefault(c => c.Id == ceremonyId && c.ModuleId == module);
            if (ceremony == null || LabCeremony.EffectiveMode(ceremony) != current.Targets[0].CeremonyMode)
                return "Choose a ceremony matching this CA and its approval mode.";
            if (current.Result.Control == HardenedControl.Recovery && findings[0] == 'Y'
                && ceremony.Recovery?.ExerciseStatus != "passed")
                return "The linked ceremony must record a successful recovery exercise.";
        }
        var old = lab.Evidence.LastOrDefault(e => e.Workload == row.Binding);
        if (old != null && old.CollectedAt > collected) return "This evidence predates the latest review evidence.";
        var evidence = new CaEvidence(CaEvidence.Version, Guid.NewGuid().ToString("N"), project.Id, current.Targets[0],
            current.Result.Control, EvidenceSource.Document, collected, "reviewed-checks.v1", artifact, row.Binding, Supersedes: old?.Id)
            { Findings = findings, ClientTest = clientTest, Validity = validity };
        var outcome = findings.Contains('N') ? ControlState.Failed :
            current.Result.ExceptionOnly ? ControlState.AcceptedException : ControlState.Verified;
        var review = new CaReview(Guid.NewGuid().ToString("N"), [evidence.Id], reviewer, now, outcome,
            RecheckTrigger: "Configuration, installation or evidence change",
            CeremonyId: ceremonyId,
            Reason: current.Result.ExceptionOnly ? "Vendor persistence required per approved preflight" : null, Witness: witness);
        lab.Evidence.Add(evidence);
        lab.Reviews.Add(review);
        try { HardenedLab.Validate(project); }
        catch (JsonException ex)
        {
            lab.Reviews.Remove(review);
            lab.Evidence.Remove(evidence);
            return ex.Message;
        }
        return null;
    }
}
