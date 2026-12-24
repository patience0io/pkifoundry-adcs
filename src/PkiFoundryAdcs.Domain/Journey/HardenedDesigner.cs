using System.Net;

namespace PkiFoundryAdcs.Domain;

public sealed record ClientPath(string Operation, string Client, string Family, string Expected, ControlResult Result, string Workload);

public static class HardenedDesigner
{
    public static readonly TimeSpan DiscoveryAge = TimeSpan.FromDays(30);
    public static readonly CaProvider Virtual = new("ksp", LabKeyStorage.TpmName, KeyDevice.VirtualTpm);
    public static HardenedDesign Default => new(new(), [], Virtual, Virtual);

    // Freeze planning dates in the draft. Reopening a saved design must never extend its signing window.
    public static HardenedDesign PlanTerms(HardenedDesign design, string family, CaTerm term, DateOnly start)
    {
        var entries = design.Overrides.ToList();
        foreach (var tier in Enum.GetValues<CaTier>())
        {
            if (tier == CaTier.Issuing && term.IssuingYears == null) continue;
            var target = new CaTarget(family, tier);
            var index = entries.FindIndex(o => o.Target == target);
            var entry = index < 0 ? new CaOverride(target) : entries[index];
            var expiry = start.AddYears(term.Years(tier));
            var planned = entry with { ValidityYears = term.Years(tier), LastSignature = expiry.AddDays(-1), ProtectionThrough = expiry };
            if (index < 0) entries.Add(planned);
            else entries[index] = planned;
        }
        return design with { Overrides = entries };
    }

    public static HardenedDesign StartTerms(HardenedDesign design, IReadOnlyDictionary<string, string> answers,
        DateOnly start, IReadOnlyList<LabHierarchy>? existing = null)
    {
        foreach (var path in LabHierarchies.All(answers))
        {
            if (existing?.Any(h => h.Family == path.Family) == true ||
                design.Overrides.Any(o => o.Target.Family == path.Family)) continue;
            design = PlanTerms(design, path.Family, CaTerm.Suggested(path.KeyAlgorithm, start, true), start);
        }
        return design;
    }

    public static HardenedDesign ChangeProfile(LabProject preview, HardenedProfile profile, DateOnly start)
    {
        var current = preview.Hardened!.Design;
        var next = current with { Policy = current.Policy with { Profile = profile } };
        foreach (var path in LabHierarchies.All(preview).Where(h => h.IsClassical))
        {
            var target = new CaTarget(path.Family, CaTier.Root);
            var term = CaTerm.For(preview, target);
            if (term.TermProblem(path.KeyAlgorithm, start) == null) continue;
            // Never rewrite the recorded lifetime of an installed CA.
            if (preview.CaInstalls.Any(i => HardenedLab.Target(preview, i.Module)?.Family == path.Family)) continue;
            var suggested = CaTerm.Suggested(path.KeyAlgorithm, start, term.IssuingYears.HasValue);
            if (term.IssuingYears is { } shorter && shorter < suggested.IssuingYears)
                suggested = suggested with { IssuingYears = shorter };
            next = PlanTerms(next, path.Family, suggested, start);
            next = next with { Overrides = next.Overrides.Select(entry =>
            {
                if (entry.Target.Family != path.Family) return entry;
                var prior = current.Overrides.SingleOrDefault(o => o.Target == entry.Target);
                if (prior?.LastSignature is not { } last || prior.ProtectionThrough is not { } through
                    || last.DayNumber + 1 == through.DayNumber && through <= start.AddYears(term.Years(entry.Target.Tier))) return entry;
                // Retain explicit ceremony dates for review, including conflicts with the new cap.
                return entry with { LastSignature = last, ProtectionThrough = through };
            }).ToArray() };
        }
        return next;
    }

    public static string? DeviceReason(TierPolicy policy, CaTarget target, KeyDevice device, CapabilityResult? facts = null)
    {
        if (target.Family == "pqc" && device is not (KeyDevice.PhysicalHsm or KeyDevice.CloudHsm))
            return "ML-DSA requires a compatible HSM provider.";
        if (device is KeyDevice.Software or KeyDevice.Simulator or KeyDevice.BoundLater or KeyDevice.Unknown)
            return "Hardened requires a new key generated in hardware.";
        if (policy.Custody == CustodyRequirement.DedicatedHsm && device != KeyDevice.PhysicalHsm)
            return "This profile requires a dedicated physical HSM.";
        if (device == KeyDevice.CloudHsm && target.Tier == CaTier.Root)
            return "The offline root requires a local device.";
        if (policy.Custody == CustodyRequirement.Physical && device is KeyDevice.VirtualTpm or KeyDevice.CloudHsm)
            return "Physical custody is required.";
        if (device is KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm)
        {
            if (device == KeyDevice.VirtualTpm && facts?.Host is { VirtualTpm: false } or { VmPresent: false })
                return "Check the named VM and enable its vTPM.";
            if (facts?.Guest?.TpmProbe == DeviceProbe.Absent) return "Guest readiness found no TPM.";
            if (facts?.TpmSupportsKey == false) return "Change the key size or curve to one supported by this TPM.";
        }
        return null;
    }

