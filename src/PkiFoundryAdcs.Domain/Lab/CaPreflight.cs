using System.Text.Json.Serialization;

namespace PkiFoundryAdcs.Domain;

public enum KeyTestMethod { Unavailable, Disposable, Alternative }
public enum PreflightCheck
{
    Created, Signed, Verified, Deleted, EquivalentCapability, DeviceReady, InDeviceGeneration,
    NoPlaintextExport, NoWrappedExport, SeparateDevices, VirtualBoundary, RecoveryPlan, LossImpact,
    RebuildApproved, BackupDecision, LeastPrivilege, ServiceAccess, ApprovedAuthentication,
    VendorRequiresPersistence, CredentialExceptionApproved, DedicatedIdentity, DefaultsReplaced,
    StoreRestricted, VolumeProtected, ConnectorRestricted, RotationPlan, AuditReviewed, DisconnectPlanned,
    CertificateAndPolicy, ModuleBoundary, Environment, Caveats, ApprovedMode, GenerationCovered, SigningCovered,
    ExperimentalStrength
}

// Operator-reviewed artifacts only. The app never invokes a provider or takes authentication material.
public sealed record PreflightReview(
    [property: JsonRequired] KeyTestMethod Method, IReadOnlyList<PreflightCheck> Checks,
    string Reviewer, string ArtifactRef, string? Witness = null, string? Reason = null,
    string? AlternativeMethod = null, CmvpStatus Status = CmvpStatus.Unknown,
    int? Level = null, DateOnly? Sunset = null, string? Resolves = null);

public sealed record PreflightRecord(string Id, string ProjectId, CaConfiguration Configuration,
    string? ReadinessHash, DateTimeOffset ReviewedAt, PreflightReview Review, string? HostHash = null);

public static class CaPreflight
{
    public const string Setup = "Configure provider authentication outside Foundry using the vendor procedure. "
        + "Verify the CertSvc service identity separately. Never enter credentials in Foundry.";
    public static bool Applies(LabProject project) =>
        LabDesigner.Architecture(DesignAnswers.Latest(project.Answers)) == LabPresets.Hardened;

    public static IReadOnlyList<PreflightCheck> Required(CaConfiguration c, KeyTestMethod method)
    {
        var provider = c.Identity.Provider;
        var setup = provider?.Setup;
        var checks = new List<PreflightCheck>();
        if (method == KeyTestMethod.Disposable)
            checks.AddRange([PreflightCheck.Created, PreflightCheck.Signed, PreflightCheck.Verified, PreflightCheck.Deleted]);
        if (method == KeyTestMethod.Alternative) checks.Add(PreflightCheck.EquivalentCapability);
        if (c.Identity.Target.Family == "pqc") checks.Add(PreflightCheck.ExperimentalStrength);
        checks.AddRange([PreflightCheck.DeviceReady, PreflightCheck.InDeviceGeneration, PreflightCheck.NoPlaintextExport,
            PreflightCheck.SeparateDevices, PreflightCheck.RecoveryPlan, PreflightCheck.LossImpact,
            PreflightCheck.LeastPrivilege, PreflightCheck.ServiceAccess, PreflightCheck.ConnectorRestricted]);
        if (c.Requirements.ProhibitWrappedExport) checks.Add(PreflightCheck.NoWrappedExport);
        if (provider?.Device == KeyDevice.VirtualTpm) checks.Add(PreflightCheck.VirtualBoundary);
        if (setup?.Recovery == RecoveryMethod.Rebuild)
            checks.AddRange([PreflightCheck.RebuildApproved, PreflightCheck.BackupDecision]);
        if (setup?.Authentication == ProviderAuthentication.VendorPlaintext)
        {
            checks.AddRange([PreflightCheck.VendorRequiresPersistence, PreflightCheck.CredentialExceptionApproved,
                PreflightCheck.DedicatedIdentity, PreflightCheck.DefaultsReplaced, PreflightCheck.StoreRestricted,
                PreflightCheck.VolumeProtected, PreflightCheck.RotationPlan, PreflightCheck.AuditReviewed]);
            if (c.Identity.Target.Tier == CaTier.Root) checks.Add(PreflightCheck.DisconnectPlanned);
        }
        if (c.Requirements.MinimumLevel > 0)
            checks.AddRange([PreflightCheck.ApprovedAuthentication, PreflightCheck.CertificateAndPolicy,
                PreflightCheck.ModuleBoundary, PreflightCheck.Environment, PreflightCheck.Caveats,
                PreflightCheck.ApprovedMode, PreflightCheck.GenerationCovered, PreflightCheck.SigningCovered]);
        return checks;
    }

