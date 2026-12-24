namespace PkiFoundryAdcs.Domain;

public enum HardenedProfile { Hardened, Fips, HighAssurance }
public enum CaTier { Root, Issuing }
public enum CustodyRequirement { Device, Physical, DedicatedHsm }
public enum KeyDevice { Unknown, Software, BoundLater, Simulator, VirtualTpm, PhysicalTpm, PhysicalHsm, CloudHsm }
public enum RecoveryMethod { Unknown, Restore, Rebuild }
public enum ProviderAuthentication { Unknown, Device, ProtectedStore, VendorPlaintext, FactoryDefault, SharedAdmin }
public enum CmvpStatus { Unknown, Active, Interim, Historical, Revoked }
public enum HardenedControl
{
    Compatibility, Strength, Custody, Generation, Export, Separation, Recovery, Fips, Authorization
}

public enum ControlState { Pending, Failed, Verified, AcceptedException, NotApplicable }
public enum PolicyOutcome { NotAssessed, Incomplete, Nonconforming, MeetsPolicy, MeetsWithExceptions }
public enum CheckStage { Design, BeforeInstall, AfterInstall }

/// <summary>Inputs are already matched to the target. Null means unknown, false means contrary evidence.</summary>
public sealed record PolicyCheck(string Requirement, bool? Met, CheckStage Stage);
public sealed record ControlResult(HardenedControl Control, IReadOnlyList<PolicyCheck> Checks,
    bool ExceptionApproved = false, bool ExceptionOnly = false, string? Exclusion = null)
{
    public bool DesignConflict => Checks.Any(c => c.Stage == CheckStage.Design && c.Met == false);
    public bool BlocksInstallation => Checks.Any(c => c.Stage != CheckStage.AfterInstall && c.Met != true);
    public ControlState State => Exclusion != null ? ControlState.NotApplicable
        : Checks.Any(c => c.Met == false) ? ControlState.Failed
        : Checks.Count == 0 || Checks.Any(c => c.Met is null) ? ControlState.Pending
        : ExceptionOnly ? ControlState.AcceptedException : ControlState.Verified;
}

public sealed record PolicySummary(int Verified, int Applicable, PolicyOutcome Outcome, bool BlocksInstallation)
{
    // Supply each applicable CA, relationship and client operation once.
    public static PolicySummary From(IEnumerable<ControlResult> results)
    {
        var all = results.ToList();
        var rows = all.Where(r => r.State != ControlState.NotApplicable).ToList();
        var outcome = rows.Count == 0 ? PolicyOutcome.NotAssessed
            : rows.Any(r => r.State == ControlState.Failed) ? PolicyOutcome.Nonconforming
            : rows.Any(r => r.State == ControlState.Pending) ? PolicyOutcome.Incomplete
            : rows.Any(r => r.ExceptionApproved || r.State == ControlState.AcceptedException)
                ? PolicyOutcome.MeetsWithExceptions : PolicyOutcome.MeetsPolicy;
        return new(rows.Count(r => r.State == ControlState.Verified), rows.Count, outcome,
            rows.Count == 0 || all.Any(r => r.BlocksInstallation));
    }
}

public sealed record TierPolicy(int MinimumLevel = 0, CustodyRequirement Custody = CustodyRequirement.Device,
    bool RequireRestore = false, bool ProhibitWrappedExport = false, int MinimumStrength = 112);

public sealed record ExceptionApproval(bool? OperatorAccepted = null, bool? IndependentWitnessAccepted = null);
public sealed record RecoveryReview(RecoveryMethod Method = RecoveryMethod.Unknown, bool? PlanDocumented = null,
    bool? LossAcknowledged = null, bool? RestoreSupported = null, bool? BackupRequired = null,
    bool? ProtectedBackup = null, bool? ExercisePassed = null, ExceptionApproval? Approval = null);

public sealed record AuthorizationReview(ProviderAuthentication Method = ProviderAuthentication.Unknown,
    bool? LeastPrivilege = null, bool? ServiceAccess = null, bool? InstalledPermissions = null,
    bool? ApprovedConfiguration = null, ExceptionApproval? Approval = null, bool? VendorRequiresPersistence = null,
    bool? DedicatedIdentity = null, bool? DefaultsReplaced = null, bool? StoreRestricted = null,
    bool? VolumeAndBackupsProtected = null, bool? ConnectorRestrictedOrUnused = null,
    bool? RotationAndResponsePlan = null, bool? AuditReviewed = null,
    bool? DisconnectPlanned = null, bool? Disconnected = null);