    public static string? AlgorithmReason(HardenedDesign design, CaTarget target, string algorithm, DateOnly start,
        CapabilityResult? facts, bool usesTpm)
    {
        if (CaTerm.MaxRootYears(algorithm, start) < 2)
            return $"No two-tier {algorithm} lifetime fits before the cutoff.";
        if (usesTpm && LabKeyStorage.TpmSupport(algorithm, facts?.Tpm) == false)
            return "Outside the TPM limits from readiness.";
        var strength = design.Policy.Evaluate(new(target.Tier, algorithm, KeyDevice.PhysicalHsm), start)
            .Controls.Single(c => c.Control == HardenedControl.Strength);
        return strength.Checks.FirstOrDefault(c => c.Stage == CheckStage.Design && c.Met == false)?.Requirement;
    }

    public static LabProject Preview(LabProject? source, IReadOnlyDictionary<string, string> answers, HardenedDesign? design)
    {
        var draft = ProjectStore.Create("Preview", DateTimeOffset.Now);
        if (source != null)
        {
            draft.Id = source.Id;
            draft.MachineNames = source.MachineNames;
            draft.MachineAddresses = source.MachineAddresses;
            draft.Observations = source.Observations;
            draft.CaInstalls = source.CaInstalls;
        }
        draft.Answers = answers.Select(pair => new Answer
            { QuestionId = pair.Key, Value = pair.Value, AnsweredAt = draft.CreatedAt }).ToList();
        if (design != null) draft.Hardened = new()
        {
            SchemaVersion = HardenedLab.Version, Design = design,
            Evidence = source?.Hardened?.Evidence.ToList() ?? [],
            Reviews = source?.Hardened?.Reviews.ToList() ?? [],
            Preflights = source?.Hardened?.Preflights.ToList() ?? []
        };
        return draft;
    }

    public static string? Endpoint(string value)
    {
        var parts = value.Split(':');
        if (parts.Length != 2 || !IPAddress.TryParse(parts[0], out var address) || address.ToString() != parts[0]
            || !ushort.TryParse(parts[1], out var port) || port == 0 || port.ToString() != parts[1])
            return null;
        var ip = address.GetAddressBytes();
        return ip is [10, _, _, _] or [172, >= 16 and <= 31, _, _] or [192, 168, _, _]
            ? $"TCP:{port}@{address}" : null;
    }

    public static string Guidance(CaProvider provider) =>
        (provider.Device switch
        {
            KeyDevice.VirtualTpm => "Enable vTPM and review host administrator access and loss recovery.",
            KeyDevice.PhysicalTpm => "Enable TPM on the physical CA and repeat readiness.",
            _ when provider.Setup?.DirectUsb == true => "Assign exclusive USB access while powered off.",
            _ when provider.Setup?.Connector is { } endpoint => "Restrict connector access to " + endpoint + ".",
            _ => "Confirm dedicated device access."
        }) + " Confirm " + provider.Name + " registration and CertSvc access. Configure credentials outside Foundry. Repeat readiness.";