    private static bool FailedTest(PreflightReview review) => review.Method == KeyTestMethod.Disposable
        && !(review.Checks.Contains(PreflightCheck.Created) && review.Checks.Contains(PreflightCheck.Signed)
            && review.Checks.Contains(PreflightCheck.Verified) && review.Checks.Contains(PreflightCheck.Deleted));

    internal static bool SameDevice(CaIdentity a, CaIdentity b) =>
        a.Target == b.Target && a.Provider?.Api == b.Provider?.Api
        && string.Equals(a.Provider?.Name, b.Provider?.Name, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Provider?.DeviceId, b.Provider?.DeviceId, StringComparison.OrdinalIgnoreCase);

    public static PreflightRecord? Unresolved(HardenedLab lab, CaIdentity identity)
    {
        PreflightRecord? failure = null;
        foreach (var record in lab.Preflights.Where(r => SameDevice(r.Configuration.Identity, identity)))
        {
            if (FailedTest(record.Review)) failure = record;
            else if (failure != null && record.Review.Method == KeyTestMethod.Disposable
                && record.Review.Resolves == failure.Id && !string.IsNullOrWhiteSpace(record.Review.Reason)
                && record.ReviewedAt >= failure.ReviewedAt) failure = null;
        }
        return failure;
    }

    public static string? Record(LabProject project, string module, PreflightReview review, DateTimeOffset now)
    {
        if (!Applies(project) || project.Hardened is not { } lab || HardenedLab.Configuration(project, module) is not { } config)
            return "Review the Hardened design and select a CA.";
        if (config.Identity.Provider == null) return "Select a provider before reviewing a key test.";
        var facts = KeyReadiness.Evaluate(project, module, now, HardenedDesigner.DiscoveryAge, config.Identity.Provider.Setup?.Host);
        if (review.Method != KeyTestMethod.Unavailable && facts.GuestHash == null && !FailedTest(review))
            return "Import current readiness for this exact CA before approving a test.";
        if (review.Method == KeyTestMethod.Alternative && Unresolved(lab, config.Identity) != null)
            return "Resolve the failed disposable test, verify cleanup and repeat it before changing methods.";
        var record = new PreflightRecord(Guid.NewGuid().ToString("N"), project.Id, config, facts.GuestHash, now,
            review with { Checks = review.Checks.ToArray() }, facts.HostHash);
        lab.Preflights.Add(record);
        try { HardenedLab.Validate(project); }
        catch (System.Text.Json.JsonException error)
        {
            lab.Preflights.Remove(record);
            return error.Message;
        }
        project.UpdatedAt = now;
        return null;
    }

    public static string? Problem(LabProject project, string module, DateTimeOffset? at = null)
    {
        if (!LabCa.IsCaStep(module)) return null;
        var now = at ?? DateTimeOffset.UtcNow;
        if (!Applies(project))
        {
            if (LabCa.IsEnterprise(module) && Problem(project, LabCa.RootOf(module), now) is { } parent)
                return $"Parent {LabCa.Machine(LabInventory.Plan(project), LabCa.RootOf(module))?.Name} · {parent}";
            if (LabCa.TpmProblem(project, LabInventory.Plan(project), module) is { } problem) return problem;
            var answers = DesignAnswers.Latest(project.Answers);
            if (!LabCaChoices.Applies(answers)) return null;
            if (HardenedLab.Identity(project, module) is not { } ca) return "Select a matching CA.";
            if (LabCaChoices.Problems(answers, ca.Target).FirstOrDefault() is { } error) return error;
            return CaState.Read(project, ca, now).Problem;
        }
        if (project.Hardened == null)
            return "CA installation blocked. Review and adopt the Hardened design, then collect target readiness. "
                + LabCa.TpmProblem(project, LabInventory.Plan(project), module);
        var modules = LabCa.IsEnterprise(module) ? new[] { LabCa.RootOf(module), module } : [module];
        var errors = modules.SelectMany(id => Missing(project, id, now)).Distinct().ToList();
        foreach (var id in modules)
            if (HardenedLab.Identity(project, id) is { } identity && CaState.Read(project, identity, now, reviewKeys: false).Problem is { } error)
                errors.Add(identity.Host + " · " + error);
        return errors.Count == 0 ? null : "CA installation blocked. " + string.Join(" ", errors);
    }

