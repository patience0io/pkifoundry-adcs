namespace PkiFoundryAdcs.Domain;

/// <summary>Catalog metadata describes the Windows registration, not the key sizes a device supports.</summary>
public sealed record HsmProviderOption(CspKspProvider Provider, string? Problem, string? NamedAlgorithm)
{
    public bool Selectable => Problem == null;
    public string? OtherAlgorithm => NamedAlgorithm == "RSA" ? null : NamedAlgorithm;
}

/// <summary>Per-CA answers for ordinary labs. Older labs inherit the original lab-wide answers until edited.
/// The family and tier are stable even when the primary hierarchy changes.</summary>
public static class LabCaChoices
{
    public static bool Applies(IReadOnlyDictionary<string, string> answers) =>
        LabDesigner.Architecture(answers) is LabPresets.Standard or LabPresets.SingleTier or LabPresets.Ceremony;

    private static string Prefix(CaTarget target) => $"ca-{target.Family}-{target.Tier.ToString().ToLowerInvariant()}-";

    public static readonly string[] Questions = (from family in LabHierarchies.FamilyOrder
        from tier in Enum.GetValues<CaTier>()
        from field in new[] { "years", "provider", "api", "device" }
        select Prefix(new(family, tier)) + field).ToArray();

    public static IEnumerable<CaTarget> Targets(IReadOnlyDictionary<string, string> answers)
    {
        foreach (var path in LabHierarchies.All(answers))
        {
            yield return new(path.Family, CaTier.Root);
            if (LabHierarchies.IsTwoTier(answers)) yield return new(path.Family, CaTier.Issuing);
        }
    }

    public static bool HasProviders(IReadOnlyDictionary<string, string> answers) =>
        Applies(answers) && !LabHsm.IsOn(answers) && !LabKeyStorage.IsQuasiHardware(answers)
        && Targets(answers).Any(t => answers.ContainsKey(Prefix(t) + "provider"));

    public static int? Years(IReadOnlyDictionary<string, string> answers, CaTarget target) =>
        Applies(answers) && int.TryParse(answers.GetValueOrDefault(Prefix(target) + "years"), out var years)
            && years >= 1 && years <= (target.Tier == CaTier.Root ? 30 : 20) ? years : null;

    public static CaProvider? Provider(IReadOnlyDictionary<string, string> answers, CaTarget target)
    {
        if (!Applies(answers) || LabHsm.IsOn(answers) || LabKeyStorage.IsQuasiHardware(answers)) return null;
        var prefix = Prefix(target);
        if (!Enum.TryParse<KeyDevice>(answers.GetValueOrDefault(prefix + "device"), out var device)
            || !answers.TryGetValue(prefix + "api", out var api)
            || !answers.TryGetValue(prefix + "provider", out var name)) return null;
        var provider = new CaProvider(api, name, device);
        return Problem(target, provider) == null ? provider : null;
    }

