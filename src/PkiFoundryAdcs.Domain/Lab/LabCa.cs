namespace PkiFoundryAdcs.Domain;

/// <summary>The person marked a lab CA installed. Foundry records what the person told it.</summary>
public sealed class CaInstall
{
    public required string Module { get; set; }

    public required string Key { get; set; }

    public required string Name { get; set; }

    /// <summary>The -KeyAlgorithm the design had when the CA was marked installed, such as ECDSA-P384.</summary>
    public required string KeyAlgorithm { get; set; }

    public required DateTimeOffset InstalledAt { get; set; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CaIdentity? Identity { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CaProvider? PlannedProvider { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CaTerm? PlannedTerm { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? CertificateId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PublicKeyId { get; set; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? InstallationId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentInstallationId { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? Offline { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? PreflightId { get; init; }

    /// <summary>
    /// The person finished a guide that included the CA audit lines (Hardened). What they marked, not
    /// something Foundry read from the CA.
    /// </summary>
    public bool AuditLines { get; set; }
}

/// <summary>
/// The CA steps: which machine each one installs, the lines for it built from the recorded design, and which CAs the
/// person marked installed. It only formats text. Foundry does not run these lines.
/// </summary>
public static class LabCa
{
    /// <summary>One tier: an online Enterprise Root CA.</summary>
    public const string EnterpriseRoot = "lab-ad-cs";

    /// <summary>A separate root on a workgroup machine, offline in a two- or three-tier design.</summary>
    public const string Root = "lab-root-ca";

    /// <summary>The Enterprise Subordinate CA the root issues.</summary>
    public const string Enterprise = "lab-enterprise-ca";

    /// <summary>Extra hierarchies use the same steps, numbered: lab-root-ca-2, lab-enterprise-ca-3, and so on.</summary>
    public const string Root2 = "lab-root-ca-2";

    public const string Enterprise2 = "lab-enterprise-ca-2";

    public const string Root3 = "lab-root-ca-3";

    public const string Enterprise3 = "lab-enterprise-ca-3";

    public const string Publishing = "lab-ca-publishing";

    public const string Publishing2 = "lab-ca-publishing-2";

    public const string Publishing3 = "lab-ca-publishing-3";

    public const string QuestionRootValidity = "ca-root-validity-years";

    public const string QuestionIssuingValidity = "ca-issuing-validity-years";

    public const int DefaultRootValidityYears = 10;

    public const int DefaultIssuingValidityYears = 5;

    public static int RootValidityYears(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(QuestionRootValidity, out var raw) && int.TryParse(raw, out var years) && years is >= 1 and <= 30
            ? years
            : DefaultRootValidityYears;

    public static int RootValidityYears(LabProject project) => RootValidityYears(DesignAnswers.Latest(project.Answers));

    public static int IssuingValidityYears(IReadOnlyDictionary<string, string> answers) =>
        answers.TryGetValue(QuestionIssuingValidity, out var raw) && int.TryParse(raw, out var years) && years is >= 1 and <= 20
            ? years
            : DefaultIssuingValidityYears;

    public static int IssuingValidityYears(LabProject project) => IssuingValidityYears(DesignAnswers.Latest(project.Answers));

    /// <summary>
    /// Evaluates configured CA certificate lifetimes against NIST IR 8547 Table 2.
    /// RSA and ECDSA at 112 bits of classical strength or more are deprecated after 2030 and disallowed after 2035.
    /// Returns null when the design has no classical hierarchy, or when those certificates expire by 2030.
    /// </summary>
    public static string? ValidityAdvisory(IReadOnlyDictionary<string, string> answers, int? currentYear = null)
    {
        var year = currentYear ?? DateTimeOffset.UtcNow.Year;
        var rootYears = RootValidityYears(answers);
        var issuingYears = IssuingValidityYears(answers);
        var rootExpiry = year + rootYears;
        var issuingExpiry = year + issuingYears;
        var hierarchies = LabHierarchies.All(answers);
        var hasRsa2048 = hierarchies.Any(h => string.Equals(h.KeyAlgorithm, "RSA-2048", StringComparison.OrdinalIgnoreCase));
        var hasRsa = hierarchies.Any(h => h.Family == "rsa");
        var hasEcc = hierarchies.Any(h => h.Family == "ecc");
        var hasMlDsa = hierarchies.Any(h => h.IsMlDsa);

        var classicalExpiry = Math.Max(rootExpiry, issuingExpiry);
        var crosses2030 = hasRsa || hasEcc ? classicalExpiry > 2030 : false;
        var crosses2035 = hasRsa || hasEcc ? classicalExpiry > 2035 : false;
        if (!crosses2030)
            return null;

        var pqcNote = hasMlDsa
            ? " A parallel ML-DSA hierarchy is a migration path. CNSA 2.0 signatures are ML-DSA-87."
            : " CNSA 2.0 signatures are ML-DSA-87.";
        var sizeNote = hasRsa2048
            ? " RSA-2048 is inside that row, and so are larger RSA sizes and ECDSA."
            : "";
        var horizon = crosses2035
            ? $" A {rootYears}-year classical root issued in {year} expires around {rootExpiry}, after the 2035 disallowance."
            : $" A certificate in this design expires around {classicalExpiry}, after the 2030 deprecation.";
        return "NIST IR 8547 Table 2: RSA and ECDSA at 112 bits of classical strength or more are deprecated after 2030 and disallowed after 2035."
            + sizeNote
            + horizon
            + pqcNote;
    }

    public static string RequestFileFor(string folder, int hierarchy, string slug = "lab") =>
        hierarchy == 1 ? folder + "\\" + slug + "-issuing.req" : folder + "\\" + slug + "-issuing-" + hierarchy + ".req";

    public static string RequestFileFor(LabProject project, int hierarchy) =>
        RequestFileFor(LabWorkspace.Folder(project), hierarchy, LabWorkspace.RequestSlug(project));

    public static string IssuedFileFor(string folder, int hierarchy, string slug = "lab") =>
        hierarchy == 1 ? folder + "\\" + slug + "-issuing.cer" : folder + "\\" + slug + "-issuing-" + hierarchy + ".cer";

    public static string IssuedFileFor(LabProject project, int hierarchy) =>
        IssuedFileFor(LabWorkspace.Folder(project), hierarchy, LabWorkspace.RequestSlug(project));

    public static bool IsCaStep(string moduleId) => moduleId == EnterpriseRoot || IsRoot(moduleId) || IsEnterprise(moduleId);

    public static bool IsRoot(string moduleId) => moduleId == Root || moduleId.StartsWith("lab-root-ca-", StringComparison.Ordinal);

    public static bool IsEnterprise(string moduleId) => moduleId == Enterprise || moduleId.StartsWith("lab-enterprise-ca-", StringComparison.Ordinal);

    public static bool IsPublishing(string moduleId) => moduleId == Publishing || moduleId.StartsWith("lab-ca-publishing-", StringComparison.Ordinal);

    public static bool IsTemplates(string moduleId) => moduleId == "lab-certificate-templates" || moduleId.StartsWith("lab-templates-", StringComparison.Ordinal);

    /// <summary>The root step of the hierarchy a step belongs to.</summary>
    public static string RootOf(string moduleId) => Hierarchy(moduleId) == 1 ? Root : "lab-root-ca-" + Hierarchy(moduleId);

    /// <summary>The enterprise issuing CA step of the hierarchy a step belongs to.</summary>
    public static string EnterpriseOf(string moduleId) => Hierarchy(moduleId) == 1 ? Enterprise : "lab-enterprise-ca-" + Hierarchy(moduleId);

    /// <summary>The hierarchy a step belongs to. The primary steps are 1. lab-root-ca-3 is 3.</summary>
    public static int Hierarchy(string moduleId)
    {
        if (IsRoot(moduleId) || IsEnterprise(moduleId) || IsPublishing(moduleId) || IsTemplates(moduleId))
        {
            var dash = moduleId.LastIndexOf('-');
            if (dash > 0 && int.TryParse(moduleId[(dash + 1)..], out var number) && number >= 2)
                return number;
        }

        return 1;
    }

    /// <summary>
    /// The -KeyAlgorithm the CA a step installs uses, from that hierarchy.
    /// In a two-tier ML-DSA hierarchy, follows Microsoft's Pure ML-DSA pilot (ML-DSA-87 offline root -> ML-DSA-65 issuing CA).
    /// </summary>
    public static string? KeyAlgorithm(LabProject project, string moduleId)
    {
        var answers = DesignAnswers.Latest(project.Answers);
        var hierarchy = LabHierarchies.ByNumber(answers, Hierarchy(moduleId));
        if (hierarchy is null)
            return null;
        if (moduleId == EnterpriseRoot)
            return hierarchy.KeyAlgorithm;
        if (IsRoot(moduleId) && hierarchy.IsMlDsa && (LabHierarchies.IsTwoTier(answers) || hierarchy.Number > 1))
            return hierarchy.RootKeyAlgorithm;
        return hierarchy.IssuingKeyAlgorithm;
    }

    /// <summary>The machine a CA step installs, or null when the design has none for it.</summary>
    public static LabMachine? Machine(LabInventoryPlan plan, string moduleId)
    {
        if (moduleId == EnterpriseRoot)
            return plan.Machines.FirstOrDefault(machine => machine.Key == LabNames.RootCa && machine.ReadinessRole == "enterprise-ca");
        var number = Hierarchy(moduleId);
        if (IsRoot(moduleId))
        {
            var key = number == 1 ? LabNames.RootCa : "root-ca-" + number;
            return plan.Machines.FirstOrDefault(machine => machine.Key == key && (number == 1 ? machine.ReadinessRole == "root-ca" : true));
        }

        if (IsEnterprise(moduleId) || IsPublishing(moduleId) || IsTemplates(moduleId))
        {
            var key = number == 1 ? LabNames.IssuingCa : "issuing-ca-" + number;
            return plan.Machines.FirstOrDefault(machine => machine.Key == key);
        }

        return null;
    }

    /// <summary>The CA common name the step installs. The publishing and OCSP steps use the same names.</summary>
    public static string CaName(LabProject project, string moduleId) =>
        IsEnterprise(moduleId) || IsPublishing(moduleId)
            ? LabCaNames.Issuing(project, Hierarchy(moduleId))
            : LabCaNames.Root(project, Hierarchy(moduleId));

    /// <summary>The root name of the hierarchy a step belongs to.</summary>
    public static string RootName(LabProject project, string moduleId) => LabCaNames.Root(project, Hierarchy(moduleId));

    /// <summary>The script a step runs on its CA.</summary>
    public static string ScriptName(string moduleId) => moduleId == EnterpriseRoot
        ? "New-LabEnterpriseRootCa.ps1"
        : IsRoot(moduleId) ? "New-LabRootCa.ps1" : "New-LabEnterpriseSubordinateCa.ps1";

    public const string ApproveScriptName = "Approve-LabSubordinateRequest.ps1";

    public static string RootCertificate(string folder, LabMachine root, string rootName) => folder + "\\" + root.Name + "_" + rootName + ".crt";

    public static string RootCrl(string folder, string rootName) => folder + "\\" + rootName + ".crl";

    public static string? TpmProblem(LabProject project, LabInventoryPlan plan, string moduleId)
    {
        if (Machine(plan, moduleId) is not { } machine || KeyAlgorithm(project, moduleId) is not { } key
            || !string.Equals(ProviderName(project, moduleId, key), LabKeyStorage.TpmName, StringComparison.OrdinalIgnoreCase))
            return null;
        if (HardenedLab.Target(project, moduleId) is { } target &&
            HardenedLab.ProviderFor(project, target, key) is { } provider &&
            LabCaChoices.DeviceProblem(project, machine, provider.Device) is { } issue)
            return machine.Name + " · " + issue;
        var tpm = ObservationStore.ExactReadinessFor(project, machine)?.Tpm;
        return LabKeyStorage.TpmSupport(key, tpm) == false ? LabKeyStorage.TpmMismatch(machine.Name, key, tpm) : null;
    }

    /// <summary>The line that installs an Enterprise Root CA (one tier) or a standalone root, with the design's key.</summary>
    public static string? InstallLine(LabProject project, LabInventoryPlan plan, string moduleId, DateTimeOffset? at = null)
    {
        if (KeyAlgorithm(project, moduleId) is not { } key || CaPreflight.Problem(project, moduleId, at) is not null)
            return null;
        switch (moduleId)
        {
            case EnterpriseRoot:
            {
                var line = Provider(".\\" + ScriptName(moduleId) + " -Lab -CACommonName \"" + LabCaNames.Root(project) + "\" -KeyAlgorithm " + key, project, moduleId, key)
                    + PolicyArgument(project);
                if (CaPreflight.Applies(project) || DesignAnswers.Value(project, QuestionRootValidity) != null || CaTerm.ForModule(project, moduleId).RootYears != DefaultRootValidityYears)
                    line += " -ValidityYears " + CaTerm.ForModule(project, moduleId).RootYears;
                return line;
            }
            case string root when IsRoot(root):
            {
                // An ML-DSA hierarchy keeps its key in the Microsoft Software Key Storage Provider. The TPM
                // provider cannot hold ML-DSA. Another hierarchy in the same lab can still use the TPM.
                var command = ".\\" + ScriptName(root) + " -Lab -CACommonName \"" + CaName(project, root) + "\" -KeyAlgorithm " + key;
                var line = Provider(command, project, moduleId, key);
                // The root publishes into the forest's configuration partition, which is named after the forest root.
                var forest = DirectoryTarget.ForestRoot(project);
                if (JourneyPlanner.ForestMode(project) != JourneyPlanner.ForestNone && !string.IsNullOrWhiteSpace(forest))
                    line += " -ForestDnsName " + forest.Trim();
                if (plan.Machines.Any(machine => machine.ReadinessRole == "publication"))
                    line += " -HttpBaseUrl " + LabUrls.Http(project);
                // One issuing CA under this root. A policy CA in the design is left unconstrained:
                // path length 1 would stop that policy CA from signing the issuing CA.
                if (IssuesOneSubordinate(plan, root) || LabRootCeremony.IsOn(project))
                    line += " -IssuesSubordinate";
                var term = CaTerm.ForModule(project, moduleId);
                var rootYears = term.RootYears;
                if (UsesCaCards(project) && CaTerm.Cutoff(key, CaPreflight.Applies(project)) is { } limit)
                    line += $" -ExpiryLimit {limit:yyyy-MM-dd}";
                if (rootYears != DefaultRootValidityYears)
                    line += " -ValidityYears " + rootYears;
                var issuingYears = term.IssuingYears ?? (LabDesigner.Architecture(DesignAnswers.Latest(project.Answers)) == LabPresets.SingleTier
                    ? Math.Min(rootYears, DefaultIssuingValidityYears) : IssuingValidityYears(project));
                if (issuingYears != DefaultIssuingValidityYears)
                    line += " -IssuedValidityYears " + issuingYears;
                return line;
            }
            default:
                return null;
        }
    }

    /// <summary>The enterprise CA's first run: it writes a request for the root, with the design's key.</summary>
    public static string? RequestLine(LabProject project) => RequestLine(project, Enterprise);

    /// <summary>A hierarchy's enterprise CA first run, with its own key and request file.</summary>
    public static string? RequestLine(LabProject project, string moduleId, DateTimeOffset? at = null)
    {
        if (!IsEnterprise(moduleId) || KeyAlgorithm(project, moduleId) is not { } key || CaPreflight.Problem(project, moduleId, at) is not null)
            return null;
        var hierarchy = Hierarchy(moduleId);
        var line = ".\\" + ScriptName(Enterprise) + " -Lab -CACommonName \"" + CaName(project, moduleId) + "\" -KeyAlgorithm " + key + " -RequestFile " + LabHost.PathArg(RequestFileFor(project, hierarchy));
        var years = CaTerm.ForModule(project, moduleId).IssuingYears ?? IssuingValidityYears(project);
        if (years != DefaultIssuingValidityYears)
            line += " -IssuingValidityYears " + years;
        return Provider(line, project, moduleId, key) + PolicyArgument(project);
    }

    /// <summary>
    /// A hardened lab names where a practice statement would be published. The file is not written.
    /// The offline root does not get this argument: a policy on the root certificate applies to every certificate it signs.
    /// </summary>
    private static string PolicyArgument(LabProject project)
    {
        if (LabDesigner.Architecture(DesignAnswers.Latest(project.Answers)) != LabPresets.Hardened)
            return "";
        return " -PolicyUrl \"" + LabUrls.Http(project) + "/cps.txt\"";
    }

    /// <summary>The root signs exactly one subordinate, so the install can cap that certificate at path length 0.</summary>
    private static bool IssuesOneSubordinate(LabInventoryPlan plan, string moduleId)
    {
        if (plan.Machines.Any(machine => machine.Key == LabNames.PolicyCa))
            return false;
        var number = Hierarchy(moduleId);
        var issuing = number == 1 ? LabNames.IssuingCa : "issuing-ca-" + number;
        return plan.Machines.Any(machine => machine.Key == issuing);
    }

    /// <summary>RSA may use a CSP. ECDSA and ML-DSA stay on a KSP. ML-DSA cannot use the TPM provider.</summary>
    private static string? ProviderName(LabProject project, string moduleId, string key) =>
        HardenedLab.Target(project, moduleId) is { } target
            ? HardenedLab.ProviderFor(project, target, key)?.Name : LabKeyStorage.NameFor(project, key);

    public static string ReviewId(LabProject project, string module) =>
        project.Hardened!.Preflights.Last(r => r.Configuration.Identity.Target == HardenedLab.Target(project, module)).Id;

    private static string Provider(string line, LabProject project, string moduleId, string key)
    {
        var name = ProviderName(project, moduleId, key);
        if (CaPreflight.Applies(project) && HardenedLab.Identity(project, moduleId) is { Provider: { } provider } ca)
            line += $" -ExpectedHost {ca.Host} -ExpectedApi {provider.Api} -ExpectedAlgorithm {ca.Algorithm} -PreflightId {ReviewId(project, moduleId)}";
        return name is null ? line : line + " -KeyStorageProvider \"" + name.Replace("\"", "", StringComparison.Ordinal) + "\"";
    }

    /// <summary>On the root: issue the enterprise CA's request.</summary>
    private static bool UsesCaCards(LabProject project) =>
        CaPreflight.Applies(project) || LabCaChoices.Applies(DesignAnswers.Latest(project.Answers));

    private static string IssuancePolicy(LabProject project, string module)
    {
        if (!UsesCaCards(project) || CaTerm.ForModule(project, module).IssuingYears is not { } years) return "";
        var args = $" -PlannedYears {years}";
        if (CaTerm.Cutoff(KeyAlgorithm(project, module)!, CaPreflight.Applies(project)) is { } limit)
            args += $" -ExpiryLimit {limit:yyyy-MM-dd}";
        if (Installed(project, RootOf(module))?.CertificateId is { Length: 40 } hash && hash.All(char.IsAsciiHexDigit))
            args += " -ParentThumbprint " + hash;
        if (HardenedLab.Configuration(project, module)?.LastSignature is { } last)
            args += $" -LastSignature {last:yyyy-MM-dd}";
        return args;
    }

    public static string ApproveLineFor(string folder, int hierarchy, string slug = "lab") =>
        ".\\" + ApproveScriptName + " -Lab -RequestFile " + LabHost.PathArg(RequestFileFor(folder, hierarchy, slug)) + " -CertificateFile " + LabHost.PathArg(IssuedFileFor(folder, hierarchy, slug));

    public static string ApproveLineFor(LabProject project, int hierarchy, DateTimeOffset? at = null)
    {
        var module = Enterprise + (hierarchy == 1 ? "" : "-" + hierarchy);
        if (Machine(LabInventory.Plan(project), module) == null || CaPreflight.Problem(project, module, at) != null) return "";
        var line = ApproveLineFor(LabWorkspace.Folder(project), hierarchy, LabWorkspace.RequestSlug(project));
        if (UsesCaCards(project) && Machine(LabInventory.Plan(project), RootOf(module)) is { } parent)
            line += $" -ParentHost {parent.Name} -ParentName \"{RootName(project, module)}\" -IssuerName \"{CaName(project, module)}\"" + IssuancePolicy(project, module);
        if (CaPreflight.Applies(project) && HardenedLab.Identity(project, RootOf(module)) is { Provider: { } provider } root)
            line += $" -ExpectedHost {root.Host} -ExpectedRoot \"{RootName(project, module)}\" -ExpectedProvider \"{provider.Name}\""
                + $" -PreflightId {ReviewId(project, RootOf(module))} -ExpectedApi {provider.Api} -ExpectedAlgorithm {root.Algorithm} -ExpectedIssuer \"{CaName(project, module)}\"";
        return line;
    }

    /// <summary>On the root, after it issued the request: one folder with the three files the enterprise CA needs.</summary>
    public static string[] ResponseFiles(LabProject project, LabMachine root, int hierarchy) =>
    [
        Path.GetFileName(IssuedFileFor(project, hierarchy)),
        root.Name + "_" + LabCaNames.Root(project, hierarchy) + ".crt",
        LabCaNames.Root(project, hierarchy) + ".crl"
    ];

    public static string GatherLine(LabProject project, LabMachine issuing, int hierarchy = 1, string? responseFolder = null)
    {
        var root = Machine(LabInventory.Plan(project), hierarchy == 1 ? Root : Root + "-" + hierarchy)
            ?? throw new InvalidOperationException("Missing parent for CA response.");
        var names = ResponseFiles(project, root, hierarchy);
        var dest = responseFolder == null
            ? "(Join-Path " + LabHost.Quote(Path.Combine(LabWorkspace.Folder(project), "for-" + issuing.Name)) + " ([guid]::NewGuid().ToString('N')))"
            : LabHost.Quote(responseFolder);
        return "$carry = " + dest + "; $enroll = Join-Path $env:windir 'System32\\CertSrv\\CertEnroll'; "
            + "$files = @(" + LabHost.Quote(IssuedFileFor(project, hierarchy)) + ", (Join-Path $enroll " + LabHost.Quote(names[1])
            + "), (Join-Path $enroll " + LabHost.Quote(names[2]) + ")); "
            + "foreach ($f in $files) { if (!(Test-Path -LiteralPath $f -PathType Leaf)) { throw \"Missing CA response file: $f\" } }; "
            + "if (Test-Path -LiteralPath $carry) { throw 'Response already staged. Review the existing response before repeating.' }; "
            + "New-Item -ItemType Directory -Path $carry -ErrorAction Stop | Out-Null; "
            + "Copy-Item -LiteralPath $files -Destination $carry -ErrorAction Stop; Get-ChildItem -LiteralPath $carry | Format-List FullName, Length";
    }

    /// <summary>The enterprise CA's second run: it publishes the root, installs the issued certificate, and starts.</summary>
    public static string InstallSubordinateLine(LabProject project, LabMachine root) => InstallSubordinateLine(project, root, Enterprise);

    public static string InstallSubordinateLine(LabProject project, LabMachine root, string moduleId, DateTimeOffset? at = null)
    {
        if (!IsEnterprise(moduleId) || CaPreflight.Problem(project, moduleId, at) != null
            || Machine(LabInventory.Plan(project), RootOf(moduleId))?.Name != root.Name) return "";
        var folder = LabWorkspace.Folder(project);
        var rootName = RootName(project, moduleId);
        var line = ".\\" + ScriptName(Enterprise) + " -Lab -CACommonName \"" + CaName(project, moduleId) + "\" -IssuedCertificate " + LabHost.PathArg(IssuedFileFor(project, Hierarchy(moduleId)))
            + " -RootCertificate \"" + RootCertificate(folder, root, rootName) + "\" -RootCrl \"" + RootCrl(folder, rootName) + "\" -RootServerName " + root.Name;
        line += IssuancePolicy(project, moduleId);
        return CaPreflight.Applies(project) ? Provider(line, project, moduleId, KeyAlgorithm(project, moduleId)!)
            + " -OriginalRequest " + LabHost.PathArg(RequestFileFor(project, Hierarchy(moduleId))) : line;
    }

    /// <summary>
    /// A read-only check on a CA: the service, and the CA certificate's key and signature, to compare with the design.
    /// </summary>
    public static string Verify(LabProject project, string moduleId) =>
        "Get-Service CertSvc | Format-Table Name, Status -AutoSize" + Environment.NewLine
        + "Get-ChildItem Cert:\\LocalMachine\\My | Where-Object { $_.Subject -like 'CN=" + CaName(project, moduleId) + "*' } | "
        + "Format-List Subject, NotAfter, @{ n = 'Key'; e = { $_.PublicKey.Oid.FriendlyName + ' ' + $_.PublicKey.Oid.Value } }, @{ n = 'Signature'; e = { $_.SignatureAlgorithm.FriendlyName + ' ' + $_.SignatureAlgorithm.Value } }";

    /// <summary>
    /// A standalone root that is online issues certificates itself, with no CA under it (the Single-tier lab). An
    /// offline root only ever signs the CA below it.
    /// </summary>
    public static bool IssuesDirectly(LabInventoryPlan plan) => Machine(plan, Root) is { Offline: false };

    /// <summary>The root install has no CRL location to give, so the script asks the person to type CONTINUE.</summary>
    public static bool NoCrlLocation(string installLine) =>
        !installLine.Contains(" -ForestDnsName ", StringComparison.Ordinal) && !installLine.Contains(" -HttpBaseUrl ", StringComparison.Ordinal);

    public static string TestInf(string folder) => folder + "\\pqc-test.inf";
    public static string TestCertificate(string folder) => folder + "\\pqc-test.cer";

    private static string TestRequest(string folder) => LabHost.PathArg(folder + "\\pqc-test.req");

    private static string TestConfig(string rootName) => "\"$env:COMPUTERNAME\\" + rootName + "\"";

    /// <summary>
    /// A request for a TLS server certificate with a new ECDSA P-256 key in the machine store. The key stays classical
    /// so any client can read it; the CA's signature on the certificate is what carries the CA's ML-DSA.
    /// </summary>
    public static string TestRequestLine(string folder) =>
        "Set-Content -LiteralPath " + LabHost.PathArg(TestInf(folder)) + " -Value '[NewRequest]', 'Subject = \"CN=pqc-test.lab\"', 'KeyAlgorithm = ECDSA_P256', 'KeyLength = 256', "
        + "'ProviderName = \"Microsoft Software Key Storage Provider\"', 'MachineKeySet = TRUE', 'RequestType = PKCS10', "
        + "'[EnhancedKeyUsageExtension]', 'OID = 1.3.6.1.5.5.7.3.1'; certreq -new -q -f " + LabHost.PathArg(TestInf(folder)) + " " + TestRequest(folder);

    /// <summary>
    /// A standalone CA holds the request; the line keeps its request ID in $id for the next lines. Every certreq line
    /// passes -f: a pending submit leaves a .rsp file that retrieve writes again, and with -q alone certreq refuses to
    /// overwrite it (ERROR_FILE_EXISTS), so nothing is retrieved. -f also lets the steps run a second time.
    /// </summary>
    public static string TestSubmitLine(string rootName, string folder) =>
        "$out = certreq -submit -q -f -config " + TestConfig(rootName) + " " + TestRequest(folder) + " " + LabHost.PathArg(TestCertificate(folder)) + "; $out; "
        + "$id = [regex]::Match(($out -join ' '), 'RequestId:\\s*\"?(\\d+)').Groups[1].Value; 'Request ' + $id";

    public const string TestIssueLine = "certutil -resubmit $id";

    public static string TestRetrieveLine(string rootName, string folder) =>
        "certreq -retrieve -q -f -config " + TestConfig(rootName) + " $id " + LabHost.PathArg(TestCertificate(folder))
        + "; if ($LASTEXITCODE -eq 0) { certreq -accept -machine -q " + LabHost.PathArg(TestCertificate(folder)) + " } else { 'Retrieve failed, so nothing was installed. Check that $id holds the request ID.' }";

    public static string TestCheck(string folder) =>
        "$c = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2 " + LabHost.Quote(TestCertificate(folder)) + "; "
        + "$c | Format-List Subject, Issuer, NotAfter, @{ n = 'Key'; e = { $_.PublicKey.Oid.FriendlyName } }, @{ n = 'Signature'; e = { $_.SignatureAlgorithm.FriendlyName + ' ' + $_.SignatureAlgorithm.Value } }";

    /// <summary>What the test certificate's signature should show: the CA key's algorithm.</summary>
    public static string SignatureExpect(string key) => key switch
    {
        _ when key.StartsWith("RSA-", StringComparison.Ordinal) => "Signature should be sha256RSA.",
        "ECDSA-P256" => "Signature should be sha256ECDSA.",
        "ECDSA-P384" => "Signature should be sha384ECDSA.",
        "ECDSA-P521" => "Signature should be sha512ECDSA.",
        "ML-DSA-44" => "Signature should show 2.16.840.1.101.3.4.3.17 (ML-DSA-44).",
        "ML-DSA-65" => "Signature should show 2.16.840.1.101.3.4.3.18 (ML-DSA-65).",
        "ML-DSA-87" => "Signature should show 2.16.840.1.101.3.4.3.19 (ML-DSA-87).",
        _ => ""
    };

    /// <summary>The Certification Services audit subcategory, by GUID so the line works in any Windows language.</summary>
    public const string AuditSubcategory = "{0CCE9221-69AE-11D9-BED3-505054503030}";

    /// <summary>
    /// Turns on CA auditing: every AuditFilter category (127), and Certification Services success and failure in the
    /// local audit policy, which the CA's events also need. CertSvc restarts to read the filter.
    /// </summary>
    public const string AuditLine =
        "certutil -setreg CA\\AuditFilter 127; auditpol /set /subcategory:\"" + AuditSubcategory + "\" /success:enable /failure:enable; Restart-Service certsvc";

    /// <summary>Reads both settings back. The filter should be 0x7f (127).</summary>
    public const string AuditCheck =
        "certutil -getreg CA\\AuditFilter; auditpol /get /subcategory:\"" + AuditSubcategory + "\"";

    // Numbered files execute in different script scopes. Keep the exact transcript path in this
    // console so another ceremony's transcript can never win a "most recently modified" lookup.
    public static string CeremonyStartFor(LabProject project)
    {
        var folder = LabHost.Quote(LabWorkspace.CeremonyFolder(project));
        return "New-Item -ItemType Directory -Force -Path " + folder + " | Out-Null; "
            + "$recordPath = Join-Path " + folder + " ('root-key-ceremony-' + $env:COMPUTERNAME + '-' + (Get-Date -Format yyyyMMdd-HHmmssfff) + '.txt'); "
            + "Start-Transcript -LiteralPath $recordPath -NoClobber -ErrorAction Stop; $env:FOUNDRY_ROOT_TRANSCRIPT = $recordPath";
    }

    public static string CeremonyEndFor(LabProject project)
    {
        var folder = LabHost.Quote(LabWorkspace.CeremonyFolder(project));
        return "if (!$env:FOUNDRY_ROOT_TRANSCRIPT -or (Split-Path -Parent $env:FOUNDRY_ROOT_TRANSCRIPT) -ne " + folder
            + ") { throw 'Use the same console that opened the ceremony record.' }; "
            + "Stop-Transcript -ErrorAction Stop; Get-FileHash -LiteralPath $env:FOUNDRY_ROOT_TRANSCRIPT -Algorithm SHA256 -ErrorAction Stop | Format-List Path, Hash; "
            + "Remove-Item Env:FOUNDRY_ROOT_TRANSCRIPT";
    }

    /// <summary>The key in words, with the hash the scripts sign with.</summary>
    public static string Describe(string key) => key switch
    {
        _ when key.StartsWith("RSA-", StringComparison.Ordinal) => "RSA " + key[4..] + "-bit, signed with SHA-256",
        "ECDSA-P256" => "ECDSA P-256, signed with SHA-256",
        "ECDSA-P384" => "ECDSA P-384, signed with SHA-384",
        "ECDSA-P521" => "ECDSA P-521, signed with SHA-512",
        _ when key.StartsWith("ML-DSA-", StringComparison.Ordinal) => key + " (post-quantum), which signs without a separate hash",
        _ => key
    };

    /// <summary>What the check should show for the design's key, in words.</summary>
    public static string Expect(string key) => key switch
    {
        _ when key.StartsWith("RSA-", StringComparison.Ordinal) => "Key should be RSA (1.2.840.113549.1.1.1) and Signature sha256RSA.",
        "ECDSA-P256" => "Key should be ECC (1.2.840.10045.2.1) and Signature sha256ECDSA.",
        "ECDSA-P384" => "Key should be ECC (1.2.840.10045.2.1) and Signature sha384ECDSA.",
        "ECDSA-P521" => "Key should be ECC (1.2.840.10045.2.1) and Signature sha512ECDSA.",
        "ML-DSA-44" => "Key and Signature should show 2.16.840.1.101.3.4.3.17 (ML-DSA-44).",
        "ML-DSA-65" => "Key and Signature should show 2.16.840.1.101.3.4.3.18 (ML-DSA-65).",
        "ML-DSA-87" => "Key and Signature should show 2.16.840.1.101.3.4.3.19 (ML-DSA-87).",
        _ => ""
    };

    // Old Hardened records stored the approved term only in the original preflight.
    internal static CaTerm? RecordedTerm(LabProject project, CaInstall mark) =>
        mark.PlannedTerm ?? (mark.PreflightId is { } id
            ? project.Hardened?.Preflights.FirstOrDefault(r => r.Id == id)?.Configuration.Term : null);

    public static CaInstall? Installed(LabProject project, string moduleId) =>
        Latest(project, moduleId) is { } mark && Mismatch(project, moduleId, mark) == null ? mark : null;

    public static string? StaleReason(LabProject project, string moduleId) =>
        Latest(project, moduleId) is { } mark ? Mismatch(project, moduleId, mark) : null;

    private static string? Mismatch(LabProject project, string moduleId, CaInstall mark)
    {
        var plan = LabInventory.Plan(project);
        if (Machine(plan, moduleId) is not { } machine || mark.Key != machine.Key
            || !string.Equals(mark.Name, machine.Name, StringComparison.OrdinalIgnoreCase))
            return $"The installation was recorded on {mark.Name}. Review the target machine.";
        var term = RecordedTerm(project, mark);
        var offline = mark.Offline ?? (IsRoot(moduleId) && term != null ? term.IssuingYears.HasValue : (bool?)null);
        if (offline != null && offline != machine.Offline)
            return machine.Offline ? "The recorded root was online. Review the offline root installation."
                : "The recorded root was offline. Review the online root installation.";
        var key = KeyAlgorithm(project, moduleId);
        if (mark.KeyAlgorithm != key) return $"Key changed from {mark.KeyAlgorithm} to {key}. Review installation.";
        var active = project.Hardened != null && CaPreflight.Applies(project);
        if (active != (mark.Identity != null)) return "The security profile changed. Review installation.";
        if (HardenedLab.Target(project, moduleId) is not { } target) return null;
        var answers = DesignAnswers.Latest(project.Answers);
        if (LabCaChoices.Problems(answers, target).FirstOrDefault() is { } error) return error;
        var prior = mark.Identity?.Provider ?? mark.PlannedProvider;
        var provider = HardenedLab.ProviderFor(project, target, key!);
        if ((active || prior != null || LabCaChoices.Provider(answers, target) != null) && prior != provider)
        {
            static string Label(CaProvider? p) => p?.Device switch
            {
                KeyDevice.Software => "Software " + p.Api.ToUpperInvariant(),
                KeyDevice.VirtualTpm => "Virtual TPM",
                KeyDevice.PhysicalTpm => "Physical TPM",
                _ => p?.Name ?? "unrecorded"
            };
            return Label(prior) == Label(provider) ? "The provider or device configuration changed. Review installation."
                : $"Provider changed from {Label(prior)} to {Label(provider)}. Review installation.";
        }
        if (active && mark.Identity != HardenedLab.Identity(project, moduleId))
            return "The CA identity or machine instance changed. Review installation.";
        if (TpmProblem(project, plan, moduleId) is { } tpm) return tpm;
        if (term != null || active || LabCaChoices.Years(answers, target) != null)
        {
            if (term == null) return "Confirm the original CA lifetime before reusing this record.";
            var years = CaTerm.For(project, target).Years(target.Tier);
            if (term.Years(target.Tier) != years)
                return $"Lifetime changed from {term.Years(target.Tier)} to {years} years. Review installation.";
        }
        if (IsEnterprise(moduleId))
        {
            var root = RootOf(moduleId);
            if (mark.ParentInstallationId != null || Latest(project, root) != null)
            {
                var parent = Installed(project, root);
                if (parent == null || parent.InstalledAt > mark.InstalledAt
                    || mark.ParentInstallationId != null && parent.InstallationId != mark.ParentInstallationId)
                    return "The parent installation changed. Review the issuing certificate against the current root.";
            }
        }
        return null;
    }

    /// <summary>The latest mark for a step's CA, whatever key it had.</summary>
    public static CaInstall? Latest(LabProject project, string moduleId) =>
        project.CaInstalls.LastOrDefault(item => item.Module == moduleId);

    public static void MarkInstalled(LabProject project, string moduleId, LabMachine machine, string keyAlgorithm, DateTimeOffset now,
        bool auditLines = false, string? certificateId = null, string? publicKeyId = null)
    {
        var active = project.Hardened != null && CaPreflight.Applies(project);
        var identity = !active ? null : HardenedLab.Identity(project, moduleId);
        var answers = DesignAnswers.Latest(project.Answers);
        var ordinary = !active && LabCaChoices.Applies(answers);
        if (active && (identity == null || identity.Host != machine.Name.ToUpperInvariant()
            || identity.Algorithm != keyAlgorithm || LabCa.Machine(LabInventory.Plan(project), moduleId)?.Key != machine.Key))
            throw new ArgumentException("The machine or key does not match the selected CA.");
        Unmark(project, moduleId);
        project.CaInstalls.Add(new CaInstall { Module = moduleId, Key = machine.Key, Name = machine.Name, KeyAlgorithm = keyAlgorithm,
            InstalledAt = now, AuditLines = auditLines, Identity = identity, CertificateId = certificateId, PublicKeyId = publicKeyId,
            PlannedProvider = ordinary ? HardenedLab.Identity(project, moduleId)?.Provider : null,
            PlannedTerm = ordinary || active ? CaTerm.ForModule(project, moduleId) : null,
            Offline = machine.Offline,
            ParentInstallationId = IsEnterprise(moduleId) ? Latest(project, RootOf(moduleId))?.InstallationId : null,
            PreflightId = identity == null ? null : project.Hardened?.Preflights.LastOrDefault(r => r.Configuration.Identity == identity)?.Id,
            InstallationId = Guid.NewGuid().ToString("N") });
    }

    public static void Unmark(LabProject project, string moduleId)
    {
        project.Hardened?.PriorInstalls.AddRange(project.CaInstalls.Where(item => item.Module == moduleId));
        project.CaInstalls.RemoveAll(item => item.Module == moduleId);
    }

    /// <summary>What a CA step still needs before it can be recorded.</summary>
    public static IReadOnlyList<string> Missing(LabProject project, string moduleId)
    {
        if (CaPreflight.Problem(project, moduleId) is { } problem)
            return [problem];
        var plan = LabInventory.Plan(project);
        if (Machine(plan, moduleId) is not { } machine)
            return [];
        if (KeyAlgorithm(project, moduleId) is not { } key)
            return ["Record the design with RSA, ECDSA, or ML-DSA first. The CA scripts need -KeyAlgorithm."];
        if (Installed(project, moduleId) is not null)
            return [];
        if (StaleReason(project, moduleId) is { } reason) return [machine.Name + " · " + reason];
        return ["Mark " + machine.Name + " installed with " + key + " before you record this step."];
    }
}
