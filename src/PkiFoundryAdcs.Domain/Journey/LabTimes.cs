namespace PkiFoundryAdcs.Domain;

/// <summary>A range of minutes. It is an estimate, and every place that shows one says so.</summary>
public readonly record struct TimeRange(int Low, int High)
{
    public static TimeRange operator +(TimeRange a, TimeRange b) => new(a.Low + b.Low, a.High + b.High);

    /// <summary>"15–40 min", "45 min–2 h" or "3–6½ h". The low end rounds down and the high end up.</summary>
    public string Text
    {
        get
        {
            if (High < 60)
            {
                var low = Math.Max(5, Low / 5 * 5);
                var high = (High + 4) / 5 * 5;
                return low >= high ? high + " min" : low + "–" + high + " min";
            }

            var top = Hours((High + 29) / 30);
            if (Low < 60)
                return Math.Max(5, Low / 5 * 5) + " min–" + top + " h";
            var bottom = Hours(Low / 30);
            return bottom == top ? top + " h" : bottom + "–" + top + " h";
        }
    }

    private static string Hours(int halves) => halves == 1 ? "½" : halves / 2 + (halves % 2 == 0 ? "" : "½");
}

/// <summary>
/// How long a lab takes. The ranges are planning estimates for each step, for someone reading the guide as they go.
/// They leave out installing Windows, downloads and patching. A finished lab shows what it took instead (ADR 036).
/// </summary>
public static class LabTimes
{
    public const string Note = "An estimate. Installing Windows, downloads and patching are extra.";

    /// <summary>A longer pause than this is a break, not work.</summary>
    public static readonly TimeSpan Break = TimeSpan.FromHours(1);

    private static readonly Dictionary<string, TimeRange> Steps = new(StringComparer.Ordinal)
    {
        [LabSeals.Charter] = new(10, 25),
        ["design-choices"] = new(5, 15),
        ["lab-vms"] = new(5, 10),
        [LabVmware.Module] = new(5, 15),
        ["lab-server-readiness"] = new(5, 10),
        [LabHsm.Module] = new(20, 45),
        ["lab-ksp"] = new(5, 15),
        ["lab-ad-ds-dns"] = new(15, 30),
        ["lab-child-domain"] = new(15, 30),
        ["lab-directory-check"] = new(5, 10),
        [LabJoin.Module] = new(5, 10),
        ["lab-pki-web"] = new(10, 20),
        ["lab-root-ca"] = new(15, 30),
        [LabRootCeremony.SignStep] = new(5, 15),
        [LabRootCeremony.CrlStep] = new(5, 10),
        ["lab-policy-ca"] = new(15, 30),
        ["lab-standalone-issuing"] = new(15, 30),
        ["lab-enterprise-ca"] = new(20, 40),
        ["lab-ad-cs"] = new(10, 20),
        ["lab-certificate-templates"] = new(10, 20),
        ["lab-ca-publishing"] = new(10, 25),
        ["lab-online-responder"] = new(15, 30),
        ["lab-online-responder-pqc"] = new(15, 30),
        ["lab-crl-automation"] = new(10, 20),
        ["lab-auto-backup"] = new(10, 20),
        ["lab-pki-alerts"] = new(10, 25),
        ["lab-ca-backup"] = new(20, 45),
        ["lab-disaster-resiliency"] = new(45, 90),
        ["lab-ad-baseline"] = new(5, 10),
        ["lab-tier0-hardening"] = new(10, 20),
        ["lab-security-baseline"] = new(10, 20),
        ["lab-pki-jump"] = new(10, 20),
        ["lab-adcs-roles"] = new(10, 25),
        ["lab-hw-key-protection"] = new(15, 30),
        ["lab-network-ports"] = new(15, 30),
        ["lab-ndes"] = new(20, 40),
        ["lab-cep-ces"] = new(20, 40),
        ["lab-kdc-check"] = new(5, 10),
        ["lab-virtual-smart-card"] = new(10, 25),
        ["lab-server-tls"] = new(15, 30),
        ["lab-key-archival"] = new(20, 40),
        ["lab-nps"] = new(30, 60),
        ["lab-pqc-test"] = new(10, 20),
        [LabHsm.PqcModule] = new(10, 20),
        [LabSeals.Closeout] = new(10, 20)
    };

    /// <summary>The steps that repeat on each machine, and what each one adds.</summary>
    private static TimeRange Each(string moduleId, LabInventoryPlan plan) => moduleId switch
    {
        "lab-vms" => Times(plan.ToBuild.Count, 2, 4),
        LabVmware.Module => Times(plan.ToBuild.Count, 4, 8),
        "lab-server-readiness" => Times(plan.ToRead.Count, 2, 3),
        LabJoin.Module => Times(LabJoin.ToJoin(plan).Count, 2, 4),
        _ => default
    };

    private static TimeRange Times(int count, int low, int high) => new(count * low, count * high);

    public static bool Knows(string moduleId) => Steps.ContainsKey(moduleId) || LabCa.Hierarchy(moduleId) > 1;

    /// <summary>One step. A sealed step takes a few minutes more, for the people who sign it.</summary>
    public static TimeRange Step(string moduleId, LabInventoryPlan plan, bool witnessed)
    {
        // A second or third hierarchy repeats the first one's steps under a numbered id.
        var id = !Steps.ContainsKey(moduleId) && LabCa.Hierarchy(moduleId) > 1
            ? LabCa.IsTemplates(moduleId) ? "lab-certificate-templates" : moduleId[..^2]
            : moduleId;
        return Steps.GetValueOrDefault(id) + Each(moduleId, plan) + (witnessed && moduleId is not (LabSeals.Charter or LabSeals.Closeout) ? new(2, 5) : default);
    }

    /// <summary>The steps still to do. One that is recorded or in place takes no more time.</summary>
    public static TimeRange Left(LabProject project, IEnumerable<PlannedModule> steps, LabInventoryPlan plan) =>
        Sum(project, steps.Where(step => step.Availability is not (ModuleAvailability.Recorded or ModuleAvailability.InPlace)), plan);

    public static TimeRange Sum(LabProject project, IEnumerable<PlannedModule> steps, LabInventoryPlan plan) =>
        steps.Aggregate(default(TimeRange), (total, step) => total + Step(step.Module.Id, plan, LabSeals.Covers(project, step.Module.Id)));

    /// <summary>
    /// How long the lab took to work through: the time between the entries in its record, without breaks longer than an
    /// hour. Null when it holds too little to measure.
    /// </summary>
    public static TimeSpan? Worked(LabProject project)
    {
        var at = project.ModuleProgress.Select(entry => entry.At).Concat(project.Activity.Select(entry => entry.At)).Order().ToList();
        var gaps = at.Zip(at.Skip(1), (first, second) => second - first).Where(gap => gap <= Break).ToList();
        var total = TimeSpan.FromTicks(gaps.Sum(gap => gap.Ticks));
        return total < TimeSpan.FromMinutes(1) ? null : total;
    }
}
