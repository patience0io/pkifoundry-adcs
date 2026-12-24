using PkiFoundryAdcs.Domain;

internal static class HardenedPolicyTests
{
    private static readonly DateOnly Today = new(2028, 1, 1);
    private static readonly HardenedPolicy Standard = new();
    private static readonly HardenedPolicy Fips = new(HardenedProfile.Fips);
    private static readonly HardenedPolicy High = new(HardenedProfile.HighAssurance);

    private static readonly CaPolicyInput Root = new(CaTier.Root, "RSA-3072", KeyDevice.PhysicalHsm)
    {
        LastSignature = Today.AddYears(10), ProtectionThrough = Today.AddYears(12),
        AlgorithmSupported = true, ProviderReady = true, InstalledBoundaryMatch = true,
        InstalledParametersMatch = true, GeneratedInDevice = true, PlaintextExportBlocked = true,
        Recovery = new(RecoveryMethod.Restore, PlanDocumented: true, LossAcknowledged: true,
            RestoreSupported: true, ProtectedBackup: true, ExercisePassed: true),
        Authorization = new(ProviderAuthentication.Device, LeastPrivilege: true, ServiceAccess: true,
            InstalledPermissions: true, ApprovedConfiguration: true),
        Module = new(CmvpStatus.Active, Level: 3, Reviewed: Today, Sunset: Today.AddYears(3),
            CurrentConfiguration: true, CertificateAndPolicy: true, ModuleVersionAndBoundary: true,
            EnvironmentAndDependencies: true, CaveatsMet: true, ApprovedMode: true,
            GenerationCovered: true, SigningCovered: true, InstalledMapping: true)
    };

    private static ControlResult Row(HardenedControl id, CaPolicyInput ca, HardenedPolicy? policy = null) =>
        (policy ?? Standard).Evaluate(ca, Today).Controls.Single(c => c.Control == id);

    public static void Profiles()
    {
        Check.Equal(Standard.Profile, HardenedProfile.Hardened, "default");
        Check.Equal(Row(HardenedControl.Fips, Root).State, ControlState.NotApplicable, "optional FIPS");
        var local = Standard with { Root = new(MinimumLevel: 2), Issuing = new(MinimumLevel: 1) };
        var high = local with { Profile = HardenedProfile.HighAssurance, PermitFipsRebuild = true };
        Check.Equal(high.Effective(CaTier.Root).MinimumLevel, 3, "root floor");
        Check.Equal(high.Effective(CaTier.Issuing).MinimumLevel, 3, "issuer floor");
        Check.True(high.Effective(CaTier.Root).RequireRestore, "High Assurance always requires restore");
        var back = high with { Profile = HardenedProfile.Fips };
        Check.Equal(back.Effective(CaTier.Root).MinimumLevel, 2, "original root override preserved");
        Check.Equal(back.Effective(CaTier.Issuing).MinimumLevel, 1, "original issuer override preserved");
        Check.Equal((High with { Issuing = new(4) }).Effective(CaTier.Issuing).MinimumLevel, 4, "stricter local floor");
        Check.Equal(PolicySummary.From(high.Evaluate(Root, Today).Controls).Outcome, PolicyOutcome.MeetsPolicy, "qualified hardware");
    }