public sealed record ModuleReview(CmvpStatus Status = CmvpStatus.Unknown, int? Level = null,
    DateOnly? Reviewed = null, DateOnly? Sunset = null, bool? CurrentConfiguration = null,
    bool? CertificateAndPolicy = null, bool? ModuleVersionAndBoundary = null,
    bool? EnvironmentAndDependencies = null, bool? CaveatsMet = null, bool? ApprovedMode = null,
    bool? GenerationCovered = null, bool? SigningCovered = null, bool? InstalledMapping = null,
    bool ExistingDeployment = false, bool? HistoricalReassessment = null);

public sealed record CaPolicyInput(CaTier Tier, string Algorithm, KeyDevice Device)
{
    public CaTerm? Term { get; init; }
    public DateOnly? InstalledOn { get; init; }
    public DateOnly? ObservedExpiry { get; init; }
    public DateOnly? LastSignature { get; init; }
    public DateOnly? ProtectionThrough { get; init; }
    public bool LegacyVerificationOnly { get; init; }
    public bool? InstalledParametersMatch { get; init; }
    public bool? AlgorithmSupported { get; init; }
    public bool? ExperimentalStrengthReviewed { get; init; }
    public TpmFacts? Tpm { get; init; }
    public bool? ProviderReady { get; init; }
    public bool? VirtualBoundaryAccepted { get; init; }
    public bool DirectUsbOnHyperV { get; init; }
    public bool? InstalledBoundaryMatch { get; init; }
    public bool? GeneratedInDevice { get; init; }
    public bool? PlaintextExportBlocked { get; init; }
    public bool? WrappedExportBlocked { get; init; }
    public bool Witnessed { get; init; }
    public RecoveryReview Recovery { get; init; } = new();
    public AuthorizationReview Authorization { get; init; } = new();
    public ModuleReview Module { get; init; } = new();
}

public sealed record CaPolicyResult(TierPolicy Effective, IReadOnlyList<ControlResult> Controls,
    DateOnly? NextReview, bool SunsetWarning);

/// <summary>Pure rules for Hardened labs. No saved answers or device state are mutated.</summary>
public sealed record HardenedPolicy(HardenedProfile Profile = HardenedProfile.Hardened)
{
    public TierPolicy Root { get; init; } = new();
    public TierPolicy Issuing { get; init; } = new();
    public bool PermitInterim { get; init; }
    public bool PermitFipsRebuild { get; init; }