    public static IReadOnlyList<string> Conflicts(HardenedDesign design, CaTarget target, CaProvider? provider,
        string algorithm, bool hyperV, DateOnly today, CapabilityResult? facts = null, CaTerm? term = null, DateOnly? installedOn = null, DateOnly? observedExpiry = null)
    {
        var local = design.Overrides.SingleOrDefault(o => o.Target == target);
        var setup = provider?.Setup;
        var checks = design.Policy.Evaluate(new(target.Tier, algorithm, provider?.Device ?? KeyDevice.Unknown)
        {
            Term = term, InstalledOn = installedOn, ObservedExpiry = observedExpiry,
            LastSignature = local?.LastSignature, ProtectionThrough = local?.ProtectionThrough,
            Tpm = facts?.Tpm, DirectUsbOnHyperV = setup?.DirectUsb == true && (hyperV
                || facts?.Guest is { Platform: LabPlatform.HyperV, Confidence: PlatformConfidence.Service }
                || facts?.Host?.UsbPassthrough == UsbCapability.Unsupported),
            Recovery = new(setup?.Recovery ?? RecoveryMethod.Unknown, RestoreSupported: setup?.RestoreSupported),
            Authorization = new(setup?.Authentication ?? ProviderAuthentication.Unknown)
        }, today);
        var reasons = checks.Controls.SelectMany(c => c.Checks)
            .Where(c => c.Stage == CheckStage.Design && c.Met == false).Select(c => c.Requirement).ToList();
        if (facts != null) reasons.AddRange(facts.HostBlockers);
        if (provider == null || provider.Device == KeyDevice.Unknown)
            reasons.Add("Specify the device and provider");
        else
        {
            if (provider.Device is KeyDevice.PhysicalHsm or KeyDevice.CloudHsm
                && LabCaChoices.Problem(target, provider, hardened: true) is { } issue)
                reasons.Add(issue);
            else if (LabKeyStorage.IsBuiltInSoftware(provider.Name) || provider.Name.Equals(LabHsm.ProviderName, StringComparison.OrdinalIgnoreCase))
                reasons.Add("Choose a hardware provider that generates keys in place");
            if (target.Family == "pqc" && (LabHsm.LacksMlDsa(provider.Name) || provider.Device is KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm))
                reasons.Add("Select an ML-DSA capable KSP");
            if (target.Tier == CaTier.Root && setup?.Connector != null)
                reasons.Add("Keep the offline root disconnected");
            if (design.Policy.Effective(target.Tier).RequireRestore && setup?.RestoreSupported == false)
                reasons.Add("Choose a device supporting restoration");
            if (provider.DeviceId is { Length: > 0 } id && design.Overrides.Where(o => o.Target.Tier != target.Tier)
                .Select(o => o.Provider).Append(target.Tier == CaTier.Root ? design.Issuing : design.Root)
                .Any(other => string.Equals(id.Trim(), other?.DeviceId?.Trim(), StringComparison.OrdinalIgnoreCase)))
                reasons.Add("Separate offline and online devices");
        }
        return reasons.Distinct().ToList();
    }

    public static bool RequiresRsa(IEnumerable<string> uses) => LabAdvisor.LightsRsa(uses);

    public static IReadOnlyList<string> Workloads(IReadOnlyDictionary<string, string> answers)
    {
        var uses = BaseWorkloads(answers).ToList();
        var additions = answers.GetValueOrDefault(LabCompatibility.Question)?.Split(',') ?? [];
        if (additions.Contains("ad") && !uses.Contains(LabAdvisor.DcCertificates)) uses.Add(LabAdvisor.DcCertificates);
        if (additions.Contains("auth") && !uses.Contains(LabAdvisor.SmartCardLogon)) uses.Add(LabAdvisor.SmartCardLogon);
        return uses;
    }

    internal static IReadOnlyList<string> BaseWorkloads(IReadOnlyDictionary<string, string> answers)
    {
        var uses = LabAdvisor.Chosen(answers).ToList();
        foreach (var (feature, use) in new[]
        {
            (LabDesigner.VirtualSmartCard, LabAdvisor.SmartCardLogon),
            (LabDesigner.Ndes, LabAdvisor.NetworkDevices), (LabDesigner.Nps, LabAdvisor.NetworkAccess),
            (LabDesigner.ServerTls, LabAdvisor.ServerTls), (LabDesigner.CodeSigning, LabAdvisor.CodeSigning),
            (LabDesigner.Cep, LabAdvisor.EnrollmentWeb)
        })
            if (LabDesigner.Has(feature, answers) && !uses.Contains(use)) uses.Add(use);
        // Smart cards and Hello add the KDC check themselves. That alone doesn't imply LDAP or ADWS.
        if (LabDesigner.Has(LabDesigner.KdcCheck, answers)
            && !uses.Any(u => u is LabAdvisor.DcCertificates or LabAdvisor.SmartCardLogon or LabAdvisor.HelloForBusiness))
            uses.Add(LabAdvisor.DcCertificates);
        return uses;
    }