    public static void ModuleValidation()
    {
        ControlResult Review(ModuleReview review, HardenedPolicy? policy = null) =>
            Row(HardenedControl.Fips, Root with { Module = review }, policy ?? Fips);
        var m = Root.Module;
        Check.Equal(Review(m).State, ControlState.Verified, "active and mapped");
        Check.Equal(Review(m with { Status = CmvpStatus.Unknown }).State, ControlState.Pending, "unknown");
        Check.Equal(Review(m with { Status = CmvpStatus.Revoked, SigningCovered = null }).State, ControlState.Failed, "revoked wins");
        Check.Equal(Review(m with { Level = 2 }, High).State, ControlState.Failed, "insufficient level");
        var interim = m with { Status = CmvpStatus.Interim };
        Check.True(Review(interim).BlocksInstallation, "interim needs permission");
        Check.Equal(Review(interim, Fips with { PermitInterim = true }).State, ControlState.Verified, "interim allowed");
        var historical = m with { Status = CmvpStatus.Historical };
        Check.True(Review(historical).DesignConflict, "no new historical deployments");
        historical = historical with { ExistingDeployment = true };
        Check.Equal(Review(historical).State, ControlState.Pending, "historical reassessment required");
        Check.Equal(Review(historical with { HistoricalReassessment = true }).State, ControlState.Verified, "reassessed");
        foreach (var stale in new[] { m with { CurrentConfiguration = false }, m with { Reviewed = Today.AddDays(1) },
            m with { Reviewed = Today.AddMonths(-12) }, m with { Sunset = Today.AddDays(-1) }, m with { ApprovedMode = null } })
            Check.True(Review(stale).State == ControlState.Pending && Review(stale).BlocksInstallation, "stale or missing review");
        Check.True(!Review(m with { InstalledMapping = null }).BlocksInstallation, "mapping follows installation");
        Check.True(Review(m with { SigningCovered = false }).BlocksInstallation, "service outside validation scope");
        Check.Equal(High.Evaluate(Root, Today).NextReview, Today.AddMonths(6), "six months");
        Check.Equal(Fips.Evaluate(Root, Today).NextReview, Today.AddMonths(12), "twelve months");
        Check.True(Review(m with { Reviewed = Today.AddMonths(-6) }, High).BlocksInstallation, "high review expired");
        foreach (var days in new[] { 90, 91 })
            Check.Equal(Fips.Evaluate(Root with { Module = m with { Sunset = Today.AddDays(days) } }, Today).SunsetWarning,
                days == 90, "sunset warning boundary");
    }

    public static void Lifetime()
    {
        var end = new DateOnly(2030, 12, 31);
        var shortLab = Root with { Algorithm = "RSA-2048", LastSignature = end, ProtectionThrough = end };
        ControlState Strength(CaPolicyInput ca) => Row(HardenedControl.Strength, ca).State;
        Check.Equal(Strength(shortLab), ControlState.Verified, "through 2030");
        Check.Equal(Strength(shortLab with { LastSignature = end.AddDays(1) }), ControlState.Failed, "late CRL");
        Check.Equal(Strength(shortLab with { ProtectionThrough = end.AddDays(1) }), ControlState.Failed, "late protection");
        Check.Equal(Strength(shortLab with { ProtectionThrough = null }), ControlState.Pending, "unknown horizon");
        Check.Equal(Strength(shortLab with { LastSignature = null }), ControlState.Pending, "unknown signature date");
        var proposal = shortLab with { Term = new(3, 2), LastSignature = new(2029, 12, 31) };
        ControlState At(DateOnly day, CaPolicyInput input) => Standard.Evaluate(input, day).Controls
            .Single(r => r.Control == HardenedControl.Strength).State;
        var start = new DateOnly(2026, 12, 31);
        Check.Equal(ControlState.Verified, At(start, proposal), "three years through 2029");
        Check.Equal(ControlState.Verified, At(start.AddYears(1), proposal), "exact 2030 boundary");
        Check.Equal(ControlState.Failed, At(start.AddYears(1).AddDays(1), proposal), "projected expiry in 2031");
        Check.Equal(ControlState.Verified, At(start.AddYears(2), proposal with { InstalledOn = start }), "installed term stays anchored");
        Check.Equal(ControlState.Failed, At(start, proposal with { Term = new(3, 3) }), "equal terms");
        Check.Equal(ControlState.Failed, At(start, proposal with { LastSignature = end }), "late signature");
        Check.Equal(ControlState.Failed, At(start, proposal with { ProtectionThrough = start }), "insufficient protection");
        var answers = new Dictionary<string, string> { [LabPresets.Question] = LabPresets.Hardened,
            [DesignAnswers.QuestionAlgorithm] = "rsa", ["ca-key-size-rsa"] = "RSA-2048" };
        Check.True(CaTerm.OptionReason(answers, LabCa.QuestionRootValidity, "3", start) == null &&
            CaTerm.OptionReason(answers, LabCa.QuestionRootValidity, "5", start) != null, "designer cutoff");
        var legacy = Standard.Evaluate(shortLab with { LegacyVerificationOnly = true }, end.AddDays(1));
        Check.True(legacy.Controls.Single(r => r.Control == HardenedControl.Strength).State == ControlState.NotApplicable
            && PolicySummary.From(legacy.Controls).BlocksInstallation, "legacy verification cannot authorize new signing");
        Check.True(Row(HardenedControl.Strength, shortLab, Standard with { Root = new(MinimumStrength: 128) }).DesignConflict,
            "local floor");
        Check.Equal(Strength(Root with { Algorithm = "ECDSA-P384" }), ControlState.Verified, "long ECC");
        Check.Equal(Strength(Root with { Algorithm = "ML-DSA-87" }), ControlState.Pending, "experimental strength requires evidence");
    }