    // The editable picker and typed names use the same checks. Legacy is advisory.
    public static IReadOnlyList<HsmProviderOption> HsmProviders(CaTarget target, string api, bool hardened)
    {
        // A name can draw attention to a different algorithm. It cannot establish RSA support or an exact limit.
        string? NamedAlgorithm(CspKspProvider p)
        {
            if (target.Family != "rsa" || !p.IsHsm || !LabKeyStorage.IsCsp(p)) return null;
            var words = p.Name.Split(' ');
            if (words.Contains("RSA", StringComparer.OrdinalIgnoreCase)) return "RSA";
            return words.FirstOrDefault(w => w.Equals("GOST", StringComparison.OrdinalIgnoreCase)
                || w.Equals("DSS", StringComparison.OrdinalIgnoreCase));
        }

        return CspKspCatalog.Providers.Select(p => new HsmProviderOption(p,
                Problem(target, new(api, p.Name, KeyDevice.PhysicalHsm), hardened), NamedAlgorithm(p)))
            .OrderByDescending(o => o.Selectable)
            .ThenByDescending(o => o.Provider.IsHsm)
            .ThenByDescending(o => o.Provider.Type.Equals(api, StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(o => o.NamedAlgorithm == "RSA")
            .ThenBy(o => o.OtherAlgorithm != null)
            .ThenByDescending(o => o.Provider.IsCurrent)
            .ThenBy(o => o.Provider.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static string? Problem(CaTarget target, CaProvider provider, bool hardened = false)
    {
        var (api, name, device, _) = provider;
        if (string.IsNullOrWhiteSpace(name) || name.Length > 256 || name.IndexOfAny(['"', '$', '`']) >= 0 || name.Any(char.IsControl))
            return "Choose a registered Windows provider.";
        if (api is not ("ksp" or "csp") || api == "csp" && target.Family != "rsa")
            return "Only RSA supports a legacy CSP.";
        var software = name == LabKeyStorage.SoftwareName;
        var csp = name is LabKeyStorage.DefaultRsaCsp or LabKeyStorage.StrongRsaCsp;
        if (device == KeyDevice.Software)
            return (api == "csp" ? csp : software) ? null : "Choose a Windows software provider for this API.";
        if (device is KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm)
            return target.Family != "pqc" && api == "ksp" && name == LabKeyStorage.TpmName ? null : "Choose a supported TPM algorithm and provider.";
        if (device is not (KeyDevice.PhysicalHsm or KeyDevice.CloudHsm) || LabKeyStorage.IsBuiltInSoftware(name))
            return "Choose a hardware provider.";
        if (name.Trim().Equals(LabKeyStorage.TpmName, StringComparison.OrdinalIgnoreCase))
            return "Select a TPM device.";
        if (CspKspCatalog.Find(name) is { } known)
        {
            if (!known.IsHsm) return $"{known.Category} provider only.";
            if (LabKeyStorage.IsCsp(known) && target.Family != "rsa") return "RSA only in Foundry.";
            if (!known.Type.Equals(api, StringComparison.OrdinalIgnoreCase))
                return $"Switch to {known.Type}.";
        }
        if (target.Family == "pqc" && LabHsm.LacksMlDsa(name))
            return "This provider does not support ML-DSA.";
        if (hardened && name.Trim().Equals(LabHsm.ProviderName, StringComparison.OrdinalIgnoreCase))
            return "Simulator provider excluded by Hardened.";
        return null;
    }

    public static Dictionary<string, string> Apply(IReadOnlyDictionary<string, string> answers, IEnumerable<CaOverride> changes)
    {
        var next = new Dictionary<string, string>(answers);
        foreach (var entry in changes)
        {
            var prefix = Prefix(entry.Target);
            if (entry.ValidityYears is { } years) next[prefix + "years"] = years.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (entry.Provider is not { } provider) continue;
            if (Problem(entry.Target, provider) is { } error) throw new ArgumentException(error);
            next[prefix + "provider"] = provider.Name;
            next[prefix + "api"] = provider.Api;
            next[prefix + "device"] = provider.Device.ToString();
        }
        return next;
    }

    public static void StartTerms(Dictionary<string, string> answers, DateOnly start)
    {
        if (!Applies(answers)) return;
        var twoTier = LabHierarchies.IsTwoTier(answers);
        foreach (var path in LabHierarchies.All(answers))
        {
            var root = new CaTarget(path.Family, CaTier.Root);
            var issuer = root with { Tier = CaTier.Issuing };
            var term = CaTerm.Suggested(path.KeyAlgorithm, start, twoTier, hardened: false);
            var initial = Math.Min(LabCa.RootValidityYears(answers), term.RootYears);
            answers.TryAdd(Prefix(root) + "years", initial.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (term.IssuingYears is not { } years) continue;
            var parent = Years(answers, root) ?? initial;
            var child = Math.Max(1, Math.Min(parent - 1, Math.Min(LabCa.IssuingValidityYears(answers), years)));
            answers.TryAdd(Prefix(issuer) + "years", child.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    public static IEnumerable<string> Problems(IReadOnlyDictionary<string, string> answers, CaTarget? only = null)
    {
        if (!Applies(answers)) yield break;
        foreach (var target in Targets(answers))
        {
            if (only != null && target != only) continue;
            var prefix = Prefix(target);
            if (answers.ContainsKey(prefix + "years") && Years(answers, target) == null)
                yield return $"Check the {target.Family} {target.Tier} lifetime.";
            if (target.Tier == CaTier.Root && LabHierarchies.IsTwoTier(answers) && Provider(answers, target)?.Device == KeyDevice.CloudHsm)
                yield return "Choose a local device for the offline root.";
            if (Provider(answers, target)?.Device == KeyDevice.CloudHsm
                && LabEnvironment.Connectivity(answers) != LabEnvironment.ConnectivityConnected)
                yield return "Cloud HSM access needs a connected lab and an approved service route. Review Environment or choose a local HSM.";
            if (!LabHsm.IsOn(answers) && !LabKeyStorage.IsQuasiHardware(answers)
                && (answers.ContainsKey(prefix + "provider") || answers.ContainsKey(prefix + "device") || answers.ContainsKey(prefix + "api"))
                && Provider(answers, target) == null)
                yield return $"Check the {target.Family} {target.Tier} provider and API.";
        }
    }

    public static string? DeviceProblem(LabProject project, LabMachine machine, KeyDevice device)
    {
        if (device is not (KeyDevice.PhysicalTpm or KeyDevice.VirtualTpm)) return null;
        var hosting = LabEnvironment.Hosting(DesignAnswers.Latest(project.Answers));
        var planned = machine.Source == MachineSource.Build ? hosting : LabEnvironment.HostingManual;
        var observation = ObservationStore.ExactReadinessFor(project, machine);
        var guest = observation is { Synthetic: false } ? observation.KeyReadiness?.Capabilities : null;
        if (guest?.TpmProbe == DeviceProbe.Absent) return "Readiness found no TPM. Check this machine.";
        if (device == KeyDevice.PhysicalTpm && (planned is LabEnvironment.HostingHyperV or LabEnvironment.HostingVmware
            || guest?.Platform is LabPlatform.HyperV or LabPlatform.Vmware))
            return "This VM requires a virtual TPM. Review hosting or choose a vTPM.";
        if (device == KeyDevice.VirtualTpm && guest?.Platform == LabPlatform.Physical)
            return "This physical CA requires a physical TPM.";
        return null;
    }

    public static string Mode(CaProvider? provider) => provider?.Device switch
    {
        KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm => LabKeyStorage.Native,
        KeyDevice.PhysicalHsm or KeyDevice.CloudHsm => LabKeyStorage.Custom,
        KeyDevice.BoundLater => LabKeyStorage.QuasiHardware,
        KeyDevice.Unknown when provider.Name == LabKeyStorage.TpmName => LabKeyStorage.Native,
        KeyDevice.Unknown when CspKspCatalog.Find(provider.Name)?.IsHsm == true => LabKeyStorage.Custom,
        _ => LabKeyStorage.Software
    };
}