    internal static CaPolicyInput Input(PreflightRecord record, CapabilityResult facts)
    {
        var c = record.Configuration;
        var ca = c.Identity;
        var provider = ca.Provider!;
        var setup = provider.Setup;
        var review = record.Review;
        bool Has(PreflightCheck check) => review.Checks.Contains(check);
        var witnessed = c.CeremonyMode != LabCeremony.ModeSingleOperator;
        var approval = new ExceptionApproval(true, !string.IsNullOrWhiteSpace(review.Witness));
        return new(ca.Target.Tier, ca.Algorithm, provider.Device)
        {
            LastSignature = c.LastSignature, ProtectionThrough = c.ProtectionThrough, Witnessed = witnessed,
            Tpm = facts.Tpm, ProviderReady = facts.ProviderRegistered, AlgorithmSupported = true,
            VirtualBoundaryAccepted = Has(PreflightCheck.VirtualBoundary),
            ExperimentalStrengthReviewed = Has(PreflightCheck.ExperimentalStrength),
            Recovery = new(setup?.Recovery ?? RecoveryMethod.Unknown, Has(PreflightCheck.RecoveryPlan),
                Has(PreflightCheck.LossImpact), setup?.RestoreSupported, Has(PreflightCheck.BackupDecision), Approval: approval),
            Authorization = new(setup?.Authentication ?? ProviderAuthentication.Unknown, Has(PreflightCheck.LeastPrivilege),
                Has(PreflightCheck.ServiceAccess), ApprovedConfiguration: Has(PreflightCheck.ApprovedAuthentication), Approval: approval,
                VendorRequiresPersistence: Has(PreflightCheck.VendorRequiresPersistence), DedicatedIdentity: Has(PreflightCheck.DedicatedIdentity),
                DefaultsReplaced: Has(PreflightCheck.DefaultsReplaced), StoreRestricted: Has(PreflightCheck.StoreRestricted),
                VolumeAndBackupsProtected: Has(PreflightCheck.VolumeProtected), ConnectorRestrictedOrUnused: Has(PreflightCheck.ConnectorRestricted),
                RotationAndResponsePlan: Has(PreflightCheck.RotationPlan), AuditReviewed: Has(PreflightCheck.AuditReviewed),
                DisconnectPlanned: Has(PreflightCheck.DisconnectPlanned)),
            Module = new(review.Status, review.Level, DateOnly.FromDateTime(record.ReviewedAt.UtcDateTime), review.Sunset,
                true, Has(PreflightCheck.CertificateAndPolicy), Has(PreflightCheck.ModuleBoundary), Has(PreflightCheck.Environment),
                Has(PreflightCheck.Caveats), Has(PreflightCheck.ApprovedMode), Has(PreflightCheck.GenerationCovered), Has(PreflightCheck.SigningCovered))
        };
    }

    // Evaluate the original installation decision, or a subsequent matching review.
    internal static (PreflightRecord? Record, DateTimeOffset At) MatchingReview(LabProject project, string module,
        CaConfiguration configuration, CaInstall? mark, DateTimeOffset now)
    {
        var records = project.Hardened!.Preflights.Where(r => r.Configuration.Identity.Target == configuration.Identity.Target);
        var at = mark?.InstalledAt ?? now;
        var record = records.LastOrDefault(r => mark == null || r.Id == mark.PreflightId);
        var latest = records.LastOrDefault();
        if (latest?.Configuration == configuration && latest.ReviewedAt >= at && latest.ReviewedAt <= now)
        {
            record = latest;
            at = latest.ReviewedAt;
        }
        return (record != null && at <= now && !Missing(project, module, at, historical: true).Any() ? record : null, at);
    }