    public static void Devices()
    {
        var vm = Root with { Device = KeyDevice.VirtualTpm, Tpm = new TpmFacts { Available = true, RsaMaxBits = 3072 } };
        ControlResult Device(CaPolicyInput ca, HardenedPolicy? policy = null) => Row(HardenedControl.Custody, ca, policy);
        Check.True(Device(vm).BlocksInstallation && !Device(vm).DesignConflict, "await virtual acceptance");
        vm = vm with { VirtualBoundaryAccepted = true };
        Check.Equal(Device(vm).State, ControlState.Verified, "accepted VM boundary");
        Check.True(Device(vm, High).DesignConflict, "virtual custody excluded");
        Check.True(Device(vm, Standard with { Root = new(Custody: CustodyRequirement.Physical) }).DesignConflict, "physical only");
        Check.True(Device(vm with { Algorithm = "RSA-4096" }).DesignConflict, "observed TPM maximum");
        Check.Equal(Device(vm with { Tpm = null }).State, ControlState.Pending, "no TPM facts");
        foreach (var device in new[] { KeyDevice.Software, KeyDevice.BoundLater, KeyDevice.Simulator, KeyDevice.CloudHsm })
            Check.True(Device(Root with { Device = device }).DesignConflict, "root excludes " + device);
        Check.True(Device(Root with { DirectUsbOnHyperV = true }).DesignConflict, "Hyper-V direct USB");
        Check.True(Device(Root with { Device = KeyDevice.PhysicalTpm }, High).DesignConflict, "dedicated HSM required");
        Check.Equal(Device(Root with { Device = KeyDevice.CloudHsm, Tier = CaTier.Issuing }).State, ControlState.Verified, "online cloud");
        Check.True(HardenedPolicy.Separation(" DeviceA ", "devicea", true).DesignConflict, "shared device");
        Check.Equal(HardenedPolicy.Separation(null, "issuer", true).State, ControlState.Pending, "device unknown");
        Check.Equal(Row(HardenedControl.Generation, Root with { GeneratedInDevice = false }).State, ControlState.Failed, "imported key");
        Check.Equal(Row(HardenedControl.Export, Root with { PlaintextExportBlocked = false }).State, ControlState.Failed, "exportable");
        Check.Equal(Row(HardenedControl.Export, Root with { WrappedExportBlocked = false },
            Standard with { Root = new(ProhibitWrappedExport: true) }).State, ControlState.Failed, "no wrapped export");
    }

    public static void Recovery()
    {
        var rebuild = Root.Recovery with { Method = RecoveryMethod.Rebuild, RestoreSupported = false,
            BackupRequired = false, ProtectedBackup = null, Approval = new(true) };
        var ca = Root with { Recovery = rebuild };
        ControlResult RecoveryRow(CaPolicyInput input, HardenedPolicy? policy = null) => Row(HardenedControl.Recovery, input, policy);
        Check.True(RecoveryRow(ca).ExceptionApproved && RecoveryRow(ca).State == ControlState.Verified, "exercise credit with exception");
        Check.True(RecoveryRow(ca with { Witnessed = true }).BlocksInstallation, "witness required");
        Check.True(!RecoveryRow(ca with { Witnessed = true, Recovery = rebuild with { Approval = new(true, true) } }).BlocksInstallation,
            "witnessed approval");
        var pending = RecoveryRow(ca with { Recovery = rebuild with { ExercisePassed = null } });
        Check.True(!pending.BlocksInstallation && pending.State == ControlState.Pending, "exercise follows installation");
        Check.True(RecoveryRow(ca, Fips).DesignConflict, "FIPS requires explicit permission");
        Check.True(!RecoveryRow(ca, Fips with { PermitFipsRebuild = true }).DesignConflict, "authorized rebuild");
        Check.True(RecoveryRow(ca, High).DesignConflict, "mandatory restore");
        Check.True(RecoveryRow(ca with { Recovery = rebuild with { RestoreSupported = true } }).DesignConflict, "recoverable root");
        Check.Equal(RecoveryRow(ca with { Tier = CaTier.Issuing, Recovery = rebuild with { BackupRequired = true } }).State,
            ControlState.Pending, "required backup missing");
        Check.Equal(PolicySummary.From(Standard.Evaluate(ca, Today).Controls).Outcome, PolicyOutcome.MeetsWithExceptions,
            "rebuild remains visible");
    }