    public TierPolicy Effective(CaTier tier)
    {
        var local = tier == CaTier.Root ? Root : Issuing;
        if (local.MinimumLevel is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(local.MinimumLevel));
        var floor = Profile switch
        {
            HardenedProfile.Hardened => 0,
            HardenedProfile.Fips => 1,
            HardenedProfile.HighAssurance => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(Profile))
        };
        var level = Math.Max(floor, local.MinimumLevel);
        return local with
        {
            MinimumLevel = level,
            Custody = floor == 3 ? CustodyRequirement.DedicatedHsm : local.Custody,
            RequireRestore = local.RequireRestore || floor == 3 || (level > 0 && !PermitFipsRebuild),
            MinimumStrength = Math.Max(112, local.MinimumStrength)
        };
    }

    private static PolicyCheck Design(string name, bool? met) => new(name, met, CheckStage.Design);
    private static PolicyCheck Before(string name, bool? met) => new(name, met, CheckStage.BeforeInstall);
    private static PolicyCheck After(string name, bool? met) => new(name, met, CheckStage.AfterInstall);

    // One result per client operation. Include every CA signature and the leaf key in the path.
    public static ControlResult Compatibility(string useCase, IReadOnlyList<string> pathAlgorithms,
        bool? providerAvailable, bool? infrastructureVerified, bool? operationPassed,
        bool requiresRsa = false, bool inScope = true)
    {
        if (!inScope)
            return new(HardenedControl.Compatibility, [], Exclusion: "Outside the confirmed client scope");
        var rsa = requiresRsa || LabAdvisor.LightsRsa([useCase]);
        var incompatible = rsa && pathAlgorithms.Any(a =>
            !string.IsNullOrWhiteSpace(a) && !a.StartsWith("RSA-", StringComparison.Ordinal));
        bool? matches = incompatible ? false
            : pathAlgorithms.Count < 2 || pathAlgorithms.Any(string.IsNullOrWhiteSpace) ? null : true;
        return new(HardenedControl.Compatibility, [
            Design("Complete compatible certificate path", matches),
            Design("Eligible provider for each CA on the path", providerAvailable),
            After("Presented certificate, chain, trust and revocation verified", infrastructureVerified),
            After("Client operation succeeded", operationPassed)]);
    }

    public static ControlResult Separation(string? rootDevice, string? onlineDevice, bool? isolated,
        bool offlineRootInScope = true)
    {
        if (!offlineRootInScope)
            return new(HardenedControl.Separation, [], Exclusion: "No offline root in scope");
        bool? separate = string.IsNullOrWhiteSpace(rootDevice) || string.IsNullOrWhiteSpace(onlineDevice)
            ? null : !string.Equals(rootDevice.Trim(), onlineDevice.Trim(), StringComparison.OrdinalIgnoreCase);
        return new(HardenedControl.Separation, [
            Design("Separate physical devices for offline and online signing", separate),
            After("Offline isolation and ceremony verified", isolated)]);
    }

    public CaPolicyResult Evaluate(CaPolicyInput ca, DateOnly today)
    {
        var policy = Effective(ca.Tier);
        var fips = Module(ca.Module, policy.MinimumLevel, today, out var due, out var warning);
        return new(policy, [
            Strength(ca, policy, today), Custody(ca, policy),
            new(HardenedControl.Generation, [
                Design("Generate in the selected device", ca.Device != KeyDevice.BoundLater && ca.Device != KeyDevice.Software),
                After("Key-specific generation evidence", ca.GeneratedInDevice)]),
            new(HardenedControl.Export, [
                After("Plaintext export prohibited", ca.PlaintextExportBlocked),
                After("Wrapped export meets policy", policy.ProhibitWrappedExport ? ca.WrappedExportBlocked : true)]),
            Recovery(ca, policy), fips, Authorization(ca, policy)
        ], due, warning);
    }

    private static ControlResult Strength(CaPolicyInput ca, TierPolicy policy, DateOnly today)
    {
        if (ca.LegacyVerificationOnly)
            return new(HardenedControl.Strength, [Before("Authorized for new signing", false)],
                Exclusion: "Legacy verification only. No approval for new signing.");
        var strength = ca.Algorithm switch
        {
            "RSA-2048" => 112,
            "RSA-3072" or "RSA-4096" or "ECDSA-P256" => 128,
            "ECDSA-P384" => 192,
            "ECDSA-P521" => 256,
            _ => 0 // No classical strength inference for experimental families.
        };
        var beyond = today.Year > 2030 || ca.LastSignature?.Year > 2030 || ca.ProtectionThrough?.Year > 2030;
        var minimum = Math.Max(policy.MinimumStrength, beyond ? 128 : 112);
        return new(HardenedControl.Strength, [
            Design("Last signing date including CRLs", ca.LastSignature.HasValue ? true : null),
            Design("Protection horizon supplied", ca.ProtectionThrough.HasValue ? true : null),
            Design("Protection covers final signature", ca.ProtectionThrough.HasValue && ca.LastSignature.HasValue
                ? ca.ProtectionThrough >= ca.LastSignature : null),
            .. ca.Term?.Checks(ca, today) ?? [],
            ca.Algorithm is "ML-DSA-44" or "ML-DSA-65" or "ML-DSA-87"
                ? Design("Experimental parameter set reviewed against strength and lifetime requirements", ca.ExperimentalStrengthReviewed)
                : Design($"At least {minimum} bits for new signing", strength == 0 ? null : strength >= minimum),
            After("Installed key and signature parameters match", ca.InstalledParametersMatch)]);
    }

    private static ControlResult Custody(CaPolicyInput ca, TierPolicy policy)
    {
        bool? accepted = ca.Device switch
        {
            KeyDevice.Unknown => null,
            KeyDevice.PhysicalHsm => true,
            KeyDevice.PhysicalTpm => policy.Custody != CustodyRequirement.DedicatedHsm,
            KeyDevice.VirtualTpm => policy.Custody == CustodyRequirement.Device,
            KeyDevice.CloudHsm => ca.Tier == CaTier.Issuing && policy.Custody == CustodyRequirement.Device,
            _ => false
        };
        var isTpm = ca.Device is KeyDevice.VirtualTpm or KeyDevice.PhysicalTpm;
        var supports = isTpm ? LabKeyStorage.TpmSupport(ca.Algorithm, ca.Tpm) : ca.AlgorithmSupported;
        return new(HardenedControl.Custody, [
            Design("Device meets custody requirement", accepted),
            Design("No direct USB on Hyper-V", !ca.DirectUsbOnHyperV),
            Design("Provider supports the algorithm", supports),
            Before("Virtual boundary accepted", ca.Device == KeyDevice.VirtualTpm ? ca.VirtualBoundaryAccepted : true),
            Before("Provider and device ready", ca.ProviderReady),
            After("Installed key matches device boundary", ca.InstalledBoundaryMatch)]);
    }

    private static bool? Approved(ExceptionApproval? approval, bool witnessed) =>
        approval?.OperatorAccepted & (witnessed ? approval?.IndependentWitnessAccepted : true);

    private static ControlResult Recovery(CaPolicyInput ca, TierPolicy policy)
    {
        var r = ca.Recovery;
        var rebuild = r.Method == RecoveryMethod.Rebuild;
        var approval = Approved(r.Approval, ca.Witnessed);
        var checks = new List<PolicyCheck>
        {
            Design("Recovery method selected", r.Method == RecoveryMethod.Unknown ? null : true),
            Before("Documented recovery plan", r.PlanDocumented),
            Before("Loss impact acknowledged", r.LossAcknowledged),
            After("Recovery exercise passed", r.ExercisePassed)
        };
        if (policy.RequireRestore || r.Method == RecoveryMethod.Restore)
        {
            checks.Add(Design("Restoration supported", r.RestoreSupported));
            checks.Add(After("Protected backup verified", r.ProtectedBackup));
        }
        if (rebuild)
        {
            checks.Add(Design("Policy permits rebuild", !policy.RequireRestore));
            if (ca.Tier == CaTier.Root)
                checks.Add(Design("Restoration unavailable for root exception", !r.RestoreSupported));
            checks.Add(Before("Rebuild approved", approval));
            checks.Add(Before("Backup requirement determined", r.BackupRequired.HasValue ? true : null));
            if (r.BackupRequired == true)
                checks.Add(After("Protected backup verified", r.ProtectedBackup));
        }
        return new(HardenedControl.Recovery, checks,
            ExceptionApproved: rebuild && checks.All(c => c.Stage == CheckStage.AfterInstall || c.Met == true));
    }

    private ControlResult Authorization(CaPolicyInput ca, TierPolicy policy)
    {
        var a = ca.Authorization;
        var plaintext = a.Method == ProviderAuthentication.VendorPlaintext;
        var checks = new List<PolicyCheck>
        {
            Before("Authentication mechanism known", a.Method == ProviderAuthentication.Unknown ? null : true),
            Before("No factory defaults or shared administration", a.Method is not (ProviderAuthentication.FactoryDefault or ProviderAuthentication.SharedAdmin)),
            Before("Least privilege", a.LeastPrivilege),
            Before("Service access", a.ServiceAccess),
            After("Installed key permissions reviewed", a.InstalledPermissions)
        };
        if (policy.MinimumLevel > 0)
            checks.Add(Before("Authentication covered by approved configuration", a.ApprovedConfiguration));
        if (plaintext)
        {
            checks.AddRange([
                Design("Profile permits credential exception", Profile != HardenedProfile.HighAssurance),
                Before("Vendor requires persistence", a.VendorRequiresPersistence),
                Before("Credential exception approved", Approved(a.Approval, ca.Witnessed)),
                Before("Dedicated identity", a.DedicatedIdentity),
                Before("Defaults replaced", a.DefaultsReplaced),
                Before("Restricted credential store", a.StoreRestricted),
                Before("Protected volume and backups", a.VolumeAndBackupsProtected),
                Before("Connector restricted or unused", a.ConnectorRestrictedOrUnused),
                Before("Rotation and incident response documented", a.RotationAndResponsePlan),
                Before("Auditing reviewed", a.AuditReviewed)]);
            if (ca.Tier == CaTier.Root)
            {
                checks.Add(Before("Device disconnect planned", a.DisconnectPlanned));
                checks.Add(After("Device disconnected after ceremony", a.Disconnected));
            }
        }
        return new(HardenedControl.Authorization, checks, ExceptionOnly: plaintext);
    }

    private ControlResult Module(ModuleReview module, int minimum, DateOnly today,
        out DateOnly? due, out bool warning)
    {
        due = null;
        warning = false;
        if (minimum == 0)
            return new(HardenedControl.Fips, [], Exclusion: "FIPS 140-3 not required");

        due = module.Reviewed?.AddMonths(Profile == HardenedProfile.HighAssurance ? 6 : 12);
        warning = module.Sunset is { } sunset && sunset >= today && sunset <= today.AddDays(90);
        bool? acceptable = module.Status switch
        {
            CmvpStatus.Active => true,
            CmvpStatus.Interim => PermitInterim,
            CmvpStatus.Historical => module.ExistingDeployment ? module.HistoricalReassessment : false,
            CmvpStatus.Revoked => false,
            _ => null
        };
        return new(HardenedControl.Fips, [
            Design("Acceptable CMVP status", acceptable),
            Design($"CMVP level {minimum} or higher", module.Level is { } level ? level >= minimum && level <= 4 : null),
            Before("Review current", module.Reviewed <= today && today < due && module.CurrentConfiguration == true ? true : null),
            Before("Status checked against sunset", module.Status == CmvpStatus.Historical || module.Sunset > today ? true : null),
            Before("FIPS 140-3 certificate and security policy reviewed", module.CertificateAndPolicy),
            Before("Module version and boundary", module.ModuleVersionAndBoundary),
            Before("Environment and dependencies", module.EnvironmentAndDependencies),
            Before("Certificate caveats", module.CaveatsMet),
            Before("Approved mode", module.ApprovedMode),
            Before("Generation covered", module.GenerationCovered),
            Before("Signing covered", module.SigningCovered),
            After("Installed provider and key mapped", module.InstalledMapping)]);
    }
}