    internal static IEnumerable<string> Missing(LabProject project, string module, DateTimeOffset now, bool historical = false)
    {
        if (project.Hardened is not { } lab || HardenedLab.Configuration(project, module) is not { } c
            || HardenedLab.ModuleFor(project, c.Identity.Target) != module)
        {
            yield return "Select a matching CA and provider for " + module + ".";
            yield break;
        }
        var ca = c.Identity;
        var label = ca.Host + " · ";
        if (ca.Provider is not { } provider)
        {
            yield return label + (ca.Target.Family == "pqc"
                ? "Choose a compatible HSM KSP for ML-DSA."
                : "Select a matching CA and provider for " + module + ".");
            yield break;
        }
        if (LabCa.TpmProblem(project, LabInventory.Plan(project), module) is { } issue) yield return issue;
        // The decision to install predates post-install observations. A failed observation must
        // remain reviewable even when it prevents release of new commands.
        var state = historical ? null : CaState.Read(project, ca, now, reviewKeys: false);
        var answers = DesignAnswers.Latest(project.Answers);
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (HardenedDesigner.RequiresRsa(HardenedDesigner.Workloads(answers))
            && !LabHierarchies.All(answers).Any(h => h.Family == "rsa"))
            yield return label + "Provide an RSA path for the selected workloads.";
        var setup = provider.Setup;
        var record = lab.Preflights.LastOrDefault(r => r.Configuration.Identity.Target == ca.Target);
        var facts = KeyReadiness.Evaluate(project, module, now, HardenedDesigner.DiscoveryAge, setup?.Host);
        // The installation mark adds identifiers. Only the original decision on that exact installation
        // may still use its pre-install readiness, never a different VM or a subsequent reinstall.
        if (record != null && LabCa.Installed(project, module) is { } mark && mark.PreflightId == record.Id
            && record.Configuration == (c with { InstallationId = null, CertificateId = null, PublicKeyId = null }))
        {
            c = record.Configuration;
            facts = KeyReadiness.ForInstallation(project, module, now, HardenedDesigner.DiscoveryAge, setup?.Host, c);
        }
        foreach (var reason in HardenedDesigner.Conflicts(lab.Design, ca.Target, provider, ca.Algorithm,
            LabEnvironment.Hosting(answers) == LabEnvironment.HostingHyperV, today, facts))
            yield return label + "Review key protection · " + reason + ".";
        if (LabHsm.IsOn(answers) || string.IsNullOrWhiteSpace(provider.DeviceId))
            yield return label + "Identify a real, dedicated device or VM custody boundary.";
        if (ObservationStore.Assumed(project) || facts.GuestHash is not { Length: 64 } || facts.ProviderRegistered != true)
            yield return label + "Import current, non-synthetic guest readiness with the exact provider and API. " + string.Join(" ", facts.Issues);
        if (ObservationStore.ExactReadinessFor(project, LabCa.Machine(LabInventory.Plan(project), module)!) is { Blockers.Count: > 0 } row)
            yield return label + string.Join(" ", row.Blockers);
        if (setup?.Host != null && facts.HostHash == null)
            yield return label + "Repeat readiness for the assigned host and guest.";
        if (setup?.Connector != null && facts.Guest?.Connector is ServiceProbe.Stopped or ServiceProbe.Absent)
            yield return label + "Start the connector and repeat readiness.";
        if (provider.Device is KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm &&
            (facts.TpmSupportsKey != true || facts.Guest?.TpmProbe == DeviceProbe.Absent
             || !provider.Name.Equals(LabKeyStorage.TpmName, StringComparison.OrdinalIgnoreCase)))
            yield return label + "Confirm TPM support for " + ca.Algorithm + " on this machine.";
        if (provider.Device is KeyDevice.PhysicalHsm or KeyDevice.CloudHsm
            && provider.Name.Equals(LabKeyStorage.TpmName, StringComparison.OrdinalIgnoreCase))
            yield return label + "The Platform Crypto Provider cannot establish HSM custody.";
        if (Unresolved(lab, ca) is { } failed)
            yield return label + "Resolve the failed disposable test and verify cleanup. Repeat the test and reference " + failed.Id + ".";
        if (record == null || record.Configuration != c || record.ProjectId != project.Id || record.ReviewedAt > now
            || now - record.ReviewedAt >= HardenedDesigner.DiscoveryAge || record.ReadinessHash != facts.GuestHash
            || record.HostHash != facts.HostHash || facts.ObservedAt > record.ReviewedAt)
        {
            yield return label + "Complete a current preflight review for this configuration and readiness file.";
            yield break;
        }
        var review = record.Review;
        if (review.Method == KeyTestMethod.Unavailable)
        {
            yield return label + "No validation method available. Obtain an approved capability test or change provider.";
            yield break;
        }
        if (review.Method == KeyTestMethod.Disposable && ca.Target.Family == "pqc")
            yield return label + "ML-DSA requires a reviewed device-specific alternative.";
        if (review.Method == KeyTestMethod.Alternative && (string.IsNullOrWhiteSpace(review.AlternativeMethod)
            || string.IsNullOrWhiteSpace(review.Reason)))
            yield return label + "Document why a disposable test is unsafe or unsupported and the approved equivalent method.";
        bool Has(PreflightCheck check) => review.Checks.Contains(check);
        foreach (var check in Required(c, review.Method).Where(check => !Has(check)))
            yield return label + "Review " + check + ".";
        var witnessed = c.CeremonyMode != LabCeremony.ModeSingleOperator;
        var exception = setup?.Recovery == RecoveryMethod.Rebuild || setup?.Authentication == ProviderAuthentication.VendorPlaintext;
        if (exception && string.IsNullOrWhiteSpace(review.Reason)) yield return label + "Document exception reason and impact.";
        if (witnessed && (exception || review.Method == KeyTestMethod.Alternative) && string.IsNullOrWhiteSpace(review.Witness))
            yield return label + "Independent witness approval required.";
        var result = lab.Design.Policy.Evaluate(Input(record, facts) with
        {
            Term = c.Term,
            InstalledOn = LabCa.Installed(project, module) is { } installed
                ? state?.Start ?? DateOnly.FromDateTime(installed.InstalledAt.UtcDateTime) : null,
            ObservedExpiry = state is { Observed: true } ? state.Expiry : null
        }, today);
        foreach (var check in result.Controls.SelectMany(control => control.Checks)
            .Where(check => check.Stage != CheckStage.AfterInstall && check.Met != true))
            yield return label + "Required · " + check.Requirement + ".";
    }
}