    public static void Authorization()
    {
        var auth = Root.Authorization with
        {
            Method = ProviderAuthentication.VendorPlaintext, Approval = new(true), VendorRequiresPersistence = true,
            DedicatedIdentity = true, DefaultsReplaced = true, StoreRestricted = true, VolumeAndBackupsProtected = true,
            ConnectorRestrictedOrUnused = true, RotationAndResponsePlan = true, AuditReviewed = true,
            DisconnectPlanned = true, Disconnected = true
        };
        ControlResult Review(AuthorizationReview a, HardenedPolicy? policy = null) =>
            Row(HardenedControl.Authorization, Root with { Authorization = a }, policy);
        Check.Equal(Review(auth).State, ControlState.AcceptedException, "approved exception");
        Check.True(Review(auth, High).DesignConflict, "no plaintext in High Assurance");
        Check.True(Review(auth with { ApprovedConfiguration = false }, Fips).BlocksInstallation, "CMVP restrictions prevail");
        Check.True(Review(auth with { Approval = null }).BlocksInstallation, "approval required");
        Check.True(Review(auth with { StoreRestricted = false }).BlocksInstallation, "access control required");
        var ceremony = Review(auth with { Disconnected = null });
        Check.True(ceremony.State == ControlState.Pending && !ceremony.BlocksInstallation, "disconnect evidence follows ceremony");
        foreach (var method in new[] { ProviderAuthentication.SharedAdmin, ProviderAuthentication.FactoryDefault })
            Check.Equal(Review(auth with { Method = method }).State, ControlState.Failed, "prohibited method");
        var rows = Fips.Evaluate(Root with { Authorization = auth }, Today).Controls
            .Append(HardenedPolicy.Separation("root", "issuer", true))
            .Append(HardenedPolicy.Compatibility(LabAdvisor.DcCertificates, ["RSA-3072", "RSA-2048"], true, true, true)).ToList();
        Check.Equal(rows.Select(r => r.Control).Distinct().Count(), 9, "all categories");
        Check.Equal(PolicySummary.From(rows), new PolicySummary(8, 9, PolicyOutcome.MeetsWithExceptions, false), "exception earns zero");
        rows.Add(ceremony);
        Check.Equal(PolicySummary.From(rows).Outcome, PolicyOutcome.Incomplete, "pending overrides exception");
        rows.Add(Review(auth with { DedicatedIdentity = false }));
        Check.Equal(PolicySummary.From(rows).Outcome, PolicyOutcome.Nonconforming, "failure overrides pending");
    }

    public static void Compatibility()
    {
        string[] rsa = ["RSA-3072", "RSA-3072", "RSA-2048"];
        string[] mixed = ["RSA-3072", "ECDSA-P384", "RSA-2048"];
        Check.True(HardenedPolicy.Compatibility(LabAdvisor.DcCertificates, mixed, true, true, true).DesignConflict, "mixed AD path");
        Check.True(HardenedPolicy.Compatibility(LabAdvisor.DcCertificates, ["", "ECDSA-P384", "RSA-2048"], null, null, null)
            .DesignConflict, "missing evidence cannot hide an incompatible issuer");
        Check.True(HardenedPolicy.Compatibility(LabAdvisor.NetworkDevices, rsa, false, null, null).DesignConflict, "no RSA provider");
        var web = HardenedPolicy.Compatibility(LabAdvisor.ServerTls, ["ECDSA-P384", "ECDSA-P384"], true, true, true);
        Check.Equal(web.State, ControlState.Verified, "independent ECC path");
        var failed = HardenedPolicy.Compatibility(LabAdvisor.DcCertificates, rsa, true, true, false);
        Check.True(failed.State == ControlState.Failed && !failed.BlocksInstallation, "application failed after TLS");
        var excluded = HardenedPolicy.Compatibility(LabAdvisor.NetworkDevices, mixed, false, null, null, inScope: false);
        Check.Equal(PolicySummary.From([excluded]).Outcome, PolicyOutcome.NotAssessed, "empty scope");
        Check.Equal(PolicySummary.From([web, excluded]).Applicable, 1, "exclude out-of-scope clients");
    }
}