    public static IEnumerable<string> Problems(LabProject project, DateTimeOffset now)
    {
        var answers = DesignAnswers.Latest(project.Answers);
        if (project.Hardened?.Design is not { } design || LabDesigner.Architecture(answers) != LabPresets.Hardened)
            yield break;
        if (RequiresRsa(Workloads(answers)) && !LabHierarchies.All(answers).Any(h => h.Family == "rsa"))
            yield return "Add an RSA hierarchy for the selected workloads.";
        var hyperV = LabEnvironment.Hosting(answers) == LabEnvironment.HostingHyperV;
        if (LabHsm.IsOn(answers))
            yield return "Remove the simulator before recording Hardened custody.";
        foreach (var ca in HardenedLab.Preview(project))
        {
            var local = design.Overrides.SingleOrDefault(o => o.Target == ca.Target);
            if (ca.Algorithm == "RSA-2048" && (local?.LastSignature == null || local.ProtectionThrough == null))
                yield return ca.Host + " needs last signature and protection dates for RSA-2048.";
            var facts = KeyReadiness.Evaluate(project, HardenedLab.ModuleFor(project, ca.Target)!, now,
                DiscoveryAge, ca.Provider?.Setup?.Host);
            var state = CaState.Read(project, ca, now);
            if (state.Problem != null) yield return ca.Host + " · " + state.Problem;
            if (ca.Provider != null && LabCa.Machine(LabInventory.Plan(project), HardenedLab.ModuleFor(project, ca.Target)!) is { } machine
                && LabCaChoices.DeviceProblem(project, machine, ca.Provider.Device) is { } issue)
                yield return ca.Host + " · " + issue;
            foreach (var reason in Conflicts(design, ca.Target, ca.Provider, ca.Algorithm, hyperV, DateOnly.FromDateTime(now.UtcDateTime),
                facts, CaTerm.For(project, ca.Target), state.Install == null ? null : state.Start, state.Observed ? state.Expiry : null))
                yield return ca.Host + " · Unmet requirement · " + reason + ". Review key protection.";
        }
    }

    public static string ScopeKey(IReadOnlyDictionary<string, string> answers) =>
        string.Join(",", Workloads(answers)) + "|" + string.Join(",", LabHierarchies.All(answers).Select(h => h.ChainLabel))
        + (answers.TryGetValue(LabCompatibility.Question, out var plan) ? "|" + plan : "");

    public static IEnumerable<ClientPath> Paths(IReadOnlyDictionary<string, string> answers, ClientScope scope,
        Func<string, bool?> eligible)
    {
        var paths = LabHierarchies.All(answers);
        var workloads = Workloads(answers);
        foreach (var use in workloads.Append(LabAdvisor.CaOperations).Distinct())
        {
            var rsa = RequiresRsa([use]);
            var family = rsa ? "rsa" : use == LabAdvisor.PostQuantum ? "pqc"
                : LabAdvisor.LightsEcc([use]) && paths.Any(h => h.Family == "ecc") ? "ecc"
                : LabHierarchies.Signing(answers)?.Family ?? "rsa";
            string[] operations = use switch
            {
                LabAdvisor.DcCertificates => ["LDAPS bind and query", "StartTLS bind and query", "ADWS query", "Kerberos PKINIT"],
                LabAdvisor.SmartCardLogon when workloads.Contains(LabAdvisor.DcCertificates) => ["Interactive smart card sign-in"],
                LabAdvisor.SmartCardLogon => ["Kerberos PKINIT", "Interactive smart card sign-in"],
                LabAdvisor.HelloForBusiness => ["KDC certificate prerequisites only"],
                LabAdvisor.NetworkAccess => ["NPS EAP-TLS", "IKEv2 connection"],
                LabAdvisor.NetworkDevices => ["SCEP enrollment and device acceptance"],
                LabAdvisor.ServerTls => ["IIS connection", "RDP connection"],
                LabAdvisor.CodeSigning => ["Verify signed artifact"],
                LabAdvisor.CaOperations => ["Check CRL and configured OCSP"],
                _ => [LabAdvisor.Titles([use])]
            };
            foreach (var f in use == LabAdvisor.CaOperations ? paths.Select(h => h.Family) : new[] { family })
            foreach (var op in operations)
            foreach (var client in scope.Clients.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!LabCompatibility.Applies(use, op, client)) continue;
                var h = paths.FirstOrDefault(p => p.Family == f);
                var leaf = use is LabAdvisor.DcCertificates or LabAdvisor.HelloForBusiness ? "RSA-3072" : h?.LeafKeyAlgorithm;
                string[] chain = h == null ? [] : [h.RootKeyAlgorithm, h.IssuingKeyAlgorithm, leaf!];
                yield return new(op, client, f, h == null ? "Add " + f : string.Join(" → ", chain),
                    HardenedPolicy.Compatibility(use, chain, h == null ? false : eligible(f), null, null, rsa), use);
            }
        }
    }
}
